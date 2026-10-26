using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.Views.Editors.Behaviour;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;
using static TT_Lab.Tests.Support.BlueprintEditors;

namespace TT_Lab.Tests.Editor;

// A body's node editors, opened from its row in a flyout: the condition and values, the commands one by one or as text. Their fields are the
// script's at their places (completion, signatures and hover of the whole script), commit only what reads (Enter, or leaving the field)
// and show what's wrong with what they make, Escape closing them without committing; Ctrl+Z undoes what's typed in a field while there's
// any, the document's history otherwise
[Collection(ProjectCollection.Name)]
public sealed class BlueprintNodeEditorTests : IDisposable
{
    private const string Script =
        "[StartFrom(Idle)]\n" +
        "behaviour COM_GUARD {\n" +
        "   state Idle() {\n" +
        "      if IsCollidable() > 0.5 {\n" +
        "         window = 0.2;\n" +
        "         NextKey();\n" +
        "         ClearTrail();\n" +
        "         execute Walk;\n" +
        "      }\n" +
        "      else {\n" +
        "         execute Idle;\n" +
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

    private readonly BlueprintEditors _editors = new();

    public void Dispose() => _editors.Dispose();

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(string script = Script)
    {
        var (document, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint);
        WaitFor(() => editor.Session!.Diagnostics != null);
        return (document, editor.Session!, view, editor.Blueprint!);
    }

    private static BodyRowView RowView(BehaviourEditorView view, BodyRowViewModel row) => Within<BodyRowView>(view, row.Card, rowView => rowView.DataContext == row);

    // The row's editor in its open flyout, laid out
    private static T Flyout<T>(BehaviourEditorView view, BodyRowViewModel row) where T : Control
    {
        var rowView = RowView(view, row);
        WaitFor(() => rowView.EditorFlyout is { IsOpen: true, Content: T { IsLoaded: true } }, $"The row's {typeof(T).Name} isn't open");
        return (T)rowView.EditorFlyout!.Content!;
    }

    private static InlineScriptEditor FieldOf(Control editor, string name) => editor.GetVisualDescendants().OfType<InlineScriptEditor>().Single(field => field.Name == name);

    // The field focused and typed into, character by character through the window
    private void Type(InlineScriptEditor field, string text)
    {
        if (!field.Editor.TextArea.IsKeyboardFocusWithin)
        {
            field.FocusText();
            WaitFor(() => field.Editor.TextArea.IsKeyboardFocusWithin, "The field doesn't take the focus");
        }

        foreach (var character in text)
        {
            _editors.Window.KeyTextInput(character.ToString());
        }

        Render();
    }

    private void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var physical = key switch
        {
            Key.Enter => PhysicalKey.Enter,
            Key.Escape => PhysicalKey.Escape,
            Key.Z => PhysicalKey.Z,
            Key.Y => PhysicalKey.Y,
            Key.Space => PhysicalKey.Space,
            Key.Tab => PhysicalKey.Tab,
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        _editors.Window.KeyPress(key, modifiers, physical, null);
        Render();
    }

    private static List<string> Suggestions(InlineScriptEditor field) =>
        field.Completion!.CompletionWindow?.CompletionList.CompletionData.Select(data => data.Text).ToList() ?? [];

    private static IReadOnlyList<string> StepNames(UndoHistory history)
    {
        var names = new List<string>();
        for (var entry = history.Current; entry != history.Root; entry = entry.Parent!)
        {
            names.Insert(0, entry.Description);
        }

        return names;
    }

