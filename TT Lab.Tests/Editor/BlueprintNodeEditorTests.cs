using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Themes.Simple;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Commands;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.Views.Editors.Behaviour;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab;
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
    private readonly Action<IAsset?, ScriptTarget> _open = BlueprintViewModel.Open;
    // What the blueprint opened of what its references found
    private readonly List<ScriptTarget> _opened = [];

    public BlueprintNodeEditorTests()
    {
        BlueprintViewModel.Open = (_, target) => _opened.Add(target);
    }

    public void Dispose()
    {
        BlueprintViewModel.Open = _open;
        _editors.Dispose();
    }

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(string script = Script)
    {
        var (document, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        return Show(document, editor);
    }

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(DocumentViewModel document,
        BehaviourEditorViewModel editor)
    {
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint);
        WaitFor(() => editor.Session!.Diagnostics != null);
        return (document, editor.Session!, view, editor.Blueprint!);
    }

    // An object the scripts refer to, CRATE_0x12 of the PS2 package
    private GameObject AddCrate() => _editors.Project.Add(new GameObject(), "CRATE", 0x12, _editors.Project.Project.Ps2Package);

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
            Key.F12 => PhysicalKey.F12,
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
        _editors.Window.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RunCommand(() => undone++) });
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

    // A command's handle pressed, moved below another line and let go of
    private static void DragBelow(CommandEditorView line, CommandEditorView below)
    {
        Render();
        var root = TopLevel.GetTopLevel(line)!;
        var from = line.Handle.TranslatePoint(new Point(line.Handle.Bounds.Width / 2, line.Handle.Bounds.Height / 2), root)!.Value;
        var to = below.TranslatePoint(new Point(line.Handle.Bounds.Width / 2, below.Bounds.Height - 2), root)!.Value;
        root.MouseDown(from, MouseButton.Left);
        root.MouseMove(from + (to - from) / 2);
        root.MouseMove(to);
        root.MouseUp(to, MouseButton.Left);
        Render();
    }

    // What's typed on a command's line stays with its command while the commands move under it, and committing it changes that command:
    // another command dragged (its handle takes no focus), one above taken out while what's typed doesn't read yet, the document's undo from
    // another line. The focus on a line that goes moves to the line in its place
    [AvaloniaFact]
    public void WhatsTypedOnACommandsLineStaysWithItsCommand()
    {
        var (document, _, view, canvas) = Show(Script.Replace("         NextKey();\n         ClearTrail();\n",
            "         NextKey();\n         ClearTrail();\n         StopMoving();\n         ClearFocus();\n"));
        // The card is at the canvas's corner, its row's flyout (wider than the card, under its middle) past the window's edge; and the app's
        // flyouts are the Simple theme's (App.axaml has it after Fluent), Fluent's are at most 456 wide and cut the list's handles off
        view.Blueprint.Editor.ViewportLocation = new Point(-300, -120);
        _editors.Window.Styles.Add(new SimpleTheme());
        Render();
        var row = canvas.CardOf("Idle")!.Rows[0];
        var list = row.EditCommands()!;
        var lines = Flyout<CommandListView>(view, row);
        CommandEditorView LineOf(string command) => lines.GetVisualDescendants().OfType<CommandEditorView>()
            .Single(line => line.DataContext is CommandEditorViewModel { IsNew: false } editor && editor.CommittedText == command);
        string[] Commands() => row.Syntax!.Commands.Select(command => command.Text).ToArray();
        void Focus(InlineScriptEditor field)
        {
            field.FocusText();
            WaitFor(() => field.Editor.TextArea.IsKeyboardFocusWithin, "The line doesn't take the focus");
        }

        var stopMoving = LineOf("StopMoving();").Field;
        Focus(stopMoving);
        stopMoving.Editor.SelectAll();
        Type(stopMoving, "ClearWobble();");
        DragBelow(LineOf("NextKey();"), LineOf("ClearFocus();"));
        Assert.Equal(["ClearTrail();", "StopMoving();", "ClearFocus();", "NextKey();"], Commands());
        Assert.True(stopMoving.Editor.TextArea.IsKeyboardFocusWithin);
        Assert.Equal("ClearWobble();", stopMoving.Editor.Text);
        Press(Key.Enter);
        Assert.Equal(["ClearTrail();", "ClearWobble();", "ClearFocus();", "NextKey();"], Commands());

        var clearFocus = LineOf("ClearFocus();").Field;
        var typed = Assert.IsType<CommandEditorViewModel>(clearFocus.Field);
        Focus(clearFocus);
        clearFocus.Editor.SelectAll();
        Type(clearFocus, "StopMoving(");
        ClickIn(LineOf("ClearTrail();").RemoveButton);
        Assert.Equal(["ClearWobble();", "ClearFocus();", "NextKey();"], Commands());
        Assert.Equal(1, typed.Index);
        Assert.Equal("ClearFocus();", typed.CommittedText);
        Assert.Equal("StopMoving(", clearFocus.Editor.Text);
        WaitFor(() => LineOf("ClearWobble();").Field.Editor.TextArea.IsKeyboardFocusWithin, "The focus isn't on the line in the place of the one taken out");

        var newLine = lines.NewCommandLine.Field;
        Focus(newLine);
        Press(Key.Z, RawInputModifiers.Control);
        Assert.Equal(["ClearTrail();", "ClearWobble();", "ClearFocus();", "NextKey();"], Commands());
        Assert.Equal(2, typed.Index);
        Assert.Equal("StopMoving(", clearFocus.Editor.Text);
        Type(clearFocus, ");");
        Press(Key.Enter);
        Assert.Equal(["ClearTrail();", "ClearWobble();", "StopMoving();", "NextKey();"], Commands());
        Assert.Same(typed, list.Commands[2]);

        // A line emptied and committed takes its command out, and the focus goes to the line now in its place
        var clearWobble = LineOf("ClearWobble();").Field;
        Focus(clearWobble);
        clearWobble.Editor.Text = string.Empty;
        Press(Key.Enter);
        Assert.Equal(["ClearTrail();", "StopMoving();", "NextKey();"], Commands());
        WaitFor(() => LineOf("StopMoving();").Field.Editor.TextArea.IsKeyboardFocusWithin, "The focus isn't on the line in the place of the one emptied");
        Assert.Equal([
            "Moved command 0 of body 0 of Idle to 3",
            "Changed command 1 of body 0 of Idle",
            "Changed command 2 of body 0 of Idle",
            "Removed command 1 of body 0 of Idle"
        ], StepNames(document.History));
    }

    // A line without a command (the new command's empty line, a line emptied to take its command out) is at no place of the script: what's
    // wrong with the body's last command, or with the one after the emptied line, is said under that command's own line only
    [AvaloniaFact]
    public void ALineWithoutACommandSaysNothingOfTheOthers()
    {
        var (_, _, view, canvas) = Show(Script.Replace("         ClearTrail();\n", "         NoSuchCommand();\n"));
        var row = canvas.CardOf("Idle")!.Rows[0];
        var list = row.EditCommands()!;
        Flyout<CommandListView>(view, row);
        WaitFor(() => list.Commands[1].Message?.Contains("NoSuchCommand") == true, "The command's line doesn't say what's wrong with it");

        Assert.Null(CheckedAgain(list.NewCommand));
        list.Commands[0].Text = string.Empty;
        Assert.Null(CheckedAgain(list.Commands[0]));
        Assert.Contains("NoSuchCommand", list.Commands[1].Message);
    }

    // What's said under a field once its check ran again
    private static string? CheckedAgain(ScriptFieldViewModel field)
    {
        var told = false;
        void Told(object? sender, PropertyChangedEventArgs e) => told |= e.PropertyName == nameof(ScriptFieldViewModel.Message);
        field.PropertyChanged += Told;
        try
        {
            field.Recheck();
            WaitFor(() => told, "The field isn't checked again");
        }
        finally
        {
            field.PropertyChanged -= Told;
        }

        return field.Message;
    }

    // A row and the editor open on it go with its body: an undo from inside the editor that moves the card's bodies leaves the editor on its
    // body, what's typed in it kept and its flyout open, whether the undo moves its row or the others (rows kept by their index showed it
    // another body); the canvas's own move takes the rows along too
    [AvaloniaTheory]
    [InlineData("IsCollidable")]
    [InlineData("IsVisible")]
    public void ARowsEditorStaysWithItsBodyThroughAnUndoMovingIt(string condition)
    {
        var (document, _, view, canvas) = Show(Script.Replace("         execute Walk;\n      }\n",
            "         execute Walk;\n      }\n      if IsVisible() > 0.5 {\n         StopMoving();\n         execute Idle;\n      }\n"));
        var card = canvas.CardOf("Idle")!;
        var collidable = card.Rows[0];
        var visible = card.Rows[1];
        card.MoveBody(0, 1);
        Assert.Equal([visible, collidable], card.Rows.Take(2));
        Assert.Equal((1, "IsCollidable"), (collidable.Index, collidable.Syntax!.Condition!.Name));
        Render();
        var row = condition == "IsCollidable" ? collidable : visible;
        var editor = row.EditCondition(BodyValue.Window)!;
        var shown = Flyout<ConditionEditorView>(view, row);
        var window = FieldOf(shown, "WindowField");
        WaitFor(() => window.Editor.TextArea.IsKeyboardFocusWithin, "The window isn't focused");
        var committed = editor.Window.CommittedText;
        // What doesn't read stays typed when the focus leaves
        window.Editor.SelectAll();
        Type(window, "0.2x");
        var threshold = FieldOf(shown, "ThresholdField");
        threshold.FocusText();
        WaitFor(() => threshold.Editor.TextArea.IsKeyboardFocusWithin, "The threshold isn't focused");

        // Nothing typed in the threshold: the document's undo, which puts the moved body back
        Press(Key.Z, RawInputModifiers.Control);

        Assert.Empty(StepNames(document.History));
        Assert.Equal([collidable, visible], card.Rows.Take(2));
        Assert.Equal(condition, row.Syntax!.Condition!.Name);
        Assert.Same(editor, row.Editor);
        Assert.Same(row, canvas.EditingRow);
        Assert.Equal((condition, "0.2x", committed), (editor.Name.Text, editor.Window.Text, editor.Window.CommittedText));
        Assert.Same(editor, Flyout<ConditionEditorView>(view, row).DataContext);
        Assert.Null(RowView(view, row == collidable ? visible : collidable).EditorFlyout);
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

    // The middle of a character of a card's line, in the window
    private Point PlaceOf(CodeLine line, int index)
    {
        Render();
        var left = line.TextLayout.HitTestTextPosition(index);
        var right = line.TextLayout.HitTestTextPosition(index + 1);
        return line.TranslatePoint(new Point((left.X + right.X) / 2 + line.Padding.Left, left.Center.Y + line.Padding.Top), _editors.Window)!.Value;
    }

    private void Hover(CodeLine line, int index)
    {
        _editors.Window.MouseMove(PlaceOf(line, index));
        Render();
    }

    private void CtrlClick(CodeLine line, int index)
    {
        var place = PlaceOf(line, index);
        _editors.Window.MouseDown(place, MouseButton.Left, RawInputModifiers.Control);
        _editors.Window.MouseUp(place, MouseButton.Left, RawInputModifiers.Control);
        Render();
    }

    // A command's field suggests, describes and opens what its place refers to the way the code editor does: an object of a packed field
    [AvaloniaFact]
    public void ACommandsFieldSuggestsDescribesAndOpensWhatItRefersTo()
    {
        var crate = AddCrate();
        var (document, session, view, canvas) = Show();
        var row = canvas.CardOf("Idle")!.Rows[0];
        row.EditCommands();
        var line = Flyout<CommandListView>(view, row).NewCommandLine.Field;
        line.FocusText();
        line.Editor.Text = "SendUserMessage({}, {object = ";
        line.Editor.CaretOffset = line.Editor.Text.Length;
        Type(line, "CR");

        Assert.Contains("CRATE", Suggestions(line));
        Assert.DoesNotContain("NextKey", Suggestions(line));
        Press(Key.Enter);
        Type(line, "}, 0, 0);");
        Assert.Equal("SendUserMessage({}, {object = CRATE}, 0, 0);", line.Editor.Text);

        var at = line.Editor.Text.IndexOf("CRATE", StringComparison.Ordinal) + 2;
        Assert.StartsWith("object CRATE of PS2, ID 0x12", line.Hints!.GetHover(at)!.Description);
        Assert.True(line.Navigation!.GoToDefinition(at));
        line.Editor.CaretOffset = at;
        Press(Key.F12);
        Assert.Equal([crate, crate], _opened.Select(target => target.Asset));

        Press(Key.Enter);
        Assert.Equal(["Added 1 command to body 0 of Idle"], StepNames(document.History));
        Assert.Contains("         SendUserMessage({}, {object = CRATE}, 0, 0);\n         execute Walk;\n", session.Text);
    }

    // A condition's parameter that refers to something is a line of script inside the condition's call (if Cond( ... ) > t {): what it refers
    // to is suggested, described and opened there, and it commits with the head, a number nothing has a warning told amber
    [AvaloniaFact]
    public void AConditionsReferenceParameterIsALineOfScriptInItsCall()
    {
        var crate = AddCrate();
        var (document, session, view, canvas) = Show(Script.Replace("if IsCollidable() > 0.5", "if FocusActorEquals(CRATE) > 0.5"));
        var row = canvas.CardOf("Idle")!.Rows[0];
        var editor = row.EditCondition()!;
        var parameter = FieldOf(Flyout<ConditionEditorView>(view, row), "ParameterField");
        Assert.True(editor.ShowsParameter);
        Assert.True(parameter.IsEffectivelyVisible);
        Assert.Equal("CRATE", parameter.Editor.Text);
        Assert.EndsWith("      if FocusActorEquals(", editor.Parameter.Context!.Prefix);
        Assert.StartsWith(") > 0.5 {\n", editor.Parameter.Context.Suffix);

        Assert.StartsWith("object CRATE of PS2, ID 0x12", parameter.Hints!.GetHover(2)!.Description);
        Assert.True(parameter.Navigation!.GoToDefinition(2));
        Assert.Same(crate, Assert.Single(_opened).Asset);

        parameter.FocusText();
        parameter.Editor.SelectAll();
        Type(parameter, "C");
        Assert.Contains("CRATE", Suggestions(parameter));
        Assert.DoesNotContain("IsCollidable", Suggestions(parameter));
        Press(Key.Escape);
        Assert.NotNull(row.Editor);

        parameter.Editor.Text = "99";
        Press(Key.Enter);
        Assert.Equal(["Changed the condition of body 0 of Idle"], StepNames(document.History));
        Assert.Contains("      if FocusActorEquals(99) > 0.5 {\n", session.Text);
        WaitFor(() => editor.Parameter.IsWarning, "The parameter doesn't tell its warning");
        Assert.Contains("No object has the ID 99", editor.Parameter.Message);
        Assert.Equal(Colors.Goldenrod, Assert.IsAssignableFrom<ISolidColorBrush>(parameter.MessageText.Foreground).Color);
        WaitFor(() => row.HasWarnings, "The row's head isn't marked");
        Assert.False(row.HasErrors);
    }

    // On a card's lines a reference is described while the pointer is over it, and Ctrl+click opens it: a command's and a body's head's
    [AvaloniaFact]
    public void ReferencesOnACardsLinesAreDescribedAndOpened()
    {
        var crate = AddCrate();
        var (_, _, view, canvas) = Show(Script.Replace("if IsCollidable() > 0.5", "if FocusActorEquals(CRATE) > 0.5")
            .Replace("         ClearTrail();\n", "         SendUserMessage({}, {object = CRATE}, 0, 0);\n"));
        var row = canvas.CardOf("Idle")!.Rows[0];
        var command = row.Commands[1];
        var line = Within<CodeLine>(view, row.Card, code => code.DataContext == command);
        var crateInLine = command.Code.Text.IndexOf("CRATE", StringComparison.Ordinal) + 1;

        Hover(line, crateInLine);
        Assert.Contains("object CRATE of PS2, ID 0x12", ToolTip.GetTip(line)?.ToString());
        Hover(line, 2);
        var tip = ToolTip.GetTip(line)?.ToString();
        Assert.Contains("SendUserMessage", tip);
        Assert.DoesNotContain("object CRATE of PS2", tip);
        CtrlClick(line, crateInLine);
        Assert.Same(crate, Assert.Single(_opened).Asset);
        // Nothing else on the line opens anything
        CtrlClick(line, 2);
        Assert.Single(_opened);

        var head = Within<CodeLine>(view, row.Card, code => code.Name == "HeadText" && code.DataContext == row);
        var crateInHead = row.Head.Text.IndexOf("CRATE", StringComparison.Ordinal) + 1;
        Hover(head, crateInHead);
        Assert.Contains("object CRATE of PS2, ID 0x12", ToolTip.GetTip(head)?.ToString());
        CtrlClick(head, crateInHead);
        Assert.Equal([crate, crate], _opened.Select(target => target.Asset));
    }

    // A reference's warning (a number nothing has) is an amber mark on the card's line and said amber under its field
    [AvaloniaFact]
    public void AReferencesWarningIsAmber()
    {
        var (_, _, view, canvas) = Show(Script.Replace("         ClearTrail();\n", "         SendUserMessage({}, {object = 99}, 0, 0);\n"));
        var row = canvas.CardOf("Idle")!.Rows[0];
        var command = row.Commands[1];
        WaitFor(() => command.HasWarnings, "The command line isn't marked");
        Assert.False(command.HasErrors);
        Assert.Contains("No object has the ID 99", command.Problems);
        var mark = Within<Border>(view, row.Card, border => border.Classes.Contains("blueprintMark") && border.DataContext == command);
        WaitFor(() => mark.BorderBrush is ISolidColorBrush { Color: var color } && color == Colors.Goldenrod, "The mark isn't amber");

        var list = row.EditCommands(1)!;
        var field = Flyout<CommandListView>(view, row).GetVisualDescendants().OfType<CommandEditorView>().Single(line => line.DataContext == list.Commands[1]).Field;
        WaitFor(() => list.Commands[1].IsWarning, "The command's field doesn't tell its warning");
        Assert.Contains("No object has the ID 99", list.Commands[1].Message);
        Assert.True(field.MessageText.IsVisible);
        Assert.Equal(Colors.Goldenrod, Assert.IsAssignableFrom<ISolidColorBrush>(field.MessageText.Foreground).Color);
    }

    // The child behaviour picker offers what the code editor suggests in a state's parentheses: the behaviours of the graph's scope of its
    // version, a name several of them have by each one's URI; Ctrl+click on a card's child opens what it finds
    [AvaloniaFact]
    public void TheChildPickerOffersTheGraphsScopeAndCtrlClickOpensTheChild()
    {
        var project = _editors.Project.Project;
        _editors.AddGraph("COM_LOOK", BehaviourGraphData.Template, package: project.Ps2Package);
        var twin = _editors.AddGraph("COM_TWIN", BehaviourGraphData.Template, package: project.Ps2Package);
        _editors.AddGraph("COM_TWIN", BehaviourGraphData.Template, package: project.GlobalPackagePS2);
        _editors.AddGraph("COM_XBOX", BehaviourGraphData.Template, package: project.XboxPackage);
        var script = Script.Replace("   state Walk() {", "   state Walk(COM_LOOK) {");
        var (document, editor) = _editors.Open(_editors.AddGraph("COM_MAIN", script, BehaviourGraphData.LayoutOf(script), project.BasePackage));
        var (_, session, view, canvas) = Show(document, editor);
        var walk = canvas.CardOf("Walk")!;

        var choices = walk.ChildChoices();
        Assert.Contains(choices, choice => choice is { Name: "COM_LOOK", Kind: ChildChoiceKind.Behaviour, Written: "COM_LOOK" });
        var twins = choices.Where(choice => choice.Name == "COM_TWIN").ToList();
        Assert.Equal(2, twins.Count);
        Assert.All(twins, choice => Assert.StartsWith("res://", choice.Written));
        Assert.DoesNotContain(choices, choice => choice.Name == "COM_XBOX");

        walk.SetChild(twins.Single(choice => choice.Written == twin.URI.ToString()));
        Assert.Contains($"   state Walk(\"{twin.URI}\") {{\n", session.Text);
        Assert.Equal($"Made Walk run {twin.URI}", document.History.Current.Description);

        _editors.Click(Within<Border>(view, walk, chip => chip.Name == "ChildChip"), MouseButton.Left, RawInputModifiers.Control);
        var opened = Assert.Single(_opened);
        Assert.Same(twin, opened.Asset);
        Assert.Equal(AgentLabReferenceKind.Behaviour, opened.Kind);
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
}
