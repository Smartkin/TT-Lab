using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.VisualTree;
using Nodify;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Blueprints;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;
using static TT_Lab.Tests.Support.BlueprintEditors;

namespace TT_Lab.Tests.Editor;

// A behaviour graph's blueprint in its editor's side pane: a card per state where the layout has it, a row per body wired to the card it
// goes to, following the document's session of the script (typing, undo, the blueprint's own edits), locked read-only on the last model that
// parsed while the script doesn't, what's wrong marked where it is, picking scrolling the code and the code's caret highlighting
[Collection(ProjectCollection.Name)]
public sealed class BlueprintViewTests : IDisposable
{
    private const string Walk =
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

    private readonly BlueprintEditors _editors = new();

    public void Dispose() => _editors.Dispose();

    // Every state a card, every body a row of it, every execute to another state a wire; the cards are as tall as the metrics say, which the
    // layout's places go by
    [AvaloniaFact]
    public void CardsRowsAndConnectionsMatchTheScript()
    {
        _editors.AddGraph("COM_LOOK", BehaviourGraphData.Template);
        var script = Guard();
        var (_, editor) = _editors.Open(script, BehaviourGraphData.CardLayoutOf(script));
        var view = _editors.Show(editor);
        var canvas = editor.Blueprint!;

        Assert.Equal(["Idle", "Walk", "Done"], canvas.Cards.Select(card => card.Name));
        Assert.Equal("COM_GUARD: 3 states", canvas.Status);
        var (idle, walk, done) = (canvas.Cards[0], canvas.Cards[1], canvas.Cards[2]);
        Assert.True(idle.IsStart);
        Assert.False(walk.IsStart);
        Assert.Equal("COM_LOOK", idle.Child);
        Assert.False(idle.IsObjectSlot);
        Assert.Equal("ControlPacket_0", idle.Packet);
        Assert.Equal("shared with Walk", idle.PacketSharedWith);
        Assert.Contains("Space = ", idle.PacketHint);
        Assert.Equal("Waits for the player\nto come close", idle.Description);
        Assert.Equal(2, idle.Rows.Count);
        var (ifRow, elseRow) = (idle.Rows[0], idle.Rows[1]);
        Assert.Equal("if IsCollidable() > 0.5", ifRow.Head.Text);
        Assert.Equal(CodeColor.Keyword, ifRow.Head.Runs[0].Color);
        Assert.Equal(CodeColor.Function, ifRow.Head.Runs.Single(run => run.Text == "IsCollidable").Color);
        Assert.Equal("window 0.2", ifRow.Window);
        Assert.Equal("weight 2.0", ifRow.Weight);
        Assert.False(ifRow.IsWeightDefault);
        Assert.Equal("Walk", ifRow.Target);
        Assert.Equal("NextKey();", Assert.Single(ifRow.Commands).Code.Text);
        Assert.Null(ifRow.More);
        Assert.Equal("else", elseRow.Head.Text);
        Assert.Equal("weight 1/0.5", elseRow.Weight);
        Assert.True(elseRow.IsWeightDefault);
        Assert.True(elseRow.Restarts);
        Assert.True(elseRow.IsSelfLoop);
        Assert.Equal("Slot OnSpawn", walk.Child);
        Assert.True(walk.IsObjectSlot);
        Assert.True(walk.IsInterrupting);
        Assert.Equal("shared with Idle", walk.PacketSharedWith);
        var completion = Assert.Single(walk.Rows);
        Assert.Equal("completion", completion.Head.Text);
        Assert.Equal(4, completion.Commands.Count);
        Assert.Equal("+1 more", completion.More);
        Assert.True(done.EndsBehaviour);
        Assert.Empty(done.Rows);
        // The jump to its own state is a loop on its row, no wire
        Assert.Equal(["Idle[0] → Walk", "Walk[0] → Done"], canvas.Connections.Select(connection => connection.ToString()));
        Assert.Equal(2, view.GetVisualDescendants().OfType<Connection>().Count());

        var model = AgentLabScript.Parse(script);
        var places = BehaviourGraphData.CardLayoutOf(script);
        foreach (var card in canvas.Cards)
        {
            Assert.Equal(BlueprintMetrics.CardHeight(model.Behaviour!.FindState(card.Name)!), Within<StateCardView>(view, card).Bounds.Height);
            Assert.Equal(BlueprintMetrics.CardWidth, Within<StateCardView>(view, card).Bounds.Width);
            var place = places.PositionOf(card.Name)!.Value;
            Assert.Equal(new Point(place.X, place.Y), ContainerOf(view, card).Location);
        }

        // A wire goes from its row's pin to the card's input
        var wire = view.GetVisualDescendants().OfType<Connection>().Single(connection => connection.DataContext == canvas.Connections[0]);
        Assert.Equal(ifRow.OutputAnchor, wire.Source);
        Assert.Equal(walk.InputAnchor, wire.Target);
        Assert.True(ifRow.OutputAnchor.X > ContainerOf(view, idle).Location.X + 250);
        Assert.True(walk.InputAnchor.X < ContainerOf(view, walk).Location.X + 40);
        // A card not made yet puts them where its connectors do, below whatever its head shows
        Assert.All(canvas.Cards, card =>
        {
            var (input, pins) = LazyCard.AnchorsOf(card);
            Assert.Equal(card.InputAnchor, input);
            Assert.Equal(card.Rows.Select(row => row.OutputAnchor), pins);
        });

        // Hovering a command says what hovering its name in the code says
        Assert.Contains("NextKey", ifRow.Commands[0].Tip.ToString());
        Assert.Contains("IsCollidable", ifRow.HeadTip.ToString());
        Assert.Same(ifRow.Commands[0].Tip, ToolTip.GetTip(Within<CodeLine>(view, idle, line => line.Code?.Text == "NextKey();")));
    }