    // A double click on a row's head opens its condition's editor, on its commands their list with the command clicked focused; the row's
    // menu opens them too, and Escape closes them without a step
    [AvaloniaFact]
    public void TheRowsEditorsOpenInFlyouts()
    {
        var (document, _, view, canvas) = Show();
        var row = canvas.CardOf("Idle")!.Rows[0];
        var head = Within<CodeLine>(view, row.Card, line => line.Name == "HeadText" && line.DataContext == row);

        _editors.DoubleClick(head);

        var condition = Flyout<ConditionEditorView>(view, row);
        var editor = Assert.IsType<ConditionEditorViewModel>(row.Editor);
        Assert.Same(editor, condition.DataContext);
        Assert.Equal("IsCollidable", editor.Name.Text);
        Assert.Equal("0.5", editor.Threshold.Text);
        Assert.Equal("0.2", editor.Window.Text);
        Assert.Equal(string.Empty, editor.Weight.Text);
        Assert.Equal("1/0.5", editor.Weight.Placeholder);
        Assert.True(editor.IsIf);
        Assert.False(editor.ShowsParameter);
        WaitFor(() => FieldOf(condition, "NameField").Editor.TextArea.IsKeyboardFocusWithin, "The condition's name isn't focused");
        Assert.StartsWith("condition IsCollidable()", editor.Signature);

        Press(Key.Escape);
        Assert.Null(row.Editor);
        WaitFor(() => RowView(view, row).EditorFlyout == null);

        var command = Within<CodeLine>(view, row.Card, line => line.Code?.Text == "ClearTrail();");
        _editors.DoubleClick(command);
        var list = Flyout<CommandListView>(view, row);
        var commands = Assert.IsType<CommandListViewModel>(row.Editor);
        Assert.Equal(["NextKey();", "ClearTrail();"], commands.Commands.Select(line => line.Text));
        WaitFor(() => list.GetVisualDescendants().OfType<CommandEditorView>().Single(line => line.DataContext == commands.Commands[1]).Field.Editor.TextArea.IsKeyboardFocusWithin,
            "The command clicked isn't focused");

        Press(Key.Escape);
        Assert.Null(row.Editor);
        Assert.Empty(StepNames(document.History));
        Assert.Equal(Script, view.ViewModel!.Session!.Text);

        // Opening another row's editor closes the first
        Assert.NotNull(row.EditCondition());
        var walk = canvas.CardOf("Walk")!.Rows[0];
        Assert.NotNull(walk.EditCommands());
        Assert.Null(row.Editor);
        walk.CloseEditor(false);

        // A double click on a window's chip focuses it, on a card's name renames its state
        _editors.DoubleClick(Within<Border>(view, row.Card, chip => chip.Name == "WindowChip" && chip.DataContext == row));
        Assert.Equal(BodyValue.Window, Assert.IsType<ConditionEditorViewModel>(row.Editor).Focus);
        WaitFor(() => FieldOf(Flyout<ConditionEditorView>(view, row), "WindowField").Editor.TextArea.IsKeyboardFocusWithin, "The window isn't focused");
        Press(Key.Escape);
        _editors.DoubleClick(Within<TextBlock>(view, walk.Card, text => text.Name == "Title"));
        WaitFor(() => walk.Card.IsRenaming, "A double click on the name doesn't rename the state");
        walk.Card.CancelRenaming();
        Assert.Empty(StepNames(document.History));
    }

