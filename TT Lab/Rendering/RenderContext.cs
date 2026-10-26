using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using GlmSharp;
using Silk.NET.Core.Native;
using Silk.NET.OpenGL;
using TT_Lab.Assets;
using TT_Lab.Rendering.Buffers;
using TT_Lab.Rendering.Factories;
using TT_Lab.Rendering.Lighting;
using TT_Lab.Rendering.Materials;
using TT_Lab.Rendering.Native;
using TT_Lab.Rendering.Passes;
using TT_Lab.Rendering.Services;
using TT_Lab.Rendering.Shaders;
using GL = Silk.NET.OpenGL.GL;
using Shader = TT_Lab.Rendering.Shaders.Shader;

namespace TT_Lab.Rendering;

internal class RenderContext : IDisposable
{
    public GL Gl
    {
        get
        {
            Debug.Assert(_isGlAccessible, "Attempting to access rendering context outside of rendering loop");
            return _gl;
        }
    }

    public event Action<double>? Render;
    public event Action? ResizeFramebuffer;
    public event Action? Destroy;

    private bool _isInit = false;
    
    private RenderPass? _currentPass;
    private readonly Dictionary<string, ShaderProgram> _programs = [];
    private GL _gl;
    private readonly ConcurrentQueue<Action> _renderQueue = new();
    // What changed since its render transform was last taken (Renderable.ApplyRenderTransform)
    private readonly ConcurrentQueue<Renderable> _changedTransforms = new();
    // The batches whose kept instances changed (RenderBatch.MarkChanged)
    private readonly ConcurrentQueue<RenderBatch> _changedBatches = new();
    private bool _invalidated = true;
    private bool _isGlAccessible = true;
    private int _outputBuffer = -1;

    public RenderContext(GL gl)
    {
        _gl = gl;
        State = new GlStateCache(gl);
        InitRenderApi();
        InitServices();
    }

    private void InitRenderApi()
    {
        var version = Gl.GetStringS(GLEnum.Version);
        if (version == null)
        {
            throw new Exception("Failed to initialize OpenGL context");
        }
        
        var majorVersion = Gl.GetInteger(GLEnum.MajorVersion);
        if (majorVersion < 4)
        {
            throw new Exception("OpenGL version 4.6 or above is required for TT Lab");
        }

        var minorVersion = Gl.GetInteger(GLEnum.MinorVersion);
        if (minorVersion < 6)
        {
            throw new Exception("OpenGL version 4.6 or above is required for TT Lab");
        }
        
        Console.WriteLine($@"OpenGL version loaded: {version}");
        var renderer = Gl.GetStringS(StringName.Renderer);
        var vendor = Gl.GetStringS(StringName.Vendor);
        Console.WriteLine($@"Renderer: {renderer}");
        Console.WriteLine($@"Vendor: {vendor}");

        var maxTextureSize = Gl.GetInteger(GLEnum.MaxTextureSize);
        Console.WriteLine($@"Max texture size: {maxTextureSize}");
        
#if DEBUG
        Gl.Enable(EnableCap.DebugOutputSynchronous);
        Gl.DebugMessageCallback(DebugCallback, IntPtr.Zero);
#endif
        
        Gl.Enable(EnableCap.DepthTest);
        Gl.Enable(EnableCap.StencilTest);
        Gl.Enable(EnableCap.ScissorTest);
        Gl.Enable(EnableCap.Blend);
        Gl.CullFace(TriangleFace.FrontAndBack);
        Gl.DepthMask(true);
        Gl.DepthFunc(DepthFunction.Lequal);

        Bindless = BindlessTextures.Of(Gl);
        DrawsIndirect = Bindless != null;
        var colorVertShader = new Shader(this, ShaderType.VertexShader, "MainPass.vert");
        var colorFragShader = new Shader(this, ShaderType.FragmentShader, "MainPass.frag", Bindless != null ? Shader.ShaderSwitches.Bindless : Shader.ShaderSwitches.None);
        var program = new ShaderProgram(this, colorVertShader, colorFragShader);
        _programs.Add("Generic", program);
        WriteProgramUniforms(program);
        
        var lineVertShader = new Shader(this, ShaderType.VertexShader, "PrimitiveLine.vert");
        var lineFragShader = new Shader(this, ShaderType.FragmentShader, "PrimitiveLine.frag");
        _programs.Add("PrimitiveLine", new ShaderProgram(this, lineVertShader, lineFragShader));

        var shapeVertShader = new Shader(this, ShaderType.VertexShader, "PrimitiveShape.vert");
        var shapeFragShader = new Shader(this, ShaderType.FragmentShader, "PrimitiveShape.frag");
        _programs.Add("PrimitiveShape", new ShaderProgram(this, shapeVertShader, shapeFragShader));

        var gridVertShader = new Shader(this, ShaderType.VertexShader, "PrimitiveGrid.vert");
        var gridFragShader = new Shader(this, ShaderType.FragmentShader, "PrimitiveGrid.frag");
        _programs.Add("PrimitiveGrid", new ShaderProgram(this, gridVertShader, gridFragShader));

        var particleVertShader = new Shader(this, ShaderType.VertexShader, "Particle.vert");
        var particleFragShader = new Shader(this, ShaderType.FragmentShader, "Particle.frag");
        _programs.Add("Particle", new ShaderProgram(this, particleVertShader, particleFragShader));

        var distortionVertShader = new Shader(this, ShaderType.VertexShader, "ParticleDistortion.vert");
        var distortionFragShader = new Shader(this, ShaderType.FragmentShader, "ParticleDistortion.frag");
        _programs.Add("ParticleDistortion", new ShaderProgram(this, distortionVertShader, distortionFragShader));

        var screenVertShader = new Shader(this, ShaderType.VertexShader, "ScreenRender.vert");
        var screenFlipFragShader = new Shader(this, ShaderType.FragmentShader, "ScreenHorizontalFlip.frag");
        var screenFlipProgram = new ShaderProgram(this, screenVertShader, screenFlipFragShader);
        _programs.Add("ScreenFlipX", screenFlipProgram);
        WriteProgramUniforms(screenFlipProgram);

        var screenFogFragShader = new Shader(this, ShaderType.FragmentShader, "ScreenFog.frag");
        _programs.Add("ScreenFog", new ShaderProgram(this, screenVertShader, screenFogFragShader));
    }

