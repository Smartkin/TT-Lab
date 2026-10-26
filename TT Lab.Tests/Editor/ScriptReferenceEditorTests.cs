using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Splat;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Project.Messages;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.Views.Editors;
using Twinsanity.AgentLab;

namespace TT_Lab.Tests.Editor;

// A script's code editor knows what its references find (Q35's R9): the hover says what a behaviour, an object, a collision surface or a
// particle system named is or why there's none, Ctrl+click and F12 open it, and the live check tells a name nothing has as an error,
// which keeps the editor from closing, and a number nothing has as a warning, which doesn't; by the document's session of the script in
// the side pane and by the editor itself inline
[Collection(ProjectCollection.Name)]
public sealed class ScriptReferenceEditorTests : IDisposable
{
    private const string Script =
        "behaviour COM_SCRIPT {\n" +
        "   state S(COM_CHILD) {\n" +
        "      if FocusActorEquals(CRATE) > 0.5 {\n" +
        "         SetSurface({surface = SURF_WATER_1});\n" +
        "         DoParticle({system = SPARKS}, {}, 0.0, 0.0, 0.0, 0.0);\n" +
        "         SendUserMessage({}, {object = none}, 0, 0);\n" +
        "         execute S;\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    private readonly TestProject _project = new();
    private readonly BehaviourGraph _child;
    private readonly GameObject _crate;
    private readonly CollisionSurface _water;
    private readonly DefaultParticles _particles;
    private readonly LevelChunk _defaultChunk;
    private Window? _window;