    // The condition's name is completed with the game's conditions and its signature shows; committed, an else body becomes an 'if' one in one
    // step, and the threshold, window and weight are a step each
    [AvaloniaFact]
    public void TheConditionIsCompletedAndCommittedAStepAtATime()
    {
        var (document, session, view, canvas) = Show();
        var row = canvas.CardOf("Idle")!.Rows[1];
        var editor = row.EditCondition()!;
        var condition = Flyout<ConditionEditorView>(view, row);
        Assert.True(editor.IsElse);
        Assert.Equal("0.5", editor.Threshold.Placeholder);

        editor.IsIf = true;
        Render();
        var name = FieldOf(condition, "NameField");
        Assert.True(name.IsEffectivelyVisible);
        Type(name, "IsCo");

        Assert.Contains("IsCollidable", Suggestions(name));
        Assert.DoesNotContain("NextKey", Suggestions(name));
        Press(Key.Enter);
        Assert.Equal("IsCollidable", name.Editor.Text);
        Assert.StartsWith("condition IsCollidable()", editor.Signature);
        Assert.StartsWith("condition IsCollidable(", name.Hints!.GetHover(3)!.Title);
        Assert.Empty(StepNames(document.History));

        Press(Key.Enter);

        Assert.Equal(["Changed the condition of body 1 of Idle"], StepNames(document.History));
        Assert.Contains("      if IsCollidable() > 0.5 {\n         execute Idle;", session.Text);
        Assert.True(editor.IsIf);
        Assert.False(editor.IsPendingIf);
        Assert.False(editor.Name.IsDirty);

        var window = FieldOf(condition, "WindowField");
        Type(window, "1.5");
        Press(Key.Enter);
        var weight = FieldOf(condition, "WeightField");
        Type(weight, "4.0");
        Press(Key.Enter);
        editor.Comparison = "<";
        editor.Restarts = true;

        Assert.Equal([
            "Changed the condition of body 1 of Idle",
            "Set the window of body 1 of Idle to 1.5",
            "Set the weight of body 1 of Idle to 4.0",
            "Changed the condition of body 1 of Idle",
            "Made body 1 of Idle restart its state"
        ], StepNames(document.History));
        var body = AgentLabScript.Parse(session.Text).Behaviour!.FindState("Idle")!.Bodies[1];
        Assert.Equal(("IsCollidable", true, "1.5", "4.0", "true"), (body.Condition!.Name, body.IsNot, body.Window!.Text, body.Weight!.Text, body.Restart!.Text));
        Assert.Equal("1.5", editor.Window.CommittedText);

        // Undone, the editor follows the script
        document.History.Undo();
        document.History.Undo();
        Assert.Equal(">", editor.Comparison);
        Assert.False(editor.Restarts);
        Assert.Equal("4.0", editor.Weight.Text);

        // Taking the window out: nothing written
        window.FocusText();
        window.Editor.SelectAll();
        _editors.Window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Assert.Equal(string.Empty, editor.Window.Text);
        Press(Key.Enter);
        Assert.Null(AgentLabScript.Parse(session.Text).Behaviour!.FindState("Idle")!.Bodies[1].Window);
        Assert.Equal("Took the window out of body 1 of Idle", document.History.Current.Description);

        // Made an else body again, the threshold it has stays as a statement
        editor.IsElse = true;
        Assert.Equal("Made body 1 of Idle an else body", document.History.Current.Description);
        Assert.Equal(BodyKind.Else, row.Kind);
        Assert.False(editor.IsIf);
    }

    // What doesn't read is underlined and never committed; what reads but is wrong is committed and said under the field once the typing
    // pauses, amber for a warning
    [AvaloniaFact]
    public void SyntaxErrorsBlockTheCommitSemanticErrorsCommitAndShow()
    {
        var (document, session, view, canvas) = Show();
        var row = canvas.CardOf("Idle")!.Rows[0];
        var list = row.EditCommands(1)!;
        var lines = Flyout<CommandListView>(view, row);
        var clearTrail = lines.GetVisualDescendants().OfType<CommandEditorView>().Single(line => line.DataContext == list.Commands[1]).Field;
        clearTrail.Editor.SelectAll();
        Type(clearTrail, "ClearTrail(");

        Assert.NotNull(list.Commands[1].Error);
        Assert.Equal(list.Commands[1].Error!.Message, clearTrail.MessageText.Text);
        Assert.True(clearTrail.MessageText.IsVisible);
        Press(Key.Enter);
        Assert.Empty(StepNames(document.History));
        Assert.Equal(Script, session.Text);
        Assert.True(list.Commands[1].IsDirty);

        // A command the game hasn't got reads: it's told under the field before it's committed, and committed all the same
        clearTrail.Editor.Text = "NoSuchCommand();";
        clearTrail.Editor.CaretOffset = clearTrail.Editor.Text.Length;
        Assert.Null(list.Commands[1].Error);
        WaitFor(() => list.Commands[1].Message?.Contains("NoSuchCommand") == true, "The field doesn't say what's wrong with the command");
        Assert.True(list.Commands[1].HasErrors);
        Assert.False(list.Commands[1].IsWarning);
        Press(Key.Enter);

        Assert.Equal(["Changed command 1 of body 0 of Idle"], StepNames(document.History));
        Assert.Contains("         NoSuchCommand();\n", session.Text);
        Assert.False(list.Commands[1].IsDirty);
        WaitFor(() => list.Commands[1].Message?.Contains("NoSuchCommand") == true && row.Commands[1].HasErrors, "The command committed isn't marked");
    }

