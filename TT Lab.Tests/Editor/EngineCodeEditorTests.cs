using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets.Code;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.Views.Editors;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// A PS2 script's editor of a project whose engine sources add commands and conditions (engine/agentlab.json): it's checked with them, its
// completion and hover show them, and it's checked again with the definitions the project has once the file changes, by the document's
// session of the script in the side pane and by itself inline
[Collection(ProjectCollection.Name)]
public sealed class EngineCodeEditorTests : IDisposable
{
    private const string Script =
        "[StartFrom(State_0)]\n" +
        "[Priority(1)]\n" +
        "behaviour COM_MOON {\n" +
        "   state State_0() {\n" +
        "      if IsOnTheMoon(3) > 0.5 {\n" +
        "         SetMoonGravity(0.5, {instant = true});\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    private readonly TestProject _project = new();
    private Window? _window;

    public EngineCodeEditorTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AdditionsPath)!);
        File.WriteAllText(AdditionsPath, FakeEngine.AgentLabAdditions);
    }

    public void Dispose()
    {
        _window?.Close();
        _project.Project.AgentLab.Dispose();
        _project.Dispose();
    }

    private string AdditionsPath => Path.Combine(_project.Project.ProjectPath, EngineFolder.FolderName, EngineFolder.AgentLabFile);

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

    // The graph's code editor shown in a window, its view once it's shown, and once the script was checked the first time: the document's
    // side pane's (its status the session's check) or one inline in an inspector, which checks the script itself
    private (CodeEditorViewModel Editor, CodeEditorView View) Show(bool inSidePane = true)
    {
        var graph = _project.Add(new BehaviourGraph(), "COM_MOON", 0x1, _project.Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = Script });
        var document = new DocumentViewModel(graph);
        document.Initialize();
        var behaviour = inSidePane
            ? Assert.IsType<BehaviourEditorViewModel>(Assert.Single(document.SideEditors))
            : Assert.IsType<BehaviourEditorViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.AssetData.Graph")!).Construct());
        var editor = behaviour.Code;
        Assert.Equal(inSidePane, editor.Session != null);
        var notChecked = editor.CodeStatus;
        _window = new Window { Content = new ContentControl { Content = behaviour }, Width = 900, Height = 700 };
        _window.Show();
        CodeEditorView? view = null;
        WaitFor(() => (view = _window.GetVisualDescendants().OfType<CodeEditorView>().FirstOrDefault()) is { Completion: not null });
        WaitFor(() => !ReferenceEquals(notChecked, editor.CodeStatus));
        return (editor, view!);
    }

    [AvaloniaFact]
    public void ThePs2ScriptIsCheckedCompletedAndHoveredWithTheAdditions()
    {
        var (editor, view) = Show();
        var definitions = TT_Lab.Project.Project.GetActionDefinitionsFile(_project.Project.AssetManager.GetAllAssetsOf<BehaviourGraph>().Single());

        Assert.StartsWith("ActionDefinitionsPs2.lab#", definitions);
        Assert.Equal(definitions, editor.ActionDefinitionsFile);
        Assert.False(editor.CodeStatus.IsError, editor.CodeStatus.Message);
        Assert.Equal(definitions, view.Completion!.ActionDefinitionsFile);
        var hover = view.Hints!.GetHover(Script.IndexOf("SetMoonGravity", StringComparison.Ordinal) + 3)!;
        Assert.Equal("action SetMoonGravity(float gravity, flags {instant, kind})", hover.Title);
        Assert.Contains("The gravity the node's physics uses", hover.Description);

        view.Editor.TextArea.Focus();
        view.Editor.CaretOffset = Script.IndexOf("SetMoonGravity", StringComparison.Ordinal);
        foreach (var character in "SetM")
        {
            _window!.KeyTextInput(character.ToString());
        }

        WaitFor(() => view.Completion.CompletionWindow != null);
        Assert.Contains("SetMoonGravity", view.Completion.CompletionWindow!.CompletionList.CompletionData.Select(data => data.Text));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheScriptIsCheckedAgainOnceTheAdditionsChange(bool inSidePane)
    {
        var (editor, view) = Show(inSidePane);
        var withAdditions = editor.ActionDefinitionsFile;
        Assert.False(editor.CodeStatus.IsError, editor.CodeStatus.Message);

        File.WriteAllText(AdditionsPath, "{}");

        WaitFor(() => editor.ActionDefinitionsFile == ProjectAgentLab.GamePs2);
        WaitFor(() => editor.CodeStatus.IsError);
        Assert.Contains("Undefined condition call IsOnTheMoon", editor.CodeStatus.Message);
        Assert.Equal(ProjectAgentLab.GamePs2, view.Completion!.ActionDefinitionsFile);
        Assert.Equal(ProjectAgentLab.GamePs2, view.Hints!.ActionDefinitionsFile);

        File.WriteAllText(AdditionsPath, FakeEngine.AgentLabAdditions);
        WaitFor(() => editor.ActionDefinitionsFile == withAdditions);
        WaitFor(() => !editor.CodeStatus.IsError);
    }
}