    // Typing a state in, renaming it and undoing: the cards follow each model, a rename (typed, undone, redone) keeping its card where it was
    [AvaloniaFact]
    public void TheCardsFollowTypingAndUndo()
    {
        var (document, editor) = _editors.Open(Walk, BehaviourGraphData.CardLayoutOf(Walk));
        _editors.Show(editor, BehaviourEditorMode.Blueprint);
        var canvas = editor.Blueprint!;
        var session = editor.Session!;
        var (idle, walk) = (canvas.Cards[0], canvas.Cards[1]);
        var walkPlace = walk.Location;

        var added = Walk.Replace("   }\n}\n", "   }\n\n\n   state Run() {\n   }\n}\n");
        Type(document, added);
        WaitFor(() => canvas.Cards.Count == 3);
        Assert.Same(idle, canvas.Cards[0]);
        Assert.Same(walk, canvas.Cards[1]);
        Assert.Equal("Run", canvas.Cards[2].Name);
        Assert.True(canvas.Cards[2].EndsBehaviour);
        // The caret moved elsewhere: the rename is a typing step of its own
        document.History.CloseStep();

        var renamed = added.Replace("Walk()", "Stroll()").Replace("execute Walk", "execute Stroll");
        Type(document, renamed);
        WaitFor(() => walk.Name == "Stroll");
        Assert.Same(walk, canvas.Cards[1]);
        Assert.Equal(walkPlace, walk.Location);
        Assert.Equal("Stroll", idle.Rows[0].Target);
        Assert.Same(walk, canvas.Connections.Single(connection => connection.Source == idle.Rows[0]).Target);

        document.History.Undo();

        Assert.Equal(added, session.Text);
        Assert.Equal(["Idle", "Walk", "Run"], canvas.Cards.Select(card => card.Name));
        Assert.Same(walk, canvas.Cards[1]);
        document.History.Redo();
        Assert.Equal(["Idle", "Stroll", "Run"], canvas.Cards.Select(card => card.Name));
        Assert.Same(walk, canvas.Cards[1]);
        document.History.Undo();
        document.History.Undo();
        Assert.Equal(Walk, session.Text);
        Assert.Equal(["Idle", "Walk"], canvas.Cards.Select(card => card.Name));
        Assert.Same(walk, canvas.Cards[1]);
        document.History.Redo();
        document.History.Redo();

        // A body typed into a state is a row more of its card
        var withBody = renamed.Replace("   state Run() {\n   }", "   state Run() {\n      else {\n         execute Idle;\n      }\n   }");
        Type(document, withBody);
        WaitFor(() => canvas.Cards[2].Rows.Count == 1);
        Assert.Equal("Idle", canvas.Cards[2].Rows[0].Target);
        Assert.False(canvas.Cards[2].EndsBehaviour);
    }