    [MemberNotNull(nameof(SkeletonManager))]
    [MemberNotNull(nameof(MeshBuilder))]
    [MemberNotNull(nameof(BatchService))]
    [MemberNotNull(nameof(TextureService))]
    [MemberNotNull(nameof(MaterialFactory))]
    [MemberNotNull(nameof(MeshFactory))]
    [MemberNotNull(nameof(MeshService))]
    [MemberNotNull(nameof(SceneInstanceFactory))]
    [MemberNotNull(nameof(PassService))]
    [MemberNotNull(nameof(PrimitiveRenderer))]
    [MemberNotNull(nameof(MaterialService))]
    [MemberNotNull(nameof(Instances))]
    [MemberNotNull(nameof(Samplers))]
    [MemberNotNull(nameof(Materials))]
    [MemberNotNull(nameof(VertexPool))]
    [MemberNotNull(nameof(IndirectDraws))]
    [MemberNotNull(nameof(ScreenCopy))]
    private void InitServices()
    {
        IndirectDraws = new IndirectDraws(this);
        ScreenCopy = new ScreenCopy(this);
        Instances = new InstanceBuffer(this);
        Samplers = new TextureSamplers(this);
        Materials = new MaterialTable(this);
        VertexPool = new VertexPool(this);
        PrimitiveRenderer = new PrimitiveRenderer(this);
        SkeletonManager = new TwinSkeletonManager(this);
        MeshBuilder = new MeshBuilder(this);
        BatchService = new BatchService(this);
        TextureService = new TextureService(this);
        MaterialFactory = new MaterialFactory(TextureService);
        MeshFactory = new MeshFactory(this, MeshBuilder, MaterialFactory);
        MeshService = new MeshService(MeshFactory);
        SceneInstanceFactory = new SceneInstanceFactory(MeshService, SkeletonManager);
        PassService = new PassService(this);
        MaterialService = new MaterialService(this, MaterialFactory);
    }
    
    public GlStateCache State { get; }
    public InstanceBuffer Instances { get; private set; }
    public TextureSamplers Samplers { get; private set; }
    public MaterialTable Materials { get; private set; }
    public VertexPool VertexPool { get; private set; }
    public IndirectDraws IndirectDraws { get; private set; }
    public ScreenCopy ScreenCopy { get; private set; }

    /// <summary>
    /// Bindless textures, none when the driver can't draw a pass's batches in indirect draws
    /// </summary>
    public BindlessTextures? Bindless { get; private set; }

    /// <summary>
    /// Whether the passes' batches are drawn in indirect draws (<see cref="Rendering.IndirectDraws"/>), only with bindless textures
    /// </summary>
    public bool DrawsIndirect { get; set; }
    // Camera the current frame gets rendered from, only valid on the render thread while rendering
    public FrameCamera FrameCamera { get; set; }
    public PassService PassService { get; private set; }
    public TwinSkeletonManager SkeletonManager { get; private set; }
    public MeshBuilder MeshBuilder { get; private set; }
    public BatchService BatchService { get; private set; }
    public TextureService TextureService { get; private set; }
    public MaterialFactory MaterialFactory { get; private set; }
    public MaterialService MaterialService { get; private set; }
    public MeshFactory MeshFactory { get; private set; }
    public MeshService MeshService { get; private set; }
    public SceneInstanceFactory SceneInstanceFactory { get; private set; }
    public PrimitiveRenderer PrimitiveRenderer { get; private set; }

    /// <summary>
    /// Seconds since the renderer started, what the shaders' Time uniform holds, set by the renderer before every frame
    /// </summary>
    public double Time { get; set; }

    /// <summary>
    /// The lights lit materials are drawn with, a chunk's scenery's. Replaced whole, the render thread gathers from it every frame
    /// </summary>
    public SceneLights Lights { get; set; } = SceneLights.Default;