    // Escape drops what's typed and closes the editor, no step
    [AvaloniaFact]
    public void EscapeCancels()
    {
        var (document, session, view, canvas) = Show();
        var row = canvas.CardOf("Idle")!.Rows[0];
        var editor = row.EditCondition(BodyValue.Window)!;
        var condition = Flyout<ConditionEditorView>(view, row);
        var window = FieldOf(condition, "WindowField");
        WaitFor(() => window.Editor.TextArea.IsKeyboardFocusWithin, "The window isn't focused");
        Type(window, "5");
        Assert.Equal("0.25", editor.Window.Text);

        Press(Key.Escape);

        Assert.Null(row.Editor);
        Assert.Equal("0.2", editor.Window.Text);
        Assert.Empty(StepNames(document.History));
        Assert.Equal(Script, session.Text);
        WaitFor(() => RowView(view, row).EditorFlyout == null);
    }

    // Ctrl+Z and Ctrl+Y in a field undo and redo what's typed there while there's any, then the document's history (whose own key bindings,
    // the window's here like a tab's, never see them first)
    [AvaloniaFact]
    public void FieldsUndoWhatsTypedThenTheDocument()
    {
        var (document, session, view, canvas) = Show();
        var undone = 0;
        _editors.Window.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new Run(() => undone++) });
        var row = canvas.CardOf("Idle")!.Rows[0];
        var list = row.EditCommands()!;
        var lines = Flyout<CommandListView>(view, row);
        var line = lines.NewCommandLine.Field;
        Type(line, "StopMoving();");
        Press(Key.Enter);
        Assert.Equal(["Added 1 command to body 0 of Idle"], StepNames(document.History));
        Assert.Equal(3, list.Commands.Count);
        Assert.Equal(string.Empty, line.Editor.Text);

        Type(line, "ClearWobble");
        // The completion's list closes first, the editor stays
        if (line.Completion!.CompletionWindow != null)
        {
            Press(Key.Escape);
        }

        Assert.NotNull(row.Editor);
        Assert.Equal("ClearWobble", line.Editor.Text);
        for (var press = 0; press < 20 && line.Editor.Text.Length > 0; press++)
        {
            Press(Key.Z, RawInputModifiers.Control);
            Assert.Single(StepNames(document.History));
        }

        Assert.Equal(string.Empty, line.Editor.Text);
        Assert.Equal(3, list.Commands.Count);

        // Nothing typed to undo: the document's
        Press(Key.Z, RawInputModifiers.Control);
        Assert.Empty(StepNames(document.History));
        Assert.Equal(Script, session.Text);
        Assert.Equal(2, list.Commands.Count);
        Press(Key.Y, RawInputModifiers.Control);
        Assert.Single(StepNames(document.History));
        Assert.Equal(3, list.Commands.Count);
        Assert.Equal("StopMoving();", list.Commands[2].Text);
        Assert.Equal(0, undone);
    }

    // The commands' list: a command's X takes it out, its handle moves it, the new command's line puts one in; as text, all of them at once
    // in one step, Escape going back to the list
    [AvaloniaFact]
    public void CommandsAreRemovedMovedAndEditedAsText()
    {
        var (document, session, view, canvas) = Show();
        var row = canvas.CardOf("Idle")!.Rows[0];
        var list = row.EditCommands()!;
        var lines = Flyout<CommandListView>(view, row);

        list.Move(1, 0);
        Assert.Contains("         window = 0.2;\n         ClearTrail();\n         NextKey();\n", session.Text);
        Assert.Equal(["ClearTrail();", "NextKey();"], list.Commands.Select(line => line.Text));

        var first = lines.GetVisualDescendants().OfType<CommandEditorView>().Single(line => line.DataContext == list.Commands[0]);
        ClickIn(first.RemoveButton);
        Assert.Equal(["NextKey();"], list.Commands.Select(line => line.Text));

        ClickIn(lines.AsTextButton);
        Assert.True(list.IsEditingAsText);
        var text = FieldOf(lines, "TextField");
        WaitFor(() => text.Editor.TextArea.IsKeyboardFocusWithin, "The text isn't focused");
        Assert.Equal("NextKey();", text.Editor.Text);
        text.Editor.SelectAll();
        Type(text, "StopMoving();");
        Press(Key.Enter);
        Type(text, "ClearFocus();");
        Assert.True(list.IsEditingAsText);
        Press(Key.Enter, RawInputModifiers.Control);

        Assert.False(list.IsEditingAsText);
        Assert.Equal(["StopMoving();", "ClearFocus();"], list.Commands.Select(line => line.Text));
        Assert.Contains("         window = 0.2;\n         StopMoving();\n         ClearFocus();\n         execute Walk;\n", session.Text);
        Assert.Equal([
            "Moved command 1 of body 0 of Idle to 0",
            "Removed command 0 of body 0 of Idle",
            "Changed the commands of body 0 of Idle"
        ], StepNames(document.History));

        // Escape in the text goes back to the list, what's typed dropped
        list.EditAsText();
        Render();
        text = FieldOf(lines, "TextField");
        text.FocusText();
        Type(text, " NextKey();");
        Press(Key.Escape);
        Assert.False(list.IsEditingAsText);
        Assert.NotNull(row.Editor);
        Assert.Equal(3, StepNames(document.History).Count);

        // A text the commands' list can't be is said, not committed
        list.EditAsText();
        list.AsText!.Text = "StopMoving(";
        Assert.False(list.CommitText());
        Assert.True(list.IsEditingAsText);
        Assert.Equal(3, StepNames(document.History).Count);
    }

    // A field's place is the script's: a command's packed fields, the literal helpers and its parameters' signature are the code editor's
    [AvaloniaFact]
    public void CommandFieldsAreCompletedLikeTheScript()
    {
        var (_, _, view, canvas) = Show();
        var row = canvas.CardOf("Idle")!.Rows[0];
        row.EditCommands();
        var line = Flyout<CommandListView>(view, row).NewCommandLine.Field;

        Type(line, "DoAnimation({");
        Type(line, "s");
        Assert.Contains("slotCount", Suggestions(line));
        Press(Key.Escape);
        Type(line, "lotCount = 1}, ");
        Assert.NotNull(line.Completion!.SignatureWindow);
        Assert.Equal("Parameter 2 of 6", line.Completion.SignatureWindow!.Provider.CurrentContent);
        Type(line, "P");
        Assert.Contains("Prop", Suggestions(line));
        Assert.Contains("Raw", Suggestions(line));
        // A body's own statements aren't commands
        Press(Key.Escape);
        line.Editor.SelectAll();
        Type(line, "exec");
        Assert.NotEmpty(Suggestions(line));
        Assert.DoesNotContain("execute", Suggestions(line));
        Assert.DoesNotContain("weight", Suggestions(line));

        // Hovering a command's name says what hovering it in the code says
        line.Editor.Text = "DoAnimation({}, 0.0, 0.0, 0.0, 0.0, {});";
        Assert.StartsWith("action DoAnimation(", line.Hints!.GetHover(3)!.Title);
    }

    // The editors shown (the condition's with its parameter, the commands' as lines and as text) log no binding warnings
    [AvaloniaFact]
    public void TheEditorsShowWithoutBindingErrors()
    {
        var (_, _, view, canvas) = Show(Script.Replace("if IsCollidable() > 0.5", "if FocusActorEquals(0) > 0.5"));
        var sink = Logger.Sink;
        var errors = new BindingErrors(_editors.Window);
        Logger.Sink = errors;
        try
        {
            var row = canvas.CardOf("Idle")!.Rows[0];
            Assert.True(row.EditCondition()!.ShowsParameter);
            Assert.True(FieldOf(Flyout<ConditionEditorView>(view, row), "ParameterField").IsEffectivelyVisible);
            var list = row.EditCommands()!;
            Flyout<CommandListView>(view, row);
            list.EditAsText();
            Render();
            list.StopEditingAsText();
            Render();
            row.CloseEditor(false);
            Render();
            errors.Settle();
        }
        finally
        {
            Logger.Sink = sink;
        }

        Assert.Empty(errors.Lines);
    }

    private sealed class Run(Action run) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => run();
    }
}