    // A script that doesn't parse locks the blueprint on the last model that did: the banner says where it stopped, nothing can be dragged or
    // wired, and Show in code shows the code with its caret at the error
    [AvaloniaFact]
    public void AScriptThatDoesntParseLocksTheBlueprint()
    {
        var (document, editor) = _editors.Open(Walk, BehaviourGraphData.CardLayoutOf(Walk));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint);
        var canvas = editor.Blueprint!;
        var broken = Walk.Replace("execute Walk;", "execute Walk");

        Type(document, broken);

        WaitFor(() => canvas.IsReadOnly);
        Assert.StartsWith("Line 6, column", canvas.Banner);
        Assert.EndsWith("The blueprint shows the script as it last parsed.", canvas.Banner);
        Assert.Equal(["Idle", "Walk"], canvas.Cards.Select(card => card.Name));
        Assert.Equal("Walk", canvas.Cards[0].Rows[0].Target);
        WaitFor(() => view.Blueprint.Banner.IsVisible);
        Assert.All(Containers(view), container => Assert.False(container.IsDraggable));
        Assert.All(view.GetVisualDescendants().OfType<Connector>(), connector => Assert.False(connector.IsEnabled));

        _editors.Click(view.Blueprint.ShowInCode);

        Assert.Equal(BehaviourEditorMode.Both, editor.Mode);
        var error = AgentLabScript.Parse(broken).Error!;
        WaitFor(() => view.CodeEditor is { } code && code.CaretOffset == error.Offset && code.TextArea.IsKeyboardFocusWithin);

