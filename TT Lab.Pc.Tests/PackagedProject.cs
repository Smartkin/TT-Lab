using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Extensions;
using TT_Lab.Mods;
using TT_Lab.Pc.Packaging;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Common;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Pc.Tests;

// A project of a default chunk and level chunks under levels/earth that tests put assets into, saved the way unpacking leaves the game's, and the packages
// made of it
internal sealed class PackagedProject : IDisposable
{
    public const string Script = """
                                 [StartFrom(Start)]
                                 behaviour COM_CRAB {
                                     starter {
                                         assigner = {
                                             AssignType = ME;
                                         }
                                     }

                                     state Start() {
                                     }
                                 }
                                 """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab PC Tests", Guid.NewGuid().ToString("N"));
    private readonly List<PcPackage> _packages = [];

    public PackagedProject(params string[] levels)
    {
        Test = new TestProject(legacy: false);
        Test.Project.RecordRelease(TestMod.Ps2Pal);
        Chunks = new TestChunks(Test, GamePlatform.PS2);
        Assets = new TestAssets(Test);
        using var writes = RetailWrites.AllowAll();
        (Default, Levels) = Chunks.Make(levels);
    }

    public TestProject Test { get; }

    public TestChunks Chunks { get; }

    public TestAssets Assets { get; }

    public LevelChunk Default { get; }

    public Dictionary<string, LevelChunk> Levels { get; }

    public TT_Lab.Project.Project Project => Test.Project;

    public Package Global => Project.GlobalPackagePS2;

    public Package Ps2 => Project.Ps2Package;

    public void Save()
    {
        using var writes = RetailWrites.AllowAll();
        Chunks.Saved();
        Project.WriteProjectFile();
    }

    // The package of the project as it's saved
    public PcPackage Make(PackageBase? over = null, JObject? tables = null)
    {
        using var gate = new MemoryGate(8L << 30);
        using var ids = ModIds.Remap(Project, GamePlatform.PS2).Use();
        var package = PcPackager.Make(new PcPackageSource
        {
            Project = Project,
            Factory = Project.CreateFactory(GamePlatform.PS2),
            SpoolFile = Path.Combine(_folder, $"{_packages.Count}.spool"),
            ReleaseId = "ps2-pal-1.01",
            Tables = tables,
            Base = over
        }, gate);
        _packages.Add(package);
        return package;
    }

    // The package saved and made, nothing of it going wrong
    public PcPackage Saved(PackageBase? over = null, JObject? tables = null)
    {
        Save();
        var package = Make(over, tables);
        Assert.Empty(package.Problems);
        return package;
    }

    // A package's file
    public string Written(PcPackage package)
    {
        var file = Path.Combine(_folder, $"{Guid.NewGuid():N}.zip");
        package.Write(file);
        return file;
    }

    public Texture AddTexture(string name, uint id, uint argb, Package? package = null, string? folder = null)
    {
        var texture = Test.Add(new Texture { AdditionalPath = folder }, name, id, package ?? Global);
        texture.SetData(TextureData.CreateSolidColor(texture, 16, argb));
        return texture;
    }

    public Material AddMaterial(string name, uint id, LabURI texture, Package? package = null, string? folder = null)
    {
        var material = Test.Add(new Material { AdditionalPath = folder }, name, id, package ?? Global);
        material.SetData(new MaterialData(material)
        {
            Name = name,
            RenderBucket = 2,
            Shaders = [new LabShader { ShaderType = TwinShader.Type.StandardLit, TxtMapping = TwinShader.TextureMapping.ON, TextureId = texture }]
        });
        return material;
    }

    // A model of one part drawn with the material
    public Mesh AddMesh(string name, LabURI material)
    {
        var mesh = Test.Add(new Mesh(), name);
        mesh.SetData(new MeshData(mesh) { Model = Assets.AddModel($"{name} Model").URI, Materials = [material, material] });
        return mesh;
    }

    // A model of a rigid body drawn with the material
    public OGI AddOgi(string name, uint id, LabURI material)
    {
        var ogi = Test.Add(new OGI(), name, id, Ps2);
        ogi.SetData(new OGIData(ogi)
        {
            BoundingBox = [new Vector4(-1, -1, -1, 1), new Vector4(1, 1, 1, 1)],
            Joints = [new TwinJoint { Index = 0, ParentIndex = 255, Id = 255, LocalTranslation = new Vector4(0, 0, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1), WorldTranslation = new Vector4(0, 0, 0, 1),
                UnusedRotation = new Vector4(0, 0, 0, 1), AdditionalAnimationRotation = new Vector4(0, 0, 0, 1) }],
            SkinInverseMatrices = [System.Numerics.Matrix4x4.Identity.ToTwin()],
            RigidModelIds = [Assets.AddRigidModel($"{name} Body", material, material).URI],
            RigidModelJoints = [0]
        });
        return ogi;
    }

