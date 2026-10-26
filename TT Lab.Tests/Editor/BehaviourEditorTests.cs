using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets.Code;
using TT_Lab.Blueprints;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.Views.Editors;
using TT_Lab.Views.Editors.Behaviour;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.Editor;

// A behaviour graph's editor in its document's side pane: Code, Blueprint or Both (an editor preference, so is the split), sharing the
// document's session of the script with its code editor. The session checks the script once per pause for both, F2 renames a state in the
// text and the layout in one step, a rename typed in the code takes the card along in the typing's step, an edit of the blueprint is never
// part of the typing, and the code editor applies the session's edits instead of the difference of the texts
[Collection(ProjectCollection.Name)]
public sealed class BehaviourEditorTests : IDisposable
{
    private const string Script =
        "[StartFrom(Idle)]\n" +
        "behaviour COM_WALK {\n" +
        "   state Idle() {\n" +
        "      if IsCollidable() > 0.5 {\n" +
        "         execute Walk;\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "\n" +
        "   state Walk() {\n" +
        "      else {\n" +
        "         execute Idle;\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    private readonly TestProject _project = new();
    private readonly string _mode = Preferences.GetPreference<string>(UiPreferences.BehaviourEditorMode);
    private readonly double _split = Preferences.GetPreference<double>(UiPreferences.BehaviourEditorSplit);
    private UInt32 _nextId = 0x11;
    private Window? _window;

    public void Dispose()
    {
        _window?.Close();
        Preferences.SetPreference(UiPreferences.BehaviourEditorMode, _mode);
        Preferences.SetPreference(UiPreferences.BehaviourEditorSplit, _split);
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

    // A graph's document and its editor in the side pane
    private (DocumentViewModel Document, BehaviourEditorViewModel Editor) Open(BlueprintLayout? layout = null, string script = Script)
    {
        var graph = _project.Add(new BehaviourGraph(), $"COM_GRAPH_{_nextId}", _nextId++, _project.Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script, Blueprint = layout });
        var document = new DocumentViewModel(graph);
        document.Initialize();
        return (document, Assert.IsType<BehaviourEditorViewModel>(Assert.Single(document.SideEditors)));
    }

    // What typing in the code editor sets: the script's node, a step of the history that typing on goes on changing
    private static void Type(DocumentViewModel document, string text) => document.PropertyGraph.Find("Root.AssetData.Graph")!.SetValue(text);

    private BehaviourEditorView Show(BehaviourEditorViewModel editor)
    {
        _window = new Window { Content = new ContentControl { Content = editor }, Width = 900, Height = 900 };
        _window.Show();
        BehaviourEditorView? view = null;
        // Shown once it's loaded, which activates it
        WaitFor(() => (view = _window.GetVisualDescendants().OfType<BehaviourEditorView>().FirstOrDefault()) is { IsLoaded: true });
        return view!;
    }

    // The editor in a window as the window's first layout pass leaves it
    private BehaviourEditorView ShowFirstLayout(BehaviourEditorViewModel editor)
    {
        _window?.Close();
        _window = new Window { Content = new ContentControl { Content = editor }, Width = 900, Height = 900 };
        _window.Show();
        return _window.GetVisualDescendants().OfType<BehaviourEditorView>().Single();
    }

    // The editor's code view once its completion is set up and the session checked the script the first time
    private CodeEditorView ShowCode(BehaviourEditorViewModel editor)
    {
        Show(editor);
        CodeEditorView? view = null;
        WaitFor(() => (view = _window!.GetVisualDescendants().OfType<CodeEditorView>().FirstOrDefault()) is { Completion: not null });
        WaitFor(() => editor.Session!.Diagnostics != null);
        return view!;
    }

    private static int Steps(UndoHistory history)
    {
        var steps = 0;
        for (var entry = history.Current; entry != history.Root; entry = entry.Parent!)
        {
            steps++;
        }

        return steps;
    }