        Type(document, Walk);
        WaitFor(() => !canvas.IsReadOnly);
        Assert.Null(canvas.Banner);
        Assert.All(Containers(view), container => Assert.True(container.IsDraggable));
    }

    // What's wrong with a script that parses is on the command, row or card it's in, every one of it; what's in no state is the canvas's
    [AvaloniaFact]
    public void WhatsWrongIsMarkedWhereItIs()
    {
        const string script =
            "behaviour COM_BAD {\n" +
            "   const Speed = Nowhere;\n" +
            "\n" +
            "   state Idle(COM_NOWHERE) {\n" +
            "      if IsCollidable() > 0.5 {\n" +
            "         NextKey();\n" +
            "         NoSuchCommand();\n" +
            "         execute Lost;\n" +
            "      }\n" +
            "   }\n" +
            "}\n";
        var (_, editor) = _editors.Open(script);
        var view = _editors.Show(editor);
        var canvas = editor.Blueprint!;
        var idle = canvas.Cards.Single();
        var row = idle.Rows.Single();

        WaitFor(() => row.Commands[1].HasErrors && row.HasErrors && idle.Problems != null && canvas.Problems != null);
        Assert.False(row.Commands[0].HasErrors);
        Assert.Contains("NoSuchCommand", row.Commands[1].Problems);
        Assert.Contains("NoSuchCommand", row.Commands[1].Tip.ToString());
        Assert.Contains("Lost", row.Problems);
        Assert.Contains("Lost", row.HeadTip.ToString());
        Assert.Contains("COM_NOWHERE", idle.Problems);
        Assert.Contains("Nowhere", canvas.Problems);
        WaitFor(() => Within<StateCardView>(view, idle).GetVisualDescendants().OfType<Border>().Count(border => border.Classes.Contains("blueprintMark")
            && (border.Classes.Contains("error") || border.Classes.Contains("warning"))) >= 3);
    }

    // Picking a row scrolls the code to its body, the code's caret and focus staying where they are; the caret put in a body highlights it
    // and its state
    [AvaloniaFact]
    public void PickingScrollsTheCodeAndTheCaretHighlights()
    {
        // The start state is the last of the script's text, its card at the canvas's corner
        var script = Largest(30).Replace("behaviour COM_LARGEST", "[StartFrom(State_29)]\nbehaviour COM_LARGEST");
        var (_, editor) = _editors.Open(script, BehaviourGraphData.CardLayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Both, 1200, 700);
        var canvas = editor.Blueprint!;
        WaitFor(() => view.CodeEditor is { } code && code.TextArea.TextView.VisualLinesValid);
        var code = view.CodeEditor!;
        var start = canvas.Cards.Single(card => card.IsStart);
        var top = code.TextArea.TextView.VerticalOffset;

        _editors.Click(Within<CodeLine>(view, start, line => line.Code?.Text == "else"));

        Assert.Same(start.Rows[1], canvas.PickedRow);
        Assert.True(start.Rows[1].IsSelected);
        WaitFor(() => code.TextArea.TextView.VerticalOffset > top + 100);
        var body = AgentLabScript.Parse(script).Behaviour!.FindState("State_29")!.Bodies[1];
        var line = code.Document.GetLineByOffset(body.Span.Start).LineNumber;
        Assert.InRange(line, code.TextArea.TextView.VisualLines[0].FirstDocumentLine.LineNumber, code.TextArea.TextView.VisualLines[^1].LastDocumentLine.LineNumber);
        Assert.Equal(0, code.CaretOffset);
        Assert.False(code.TextArea.IsKeyboardFocusWithin);

        var third = AgentLabScript.Parse(script).Behaviour!.FindState("State_2")!;
        code.CaretOffset = third.Bodies[1].Commands[0].Span.Start;

        var card = canvas.CardOf("State_2")!;
        Assert.True(card.IsHighlighted);
        Assert.True(card.Rows[1].IsHighlighted);
        Assert.False(card.Rows[0].IsHighlighted);
        Assert.Equal(1, canvas.Cards.Count(other => other.IsHighlighted));
        code.CaretOffset = 0;
        Assert.False(card.IsHighlighted);
    }

    // Dragging a card writes its place into the layout once the drag ends, one step of the history, which undo takes back with the card
    [AvaloniaFact]
    public void DraggingACardIsOneLayoutStep()
    {
        var layout = BehaviourGraphData.CardLayoutOf(Walk);
        var (document, editor) = _editors.Open(Walk, layout);
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint);
        var canvas = editor.Blueprint!;
        var walk = canvas.Cards[1];
        var from = walk.Location;

        _editors.Drag(Within<TextBlock>(view, walk, text => text.Name == "Title"), new Vector(80, 60));

        Assert.NotEqual(from, walk.Location);
        Assert.Equal(1, Steps(document.History));
        Assert.Equal("Moved Walk", document.History.Current.Description);
        Assert.Equal(BlueprintViewModel.Round(walk.Location), editor.Session!.Layout!.PositionOf("Walk"));
        Assert.Equal(walk.Location, ContainerOf(view, walk).Location);
        Assert.Equal(Walk, editor.Session.Text);

        document.History.Undo();

        Assert.Equal(from, walk.Location);
        Assert.Equal(layout, editor.Session.Layout);
        Render();
        Assert.Equal(from, ContainerOf(view, walk).Location);
    }

    // Showing the blueprint (its frames, notes, a packet's editor, a card's name, child and a row's commands typed in their place), switching
    // modes and locking it log no binding warnings
    [AvaloniaFact]
    public void TheBlueprintShowsWithoutBindingErrors()
    {
        var script = Guard();
        var layout = BehaviourGraphData.CardLayoutOf(script) with
        {
            Groups = [new BlueprintGroup("frame", "Patrol", -40, -60, 420, 320)],
            Comments = [new BlueprintComment("note", "Watch the gate", 900, 0, 220)]
        };
        var (document, editor) = _editors.Open(script, layout);
        var sink = Logger.Sink;
        var window = new Window { Width = 1200, Height = 900 };
        var errors = new BindingErrors(window);
        Logger.Sink = errors;
        try
        {
            window.Content = new ContentControl { Content = editor };
            window.Show();
            WaitFor(() => window.GetVisualDescendants().OfType<ItemContainer>().Count() == 5);
            var idle = editor.Blueprint!.CardOf("Idle")!;
            idle.IsPacketExpanded = true;
            idle.StartRenaming();
            Render();
            WaitFor(() => window.GetVisualDescendants().OfType<PacketEditorView>().Any());
            idle.CancelRenaming();
            idle.EditChild(pick: true);
            Render();
            idle.Rows[0].EditCommands();
            Render();
            editor.Blueprint.CloseEditor();
            editor.Blueprint.Frames[0].StartRenaming();
            editor.Blueprint.Notes[0].StartEditing();
            Render();
            editor.Blueprint.Notes[0].CancelEditing();
            editor.Blueprint.Frames[0].CancelRenaming();
            editor.Mode = BehaviourEditorMode.Blueprint;
            Render();
            Type(document, script.Replace("execute Done;", "execute Done"));
            WaitFor(() => editor.Blueprint!.IsReadOnly);
            Type(document, script);
            WaitFor(() => !editor.Blueprint!.IsReadOnly);
            editor.Mode = BehaviourEditorMode.Code;
            Render();
            editor.Mode = BehaviourEditorMode.Both;
            Render();
            errors.Settle();
        }
        finally
        {
            Logger.Sink = sink;
            window.Close();
        }

        Assert.Empty(errors.Lines);
    }

    // A card's view is made once the canvas shows the card, the others a few at a time while the UI thread is idle: making every card of
    // the largest graph took most of the time opening it. Until then a card is as big as the metrics make it, its anchors where its
    // connectors put them once it's made
    [AvaloniaFact]
    public void CardsAreMadeOnceTheCanvasShowsThem()
    {
        var script = Largest();
        var (_, editor) = _editors.Open(script, BehaviourGraphData.CardLayoutOf(script));
        var view = _editors.ShowFirstLayout(editor, BehaviourEditorMode.Blueprint);
        var canvas = editor.Blueprint!;
        var shown = new Rect(view.Blueprint.Editor.ViewportLocation, view.Blueprint.Editor.ViewportSize);
        var made = Cards(view).Where(card => card.IsMade).Select(card => card.Card!).ToList();

        Assert.Equal(59, Cards(view).Count());
        Assert.InRange(made.Count, 1, 20);
        Assert.All(canvas.Cards, card => Assert.Equal(card.Bounds.Intersects(shown), made.Contains(card)));
        Assert.All(Cards(view).Where(card => !card.IsMade), card => Assert.Equal(card.Card!.Size, card.Bounds.Size));
        var estimated = canvas.Cards.ToDictionary(card => card, LazyCard.AnchorsOf);
        AssertAnchors(estimated);

        WaitFor(() => Cards(view).All(card => card.IsMade));
        AssertAnchors(estimated);
        var model = AgentLabScript.Parse(script);
        Assert.All(canvas.Cards, card => Assert.Equal(BlueprintMetrics.CardHeight(model.Behaviour!.FindState(card.Name)!), Within<StateCardView>(view, card).Bounds.Height));

        // A card moved while its view isn't made takes its anchors along, the connectors' are the same once it's made
        var far = canvas.Cards.Last();
        view = _editors.ShowFirstLayout(editor, BehaviourEditorMode.Blueprint);
        Assert.False(Cards(view).Single(card => card.Card == far).IsMade);
        far.Location += new Vector(40, 30);
        estimated = canvas.Cards.ToDictionary(card => card, LazyCard.AnchorsOf);
        AssertAnchors(estimated);
        WaitFor(() => Cards(view).All(card => card.IsMade));
        AssertAnchors(estimated);

        static void AssertAnchors(Dictionary<StateCardViewModel, (Point Input, IReadOnlyList<Point> Pins)> anchors)
        {
            foreach (var (card, (input, pins)) in anchors)
            {
                Assert.Equal(input, card.InputAnchor);
                Assert.Equal(pins, card.Rows.Select(row => row.OutputAnchor));
            }
        }
    }

    // A part typed in its place on a card the canvas hasn't made yet shows once its view is made, the focus in it: the view is made in the
    // change asking for it, which it never hears. One at a time: another card's opening closes it
    [AvaloniaFact]
    public void APartTypedOnACardNotMadeYetShows()
    {
        var script = Largest();
        var (_, editor) = _editors.Open(script, BehaviourGraphData.CardLayoutOf(script));
        var view = _editors.ShowFirstLayout(editor, BehaviourEditorMode.Blueprint);
        var canvas = editor.Blueprint!;
        var (child, commands) = (canvas.Cards[^1], canvas.Cards[^2]);
        Assert.False(Cards(view).Single(card => card.Card == child).IsMade);
        Assert.False(Cards(view).Single(card => card.Card == commands).IsMade);

        var field = child.EditChild();

        Assert.NotNull(field);
        WaitFor(() => Within<StateCardView>(view, child).FieldEditor is { IsLoaded: true } shown && shown.Field == field && shown.Editor.TextArea.IsKeyboardFocusWithin,
            "The child's field never showed");

        var lines = commands.Rows[0].EditCommands();
        Assert.False(field!.IsOpen);
        Assert.Null(child.Editing);
        WaitFor(() => Within<BodyRowView>(view, commands, row => row.DataContext == commands.Rows[0]).FieldEditor is { IsLoaded: true } shown && shown.Field == lines,
            "The commands' field never showed");
        Assert.Null(Within<StateCardView>(view, child).FieldEditor);
        Assert.Same(lines, canvas.EditingField);
    }

    // The largest graph's blueprint shows within the bound the design gives a headless run (300 ms to the first frame in the app): the
    // window's first layout, which makes only the cards the canvas shows, the view loaded, which activates it, and its first frame, the
    // other cards made once the UI thread is idle after it (RenderFirstFrame leaves that work, which a plain Render does too). And an edit's
    // round trip (the edit, the script set, its model, the cards diffed) within its own (30 ms in the app)
    [AvaloniaFact]
    public void TheLargestGraphShowsAndEditsQuickly()
    {
        var script = Largest();
        var (_, editor) = _editors.Open(script, BehaviourGraphData.CardLayoutOf(script));
        var watch = Stopwatch.StartNew();
        var view = _editors.ShowFirstLayout(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var madeFirst = Cards(view).Count(card => card.IsMade);
        RenderFirstFrame(view);
        var shown = watch.Elapsed;
        Assert.Equal(59, editor.Blueprint!.Cards.Count);
        Assert.True(shown < TimeSpan.FromSeconds(3), $"The blueprint of 59 states took {shown.TotalMilliseconds} ms to show");
        Assert.InRange(madeFirst, 1, 30);
        Assert.Contains(Cards(view), card => !card.IsMade);
        WaitFor(() => Cards(view).All(card => card.IsMade));

        var card = editor.Blueprint.CardOf("State_30")!;
        var row = card.Rows[0];
        watch.Restart();
        editor.Session!.Apply(model => BehaviourEdits.InsertCommands(model, "State_30", 0, 0, "ClearFocus();"));
        Render();
        var edited = watch.Elapsed;
        Assert.Equal(4, row.Commands.Count);
        Assert.Equal("ClearFocus();", row.Commands[0].Code.Text);
        Assert.Same(card, editor.Blueprint.CardOf("State_30"));
        Assert.True(edited < TimeSpan.FromSeconds(1), $"An edit's round trip took {edited.TotalMilliseconds} ms");
    }
}