    public BehaviourGraph AddGraph(string name, uint id, Package? package = null, string? variation = null, string script = Script)
    {
        var graph = Test.Add(new BehaviourGraph { Variation = variation ?? string.Empty }, name, id, package ?? Ps2);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script.Replace("COM_CRAB", name) });
        return graph;
    }

    public GameObject AddObject(string name, uint id, Action<GameObjectData>? change = null, Package? package = null)
    {
        var gameObject = Test.Add(new GameObject(), name, id, package ?? Ps2);
        var data = new GameObjectData(gameObject) { Name = name };
        change?.Invoke(data);
        gameObject.SetData(data);
        return gameObject;
    }

    // A sound of its name and language's own samples, or of the one given
    public T AddSound<T>(string name, uint id, Package? package = null, byte? sample = null) where T : SoundEffect, new()
    {
        var sound = Test.Add(new T { LoopStart = 28, LoopEnd = 196 }, name, id, package ?? Ps2);
        SetSamples(sound, sample ?? (byte)(typeof(T).Name.Sum(character => character) & 0xFF), sample ?? (byte)name.Length);
        return sound;
    }

    public void SetSamples(SoundEffect sound, params byte[] samples)
    {
        Directory.CreateDirectory(_folder);
        var wave = Path.Combine(_folder, $"{Guid.NewGuid():N}.wav");
        short channels = 1;
        uint rate = 22050;
        var pcm = new byte[280 * 2];
        samples.CopyTo(pcm, 0);
        using (var writer = new BinaryWriter(File.Create(wave)))
        {
            Riff.SaveRiff(writer, pcm, ref channels, ref rate);
        }

        sound.SetData(new SoundEffectData(sound, wave));
    }

    // A picture's part: a texture of the pixels (ARGB, the way up the game keeps it) and the material it's drawn with
    public PTC AddPart(string name, string folder, int width, int height, uint[]? pixels = null, Action<LabShader>? change = null, Package? package = null)
    {
        var texture = Test.Add(new Texture { AdditionalPath = folder }, $"{name} texture", 0, package ?? Global);
        texture.SetData(TextureData.FromPixels(texture, pixels ?? Enumerable.Range(0, width * height).Select(pixel => 0xFF000000 | (uint)pixel).ToArray(), width, height));
        var material = Test.Add(new Material { AdditionalPath = folder }, $"{name} material", 0, package ?? Global);
        var shader = new LabShader { ShaderType = TwinShader.Type.UiShader, TxtMapping = TwinShader.TextureMapping.ON, TextureId = texture.URI };
        change?.Invoke(shader);
        material.SetData(new MaterialData(material) { Name = name, RenderBucket = 24, Shaders = [shader] });
        var ptc = Test.Add(new PTC { GlobalPath = folder }, name, 0, package ?? Global);
        ptc.SetData(new PTCData(ptc) { TextureID = texture.URI, MaterialID = material.URI });
        return ptc;
    }

    public PSM AddPsm(string name, string folder, params PTC[] parts)
    {
        var psm = Test.Add(new PSM { GlobalPath = folder }, name, 0, Global);
        psm.SetData(new PSMData(psm) { PTCs = parts.Select(part => part.URI).ToList() });
        return psm;
    }

    public T AddInstance<T>(LevelChunk chunk, string name, uint id, Func<IAsset, AbstractAssetData> data, int layout = 0) where T : SerializableInstance, new()
    {
        var path = chunk.AdditionalPath!;
        var instance = Test.Add(new T { Chunk = path, AdditionalPath = path, LayoutID = layout }, name, id, Ps2);
        instance.SetData(data(instance));
        chunk.ChunkResources.Add(instance.URI);
        return instance;
    }

    // An instance of the object placed in the chunk
    public ObjectInstance Place(LevelChunk chunk, GameObject gameObject, string name = "Instance 0", uint id = 0, int layout = 0)
    {
        return AddInstance<ObjectInstance>(chunk, name, id, asset => new TT_Lab.AssetData.Instance.ObjectInstanceData(asset) { ObjectId = gameObject.URI }, layout);
    }

    // A value of the chunk's own of an asset it shares
    public void SetOwn(LevelChunk chunk, IAsset asset, string path, JToken value)
    {
        var own = chunk.Overrides.Find(@override => @override.Asset == asset.URI);
        if (own == null)
        {
            chunk.Overrides.Add(own = new AssetOverride { Asset = asset.URI });
        }

        own.Values[path] = value;
    }

    public static JObject LinkTo(IAsset asset) => new() { ["_uri"] = asset.URI.ToString() };

    public void Dispose()
    {
        foreach (var package in _packages)
        {
            package.Dispose();
        }

        Test.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }
}

// What a package holds, read back of its store
internal static class PackageReading
{
    public static byte[] Bytes(this PcPackage package, string entry) => package.Store.Read(package.Entries[entry]);

    public static JObject Json(this PcPackage package, string entry) => JObject.Parse(Encoding.UTF8.GetString(package.Bytes(entry)));

    public static JObject Level(this PcPackage package, string level) => JObject.Parse(Encoding.UTF8.GetString(package.Store.Read(package.Levels[level])));

    public static JObject Table(this PcPackage package, string level) => (JObject)package.Level(level)["Resources"]!;

    public static IEnumerable<string> Paths(this PcPackage package, string kind) => package.Entries.Keys.Where(path => path.StartsWith($"{kind}/", StringComparison.Ordinal)).Order(StringComparer.Ordinal);

    public static IEnumerable<string?> Texts(this JToken token) => token.Values<string>();

    // A PNG's pixels (ARGB, top row first) with its size
    public static (uint[] Pixels, int Width, int Height) Picture(this PcPackage package, string entry) => TextureData.DecodePng(new MemoryStream(package.Bytes(entry)));

    // A model file of the package
    public static TT_Lab.AssetData.Graphics.TlModel.TlmFile Model(this PcPackage package, string entry)
    {
        using var stream = new MemoryStream(package.Bytes(entry));
        return TT_Lab.AssetData.Graphics.TlModel.TlmFile.Read(stream);
    }

    // What a package as a base is, without writing it
    public static PackageBase AsBase(this PcPackage package) => new(PackageIndex.Parse(package.Json(PcFormat.IndexEntry)), package.IndexContent.Hash);
}
