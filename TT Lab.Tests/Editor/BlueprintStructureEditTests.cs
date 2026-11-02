using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Nodify;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Blueprints;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.Views.Editors.Behaviour;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;
using static TT_Lab.Tests.Support.BlueprintEditors;

namespace TT_Lab.Tests.Editor;

// The blueprint's edits of a graph's structure through its canvas, each one step of the document's history named after it, which undo takes
// back and redo brings again: states added on the canvas and named on their cards (a click on a name types it in its place), taken out with
// Delete (the start state after asking), wired by dragging a row's pin onto a card, bodies changed through a row's menu and moved by its
// handle, a state's flags, bodies, child behaviour, object slot and control packet through its card's menu and its parts typed in their
// place, frames and notes, arranging and the priorities. Saving writes the script and its layout, and a game's graph's layout goes back to
// the game's
[Collection(ProjectCollection.Name)]
public sealed class BlueprintStructureEditTests : IDisposable
{
    private const string Walk =
        "[StartFrom(Idle)]\n" +
        "behaviour COM_WALK {\n" +
        "   state Idle() {\n" +
        "      if IsCollidable() > 0.5 {\n" +
        "         execute Walk;\n" +
        "      }\n" +
        "      else {\n" +
        "         NextKey();\n" +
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
        "\n" +
        "\n" +
        "   state Done() {\n" +
        "   }\n" +
        "}\n";

    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = BlueprintViewModel.Ask;
    private BlueprintEditors? _editors;

    private BlueprintEditors Editors => _editors ??= new BlueprintEditors();

    public void Dispose()
    {
        BlueprintViewModel.Ask = _ask;
        _editors?.Dispose();
    }

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(string script)
    {
        var (document, editor) = Editors.Open(script, BehaviourGraphData.CardLayoutOf(script));
        return Show(document, editor);
    }

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(DocumentViewModel document,
        BehaviourEditorViewModel editor)
    {
        var view = Editors.Show(editor, BehaviourEditorMode.Blueprint);
        return (document, editor.Session!, view, editor.Blueprint!);
    }

    private static IReadOnlyList<string> StepNames(UndoHistory history)
    {
        var names = new List<string>();
        for (var entry = history.Current; entry != history.Root; entry = entry.Parent!)
        {
            names.Insert(0, entry.Description);
        }

        return names;
    }

    // The wires by the rows and cards they join, sorted
    private static IReadOnlyList<string> Wires(BlueprintViewModel canvas) =>
        canvas.Connections.Select(connection => connection.ToString()).Order(StringComparer.Ordinal).ToList();

    private static void UndoAll(UndoHistory history)
    {
        while (history.CanUndo)
        {
            history.Undo();
        }
    }