    public ScriptReferenceEditorTests()
    {
        var project = _project.Project;
        _child = _project.Add(new BehaviourGraph(), "COM_CHILD", 0x11, project.Ps2Package);
        _crate = _project.Add(new GameObject(), "CRATE", 0x12, project.Ps2Package);
        _defaultChunk = _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: project.GlobalPackagePS2);
        _project.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_DEFAULT_0", 0, project.GlobalPackagePS2);
        _water = _project.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_WATER_1", 1, project.GlobalPackagePS2);
        _particles = _project.Add(new DefaultParticles(), "Default Particles", package: project.GlobalPackagePS2);
        var data = new DefaultParticleData(_particles);
        data.ParticleSystems.AddRange(new[] { "RING", "SPARKS", "FLASH" }.Select(name => new ParticleSystem { Name = name }));
        _particles.SetData(data);
    }

    public void Dispose()
    {
        _window?.Close();
        _project.Dispose();
    }

    private static void WaitFor(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "It never happened");
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(10);
        }
    }

    // The graph's code editor shown in a window once it checked the script the first time: the document's side pane's (its status the
    // session's check) or one inline in an inspector, which checks the script itself
    private (CodeEditorViewModel Editor, CodeEditorView View) Show(bool inSidePane = true)
    {
        var graph = _project.Add(new BehaviourGraph(), "COM_SCRIPT", 0x13, _project.Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = Script });
        var document = new DocumentViewModel(graph);
        document.Initialize();
        var behaviour = inSidePane
            ? Assert.IsType<BehaviourEditorViewModel>(Assert.Single(document.SideEditors))
            : Assert.IsType<BehaviourEditorViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.AssetData.Graph")!).Construct());
        var editor = behaviour.Code;
        var notChecked = editor.CodeStatus;
        _window = new Window { Content = new ContentControl { Content = behaviour }, Width = 900, Height = 700 };
        _window.Show();
        CodeEditorView? view = null;
        WaitFor(() => (view = _window.GetVisualDescendants().OfType<CodeEditorView>().FirstOrDefault()) is { Navigation: not null });
        WaitFor(() => !ReferenceEquals(notChecked, editor.CodeStatus));
        return (editor, view!);
    }

    private static int At(string text, int after = 2) => Script.IndexOf(text, StringComparison.Ordinal) + after;

    [AvaloniaFact]
    public void TheHoverSaysWhatAReferenceFinds()
    {
        var (editor, view) = Show();
        Assert.False(editor.CodeStatus.IsError, editor.CodeStatus.Message);

        var child = view.Hints!.GetHover(At("COM_CHILD"))!;
        Assert.Equal("behaviour COM_CHILD", child.Title);
        Assert.StartsWith("behaviour COM_CHILD of PS2, ID 0x11", child.Description);
        Assert.Contains(_child.URI.ToString(), child.Description);
        Assert.EndsWith("Ctrl+click or F12 opens it", child.Description);
        Assert.StartsWith("object CRATE of PS2, ID 0x12", view.Hints.GetHover(At("CRATE"))!.Description);
        Assert.StartsWith("collision surface SURF_WATER_1 of Global PS2, ID 1", view.Hints.GetHover(At("SURF_WATER_1"))!.Description);
        Assert.StartsWith("Particle system SPARKS of the default chunk, index 1", view.Hints.GetHover(At("SPARKS"))!.Description);
        Assert.Equal("none, the value 255: field object of flags of SendUserMessage reads it as nothing", view.Hints.GetHover(At("none"))!.Description);

        // A number: what has it, or that nothing does
        editor.Code = Script.Replace("FocusActorEquals(CRATE)", "FocusActorEquals(18)").Replace("{surface = SURF_WATER_1}", "{surface = 9}");
        WaitFor(() => view.Editor.Text == editor.Code);
        var text = view.Editor.Text;
        Assert.StartsWith("object CRATE of PS2, ID 0x12", view.Hints.GetHover(text.IndexOf("(18)", StringComparison.Ordinal) + 2)!.Description);
        Assert.Equal("No collision surface has the ID 9 in the PS2 version's default chunk", view.Hints.GetHover(text.IndexOf("= 9", StringComparison.Ordinal) + 2)!.Description);
    }

    // Each kind opens: a behaviour, an object and a surface in their editors, a default particle system in the default chunk's inspector
    [AvaloniaFact]
    public void CtrlClickAndF12OpenWhatAReferenceFinds()
    {
        var (_, view) = Show();
        var opened = new List<ScriptTarget>();
        view.Open = opened.Add;

        Assert.True(view.Navigation!.GoToDefinition(At("COM_CHILD")));
        Assert.True(view.Navigation.GoToDefinition(At("CRATE")));
        Assert.True(view.Navigation.GoToDefinition(At("SURF_WATER_1")));
        Assert.True(view.Navigation.GoToDefinition(At("SPARKS")));
        Assert.Equal(
            [(AgentLabReferenceKind.Behaviour, (IAsset)_child, (int?)null), (AgentLabReferenceKind.Object, _crate, null), (AgentLabReferenceKind.CollisionSurface, _water, null),
                (AgentLabReferenceKind.ParticleSystem, _particles, 1)],
            opened.Select(target => (target.Kind, target.Asset, target.SystemIndex)));
        // none finds nothing to open
        Assert.False(view.Navigation.GoToDefinition(At("none")));

        view.Editor.TextArea.Focus();
        view.Editor.CaretOffset = At("CRATE");
        _window!.KeyPressQwerty(PhysicalKey.F12, RawInputModifiers.None);
        Assert.Equal(5, opened.Count);
        Assert.Same(_crate, opened[^1].Asset);
    }

    // What opens what a reference found, the code editor's (and the blueprint's fields'): an asset in its editor through the shell, a default
    // particle system in the default chunk's inspector, which opens the default chunk
    [AvaloniaFact]
    public void WhatAReferenceFindsOpensInItsEditorADefaultSystemInTheDefaultChunk()
    {
        var shell = new Shell();
        Locator.CurrentMutable.RegisterConstant<ILabManager>(shell);
        try
        {
            using var editors = new TestEditors(false);
            var (_, view) = Show();

            Assert.True(view.Navigation!.GoToDefinition(At("CRATE")));
            Assert.True(view.Navigation.GoToDefinition(At("COM_CHILD")));
            Assert.True(view.Navigation.GoToDefinition(At("SPARKS")));
            Assert.Equal([_crate, _child, _defaultChunk], shell.Opened);
        }
        finally
        {
            Locator.CurrentMutable.UnregisterAll<ILabManager>();
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANameNothingHasIsAnErrorAndANumberNothingHasAWarning(bool inSidePane)
    {
        var (editor, view) = Show(inSidePane);
        Assert.False(editor.CodeStatus.IsError, editor.CodeStatus.Message);
        Assert.Empty(editor.WarningText);
        Assert.False(view.CodeWarning.IsVisible);

        editor.Code = Script.Replace("FocusActorEquals(CRATE)", "FocusActorEquals(99)");
        WaitFor(() => editor.WarningText != string.Empty);
        Assert.Equal("Warning, line 3, column 27: No object has the ID 99 in PS2 or the packages it depends on", editor.WarningText);
        Assert.False(editor.CodeStatus.IsError, editor.CodeStatus.Message);
        Assert.True(editor.CanClose());
        Assert.True(view.CodeWarning.IsVisible);
        Assert.Equal(editor.WarningText, view.CodeWarning.Text);

        // The error comes first, the warnings stay under it
        editor.Code = Script.Replace("FocusActorEquals(CRATE)", "FocusActorEquals(99)").Replace("{surface = SURF_WATER_1}", "{surface = SURF_LAVA_7}");
        WaitFor(() => editor.CodeStatus.IsError);
        Assert.Contains("SURF_LAVA_7 isn't a collision surface of the PS2 version's default chunk", editor.CodeStatus.Message);
        Assert.False(editor.CanClose());
        Assert.StartsWith("Warning, line 3", editor.WarningText);

        editor.Code = Script;
        WaitFor(() => !editor.CodeStatus.IsError && editor.WarningText == string.Empty);
        Assert.True(editor.CanClose());
        WaitFor(() => !view.CodeWarning.IsVisible);
    }

    // The shell, what it's asked to open
    private sealed class Shell : ILabManager
    {
        public List<IAsset> Opened { get; } = [];

        public Task HandleAsync(ProjectManagerMessage message, CancellationToken cancellationToken) => Task.CompletedTask;

        public void SaveProject()
        {
        }

        public void OpenEditor(IAsset asset) => Opened.Add(asset);

        public void BuildPs2()
        {
        }

        public void BuildPs2Iso()
        {
        }

        public void BuildXbox()
        {
        }

        public void BuildXboxImage()
        {
        }
    }
}