    // Both by default; the mode and the split chosen are the editor's preferences, which the next editor starts with, and the view shows
    // the halves the mode says. Inline in an inspector there's no mode: the code alone, checked by itself
    [AvaloniaFact]
    public void TheModeAndSplitAreEditorPreferences()
    {
        Preferences.SetPreference(UiPreferences.BehaviourEditorMode, "Both");
        var (document, editor) = Open();
        var view = Show(editor);

        Assert.Equal(BehaviourEditorMode.Both, editor.Mode);
        Assert.True(editor.ShowsCode && editor.ShowsBlueprint && editor.IsBothMode);
        Assert.True(view.BlueprintHalf.IsVisible && view.Splitter.IsVisible && view.CodeHalf.IsVisible && view.Modes.IsVisible);
        Assert.Equal(new GridLength(editor.Split, GridUnitType.Star), view.Halves.RowDefinitions[0].Height);

        editor.IsCodeMode = true;

        Assert.Equal(BehaviourEditorMode.Code, editor.Mode);
        Assert.Equal("Code", Preferences.GetPreference<string>(UiPreferences.BehaviourEditorMode));
        Assert.False(view.BlueprintHalf.IsVisible || view.Splitter.IsVisible);
        Assert.True(view.CodeHalf.IsVisible);
        Assert.Equal(BehaviourEditorMode.Code, Open().Editor.Mode);

        editor.Mode = BehaviourEditorMode.Blueprint;
        Assert.True(view.BlueprintHalf.IsVisible);
        Assert.False(view.CodeHalf.IsVisible || view.Splitter.IsVisible);
        Assert.False(editor.IsCodeMode);
        Assert.True(editor.IsBlueprintMode);

        editor.Mode = BehaviourEditorMode.Both;
        editor.Split = 0.3;
        Assert.Equal(0.3, Preferences.GetPreference<double>(UiPreferences.BehaviourEditorSplit));
        Assert.Equal(new GridLength(0.3, GridUnitType.Star), view.Halves.RowDefinitions[0].Height);
        Assert.Equal(new GridLength(0.7, GridUnitType.Star), view.Halves.RowDefinitions[2].Height);
        editor.Split = 2;
        Assert.Equal(0.9, editor.Split);
        Assert.Contains("2 states", editor.Blueprint!.Status);

        var inline = Assert.IsType<BehaviourEditorViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.AssetData.Graph")!).Construct());
        Assert.False(inline.IsInSidePane);
        Assert.True(inline.ShowsCode);
        Assert.False(inline.ShowsBlueprint);
        Assert.Null(inline.Session);
        Assert.Null(inline.Code.Session);
    }

    // The view is laid out for its mode from its first layout pass, before it's loaded and activated: in Code mode the blueprint's canvas
    // lays no card out (that pass made and measured the card of every state) until the blueprint shows; the code's view is made in every
    // mode, of no height until the view is loaded where it isn't shown, and gets the script's text
    [AvaloniaFact]
    public void TheModeIsLaidOutFromTheFirstLayoutPass()
    {
        Preferences.SetPreference(UiPreferences.BehaviourEditorMode, "Code");
        var script = BlueprintEditors.Largest(20);
        var (_, editor) = Open(BehaviourGraphData.LayoutOf(script), script);
        var view = ShowFirstLayout(editor);

        Assert.False(view.IsLoaded);
        Assert.False(view.BlueprintHalf.IsVisible);
        Assert.Empty(BlueprintEditors.Containers(view));
        Assert.NotNull(view.CodeEditor);
        WaitFor(() => view.IsLoaded && view.CodeEditor!.Document.Text == script);
        Assert.Empty(BlueprintEditors.Containers(view));
        Assert.Equal(20, editor.Blueprint!.Cards.Count);

        editor.Mode = BehaviourEditorMode.Blueprint;
        WaitFor(() => BlueprintEditors.Containers(view).Count() == 20);
        Assert.False(view.CodeHalf.IsVisible);

        Preferences.SetPreference(UiPreferences.BehaviourEditorMode, "Blueprint");
        (_, editor) = Open(BehaviourGraphData.LayoutOf(script), script);
        view = ShowFirstLayout(editor);
        Assert.True(view.BlueprintHalf.IsVisible);
        Assert.True(view.CodeHalf.IsVisible);
        Assert.Equal(new GridLength(0), view.Halves.RowDefinitions[2].Height);
        Assert.NotNull(view.CodeEditor);
        Assert.Equal(20, BlueprintEditors.Containers(view).Count());
        WaitFor(() => view.IsLoaded && view.CodeEditor!.Document.Text == script);
        Assert.False(view.CodeHalf.IsVisible);
    }