    private void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None) => Editors.Press(key, modifiers);

    private void TypeText(string text)
    {
        Editors.Window.KeyTextInput(text);
        Render();
    }

    private ContextMenu RightClickAt(BehaviourEditorView view, Point place) => Editors.RightClickAt(view, place);

    private ContextMenu RightClick(BehaviourEditorView view, Visual control) => Editors.RightClick(view, control);

    // A card picked by a click on it that types none of its parts
    private void Pick(BehaviourEditorView view, StateCardViewModel card) => Editors.ClickAt(Editors.CardPlace(view, card));

    private static void ClickButton(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render();
    }

    private Rect WindowBounds(Visual control)
    {
        var corner = control.TranslatePoint(default, Editors.Window)!.Value;
        var far = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), Editors.Window)!.Value;
        return new Rect(corner, far);
    }

    // A place of the canvas with room below and right of it (for a frame by default), away from the cards, frames, notes and the minimap
    private Point EmptyPlace(BehaviourEditorView view, double width = 420, double height = 320)
    {
        Render();
        var taken = Containers(view).Select(container => WindowBounds(container).Inflate(16)).Append(WindowBounds(view.Blueprint.Minimap).Inflate(16)).ToList();
        var canvas = WindowBounds(view.Blueprint.Editor).Deflate(24);
        for (var y = canvas.Top; y + height < canvas.Bottom; y += 20)
        {
            for (var x = canvas.Left; x + width < canvas.Right; x += 20)
            {
                var room = new Rect(x, y, width, height);
                if (!taken.Any(rect => rect.Intersects(room)))
                {
                    return room.TopLeft;
                }
            }
        }

        throw new InvalidOperationException("The canvas has no empty place");
    }

    private static TextBlock TitleOf(BehaviourEditorView view, StateCardViewModel card) => Within<TextBlock>(view, card, text => text.Name == "Title");

    // The field typed in a part of the card's place, laid out with the focus in it
    private static InlineScriptEditor Typing(BehaviourEditorView view, StateCardViewModel card)
    {
        InlineScriptEditor? field = null;
        WaitFor(() => (field = ContainerOf(view, card).GetVisualDescendants().OfType<InlineScriptEditor>().SingleOrDefault()) is { IsLoaded: true }
                      && field.Editor.TextArea.IsKeyboardFocusWithin, $"Nothing is typed in a part of {card.Name}");
        return field!;
    }

    // A click on the child's or slot's chip, at its text's start: the wires going back to cards on the left cross its middle
    private void ClickChild(BehaviourEditorView view, StateCardViewModel card) =>
        Editors.ClickAt(Editors.CaretPlace((TextBlock)Within<Border>(view, card, border => border.Name == "ChildChip").Child!, 1));

    // The child or object slot typed on its chip over what it has, committed with Enter
    private void TypeChild(BehaviourEditorView view, StateCardViewModel card, string text)
    {
        ClickChild(view, card);
        var field = Typing(view, card);
        field.Editor.SelectAll();
        if (text.Length == 0)
        {
            Press(Key.Back);
        }
        else
        {
            field.Editor.TextArea.Selection.ReplaceSelectionWithText(text);
        }

        Press(Key.Enter);
        WaitFor(() => card.Canvas.EditingField == null, $"The field of {card.Name} didn't close");
    }

    private static CodeLine HeadOf(BehaviourEditorView view, BodyRowViewModel row) =>
        Within<CodeLine>(view, row.Card, line => line.Name == "HeadText" && line.DataContext == row);

    private static BodyRowView RowView(BehaviourEditorView view, BodyRowViewModel row) =>
        Within<BodyRowView>(view, row.Card, rowView => rowView.DataContext == row);

    // A state added at the place right clicked, its card named as it's laid out: a name it can't have says why and isn't taken, Enter renames
    // it, and what's typed into the name is the name's (Delete, F2 and Home leave the canvas alone); F2 names the card picked, a click on a
    // name types it with the caret where it was clicked, and a click away renames the state
    [AvaloniaFact]
    public void AStateIsAddedAtThePlaceAndNamedOnItsCard()
    {
        var (document, session, view, canvas) = Show(Walk);
        var place = EmptyPlace(view);

        Choose(RightClickAt(view, place), "Add state here");

        var added = Walk.Replace("   state Done() {\n   }\n}\n", "   state Done() {\n   }\n\n\n   state State_3() {\n   }\n}\n");
        Assert.Equal(added, session.Text);
        Assert.Equal(["Added state State_3"], StepNames(document.History));
        var card = canvas.CardOf("State_3")!;
        Assert.True(card.IsRenaming);
        WaitFor(() => Containers(view).Any(container => container.DataContext == card && container.Bounds.Height > 0));
        var corner = ContainerOf(view, card).TranslatePoint(default, Editors.Window)!.Value;
        Assert.True(Math.Abs(corner.X - place.X) <= 2 && Math.Abs(corner.Y - place.Y) <= 2, $"The card is at {corner}, the click was at {place}");
        Assert.Equal(BlueprintViewModel.Round(ContainerOf(view, card).Location), session.Layout!.PositionOf("State_3"));
        var box = Within<TextBox>(view, card, text => text.Name == "RenameBox");
        WaitFor(() => box.IsFocused, "The new card's name isn't being typed");
        Assert.Equal("State_3", box.SelectedText);

        TypeText("Walk");
        Assert.Contains("Walk", card.RenameError);
        Assert.True(Within<Border>(view, card, border => border.Name == "RenameErrorBox").IsVisible);
        Press(Key.Enter);
        Assert.True(card.IsRenaming);
        Assert.Single(StepNames(document.History));
        Press(Key.Delete);
        Press(Key.F2);
        Press(Key.Home);
        Assert.Equal("Walk", box.Text);
        Assert.Same(card, canvas.CardOf("State_3"));
        Assert.Single(StepNames(document.History));

        box.SelectAll();
        TypeText("Run");
        Assert.Null(card.RenameError);
        Press(Key.Enter);

        var renamed = added.Replace("State_3", "Run");
        Assert.False(card.IsRenaming);
        Assert.Equal(renamed, session.Text);
        Assert.Same(card, canvas.CardOf("Run"));
        Assert.Equal(["Added state State_3", "Renamed state State_3 to Run"], StepNames(document.History));

        document.History.Undo();
        Assert.Equal(added, session.Text);
        Assert.Same(card, canvas.CardOf("State_3"));
        document.History.Undo();
        Assert.Equal(Walk, session.Text);
        Assert.Null(canvas.CardOf("State_3"));
        Assert.Equal(BehaviourGraphData.CardLayoutOf(Walk), session.Layout);
        document.History.Redo();
        document.History.Redo();
        Assert.Equal(renamed, session.Text);
        Assert.Equal(BlueprintViewModel.Round(canvas.CardOf("Run")!.Location), session.Layout!.PositionOf("Run"));

        // F2 names the card picked, Escape leaves the name, a click away renames the state
        var walk = canvas.CardOf("Walk")!;
        Pick(view, walk);
        Assert.True(walk.IsSelected);
        Assert.False(walk.IsRenaming);
        Press(Key.F2);
        Assert.True(walk.IsRenaming);
        var walkBox = Within<TextBox>(view, walk, text => text.Name == "RenameBox");
        WaitFor(() => walkBox.IsFocused);
        Assert.Equal("Walk", walkBox.SelectedText);
        TypeText("Stroll");
        Press(Key.Escape);
        Assert.False(walk.IsRenaming);
        Assert.Equal(renamed, session.Text);
        Press(Key.F2);
        WaitFor(() => walkBox.IsFocused);
        TypeText("Stroll");
        Pick(view, canvas.CardOf("Done")!);
        Assert.False(walk.IsRenaming);
        var strolled = renamed.Replace("Walk;", "Stroll;").Replace("state Walk()", "state Stroll()");
        Assert.Equal(strolled, session.Text);
        Assert.Equal("Renamed state Walk to Stroll", document.History.Current.Description);

        // A click on a name types it in its place, the caret where it was clicked: before the n of Done
        var done = canvas.CardOf("Done")!;
        Editors.ClickAt(Editors.CaretPlace(TitleOf(view, done), 2));
        Assert.True(done.IsRenaming);
        var doneBox = Within<TextBox>(view, done, text => text.Name == "RenameBox");
        WaitFor(() => doneBox.IsFocused);
        Assert.Equal((2, string.Empty), (doneBox.CaretIndex, doneBox.SelectedText ?? string.Empty));
        TypeText("w");
        Press(Key.Enter);
        Assert.Equal(strolled.Replace("state Done()", "state Downe()"), session.Text);
        Assert.Equal("Renamed state Done to Downe", document.History.Current.Description);
    }

    // Delete takes the picked cards' states out, one step: the start state only once it's said that the first state starts the behaviour then
    [AvaloniaFact]
    public void DeleteTakesThePickedStatesOutTheStartAfterAsking()
    {
        var (document, session, view, canvas) = Show(Walk);
        var (idle, walk, done) = (canvas.Cards[0], canvas.Cards[1], canvas.Cards[2]);

        Pick(view, walk);
        Assert.True(walk.IsSelected);
        Press(Key.Delete);

        Assert.Equal(["Removed state Walk"], StepNames(document.History));
        Assert.Equal(["Idle", "Done"], canvas.Cards.Select(card => card.Name));
        Assert.Equal(["Idle", "Done"], AgentLabScript.Parse(session.Text).Behaviour!.States.Select(state => state.Name));
        Assert.DoesNotContain("Walk", session.Text);
        Assert.Null(idle.Rows[0].Target);
        Assert.Null(session.Layout!.PositionOf("Walk"));

        var asked = new List<string>();
        BlueprintViewModel.Ask = (_, text, _) =>
        {
            asked.Add(text);
            return Task.FromResult<int?>(null);
        };
        idle.IsSelected = true;
        done.IsSelected = true;
        Press(Key.Delete);

        Assert.Equal("Idle is the state the behaviour starts in: without it the behaviour starts in its first state.", Assert.Single(asked));
        Assert.Single(StepNames(document.History));
        Assert.Equal(2, canvas.Cards.Count);

        BlueprintViewModel.Ask = (_, _, answers) => Task.FromResult<int?>(answers.Count == 1 ? 0 : null);
        Press(Key.Delete);

        Assert.Equal(["Removed state Walk", "Removed 2 states"], StepNames(document.History));
        Assert.Empty(canvas.Cards);
        Assert.Equal("behaviour COM_WALK {\n}\n", session.Text);

        document.History.Undo();
        Assert.Equal(["Idle", "Done"], canvas.Cards.Select(card => card.Name));
        document.History.Undo();
        Assert.Equal(Walk, session.Text);
        Assert.Equal(["Idle", "Walk", "Done"], canvas.Cards.Select(card => card.Name));
        Assert.Equal(BehaviourGraphData.CardLayoutOf(Walk), session.Layout);
        document.History.Redo();
        document.History.Redo();
        Assert.Empty(canvas.Cards);
    }

    // A row's pin dragged onto a card makes its body go there, Alt and a click on the pin makes it go nowhere, the wire's menu too
    [AvaloniaFact]
    public void ARowsPinDraggedOntoACardWiresItsBody()
    {
        var (document, session, view, canvas) = Show(Walk);
        var (idle, done) = (canvas.Cards[0], canvas.Cards[2]);
        var loop = idle.Rows[1];
        Assert.True(loop.IsSelfLoop);

        Editors.Drag(Editors.Middle(Within<Connector>(view, idle, pin => pin.Name == "Pin" && pin.DataContext == loop)), Editors.Middle(TitleOf(view, done)));

        Assert.Equal(["Body 1 of Idle goes to Done"], StepNames(document.History));
        Assert.Equal(Walk.Replace("NextKey();\n         execute Idle;", "NextKey();\n         execute Done;"), session.Text);
        Assert.Equal("Done", loop.Target);
        var wire = canvas.Connections.Single(connection => connection.Source == loop);
        Assert.Same(done, wire.Target);
        WaitFor(() => view.GetVisualDescendants().OfType<Connection>().Any(connection => connection.DataContext == wire));

        // The wire right clicked halfway (the middle of the anchors is on its curve): its menu takes its execute out
        var line = view.GetVisualDescendants().OfType<Connection>().Single(connection => connection.DataContext == wire);
        var halfway = line.TranslatePoint(new Point((line.Source.X + line.Target.X) / 2, (line.Source.Y + line.Target.Y) / 2), Editors.Window)!.Value;
        var menu = RightClickAt(view, halfway);
        Assert.Equal("Takes the execute of Idle's body out", ToolTip.GetTip(ItemOf(menu, "Disconnect")));
        Choose(menu, "Disconnect");

        var nowhere = Walk.Replace("NextKey();\n         execute Idle;\n", "NextKey();\n");
        Assert.Equal(["Body 1 of Idle goes to Done", "Body 1 of Idle goes nowhere"], StepNames(document.History));
        Assert.Null(loop.Target);
        Assert.DoesNotContain(canvas.Connections, connection => connection.Source == loop);
        Assert.Equal(nowhere, session.Text);

        // Alt and a click on the pin of a body that goes somewhere
        document.History.Undo();
        Assert.Equal("Done", loop.Target);
        Editors.Click(Within<Connector>(view, idle, pin => pin.Name == "Pin" && pin.DataContext == loop), MouseButton.Left, RawInputModifiers.Alt);

        Assert.Equal(["Body 1 of Idle goes to Done", "Body 1 of Idle goes nowhere"], StepNames(document.History));
        Assert.Null(loop.Target);
        Assert.Equal(nowhere, session.Text);

        UndoAll(document.History);
        Assert.Equal(Walk, session.Text);
        Assert.True(loop.IsSelfLoop);
        Assert.Equal(["Idle[0] → Walk", "Walk[0] → Idle"], canvas.Connections.Select(connection => connection.ToString()));
    }

    // A row's menu: where its body goes, its restart, its kind, its place and taking it out, each a step
    [AvaloniaFact]
    public void ARowsMenuChangesItsBody()
    {
        var (document, session, view, canvas) = Show(Walk);
        var idle = canvas.Cards[0];

        Choose(RightClick(view, HeadOf(view, idle.Rows[0])), "Execute", "Done");
        Assert.Equal("Done", idle.Rows[0].Target);
        Assert.True(ItemOf(RightClick(view, HeadOf(view, idle.Rows[0])), "Execute", "Done").IsChecked);

        Choose(RightClick(view, HeadOf(view, idle.Rows[0])), "Restart");
        Assert.True(idle.Rows[0].Restarts);

        Choose(RightClick(view, HeadOf(view, idle.Rows[0])), "Move down");
        Assert.Equal("else", idle.Rows[0].Head.Text);
        Assert.Equal("Done", idle.Rows[1].Target);

        // A command line's menu is its row's
        var command = Within<CodeLine>(view, idle, code => code.Code?.Text == "NextKey();");
        Choose(RightClick(view, command), "Make it the 'completion' body");
        Assert.Equal("completion", idle.Rows[0].Head.Text);

        // The body taken out takes its row's wire with it, and the row isn't the picked one any more
        Editors.Click(HeadOf(view, idle.Rows[1]));
        Assert.Same(idle.Rows[1], canvas.PickedRow);
        Assert.Equal(["Idle[1] → Done", "Walk[0] → Idle"], Wires(canvas));
        Choose(RightClick(view, HeadOf(view, idle.Rows[1])), "Remove body");
        Assert.Single(idle.Rows);
        Assert.Null(canvas.PickedRow);
        Assert.Equal(["Walk[0] → Idle"], Wires(canvas));

        Assert.Equal([
            "Body 0 of Idle goes to Done",
            "Made body 0 of Idle restart its state",
            "Moved body 0 of Idle to 1",
            "Made body 0 of Idle the completion body",
            "Removed body 1 of Idle"
        ], StepNames(document.History));
        var bodies = AgentLabScript.Parse(session.Text).Behaviour!.FindState("Idle")!.Bodies;
        Assert.Equal(BodyKind.Completion, Assert.Single(bodies).Kind);
        Assert.Equal("Idle", bodies[0].Execute?.Target);

        UndoAll(document.History);
        Assert.Equal(Walk, session.Text);
        Assert.Equal(["if IsCollidable() > 0.5", "else"], idle.Rows.Select(row => row.Head.Text));
        Assert.Equal(["Idle[0] → Walk", "Walk[0] → Idle"], Wires(canvas));
        for (var step = 0; step < 5; step++)
        {
            document.History.Redo();
        }

        Assert.Equal("completion", Assert.Single(idle.Rows).Head.Text);
        Assert.Equal(["Walk[0] → Idle"], Wires(canvas));
    }

    // A row's handle dragged past another row's middle moves its body there, one step; the card stays where it is
    [AvaloniaFact]
    public void ARowsHandleMovesItsBody()
    {
        var (document, session, view, canvas) = Show(Walk);
        var idle = canvas.Cards[0];
        var place = idle.Location;
        var (first, second) = (idle.Rows[0], idle.Rows[1]);
        var below = WindowBounds(RowView(view, second)).Bottom - 2;

        var handle = Within<Border>(view, idle, border => border.Name == "Handle" && border.DataContext == first);
        Editors.Drag(Editors.Middle(handle), new Point(Editors.Middle(handle).X, below));

        Assert.Equal(["Moved body 0 of Idle to 1"], StepNames(document.History));
        Assert.Equal(["else", "if IsCollidable() > 0.5"], idle.Rows.Select(row => row.Head.Text));
        Assert.Equal(place, idle.Location);
        var bodies = AgentLabScript.Parse(session.Text).Behaviour!.FindState("Idle")!.Bodies;
        Assert.Equal([BodyKind.Else, BodyKind.If], bodies.Select(body => body.Kind));
        Assert.All(Within<BodyRowView>(view, idle).GetVisualDescendants().OfType<Border>().Where(border => border.Classes.Contains("blueprintDrop")),
            border => Assert.False(border.IsVisible));

        // Dragged back above the other row's middle it goes first again
        var top = WindowBounds(RowView(view, idle.Rows[0])).Top + 2;
        var moved = Within<Border>(view, idle, border => border.Name == "Handle" && border.DataContext == idle.Rows[1]);
        Editors.Drag(Editors.Middle(moved), new Point(Editors.Middle(moved).X, top));

        Assert.Equal(["Moved body 0 of Idle to 1", "Moved body 1 of Idle to 0"], StepNames(document.History));
        Assert.Equal(Walk, session.Text);
        document.History.Undo();
        document.History.Undo();
        Assert.Equal(Walk, session.Text);
        Assert.Empty(StepNames(document.History));
    }

    // A card's menu: the start state, its flags, its bodies (an 'if' one once its condition's typed in a row under the others, the game's
    // conditions offered) and taking it out; its Interrupting chip switched off by a click
    [AvaloniaFact]
    public void ACardsMenuChangesItsState()
    {
        var (document, session, view, canvas) = Show(Walk);
        var walk = canvas.Cards[1];

        Assert.False(ItemOf(RightClick(view, TitleOf(view, canvas.Cards[0])), "Make it the start state").IsEnabled);
        Choose(RightClick(view, TitleOf(view, walk)), "Make it the start state");
        Assert.True(walk.IsStart);
        Assert.StartsWith("[StartFrom(Walk)]\n", session.Text);

        Choose(RightClick(view, TitleOf(view, walk)), "Interrupting");
        Assert.True(walk.IsInterrupting);
        Assert.True(ItemOf(RightClick(view, TitleOf(view, walk)), "Interrupting").IsChecked);

        // The 'completion' body goes first, a state has one at most
        Choose(RightClick(view, TitleOf(view, walk)), "Add the 'completion' body");
        Assert.Equal("completion", walk.Rows[0].Head.Text);
        var menu = RightClick(view, TitleOf(view, walk));
        Assert.False(ItemOf(menu, "Add the 'completion' body").IsEnabled);
        Assert.DoesNotContain("Skip first body", menu.ItemsSource!.OfType<MenuItem>().Select(item => item.Header as string));
        menu.Close();

        // An 'if' body's row: its condition typed with the game's conditions offered, Escape adding none
        Choose(RightClick(view, TitleOf(view, walk)), "Add an 'if' body");
        var field = Typing(view, walk);
        Assert.IsType<NewBodyFieldViewModel>(field.Field);
        Assert.Contains("IsCollidable", field.Completion!.CompletionWindow!.CompletionList.CompletionData.Select(data => data.Text));
        Assert.Equal(2, walk.Rows.Count);
        // The list closes first
        Press(Key.Escape);
        Press(Key.Escape);
        WaitFor(() => canvas.EditingField == null);
        Assert.Equal(3, StepNames(document.History).Count);
        Choose(RightClick(view, TitleOf(view, walk)), "Add an 'if' body");
        field = Typing(view, walk);
        Editors.TypeKeys("IsCollidable");
        Press(Key.Enter);
        Assert.Equal("IsCollidable", field.Editor.Text);
        Press(Key.Enter);
        WaitFor(() => canvas.EditingField == null);
        Assert.StartsWith("if IsCollidable() > 0.5", walk.Rows[^1].Head.Text);

        Editors.ClickAt(Editors.CaretPlace((TextBlock)Within<Border>(view, walk, border => border.Name == "InterruptingChip").Child!, 1));
        Assert.False(walk.IsInterrupting);

        var state = AgentLabScript.Parse(session.Text).Behaviour!.FindState("Walk")!;
        Assert.Null(state.Interrupting);
        Assert.Equal([BodyKind.Completion, BodyKind.Else, BodyKind.If], state.Bodies.Select(body => body.Kind));
        Assert.Equal([
            "Made Walk the start state",
            "Made Walk interrupting",
            "Added a completion body to Walk",
            "Added an if body to Walk",
            "Made Walk not interrupting"
        ], StepNames(document.History));

        BlueprintViewModel.Ask = (_, _, _) => Task.FromResult<int?>(0);
        Choose(RightClick(view, TitleOf(view, walk)), "Remove state");
        Assert.Null(canvas.CardOf("Walk"));
        Assert.Equal("Removed state Walk", document.History.Current.Description);

        UndoAll(document.History);
        Assert.Equal(Walk, session.Text);
        Assert.False(canvas.CardOf("Walk")!.IsInterrupting);
    }

    // The child typed on its chip (shown for it through the card's menu with the behaviours offered, then a click on it): a behaviour of the
    // graph's scope, a number (the way a child nothing names is written) and none; an object slot picked from the menu and typed on its chip;
    // each a step undone and redone
    [AvaloniaFact]
    public void TheChildAndObjectSlotAreTypedOnTheirChip()
    {
        Editors.AddGraph("COM_LOOK", BehaviourGraphData.Template);
        var (document, session, view, canvas) = Show(Walk);
        var walk = canvas.Cards[1];
        Assert.False(Within<StackPanel>(view, walk, panel => panel.Name == "Chips").IsVisible);

        Choose(RightClick(view, TitleOf(view, walk)), "Child behaviour");
        var field = Typing(view, walk);
        Assert.IsType<ChildFieldViewModel>(field.Field);
        Assert.True(Within<StackPanel>(view, walk, panel => panel.Name == "Chips").IsVisible);
        Assert.Contains("COM_LOOK", field.Completion!.CompletionWindow!.CompletionList.CompletionData.Select(data => data.Text));
        Editors.TypeKeys("COM_LO");
        Press(Key.Enter);
        Assert.Equal("COM_LOOK", field.Editor.Text);
        Press(Key.Enter);
        WaitFor(() => canvas.EditingField == null);
        Assert.Contains("   state Walk(COM_LOOK) {\n", session.Text);
        Assert.Equal("COM_LOOK", walk.Child);

        TypeChild(view, walk, "12");
        Assert.Contains("   state Walk(12) {\n", session.Text);

        var slots = ItemOf(RightClick(view, TitleOf(view, walk)), "Object slot");
        Assert.True(slots.ItemsSource!.OfType<MenuItem>().Single(item => item.Header as string == "None").IsChecked);
        Choose(RightClick(view, TitleOf(view, walk)), "Object slot", "OnSpawn");
        Assert.Contains("   [UseObjectSlot(OnSpawn)]\n   state Walk() {\n", session.Text);
        Assert.True(walk.IsObjectSlot);
        Assert.Equal("Slot OnSpawn", walk.Child);
        var checkedSlot = RightClick(view, TitleOf(view, walk));
        Assert.True(ItemOf(checkedSlot, "Object slot", "OnSpawn").IsChecked);
        checkedSlot.Close();

        TypeChild(view, walk, "OnTrigger");
        Assert.Contains("   [UseObjectSlot(OnTrigger)]\n   state Walk() {\n", session.Text);
        TypeChild(view, walk, string.Empty);
        Assert.Equal(Walk, session.Text);
        Assert.Null(walk.Child);
        Assert.False(Within<StackPanel>(view, walk, panel => panel.Name == "Chips").IsVisible);

        Assert.Equal([
            "Made Walk run COM_LOOK",
            "Made Walk run behaviour 12",
            "Made Walk run the object's slot OnSpawn",
            "Made Walk run the object's slot OnTrigger",
            "Made Walk run no object slot"
        ], StepNames(document.History));
        document.History.Undo();
        Assert.Equal("Slot OnTrigger", walk.Child);
        document.History.Undo();
        document.History.Undo();
        Assert.Contains("state Walk(12)", session.Text);
        Assert.False(walk.IsObjectSlot);
        for (var step = 0; step < 3; step++)
        {
            document.History.Redo();
        }

        Assert.Equal(Walk, session.Text);

        // Nothing typed for a child takes it away
        Choose(RightClick(view, TitleOf(view, walk)), "Child behaviour");
        Typing(view, walk);
        Editors.TypeKeys("COM_LOOK");
        Press(Key.Escape);
        Press(Key.Enter);
        WaitFor(() => canvas.EditingField == null);
        TypeChild(view, walk, string.Empty);
        Assert.Equal(Walk, session.Text);
        Assert.Equal("Took the child behaviour of Walk away", document.History.Current.Description);
    }

    // A child written as a string is typed as it's written, its quotes with it: left as it is, nothing changes; a string typed with its quotes
    // is the name or URI between them, written the way the writing rule writes it
    [AvaloniaFact]
    public void AChildWrittenAsAStringIsTypedAsItsWritten()
    {
        string uri = Editors.AddGraph("COM_LOOK", BehaviourGraphData.Template).URI;
        var script = Walk.Replace("   state Walk() {", $"   state Walk(\"{uri}\") {{").Replace("   state Done() {", "   state Done(\"COM_LOOK\") {");
        var (document, session, view, canvas) = Show(script);
        var (walk, done) = (canvas.Cards[1], canvas.Cards[2]);
        Assert.Equal($"\"{uri}\"", walk.Child);

        ClickChild(view, walk);
        Assert.Equal($"\"{uri}\"", Typing(view, walk).Editor.Text);
        Press(Key.Enter);
        WaitFor(() => canvas.EditingField == null);
        ClickChild(view, done);
        Assert.Equal("\"COM_LOOK\"", Typing(view, done).Editor.Text);
        Press(Key.Enter);
        WaitFor(() => canvas.EditingField == null);
        Assert.Equal(script, session.Text);
        Assert.Empty(StepNames(document.History));

        TypeChild(view, walk, "'COM_LOOK'");
        Assert.Contains("   state Walk(COM_LOOK) {\n", session.Text);
        TypeChild(view, walk, $" \"{uri}\" ");
        Assert.Equal(script, session.Text);
        Assert.Equal(["Made Walk run COM_LOOK", $"Made Walk run {uri}"], StepNames(document.History));
    }

    // A card's control packet: one of its own for a state that shares it, its editor's settings and data, and taking it off, each a step the
    // editor follows
    [AvaloniaFact]
    public void AControlPacketIsEditedOnItsCard()
    {
        var script = Guard();
        var (document, session, view, canvas) = Show(script);
        var (idle, walk) = (canvas.Cards[0], canvas.Cards[1]);
        Assert.Equal("shared with Idle", walk.PacketSharedWith);

        Choose(RightClick(view, TitleOf(view, walk)), "Copy the control packet for this state");
        Assert.Equal("ControlPacket_1", walk.Packet);
        Assert.Null(walk.PacketSharedWith);
        Assert.Null(idle.PacketSharedWith);

        Editors.Click(Within<ToggleButton>(view, walk, toggle => toggle.Name == "PacketToggle"));
        Assert.True(walk.IsPacketExpanded);
        WaitFor(() => Within<StateCardView>(view, walk).GetVisualDescendants().OfType<PacketEditorView>().Any());
        var editor = walk.PacketEditor!;
        Assert.Equal("ControlPacket_1", editor.Name);
        Assert.Contains(editor.Settings, setting => setting is { Name: "Translates", IsBool: true });

        var motion = Within<ComboBox>(view, walk, box => box.DataContext is PacketSettingViewModel { Name: "Motion" });
        motion.SelectedItem = "CONSTANT_VEL";
        Render();
        Assert.Equal("CONSTANT_VEL", editor.Settings.Single(setting => setting.Name == "Motion").Value);

        var translates = Within<CheckBox>(view, walk, box => box.DataContext is PacketSettingViewModel { Name: "Translates" });
        translates.IsChecked = !translates.IsChecked;
        Render();

        Within<ComboBox>(view, walk, box => box.Name == "NewData").SelectedItem = "Delay";
        ClickButton(Within<Button>(view, walk, button => button.Name == "AddData"));
        Assert.Equal("0.0", Assert.Single(editor.Data).Value);
        Assert.DoesNotContain("Delay", editor.NewDataNames);

        var delay = Within<TextBox>(view, walk, box => box.Classes.Contains("packetData"));
        delay.Focus();
        delay.SelectAll();
        TypeText("2.5");
        Press(Key.Enter);
        Assert.Equal("2.5", editor.Data[0].Value);
        // A value that doesn't read is said and goes back to the packet's
        delay.SelectAll();
        TypeText("2.5.5");
        Press(Key.Enter);
        Assert.NotNull(canvas.Notice);
        Assert.Equal("2.5", delay.Text);

        var packet = AgentLabScript.Parse(session.Text).Behaviour!.FindPacket("ControlPacket_1")!;
        Assert.Equal("CONSTANT_VEL", packet.Settings.Last(setting => setting.Name == "Motion").ValueText);
        Assert.Equal("2.5", Assert.Single(packet.Data).ValueText);

        ClickButton(Within<Button>(view, walk, button => button.Classes.Contains("removeData")));
        Assert.Empty(editor.Data);

        Choose(RightClick(view, TitleOf(view, walk)), "Remove the control packet");
        Assert.Null(walk.Packet);
        Assert.Null(walk.PacketEditor);

        var steps = StepNames(document.History);
        Assert.Equal("Gave Walk a copy of ControlPacket_0, ControlPacket_1", steps[0]);
        Assert.Equal("Set Motion of ControlPacket_1 to CONSTANT_VEL", steps[1]);
        Assert.StartsWith("Set Translates of ControlPacket_1 to ", steps[2]);
        Assert.Equal(["Set Delay of ControlPacket_1 to 0.0", "Set Delay of ControlPacket_1 to 2.5", "Took Delay out of ControlPacket_1",
            "Took the control packet ControlPacket_1 off Walk"], steps.Skip(3));

        document.History.Undo();
        Assert.Equal("ControlPacket_1", walk.Packet);
        UndoAll(document.History);
        Assert.Equal(script, session.Text);
        Assert.Equal("shared with Idle", walk.PacketSharedWith);
    }

    // Frames and notes are the layout's alone: added, renamed, edited and deleted, each a step that leaves the script as it is
    [AvaloniaFact]
    public void FramesAndNotesAreStepsOfTheLayout()
    {
        var (document, session, view, canvas) = Show(Walk);
        var idle = canvas.Cards[0];
        // The first card is at the canvas's corner: a frame around it goes past the view's edge
        view.Blueprint.Editor.ViewportLocation = new Point(-120, -120);

        // A game's graph in legacy mode has no layout of the game's under it
        var reset = ItemOf(RightClickAt(view, EmptyPlace(view, 20, 20)), "Reset layout to retail");
        Assert.False(reset.IsEnabled);
        Assert.StartsWith("Legacy mode saves the game's graph in place", ToolTip.GetTip(reset) as string);
        Assert.False(view.Blueprint.ResetLayout.IsVisible);

        var place = EmptyPlace(view);
        Choose(RightClickAt(view, place), "Add frame here");
        var frame = Assert.Single(canvas.Frames);
        Assert.True(frame.IsRenaming);
        WaitFor(() => Containers(view).Any(container => container.DataContext == frame && container.Bounds.Height > 0));
        var frameBox = Within<TextBox>(view, frame, box => box.Name == "RenameBox");
        WaitFor(() => frameBox.IsFocused);
        TypeText("Patrol");
        Press(Key.Enter);
        Assert.Equal("Patrol", frame.Title);
        Assert.Equal("Patrol", Assert.Single(session.Layout!.Groups).Title);

        Pick(view, idle);
        Choose(RightClickAt(view, EmptyPlace(view, 20, 20)), "Frame the picked cards");
        var around = canvas.Frames.Single(other => other != frame);
        Assert.True(around.Bounds.Contains(idle.Bounds));
        WaitFor(() => Containers(view).Any(container => container.DataContext == around && container.Bounds.Height > 0));
        var aroundBox = Within<TextBox>(view, around, box => box.Name == "RenameBox");
        WaitFor(() => aroundBox.IsFocused);
        Press(Key.Escape);
        Assert.False(around.IsRenaming);

        // Dragged by its title a frame takes the cards in it along, one step; its thumb resizes it
        var idlePlace = idle.Location;
        Editors.Drag(Within<TextBlock>(view, around, text => text.Name == "Title"), new Vector(50, 40));
        Assert.Equal("Moved Idle and frame Frame", document.History.Current.Description);
        Assert.NotEqual(idlePlace, idle.Location);
        Assert.True(around.Bounds.Contains(idle.Bounds));
        var size = around.Size;
        Editors.Drag(ContainerOf(view, around).GetVisualDescendants().OfType<Control>().Single(control => control.Name == "PART_ResizeThumb"), new Vector(60, 40));
        Assert.Equal("Resized frame Frame", document.History.Current.Description);
        Assert.True(around.Size.Width > size.Width && around.Size.Height > size.Height, $"The frame is {around.Size}, it was {size}");
        Assert.Equal(around.ToGroup(), session.Layout!.Groups.Single(group => group.Id == around.Id));

        Choose(RightClickAt(view, EmptyPlace(view, 240, 100)), "Add note here");
        var note = Assert.Single(canvas.Notes);
        WaitFor(() => Containers(view).Any(container => container.DataContext == note && container.Bounds.Height > 0));
        var noteBox = Within<TextBox>(view, note, box => box.Name == "EditBox");
        WaitFor(() => noteBox.IsFocused);
        TypeText("Watch the gate");
        Press(Key.Enter, RawInputModifiers.Control);
        Assert.Equal("Watch the gate", note.Text);

        // F2 renames the one frame picked
        foreach (var item in canvas.Items)
        {
            item.IsSelected = item == frame;
        }

        view.Blueprint.Focus();
        Press(Key.F2);
        Assert.True(frame.IsRenaming);
        Press(Key.Escape);

        Assert.Equal([
            "Added a frame",
            "Renamed frame Frame to Patrol",
            "Framed Idle",
            "Moved Idle and frame Frame",
            "Resized frame Frame",
            "Added a note",
            "Edited a note"
        ], StepNames(document.History));
        Assert.Equal(Walk, session.Text);

        frame.IsSelected = true;
        note.IsSelected = true;
        view.Blueprint.Focus();
        Press(Key.Delete);
        Assert.Equal("Deleted from the blueprint", document.History.Current.Description);
        Assert.Equal([around], canvas.Frames);
        Assert.Empty(canvas.Notes);
        Assert.Equal(Walk, session.Text);
        Assert.Equal(["Idle", "Walk", "Done"], canvas.Cards.Select(card => card.Name));

        document.History.Undo();
        Assert.Equal(2, canvas.Frames.Count);
        Assert.Equal("Watch the gate", Assert.Single(canvas.Notes).Text);
        UndoAll(document.History);
        Assert.Empty(canvas.Frames);
        Assert.Empty(canvas.Notes);
        Assert.Equal(BehaviourGraphData.CardLayoutOf(Walk), session.Layout);
    }

    // Arranging lays every card out anew, one step, and the toolbar's priorities are a step each: a number, nothing to take it off, what isn't
    // one said and left
    [AvaloniaFact]
    public void ArrangingAndThePrioritiesAreAStepEach()
    {
        var scattered = BlueprintLayout.Empty.WithState("Idle", new BlueprintPoint(1200, 800)).WithState("Walk", new BlueprintPoint(-300, 40))
            .WithState("Done", new BlueprintPoint(40, 2000));
        var (document, editor) = Editors.Open(Walk, scattered);
        var (_, session, view, canvas) = Show(document, editor);

        Editors.Click(view.Blueprint.ArrangeButton);
        Assert.Equal(["Auto-arranged the blueprint"], StepNames(document.History));
        Assert.Equal(BehaviourGraphData.CardLayoutOf(Walk).States, session.Layout!.States);
        Assert.Equal(Walk, session.Text);
        var arranged = BehaviourGraphData.CardLayoutOf(Walk).PositionOf("Done")!.Value;
        Assert.Equal(new Point(arranged.X, arranged.Y), canvas.CardOf("Done")!.Location);

        var priority = view.Blueprint.PriorityBox;
        priority.Focus();
        TypeText("5");
        Press(Key.Enter);
        Assert.Equal("5", AgentLabScript.Parse(session.Text).Behaviour!.Priority?.Value);
        Assert.Equal("5", canvas.Priority);

        priority.SelectAll();
        TypeText("high");
        Press(Key.Enter);
        Assert.Equal("high isn't a priority: a priority is a whole number", canvas.Notice);
        Assert.Equal("5", priority.Text);

        var graph = view.Blueprint.GraphPriorityBox;
        graph.Focus();
        TypeText("3");
        Press(Key.Enter);
        Assert.Equal("3", AgentLabScript.Parse(session.Text).Behaviour!.GraphPriority?.Value);

        // Delete typed into the field is the field's: the cards stay
        priority.Focus();
        priority.SelectAll();
        Press(Key.Delete);
        Assert.Equal(string.Empty, priority.Text);
        Assert.Equal(3, canvas.Cards.Count);
        Press(Key.Enter);
        Assert.Null(AgentLabScript.Parse(session.Text).Behaviour!.Priority);

        Assert.Equal([
            "Auto-arranged the blueprint",
            "Set the behaviour's priority to 5",
            "Set the behaviour's graph priority to 3",
            "Took the behaviour's priority off"
        ], StepNames(document.History));
        UndoAll(document.History);
        Assert.Equal(Walk, session.Text);
        Assert.Equal(scattered, session.Layout);
        Assert.Equal(string.Empty, canvas.Priority);
    }

    // Saving writes the script into the graph's .lab and its layout into its .blab, what the session has
    [AvaloniaFact]
    public void SavingWritesTheScriptAndItsLayout()
    {
        var project = Editors.Project;
        var mine = new Package("Mine");
        mine.AddDependency(project.Project.GlobalPackagePS2.URI);
        mine.RegenerateUri();
        project.AssetManager.AddAsset(mine);
        project.Project.BasePackage.AddDependency(mine.URI);
        mine.Serialize();
        var graph = Editors.AddGraph("COM_SAVED", Walk, BehaviourGraphData.CardLayoutOf(Walk), mine);
        graph.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData | SerializationFlags.FixReferences);
        var (document, editor) = Editors.Open(graph);
        var (_, session, view, canvas) = Show(document, editor);

        Choose(RightClickAt(view, EmptyPlace(view)), "Add state here");
        Press(Key.Escape);
        Editors.Drag(TitleOf(view, canvas.CardOf("Walk")!), new Vector(60, 90));
        Assert.Equal(["Added state State_3", "Moved Walk"], StepNames(document.History));
        Assert.True(document.IsDirty);

        document.Save();

        Assert.False(document.IsDirty);
        Assert.Equal(session.Text, File.ReadAllText(graph.FullDataPath));
        var layout = BlueprintContinuity.Prune(AgentLabScript.Parse(session.Text), session.Layout!);
        var written = File.ReadAllText(graph.SidecarPath(BlueprintLayoutFile.Extension));
        Assert.Equal(layout, BlueprintLayoutFile.Parse(written));
        Assert.Equal(BlueprintLayoutFile.ToText(layout), written);
        Assert.NotNull(layout.PositionOf("State_3"));
        Assert.Equal(BlueprintViewModel.Round(canvas.CardOf("Walk")!.Location), layout.PositionOf("Walk"));

        // What's read again is what was saved
        graph.UnloadData();
        var read = ((IAsset)graph).GetData<BehaviourGraphData>();
        Assert.Equal(session.Text, read.Graph);
        Assert.Equal(layout, read.Blueprint);
    }

    // A game's graph's layout the project changed goes back to the game's: one step, which saving makes no change of the project's override
    [AvaloniaFact]
    public void ResettingAGamesGraphsLayoutPutsTheGamesBack()
    {
        _editors = new BlueprintEditors(legacy: false);
        var graph = Editors.AddGraph("COM_RETAIL", Walk, BehaviourGraphData.CardLayoutOf(Walk));
        Editors.Project.WriteRetail();
        var overrides = Editors.Project.Project.Overrides;
        var (document, editor) = Editors.Open(graph);
        var (_, session, view, canvas) = Show(document, editor);
        var walk = canvas.CardOf("Walk")!;
        var place = walk.Location;
        WaitFor(() => view.Blueprint.ResetLayout.IsVisible);
        var menu = RightClickAt(view, EmptyPlace(view, 20, 20));
        Assert.True(ItemOf(menu, "Reset layout to retail").IsEnabled);
        menu.Close();

        Editors.Drag(TitleOf(view, walk), new Vector(120, 80));
        document.Save();
        Assert.True(overrides.HasSidecarDelta(graph, BlueprintLayoutFile.Extension));
        Assert.NotEqual(place, walk.Location);

        Editors.Click(view.Blueprint.ResetLayout);

        Assert.Equal(["Moved Walk", "Reset the layout to retail"], StepNames(document.History));
        Assert.Equal(place, walk.Location);
        Assert.Equal(BehaviourGraphData.CardLayoutOf(Walk), session.Layout);
        Assert.Equal(Walk, session.Text);
        document.Save();
        Assert.False(overrides.HasSidecarDelta(graph));
        Assert.False(overrides.HasProjectOverride(graph));

        document.History.Undo();
        Assert.NotEqual(place, walk.Location);
        document.History.Redo();
        Assert.Equal(place, walk.Location);
    }

    // While the script doesn't parse the canvas edits nothing: the field typed in a part's place closes, a click on a part types nothing, its
    // menus say so, Delete and F2 do nothing
    [AvaloniaFact]
    public void AScriptThatDoesntParseEditsNothing()
    {
        var (document, session, view, canvas) = Show(Walk);
        var idle = canvas.Cards[0];
        Editors.ClickAt(Editors.CaretPlace(HeadOf(view, idle.Rows[0]), 5));
        Typing(view, idle);
        var broken = Walk.Replace("execute Walk;", "execute Walk");
        Type(document, broken);
        WaitFor(() => canvas.IsReadOnly);
        WaitFor(() => canvas.EditingField == null && !ContainerOf(view, idle).GetVisualDescendants().OfType<InlineScriptEditor>().Any());
        var steps = StepNames(document.History).Count;

        Editors.ClickAt(Editors.CaretPlace(HeadOf(view, idle.Rows[0]), 5));
        Editors.Click(TitleOf(view, canvas.Cards[1]));
        Assert.Null(canvas.EditingField);
        Assert.False(canvas.Cards[1].IsRenaming);
        Assert.Null(idle.Rows[0].EditCondition());

        var menu = RightClickAt(view, EmptyPlace(view, 20, 20));
        var only = Assert.Single(menu.ItemsSource!.Cast<object>());
        Assert.False(((MenuItem)only).IsEnabled);
        Assert.Single(RightClick(view, TitleOf(view, canvas.Cards[1])).ItemsSource!.Cast<object>());

        canvas.Cards[1].IsSelected = true;
        view.Blueprint.Focus();
        Press(Key.Delete);
        Press(Key.F2);
        Assert.False(canvas.Cards[1].IsRenaming);
        Assert.False(canvas.Edit(script => BehaviourEdits.RemoveState(script, "Walk")));
        Assert.Equal("The script doesn't parse: the blueprint is read-only until it does", canvas.Notice);
        Assert.Equal(broken, session.Text);
        Assert.Equal(steps, StepNames(document.History).Count);
        Assert.Equal(3, canvas.Cards.Count);
    }
}