    /// <summary>
    /// The game's fog of the chunk shown, which also clears the frame black like the game's, none for the editor's other views. Replaced
    /// whole, the render thread reads it every frame
    /// </summary>
    public GameFog? Fog { get; set; }

    /// <summary>
    /// Whether the scenery's levels of detail are left out past their distances like the game leaves them out (<see cref="Objects.LodVisual"/>),
    /// set by the viewport's toolbar, read on the render thread
    /// </summary>
    public bool CullsLods { get; set; }

    /// <summary>
    /// Whether models draw their skeletons over themselves, set by the viewport, which keeps it while the models get made again
    /// </summary>
    public bool ShowsSkeletons { get; set; }

    public vec2 ViewportSize { get; set; }

    /// <summary>
    /// The assets whose data the renderer read for the scene (meshes, materials, textures), which the document showing the scene doesn't
    /// reach. Another program changing one of their files makes the scene again
    /// </summary>
    public ConcurrentDictionary<LabURI, bool> ReadAssets { get; } = new();

    public void SetGlAccessibility(bool isAccessible)
    {
        _isGlAccessible = isAccessible;
    }

    public void FireResize()
    {
        ResizeFramebuffer?.Invoke();
    }

    // Framebuffer the viewport shows, the context's window is only there to make the context current
    public uint OutputBuffer { get; set; }

    public uint GetOutputBuffer() => OutputBuffer;

    public void QueueRenderAction(Action action)
    {
        _renderQueue.Enqueue(action);
    }

    internal void QueueRenderTransform(Renderable renderable)
    {
        _changedTransforms.Enqueue(renderable);
    }

    internal void QueueChangedBatch(RenderBatch batch)
    {
        _changedBatches.Enqueue(batch);
    }

    internal bool TakeChangedBatch(out RenderBatch batch)
    {
        return _changedBatches.TryDequeue(out batch!);
    }

    /// <summary>
    /// What moved since becomes what's rendered (the UI thread moves things while a frame is drawn): after every frame and before pictures
    /// are taken, on the render thread
    /// </summary>
    public void FlushRenderTransforms()
    {
        while (_changedTransforms.TryDequeue(out var renderable))
        {
            renderable.ApplyRenderTransform();
        }
    }

    public void PerformRender(float delta)
    {
        ProcessRenderQueue();
        Render?.Invoke(delta);
    }

    public void ProcessRenderQueue()
    {
        while (_renderQueue.TryDequeue(out var renderAction))
        {
            renderAction.Invoke();
        }

        RenderQueueProcessed?.Invoke();
    }

    /// <summary>
    /// Raised on the render thread once the queued work is done, whether a frame gets rendered after it or not (a hidden tab's): what it
    /// made is in the scene then, what it took out of it can be let go of
    /// </summary>
    public event Action? RenderQueueProcessed;

    public ShaderProgram GetProgram(string shaderName)
    {
        return _programs[shaderName];
    }

    public void ChangePass(RenderPass? pass)
    {
        _currentPass = pass;
    }

    public void Invalidate()
    {
        _invalidated = true;
    }

    public void Validate()
    {
        _invalidated = false;
    }
    
    public bool Invalidated => _invalidated;
    public RenderPass CurrentPass => _currentPass;

    private void WriteProgramUniforms(ShaderProgram program)
    {
        Gl.GetProgram(program.Handle, GLEnum.ActiveUniforms, out var uniformCount);
        for (var i = 0; i < uniformCount; i++)
        {
            var name = Gl.GetActiveUniform(program.Handle, (uint)i, out var size, out var type);
            Console.WriteLine($@"Uniform {i}: {name} {type} {size}");
        }
    }

    // Kept alive for as long as the driver can call it
    private static readonly DebugProc DebugCallback = DebugGlCallback;

    private static void DebugGlCallback(GLEnum source, GLEnum type, int id, GLEnum severity, int length, IntPtr message, IntPtr userParam)
    {
        // TODO: We don't care about performance right now, maybe we will later... Also we don't care about notifications
        if (type == GLEnum.DebugTypePerformance || severity == GLEnum.DebugSeverityNotification)
        {
            return;
        }

        var msg = SilkMarshal.PtrToString(message);
        // Exceptions can't go through the driver's frames back to managed code, throwing here ended the application
        if (type == GLEnum.DebugTypeError)
        {
            Log.WriteLine($"GL error: {msg}\n{Environment.StackTrace}", Log.LogType.Error);
            return;
        }
        
        Console.WriteLine($@"GL {source} {type} {severity}: {msg}");
    }

    public void Dispose()
    {
        Destroy?.Invoke();
        Instances.Dispose();
        Samplers.Dispose();
        Materials.Dispose();
        VertexPool.Dispose();
        IndirectDraws.Dispose();
        ScreenCopy.Dispose();
        PrimitiveRenderer.Dispose();
        Gl.Dispose();
        SetGlAccessibility(false);
        GC.SuppressFinalize(this);
    }
}