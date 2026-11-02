using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit.CodeCompletion;
using TT_Lab.AgentLab;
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

// A card's parts typed in their place like code: a click on a part of a body's head, a value's chip, a command line or "+N more" puts a field
// there, in the card (no pop-up), with the caret where it was clicked and the focus in it; Enter (Ctrl+Enter for the commands, which are typed
// as one text) or leaving commits what reads, one step, Escape cancels, and the part shows again. The fields are the script's at their places
// (completion, signatures and hover of the whole script), what doesn't read is underlined and never committed, what's wrong with what they
// make is said under them; Ctrl+Z undoes what's typed while there's any, the document's history otherwise. The right-click menus are the
// only pop-ups: they open the fields of what a body or a state doesn't write yet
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
        var (document, editor) = _editors.Open(script, BehaviourGraphData.CardLayoutOf(script));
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

    // The row's view while it has one: a moved row's is made again
    private static BodyRowView? ShownRowView(BehaviourEditorView view, BodyRowViewModel row) =>
        ContainerOf(view, row.Card).GetVisualDescendants().OfType<BodyRowView>().FirstOrDefault(rowView => rowView.DataContext == row);

    private static CodeLine HeadOf(BehaviourEditorView view, BodyRowViewModel row) => Within<CodeLine>(view, row.Card, line => line.Name == "HeadText" && line.DataContext == row);

    private static CodeLine CommandLineOf(BehaviourEditorView view, CommandLineViewModel command) => Within<CodeLine>(view, command.Row.Card, line => line.DataContext == command);

    private static TextBlock ChipText(BehaviourEditorView view, BodyRowViewModel row, string chip) =>
        (TextBlock)Within<Border>(view, row.Card, border => border.Name == chip && border.DataContext == row).Child!;

    // The field typed in the place of a part of the card, none for none
    private static InlineScriptEditor? FieldIn(BehaviourEditorView view, StateCardViewModel card) =>
        ContainerOf(view, card).GetVisualDescendants().OfType<InlineScriptEditor>().SingleOrDefault();

    // The field typed in a part of the card's place, laid out with the focus in it: in the card's container, of the window (no pop-up's)
    private InlineScriptEditor Typing(BehaviourEditorView view, StateCardViewModel card)
    {
        InlineScriptEditor? field = null;
        WaitFor(() => (field = FieldIn(view, card)) is { IsLoaded: true } && field.Editor.TextArea.IsKeyboardFocusWithin, $"Nothing is typed in a part of {card.Name}");
        Assert.Same(_editors.Window, TopLevel.GetTopLevel(field!));
        return field!;
    }

    private static void Closed(BehaviourEditorView view, StateCardViewModel card) =>
        WaitFor(() => FieldIn(view, card) == null && card.Canvas.EditingField == null, $"A part of {card.Name} is still typed in its place");

    private void ClickAt(TextBlock text, int index) => _editors.ClickAt(_editors.CaretPlace(text, index));

    private void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None) => _editors.Press(key, modifiers);

    // Everything in the field typed over
    private void TypeOver(InlineScriptEditor field, string text)
    {
        field.Editor.SelectAll();
        _editors.TypeKeys(text);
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

    // A click on a part puts its field in its place in the card with the caret where it was clicked: the condition's name, the threshold,
    // a value's chip, a command line (the body's commands as one text, the caret on the command's line) and "+N more" (every command); Escape
    // shows the part again, no step
    [AvaloniaFact]
    public void AClickTypesAPartInItsPlaceWithTheCaretThere()
    {
        var script = Script.Replace("         ClearTrail();\n", "         ClearTrail();\n         StopMoving();\n         ClearFocus();\n         ToggleState();\n");
        var (document, session, view, canvas) = Show(script);
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[0];
        var head = HeadOf(view, row);
        Assert.Equal("if IsCollidable() > 0.5", head.Code!.Text);

        // Before the C of IsCollidable
        ClickAt(head, 5);

        var field = Typing(view, card);
        var condition = Assert.IsType<ConditionFieldViewModel>(field.Field);
        Assert.Same(condition, row.Editing);
        Assert.Same(condition, canvas.EditingField);
        Assert.Equal("IsCollidable", field.Editor.Text);
        Assert.Equal(2, field.Editor.CaretOffset);
        Assert.False(head.IsEffectivelyVisible);
        Assert.Equal(["if ", "() > 0.5"], RowView(view, row).Head.GetVisualDescendants().OfType<CodeLine>().Where(line => line != head).Select(line => line.Code!.Text));
        WaitFor(() => condition.Message?.StartsWith("condition IsCollidable()", StringComparison.Ordinal) == true, "The condition's signature isn't said under it");
        Assert.True(condition.IsHint);
        Assert.True(field.MessageText.IsVisible);

        Press(Key.Escape);
        Closed(view, card);
        Assert.Null(row.Editing);
        Assert.True(head.IsEffectivelyVisible);

        // The parentheses of a condition that reads no parameter are its name's
        ClickAt(head, 15);
        field = Typing(view, card);
        Assert.Equal(("IsCollidable", 12), (field.Editor.Text, field.Editor.CaretOffset));
        Press(Key.Escape);
        Closed(view, card);

        // Before the . of the threshold
        ClickAt(head, 21);
        field = Typing(view, card);
        Assert.Equal(BodyValue.Threshold, Assert.IsType<ValueFieldViewModel>(field.Field).Value);
        Assert.Equal(("0.5", 1), (field.Editor.Text, field.Editor.CaretOffset));
        Press(Key.Escape);
        Closed(view, card);

        // Before the . of the window's value, "window 0.2"
        ClickAt(ChipText(view, row, "WindowChip"), 8);
        field = Typing(view, card);
        Assert.Equal(BodyValue.Window, Assert.IsType<ValueFieldViewModel>(field.Field).Value);
        Assert.Equal(("0.2", 1), (field.Editor.Text, field.Editor.CaretOffset));
        Assert.False(Within<Border>(view, card, border => border.Name == "WindowChip").IsVisible);
        Press(Key.Escape);
        Closed(view, card);
        Assert.True(Within<Border>(view, card, border => border.Name == "WindowChip").IsVisible);

        // Before the T of ClearTrail();
        ClickAt(CommandLineOf(view, row.Commands[1]), 5);
        field = Typing(view, card);
        Assert.IsType<CommandsTextFieldViewModel>(field.Field);
        const string commands = "NextKey();\nClearTrail();\nStopMoving();\nClearFocus();\nToggleState();";
        Assert.Equal(commands, field.Editor.Text);
        Assert.Equal("NextKey();\nClearTrail();".Length - "Trail();".Length, field.Editor.CaretOffset);
        Assert.False(Within<ItemsControl>(view, card, items => items.Name == "Commands").IsVisible);
        Press(Key.Escape);
        Closed(view, card);

        // "+1 more": every command, the caret at the one the row didn't show
        Assert.Equal("+1 more", row.More);
        _editors.Click(Within<Border>(view, card, border => border.Name == "More"));
        field = Typing(view, card);
        Assert.Equal(commands, field.Editor.Text);
        Assert.Equal(commands.IndexOf("ToggleState", StringComparison.Ordinal), field.Editor.CaretOffset);
        Press(Key.Escape);
        Closed(view, card);

        Assert.Empty(StepNames(document.History));
        Assert.Equal(script, session.Text);
    }

    // Enter commits what's typed, one step the history undoes and redoes; Escape drops it; leaving the field commits what reads, and what
    // doesn't read stays typed in its place, said under it, until another part is clicked
    [AvaloniaFact]
    public void EnterAndLeavingCommitEscapeCancels()
    {
        var (document, session, view, canvas) = Show();
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[0];

        ClickAt(HeadOf(view, row), 22);
        var field = Typing(view, card);
        TypeOver(field, "0.7");
        Press(Key.Enter);
        Closed(view, card);
        Assert.Equal(["Set the threshold of body 0 of Idle to 0.7"], StepNames(document.History));
        Assert.Equal(Script.Replace("> 0.5", "> 0.7"), session.Text);
        Assert.Equal("if IsCollidable() > 0.7", row.Head.Text);

        // Past the end of "window 0.2"
        ClickAt(ChipText(view, row, "WindowChip"), 10);
        field = Typing(view, card);
        _editors.TypeKeys("5");
        Assert.Equal("0.25", field.Editor.Text);
        Press(Key.Escape);
        Closed(view, card);
        Assert.Equal("window 0.2", row.Window);
        Assert.Single(StepNames(document.History));

        // Leaving: a click on the canvas
        ClickAt(ChipText(view, row, "WindowChip"), 9);
        field = Typing(view, card);
        TypeOver(field, "1.5");
        _editors.ClickAt(_editors.CanvasPlace(view));
        Closed(view, card);
        Assert.Equal("Set the window of body 0 of Idle to 1.5", document.History.Current.Description);
        Assert.Equal("window 1.5", row.Window);

        // What doesn't read stays typed
        ClickAt(ChipText(view, row, "WindowChip"), 9);
        field = Typing(view, card);
        TypeOver(field, "1.5)");
        Assert.NotNull(field.Field!.Error);
        _editors.ClickAt(_editors.CanvasPlace(view));
        WaitFor(() => !field.Editor.TextArea.IsKeyboardFocusWithin);
        Assert.Same(field.Field, canvas.EditingField);
        Assert.Equal("1.5)", field.Editor.Text);
        Assert.True(field.MessageText.IsVisible);
        Assert.Equal(2, StepNames(document.History).Count);

        // Another part clicked: what doesn't read is dropped, the part opens
        ClickAt(HeadOf(view, row), 20);
        field = Typing(view, card);
        Assert.Equal(BodyValue.Threshold, Assert.IsType<ValueFieldViewModel>(field.Field).Value);
        Assert.Equal("window 1.5", row.Window);
        Press(Key.Escape);
        Closed(view, card);

        document.History.Undo();
        Assert.Equal("window 0.2", row.Window);
        document.History.Undo();
        Assert.Equal(Script, session.Text);
        Assert.Equal("if IsCollidable() > 0.5", row.Head.Text);
        document.History.Redo();
        document.History.Redo();
        Assert.Equal(Script.Replace("> 0.5", "> 0.7").Replace("window = 0.2", "window = 1.5"), session.Text);
    }

    // An else body made an 'if' one through its row's menu: its head is typed as one with the game's conditions offered, the condition
    // committed one step; the window and weight it doesn't write added through the menu and its greyed weight, the comparison and restart
    // switched by a click, each a step undone and redone
    [AvaloniaFact]
    public void ABodysConditionAndValuesAreTypedAndSwitchedAStepEach()
    {
        var (document, session, view, canvas) = Show();
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[1];

        Choose(_editors.RightClick(view, HeadOf(view, row)), "Make it an 'if' body");
        var field = Typing(view, card);
        var condition = Assert.IsType<ConditionFieldViewModel>(field.Field);
        Assert.True(condition.IsPendingIf);
        Assert.Contains("IsCollidable", Suggestions(field));
        Assert.Equal(["if ", "() > 0.5"], RowView(view, row).Head.GetVisualDescendants().OfType<CodeLine>().Where(line => line.Name != "HeadText").Select(line => line.Code!.Text));
        _editors.TypeKeys("IsCo");
        Assert.Contains("IsCollidable", Suggestions(field));
        Assert.DoesNotContain("NextKey", Suggestions(field));
        Press(Key.Enter);
        Assert.Equal("IsCollidable", field.Editor.Text);
        Assert.StartsWith("condition IsCollidable(", field.Hints!.GetHover(3)!.Title);
        Assert.Empty(StepNames(document.History));

        Press(Key.Enter);
        Closed(view, card);
        Assert.Equal(["Changed the condition of body 1 of Idle"], StepNames(document.History));
        Assert.Contains("      if IsCollidable() > 0.5 {\n         execute Idle;", session.Text);
        Assert.Equal(BodyKind.If, row.Kind);

        Choose(_editors.RightClick(view, HeadOf(view, row)), "Add a window");
        field = Typing(view, card);
        Assert.Equal(string.Empty, field.Editor.Text);
        Assert.Equal("none", field.Field!.Placeholder);
        _editors.TypeKeys("1.5");
        Press(Key.Enter);
        Closed(view, card);

        // The weight shows greyed while it isn't written: a click types it
        Assert.True(row.IsWeightDefault);
        _editors.Click(ChipText(view, row, "WeightChip"));
        field = Typing(view, card);
        Assert.Equal((string.Empty, "1/0.5"), (field.Editor.Text, field.Field!.Placeholder));
        _editors.TypeKeys("4.0");
        Press(Key.Enter);
        Closed(view, card);

        // The comparison and restart are switched
        ClickAt(HeadOf(view, row), 18);
        Assert.Equal("if IsCollidable() < 0.5", row.Head.Text);
        Choose(_editors.RightClick(view, HeadOf(view, row)), "Restart");
        Assert.True(row.Restarts);
        _editors.Click(Within<Border>(view, card, border => border.Name == "RestartChip" && border.DataContext == row));
        Assert.False(row.Restarts);
        Assert.Null(canvas.EditingField);

        var steps = new[]
        {
            "Changed the condition of body 1 of Idle",
            "Set the window of body 1 of Idle to 1.5",
            "Set the weight of body 1 of Idle to 4.0",
            "Changed the condition of body 1 of Idle",
            "Made body 1 of Idle restart its state",
            "Made body 1 of Idle not restart its state"
        };
        Assert.Equal(steps, StepNames(document.History));
        var body = AgentLabScript.Parse(session.Text).Behaviour!.FindState("Idle")!.Bodies[1];
        Assert.Equal(("IsCollidable", true, "1.5", "4.0", null), (body.Condition!.Name, body.IsNot, body.Window!.Text, body.Weight!.Text, body.Restart?.Text));

        // Each step undone and redone, the row following
        document.History.Undo();
        Assert.True(row.Restarts);
        document.History.Undo();
        document.History.Undo();
        Assert.Equal("if IsCollidable() > 0.5", row.Head.Text);
        document.History.Undo();
        Assert.True(row.IsWeightDefault);
        document.History.Undo();
        Assert.Null(row.Window);
        document.History.Undo();
        Assert.Equal(BodyKind.Else, row.Kind);
        Assert.Equal(Script, session.Text);
        for (var step = 0; step < steps.Length; step++)
        {
            document.History.Redo();
        }

        Assert.Equal(steps, StepNames(document.History));
        Assert.Equal(("if IsCollidable() < 0.5", "window 1.5", "weight 4.0"), (row.Head.Text, row.Window, row.Weight));
    }

    // What doesn't read is underlined and never committed; what reads but is wrong is committed and said under the field once the typing
    // pauses, and marked on the card once it's committed
    [AvaloniaFact]
    public void SyntaxErrorsBlockTheCommitSemanticErrorsCommitAndShow()
    {
        var (document, session, view, canvas) = Show();
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[0];
        ClickAt(CommandLineOf(view, row.Commands[1]), 0);
        var field = Typing(view, card);
        var commands = Assert.IsType<CommandsTextFieldViewModel>(field.Field);
        field.Editor.SelectAll();
        _editors.TypeKeys("NextKey();");
        Press(Key.Enter);
        _editors.TypeKeys("ClearTrail(");

        Assert.Equal("NextKey();\nClearTrail(", field.Editor.Text);
        Assert.NotNull(commands.Error);
        Assert.Equal(commands.Error!.Message, field.MessageText.Text);
        Assert.True(field.MessageText.IsVisible);
        Press(Key.Enter, RawInputModifiers.Control);
        Assert.Empty(StepNames(document.History));
        Assert.Equal(Script, session.Text);
        Assert.Same(commands, canvas.EditingField);

        // A command the game hasn't got reads: it's told under the field before it's committed, and committed all the same
        field.Editor.Text = "NextKey();\nNoSuchCommand();";
        Assert.Null(commands.Error);
        WaitFor(() => commands.Message?.Contains("NoSuchCommand") == true, "The field doesn't say what's wrong with the command");
        Assert.True(commands.HasErrors);
        Assert.False(commands.IsWarning);
        Press(Key.Enter, RawInputModifiers.Control);

        Closed(view, card);
        Assert.Equal(["Changed the commands of body 0 of Idle"], StepNames(document.History));
        Assert.Contains("         NextKey();\n         NoSuchCommand();\n", session.Text);
        WaitFor(() => row.Commands[1].HasErrors, "The command committed isn't marked");
    }

    // Ctrl+Z and Ctrl+Y in a field undo and redo what's typed there while there's any, then the document's history (whose own key bindings,
    // the window's here like a tab's, never see them first); the field follows the document's undo
    [AvaloniaFact]
    public void FieldsUndoWhatsTypedThenTheDocument()
    {
        var (document, session, view, canvas) = Show();
        var undone = 0;
        _editors.Window.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RunCommand(() => undone++) });
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[0];

        // Add commands: the commands' text with a new last line
        Choose(_editors.RightClick(view, CommandLineOf(view, row.Commands[0])), "Add commands");
        var field = Typing(view, card);
        Assert.Equal(("NextKey();\nClearTrail();\n", "NextKey();\nClearTrail();\n".Length), (field.Editor.Text, field.Editor.CaretOffset));
        _editors.TypeKeys("StopMoving();");
        Press(Key.Enter, RawInputModifiers.Control);
        Closed(view, card);
        Assert.Equal(["Changed the commands of body 0 of Idle"], StepNames(document.History));
        Assert.Equal(["NextKey();", "ClearTrail();", "StopMoving();"], row.Commands.Select(command => command.Code.Text));

        ClickAt(CommandLineOf(view, row.Commands[2]), 4);
        field = Typing(view, card);
        _editors.TypeKeys("Wobble");
        Assert.Equal("NextKey();\nClearTrail();\nStopWobbleMoving();", field.Editor.Text);
        for (var press = 0; press < 20 && field.Editor.CanUndo; press++)
        {
            Press(Key.Z, RawInputModifiers.Control);
            Assert.Single(StepNames(document.History));
        }

        Assert.Equal("NextKey();\nClearTrail();\nStopMoving();", field.Editor.Text);

        // Nothing typed to undo: the document's, which the field follows
        Press(Key.Z, RawInputModifiers.Control);
        Assert.Empty(StepNames(document.History));
        Assert.Equal(Script, session.Text);
        Assert.Equal("NextKey();\nClearTrail();", field.Editor.Text);
        Press(Key.Y, RawInputModifiers.Control);
        Assert.Single(StepNames(document.History));
        Assert.Equal("NextKey();\nClearTrail();\nStopMoving();", field.Editor.Text);
        Assert.Same(field.Field, canvas.EditingField);
        Assert.Equal(0, undone);
    }

    // The commands are one text: lines taken out, moved and put in, one step; nothing written takes them all out; a body without commands
    // gets them through its row's menu
    [AvaloniaFact]
    public void TheCommandsAreTypedAsOneText()
    {
        var (document, session, view, canvas) = Show();
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[0];

        ClickAt(CommandLineOf(view, row.Commands[0]), 3);
        var field = Typing(view, card);
        Assert.Equal(3, field.Editor.CaretOffset);
        field.Editor.SelectAll();
        _editors.TypeKeys("ClearTrail();");
        Press(Key.Enter);
        _editors.TypeKeys("StopMoving();");
        Press(Key.Enter);
        _editors.TypeKeys("NextKey();");
        Press(Key.Enter, RawInputModifiers.Control);
        Closed(view, card);
        Assert.Equal(["Changed the commands of body 0 of Idle"], StepNames(document.History));
        Assert.Contains("         window = 0.2;\n         ClearTrail();\n         StopMoving();\n         NextKey();\n         execute Walk;\n", session.Text);
        Assert.Equal(["ClearTrail();", "StopMoving();", "NextKey();"], row.Commands.Select(command => command.Code.Text));

        ClickAt(CommandLineOf(view, row.Commands[1]), 0);
        field = Typing(view, card);
        field.Editor.SelectAll();
        Press(Key.Back);
        Press(Key.Enter, RawInputModifiers.Control);
        Closed(view, card);
        Assert.Empty(row.Commands);
        Assert.Contains("         window = 0.2;\n         execute Walk;\n", session.Text);

        var other = card.Rows[1];
        Choose(_editors.RightClick(view, HeadOf(view, other)), "Add commands");
        field = Typing(view, card);
        Assert.Equal(string.Empty, field.Editor.Text);
        _editors.TypeKeys("NextKey();");
        Press(Key.Enter, RawInputModifiers.Control);
        Closed(view, card);
        Assert.Equal("NextKey();", Assert.Single(other.Commands).Code.Text);
        Assert.Equal(3, StepNames(document.History).Count);

        document.History.Undo();
        document.History.Undo();
        Assert.Equal(["ClearTrail();", "StopMoving();", "NextKey();"], row.Commands.Select(command => command.Code.Text));
        document.History.Undo();
        Assert.Equal(Script, session.Text);
        document.History.Redo();
        document.History.Redo();
        document.History.Redo();
        Assert.Empty(row.Commands);
        Assert.Single(other.Commands);
    }

    // A field goes with its body: an undo moving the card's bodies leaves it on its body, what's typed kept, shown in the body's row wherever it
    // went (the row's new view), whether the undo moves its row or the others (rows kept by their index typed it in another body's place)
    [AvaloniaTheory]
    [InlineData("IsCollidable")]
    [InlineData("IsVisible")]
    public void AFieldStaysWithItsBodyThroughAnUndoMovingIt(string condition)
    {
        var (document, _, view, canvas) = Show(Script.Replace("         execute Walk;\n      }\n",
            "         execute Walk;\n      }\n      if IsVisible() > 0.5 {\n         StopMoving();\n         execute Idle;\n      }\n"));
        var card = canvas.CardOf("Idle")!;
        var (collidable, visible) = (card.Rows[0], card.Rows[1]);
        card.MoveBody(0, 1);
        Assert.Equal([visible, collidable], card.Rows.Take(2));
        Render();
        var row = condition == "IsCollidable" ? collidable : visible;
        ClickAt(HeadOf(view, row), row.Head.Text.IndexOf("0.5", StringComparison.Ordinal));
        var field = Typing(view, card);
        var threshold = Assert.IsType<ValueFieldViewModel>(field.Field);

        // Nothing typed: the document's undo, which puts the moved body back
        Press(Key.Z, RawInputModifiers.Control);

        Assert.Empty(StepNames(document.History));
        Assert.Equal([collidable, visible], card.Rows.Take(2));
        Assert.Equal(condition, row.Syntax!.Condition!.Name);
        Assert.Same(threshold, row.Editing);
        Assert.Same(threshold, canvas.EditingField);
        WaitFor(() => ShownRowView(view, row)?.FieldEditor is { IsLoaded: true } shown && shown.Field == threshold && shown.Editor.TextArea.IsKeyboardFocusWithin,
            "The field isn't shown in its row's place");
        Assert.Null(RowView(view, row == collidable ? visible : collidable).FieldEditor);

        // What's typed (at the caret, kept where it was clicked) stays with its body through the redo moving it again
        _editors.TypeKeys("1");
        document.History.Redo();
        Assert.Same(threshold, row.Editing);
        Assert.Equal("10.5", threshold.Text);
        WaitFor(() => ShownRowView(view, row)?.FieldEditor?.Editor.Text == "10.5", "What's typed isn't shown in its row's place");

        // Its body taken out, it goes
        canvas.Session.Apply(script => BehaviourEdits.RemoveBody(script, "Idle", row.Index));
        Closed(view, card);
        Assert.DoesNotContain(row, card.Rows);
    }

    // Enter on the row picked types its condition; the canvas's keys are the field's while it's typed in: Delete, F2 and Home take no card out
    // and rename nothing
    [AvaloniaFact]
    public void TheCanvasKeysAreTheFieldsWhileItsTyped()
    {
        var (document, session, view, canvas) = Show();
        var card = canvas.CardOf("Idle")!;
        // The if of the head is no part: the row is picked
        ClickAt(HeadOf(view, card.Rows[0]), 0);
        Assert.Same(card.Rows[0], canvas.PickedRow);
        Assert.Null(canvas.EditingField);
        Press(Key.Enter);
        var condition = Typing(view, card);
        Assert.Equal(("IsCollidable", 12), (condition.Editor.Text, condition.Editor.CaretOffset));
        Press(Key.Escape);
        Closed(view, card);

        card.IsSelected = true;
        ClickAt(HeadOf(view, card.Rows[0]), 20);
        var field = Typing(view, card);

        Press(Key.Delete);
        Press(Key.F2);
        Press(Key.Home);

        Assert.Equal(".5", field.Editor.Text);
        Assert.Equal(0, field.Editor.CaretOffset);
        Assert.False(card.IsRenaming);
        Assert.Equal(2, canvas.Cards.Count);
        Assert.Empty(StepNames(document.History));
        Assert.Equal(Script, session.Text);
    }

    // A field's place is the script's: a command's packed fields, the literal helpers and its parameters' signature are the code editor's
    [AvaloniaFact]
    public void CommandFieldsAreCompletedLikeTheScript()
    {
        var (_, _, view, canvas) = Show();
        var card = canvas.CardOf("Idle")!;
        card.Rows[0].AddCommands();
        var line = Typing(view, card);

        _editors.TypeKeys("DoAnimation({");
        _editors.TypeKeys("s");
        Assert.Contains("slotCount", Suggestions(line));
        Press(Key.Escape);
        Assert.NotNull(card.Rows[0].Editing);
        _editors.TypeKeys("lotCount = 1}, ");
        Assert.NotNull(line.Completion!.SignatureWindow);
        Assert.Equal("Parameter 2 of 6", line.Completion.SignatureWindow!.Provider.CurrentContent);
        _editors.TypeKeys("P");
        Assert.Contains("Prop", Suggestions(line));
        Assert.Contains("Raw", Suggestions(line));
        // A body's own statements aren't commands
        Press(Key.Escape);
        line.Editor.SelectAll();
        _editors.TypeKeys("exec");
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

    // The commands' field suggests, describes and opens what its place refers to the way the code editor does: an object of a packed field
    [AvaloniaFact]
    public void ACommandsFieldSuggestsDescribesAndOpensWhatItRefersTo()
    {
        var crate = AddCrate();
        var (document, session, view, canvas) = Show();
        var card = canvas.CardOf("Idle")!;
        card.Rows[0].AddCommands();
        var line = Typing(view, card);
        line.Editor.Document.Insert(line.Editor.CaretOffset, "SendUserMessage({}, {object = ");
        line.Editor.CaretOffset = line.Editor.Document.TextLength;
        _editors.TypeKeys("CR");

        Assert.Contains("CRATE", Suggestions(line));
        Assert.DoesNotContain("NextKey", Suggestions(line));
        Press(Key.Enter);
        _editors.TypeKeys("}, 0, 0);");
        Assert.EndsWith("\nSendUserMessage({}, {object = CRATE}, 0, 0);", line.Editor.Text);

        var at = line.Editor.Text.IndexOf("CRATE", StringComparison.Ordinal) + 2;
        Assert.StartsWith("object CRATE of PS2, ID 0x12", line.Hints!.GetHover(at)!.Description);
        Assert.True(line.Navigation!.GoToDefinition(at));
        line.Editor.CaretOffset = at;
        Press(Key.F12);
        Assert.Equal([crate, crate], _opened.Select(target => target.Asset));

        Press(Key.Enter, RawInputModifiers.Control);
        Closed(view, card);
        Assert.Equal(["Changed the commands of body 0 of Idle"], StepNames(document.History));
        Assert.Contains("         SendUserMessage({}, {object = CRATE}, 0, 0);\n         execute Walk;\n", session.Text);
    }

    // A condition's parameter that refers to something is typed inside the condition's call (if Cond( ... ) > t {): what it refers to is
    // suggested, described and opened there, a number nothing has a warning told amber, and it commits with the head's other parts
    [AvaloniaFact]
    public void AConditionsReferenceParameterIsTypedInItsCall()
    {
        var crate = AddCrate();
        var (document, session, view, canvas) = Show(Script.Replace("if IsCollidable() > 0.5", "if FocusActorEquals(CRATE) > 0.5"));
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[0];
        var head = HeadOf(view, row);
        Assert.Equal("if FocusActorEquals(CRATE) > 0.5", head.Code!.Text);

        // Before the A of CRATE
        ClickAt(head, 22);
        var parameter = Typing(view, card);
        var field = Assert.IsType<ConditionFieldViewModel>(parameter.Field);
        Assert.True(field.IsParameter);
        Assert.Equal(("CRATE", 2), (parameter.Editor.Text, parameter.Editor.CaretOffset));
        Assert.EndsWith("      if FocusActorEquals(", field.Context!.Prefix);
        Assert.StartsWith(") > 0.5 {\n", field.Context.Suffix);

        Assert.StartsWith("object CRATE of PS2, ID 0x12", parameter.Hints!.GetHover(2)!.Description);
        Assert.True(parameter.Navigation!.GoToDefinition(2));
        Assert.Same(crate, Assert.Single(_opened).Asset);

        parameter.Editor.SelectAll();
        _editors.TypeKeys("C");
        Assert.Contains("CRATE", Suggestions(parameter));
        Assert.DoesNotContain("IsCollidable", Suggestions(parameter));
        Press(Key.Escape);
        Assert.Same(field, row.Editing);

        TypeOver(parameter, "99");
        WaitFor(() => field.IsWarning, "The parameter doesn't tell its warning");
        Assert.Contains("No object has the ID 99", field.Message);
        Assert.Equal(Colors.Goldenrod, Assert.IsAssignableFrom<ISolidColorBrush>(parameter.MessageText.Foreground).Color);
        Press(Key.Enter);
        Closed(view, card);
        Assert.Equal(["Changed the condition of body 0 of Idle"], StepNames(document.History));
        Assert.Contains("      if FocusActorEquals(99) > 0.5 {\n", session.Text);
        WaitFor(() => row.HasWarnings, "The row's head isn't marked");
        Assert.False(row.HasErrors);

        document.History.Undo();
        Assert.Equal("if FocusActorEquals(CRATE) > 0.5", row.Head.Text);
        document.History.Redo();
        Assert.Equal("if FocusActorEquals(99) > 0.5", row.Head.Text);
    }

    // A pointer over a part a click types outlines it with an I-beam (a hand over what a click switches): the head's name with its
    // parentheses (a condition reading no parameter), the comparison, a command line, a value's chip; not the if, and nothing while the script
    // doesn't parse
    [AvaloniaFact]
    public void APointerOverAPartShowsItCanBeTyped()
    {
        var (document, _, view, canvas) = Show();
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[0];
        var head = HeadOf(view, row);

        Hover(head, 6);
        Assert.Equal((3, 17, false), head.HoveredPart);
        Assert.NotNull(head.Cursor);
        Hover(head, 18);
        Assert.Equal((18, 19, true), head.HoveredPart);
        Hover(head, 0);
        Assert.Null(head.HoveredPart);
        Assert.Null(head.Cursor);

        var command = CommandLineOf(view, row.Commands[0]);
        Hover(command, 2);
        Assert.Equal((0, "NextKey();".Length, false), command.HoveredPart);

        var chip = Within<Border>(view, card, border => border.Name == "WindowChip" && border.DataContext == row);
        void PointAt(Visual control)
        {
            _editors.Window.MouseMove(_editors.CanvasPlace(view));
            _editors.Window.MouseMove(_editors.Middle(control));
            Render();
        }

        PointAt(chip);
        Assert.True(chip.IsPointerOver);
        Assert.True(chip.BoxShadow.Count > 0);
        Assert.NotNull(chip.Cursor);
        PointAt(Within<Border>(view, card, border => border.Name == "TitleBox"));
        Assert.True(Within<Border>(view, card, border => border.Name == "TitleBox").BoxShadow.Count > 0);

        Type(document, Script.Replace("execute Walk;", "execute Walk"));
        WaitFor(() => canvas.IsReadOnly);
        Hover(head, 6);
        Assert.Null(head.HoveredPart);
        PointAt(chip);
        Assert.True(chip.IsPointerOver);
        Assert.Equal(0, chip.BoxShadow.Count);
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
        var line = CommandLineOf(view, command);
        var crateInLine = command.Code.Text.IndexOf("CRATE", StringComparison.Ordinal) + 1;

        Hover(line, crateInLine);
        Assert.Contains("object CRATE of PS2, ID 0x12", ToolTip.GetTip(line)?.ToString());
        Hover(line, 2);
        var tip = ToolTip.GetTip(line)?.ToString();
        Assert.Contains("SendUserMessage", tip);
        Assert.DoesNotContain("object CRATE of PS2", tip);
        CtrlClick(line, crateInLine);
        Assert.Same(crate, Assert.Single(_opened).Asset);
        // Nothing else on the line opens anything, and Ctrl+click types nothing
        CtrlClick(line, 2);
        Assert.Single(_opened);
        Assert.Null(canvas.EditingField);

        var head = HeadOf(view, row);
        var crateInHead = row.Head.Text.IndexOf("CRATE", StringComparison.Ordinal) + 1;
        Hover(head, crateInHead);
        Assert.Contains("object CRATE of PS2, ID 0x12", ToolTip.GetTip(head)?.ToString());
        CtrlClick(head, crateInHead);
        Assert.Equal([crate, crate], _opened.Select(target => target.Asset));
    }

    // A reference's warning (a number nothing has) is an amber mark on the card's line and said amber under the commands' field
    [AvaloniaFact]
    public void AReferencesWarningIsAmber()
    {
        var (_, _, view, canvas) = Show(Script.Replace("         ClearTrail();\n", "         SendUserMessage({}, {object = 99}, 0, 0);\n"));
        var card = canvas.CardOf("Idle")!;
        var row = card.Rows[0];
        var command = row.Commands[1];
        WaitFor(() => command.HasWarnings, "The command line isn't marked");
        Assert.False(command.HasErrors);
        Assert.Contains("No object has the ID 99", command.Problems);
        var mark = Within<Border>(view, card, border => border.Classes.Contains("blueprintMark") && border.DataContext == command);
        WaitFor(() => mark.BorderBrush is ISolidColorBrush { Color: var color } && color == Colors.Goldenrod, "The mark isn't amber");

        ClickAt(CommandLineOf(view, command), 0);
        var field = Typing(view, card);
        WaitFor(() => field.Field!.IsWarning, "The commands' field doesn't tell its warning");
        Assert.Contains("No object has the ID 99", field.Field!.Message);
        Assert.True(field.MessageText.IsVisible);
        Assert.Equal(Colors.Goldenrod, Assert.IsAssignableFrom<ISolidColorBrush>(field.MessageText.Foreground).Color);
    }

    // The child is typed on its chip with what the code editor suggests in a state's parentheses: the behaviours of the graph's scope of its
    // version, a name several of them have by each one's URI; Ctrl+click on a card's child opens what it finds
    [AvaloniaFact]
    public void TheChildIsTypedWithTheBehavioursInScopeAndCtrlClickOpensIt()
    {
        var project = _editors.Project.Project;
        _editors.AddGraph("COM_LOOK", BehaviourGraphData.Template, package: project.Ps2Package);
        var twin = _editors.AddGraph("COM_TWIN", BehaviourGraphData.Template, package: project.Ps2Package);
        _editors.AddGraph("COM_TWIN", BehaviourGraphData.Template, package: project.GlobalPackagePS2);
        _editors.AddGraph("COM_XBOX", BehaviourGraphData.Template, package: project.XboxPackage);
        var script = Script.Replace("   state Walk() {", "   state Walk(COM_LOOK) {");
        var (document, editor) = _editors.Open(_editors.AddGraph("COM_MAIN", script, BehaviourGraphData.CardLayoutOf(script), project.BasePackage));
        var (_, session, view, canvas) = Show(document, editor);
        var walk = canvas.CardOf("Walk")!;

        // Before the L of COM_LOOK
        var chip = (TextBlock)Within<Border>(view, walk, border => border.Name == "ChildChip").Child!;
        ClickAt(chip, 4);
        var field = Typing(view, walk);
        Assert.IsType<ChildFieldViewModel>(field.Field);
        Assert.Equal(("COM_LOOK", 4), (field.Editor.Text, field.Editor.CaretOffset));
        Assert.False(Within<Border>(view, walk, border => border.Name == "ChildChip").IsVisible);

        field.Editor.SelectAll();
        _editors.TypeKeys("COM_");
        var offered = field.Completion!.CompletionWindow!.CompletionList.CompletionData.OfType<AgentLabCompletionData>().Select(data => data.Item).ToList();
        Assert.Contains(offered, item => item is { Text: "COM_LOOK", InsertText: "COM_LOOK" });
        var twins = offered.Where(item => item.Text == "COM_TWIN").ToList();
        Assert.Equal(2, twins.Count);
        Assert.All(twins, item => Assert.StartsWith("\"res://", item.InsertText));
        Assert.DoesNotContain(offered, item => item.Text == "COM_XBOX");

        var list = field.Completion.CompletionWindow.CompletionList;
        list.SelectedItem = list.CompletionData.OfType<AgentLabCompletionData>().Single(data => data.Item.InsertText == $"\"{twin.URI}\"");
        Press(Key.Enter);
        Assert.Equal($"\"{twin.URI}\"", field.Editor.Text);
        Press(Key.Enter);
        Closed(view, walk);
        Assert.Contains($"   state Walk(\"{twin.URI}\") {{\n", session.Text);
        Assert.Equal($"Made Walk run {twin.URI}", document.History.Current.Description);

        _editors.Click(Within<Border>(view, walk, border => border.Name == "ChildChip"), MouseButton.Left, RawInputModifiers.Control);
        var opened = Assert.Single(_opened);
        Assert.Same(twin, opened.Asset);
        Assert.Equal(AgentLabReferenceKind.Behaviour, opened.Kind);
        Assert.Null(canvas.EditingField);
    }

    // Every part typed or switched on the canvas, and every field the menus open, opens no pop-up: only the menus themselves, the fields'
    // completion lists (and their suggestions' descriptions) and signatures, and tooltips
    [AvaloniaFact]
    public void NothingOnTheCanvasOpensAPopUpToEdit()
    {
        var (_, _, view, canvas) = Show(Script.Replace("if IsCollidable() > 0.5", "if FocusActorEquals(0) > 0.5")
            .Replace("   state Walk() {", "   [UseObjectSlot(OnSpawn)]\n   [Interrupting]\n   state Walk() {"));
        var opened = new List<Popup>();
        using var watch = Popup.IsOpenProperty.Changed.Subscribe(change =>
        {
            if (change.NewValue.GetValueOrDefault() && change.Sender is Popup popup)
            {
                opened.Add(popup);
            }
        });
        var (idle, walk) = (canvas.CardOf("Idle")!, canvas.CardOf("Walk")!);
        var row = idle.Rows[0];

        // Escape closes a completion list or a parameter hint open first
        void Typed(StateCardViewModel card)
        {
            Typing(view, card);
            for (var press = 0; press < 3 && canvas.EditingField != null; press++)
            {
                _editors.Press(Key.Escape);
            }

            Closed(view, card);
        }

        // "if FocusActorEquals(0) > 0.5": the name, the parameter, the threshold
        foreach (var at in new[] { 5, 20, 26 })
        {
            ClickAt(HeadOf(view, row), at);
            Typed(idle);
        }

        foreach (var chip in new[] { "WindowChip", "WeightChip" })
        {
            ClickAt(ChipText(view, row, chip), 0);
            Typed(idle);
        }

        ClickAt(CommandLineOf(view, row.Commands[0]), 0);
        Typed(idle);
        ClickAt((TextBlock)Within<Border>(view, walk, border => border.Name == "ChildChip").Child!, 6);
        Assert.IsType<SlotFieldViewModel>(canvas.EditingField);
        Typed(walk);
        _editors.Click(Within<TextBlock>(view, walk, text => text.Name == "Title"));
        WaitFor(() => walk.IsRenaming);
        _editors.Press(Key.Escape);

        Choose(_editors.RightClick(view, HeadOf(view, idle.Rows[1])), "Make it an 'if' body");
        Typed(idle);
        Choose(_editors.RightClick(view, HeadOf(view, idle.Rows[1])), "Add a threshold");
        Typed(idle);
        Choose(_editors.RightClick(view, HeadOf(view, idle.Rows[1])), "Add commands");
        Typed(idle);
        Choose(_editors.RightClick(view, Within<TextBlock>(view, idle, text => text.Name == "Title")), "Add an 'if' body");
        Typed(idle);
        Choose(_editors.RightClick(view, Within<TextBlock>(view, idle, text => text.Name == "Title")), "Child behaviour");
        Typed(idle);

        // The switches: the comparison, the slot's Interrupting (at its text's start: the wire back to Idle crosses the chips' middles)
        ClickAt(HeadOf(view, row), 23);
        Assert.True(row.IsNot);
        ClickAt((TextBlock)Within<Border>(view, walk, border => border.Name == "InterruptingChip").Child!, 1);
        Assert.False(walk.IsInterrupting);

        // A completion list's description of its suggestion is a pop-up of its own
        Assert.All(opened, popup => Assert.True(popup is CompletionWindowBase || popup.Child is ContextMenu or ToolTip or CompletionTipContentControl,
            $"A pop-up of {popup.Child?.GetType().Name ?? popup.GetType().Name} opened"));
        Assert.Contains(opened, popup => popup.Child is ContextMenu);
        Assert.Contains(opened, popup => popup is CompletionWindowBase);
    }

    // The fields shown (a condition's name and parameter, a value, the commands, the child, an object slot, a new body's condition) log no
    // binding warnings
    [AvaloniaFact]
    public void TheFieldsShowWithoutBindingErrors()
    {
        var (_, _, view, canvas) = Show(Script.Replace("if IsCollidable() > 0.5", "if FocusActorEquals(0) > 0.5"));
        var sink = Logger.Sink;
        var errors = new BindingErrors(_editors.Window);
        Logger.Sink = errors;
        try
        {
            var card = canvas.CardOf("Idle")!;
            var row = card.Rows[0];
            var fields = new Func<ScriptFieldViewModel?>[]
            {
                () => row.EditCondition(), () => row.EditParameter(), () => row.EditValue(BodyValue.Threshold), () => row.EditValue(BodyValue.Weight),
                () => row.EditCommands(), () => card.EditChild(), () => card.EditSlot(), () => card.AddIfBody()
            };
            foreach (var open in fields)
            {
                Assert.NotNull(open());
                Typing(view, card);
            }

            canvas.CloseEditor();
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