    // F2 on an execute's target opens the rename box, which says why a name taken can't be the state's; Enter renames the state in the
    // text and its card in the layout, one step, which one undo takes back
    [AvaloniaFact]
    public void F2RenamesTheStateInTheTextAndTheLayoutInOneStep()
    {
        var layout = BehaviourGraphData.LayoutOf(Script);
        var (document, editor) = Open(layout);
        var code = ShowCode(editor);
        var session = editor.Session!;
        code.Editor.TextArea.Focus();
        code.Editor.CaretOffset = Script.IndexOf("execute Walk", StringComparison.Ordinal) + "execute Wa".Length;

        _window!.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);

        WaitFor(() => code.Rename!.NameBox != null);
        var rename = code.Rename!;
        Assert.Equal("Walk", rename.NameBox!.Text);
        rename.NameBox.Text = "Idle";
        WaitFor(() => rename.ErrorText!.IsVisible);
        rename.NameBox.Text = "Stroll";
        WaitFor(() => !rename.ErrorText!.IsVisible);
        rename.NameBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });

        var renamed = Script.Replace("Walk()", "Stroll()").Replace("execute Walk", "execute Stroll");
        Assert.Equal(renamed, session.Text);
        Assert.Equal(renamed, code.Editor.Text);
        Assert.Equal(layout.PositionOf("Walk"), session.Layout!.PositionOf("Stroll"));
        Assert.Null(session.Layout.PositionOf("Walk"));
        Assert.Equal(1, Steps(document.History));
        Assert.Contains("Stroll", document.History.Current.Description);

        document.History.Undo();

        Assert.Equal(Script, session.Text);
        Assert.Equal(Script, code.Editor.Text);
        Assert.Equal(layout, session.Layout);
        Assert.Equal(["Idle", "Walk"], session.Current!.Behaviour!.States.Select(state => state.Name));
    }

    // Typing a state's new name in the code takes its card along once the typing pauses, part of the typing's step: one undo takes back
    // the text and the layout
    [AvaloniaFact]
    public void ARenameTypedInTheCodeTakesTheCardAlong()
    {
        var layout = BehaviourGraphData.LayoutOf(Script);
        var (document, editor) = Open(layout);
        var session = editor.Session!;
        var typed = Script.Replace("Walk()", "Stroll()").Replace("execute Walk", "execute Stroll");

        Type(document, typed);

        Assert.Null(session.Current);
        WaitFor(() => session.Current != null);
        Assert.Equal(layout.PositionOf("Walk"), session.Layout!.PositionOf("Stroll"));
        Assert.Equal(1, Steps(document.History));

        document.History.Undo();

        Assert.Equal(Script, session.Text);
        Assert.Equal(layout, session.Layout);
        Assert.Equal(0, Steps(document.History));
    }

    // Typing goes on changing its step, an edit of the blueprint made meanwhile is a step of its own after it
    [AvaloniaFact]
    public void ABlueprintEditIsntPartOfTheTyping()
    {
        var (document, editor) = Open(BehaviourGraphData.LayoutOf(Script));
        var session = editor.Session!;
        var typed = Script + "// Walks around\n";
        Type(document, typed);

        var change = session.Apply(script => BehaviourEdits.SetInterrupting(script, "Idle", true));

        Assert.Equal(2, Steps(document.History));
        Assert.Equal(change.Description, document.History.Current.Description);
        Assert.Same(change.NewScript, session.Current);
        document.History.Undo();
        Assert.Equal(typed, session.Text);
        Assert.Equal(1, Steps(document.History));
    }

    // Typed characters in a row are checked once the typing pauses, once for the code editor and the blueprint both: the code editor
    // doesn't check the script itself, its status is the session's first error
    [AvaloniaFact]
    public void TheScriptIsCheckedOncePerPause()
    {
        var (_, editor) = Open(BehaviourGraphData.LayoutOf(Script));
        var code = ShowCode(editor);
        var session = editor.Session!;
        var checks = session.Diagnoses;
        Assert.False(editor.Code.CodeStatus.IsError, editor.Code.CodeStatus.Message);
        code.Editor.TextArea.Focus();
        code.Editor.CaretOffset = Script.IndexOf("Walk()", StringComparison.Ordinal) + "Walk".Length;

        foreach (var character in "ing")
        {
            _window!.KeyTextInput(character.ToString());
        }

        WaitFor(() => editor.Code.CodeStatus.IsError);
        Assert.Equal(checks + 1, session.Diagnoses);
        Assert.Equal(0, editor.Code.Checks);
        Assert.Equal(AgentLabCompiler.CompilerStatus.Of(session.Diagnostics).Message, editor.Code.CodeStatus.Message);
        // a typed rename: the card went along, and the execute naming the old name is the error
        Assert.NotNull(session.Layout!.PositionOf("Walking"));
        Assert.Contains("Walk", editor.Code.CodeStatus.Message);
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromMilliseconds(500))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        Assert.Equal(checks + 1, session.Diagnoses);
    }

    // Closing a document closes its side pane's editor, whose session stops following the project's definitions: a closed graph's script
    // was parsed again whenever engine/agentlab.json changed, until the project closed. An open document's session goes on following them
    [AvaloniaFact]
    public void AClosedDocumentsSessionStopsFollowingTheDefinitions()
    {
        var additions = System.IO.Path.Combine(_project.Project.ProjectPath, EngineFolder.FolderName, EngineFolder.AgentLabFile);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(additions)!);
        File.WriteAllText(additions, FakeEngine.AgentLabAdditions);
        try
        {
            var (closed, closedEditor) = Open();
            var (_, openEditor) = Open();
            var closedSession = closedEditor.Session!;
            var openSession = openEditor.Session!;
            var withAdditions = closedSession.Definitions;
            Assert.StartsWith("ActionDefinitionsPs2.lab#", withAdditions);
            Assert.Equal(withAdditions, openSession.Definitions);

            closed.Close();
            File.WriteAllText(additions, "{}");
            // What asks for the definitions next finds them changed
            TT_Lab.Project.Project.GetActionDefinitionsFile(openEditor.Blueprint!.Asset);

            WaitFor(() => openSession.Definitions == ProjectAgentLab.GamePs2);
            Assert.Equal(withAdditions, closedSession.Definitions);
        }
        finally
        {
            _project.Project.AgentLab.Dispose();
        }
    }

    // The code editor applies the session's edit as its edits: a caret after them moves with the text it's in, one before them stays,
    // where the difference of the texts put it at the end of the change
    [AvaloniaFact]
    public void TheCodeEditorAppliesTheSessionsEdits()
    {
        var (_, editor) = Open();
        var code = ShowCode(editor);
        var session = editor.Session!;
        var after = Script.IndexOf("state Walk()", StringComparison.Ordinal) + 2;
        code.Editor.CaretOffset = after;

        var change = session.Apply(script => BehaviourEdits.InsertCommands(script, "Idle", 0, 0, "NextKey();"));

        Assert.Equal(change.NewText, code.Editor.Text);
        Assert.Equal(after + change.NewText.Length - Script.Length, code.Editor.CaretOffset);

        var before = 5;
        code.Editor.CaretOffset = before;
        var removal = session.Apply(script => BehaviourEdits.RemoveCommand(script, "Idle", 0, 0));

        Assert.Equal(removal.NewText, code.Editor.Text);
        Assert.Equal(before, code.Editor.CaretOffset);
        Assert.Equal(Script, code.Editor.Text);
    }
}
