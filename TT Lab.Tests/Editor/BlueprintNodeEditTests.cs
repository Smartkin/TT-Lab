using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using static TT_Lab.Tests.Support.BlueprintEditors;

namespace TT_Lab.Tests.Editor;

// The blueprint of nodes edited without code: a value typed into a pin (checked as it's typed, never committed while it doesn't read), a wire
// dragged between pins that fit (the others dimmed, the status line saying why one doesn't), a node made from a pin's wire let go of over the
// canvas, Alt and a click unwiring, the order of commands by their pins, constants, folding, the canvas's keys and its menus; each one step of
// the document's history, which undo takes back
[Collection(ProjectCollection.Name)]
public sealed class BlueprintNodeEditTests : IDisposable
{
    private const string Script =
        "[StartFrom(Idle)]\n" +
        "behaviour COM_WALK {\n" +
        "   state Idle() {\n" +
        "      if IsCollidable() > 0.5 {\n" +
        "         NowMoveForwards(1.0);\n" +
        "         NextKey();\n" +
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
        "         ClearTrail();\n" +
        "         execute Idle;\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "\n" +
        "   state Done() {\n" +
        "   }\n" +
        "}\n";

    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = BlueprintViewModel.Ask;
    private readonly Action<IAsset?, ScriptTarget> _open = BlueprintViewModel.Open;
    private readonly BlueprintEditors _editors = new();
    // What the canvas opened of what its references found
    private readonly List<ScriptTarget> _opened = [];

    public BlueprintNodeEditTests()
    {
        BlueprintViewModel.Open = (_, target) => _opened.Add(target);
    }

    public void Dispose()
    {
        BlueprintViewModel.Ask = _ask;
        BlueprintViewModel.Open = _open;
        _editors.Dispose();
    }

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(string script,
        BlueprintLayout? layout = null)
    {
        var (document, editor) = _editors.Open(script, layout ?? BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        return (document, editor.Session!, view, editor.Blueprint!);
    }

    private static BlueprintNodeViewModel Node(BlueprintViewModel canvas, string key) => canvas.NodeOf(BlueprintNodeKey.Parse(key)!.Value)!;

    private static BlueprintPinViewModel Pin(BlueprintViewModel canvas, string node, string pin) => Node(canvas, node).PinNamed(pin)!;

    private static IReadOnlyList<string> StepNames(UndoHistory history)
    {
        var names = new List<string>();
        for (var entry = history.Current; entry != history.Root; entry = entry.Parent!)
        {
            names.Insert(0, entry.Description);
        }

        return names;
    }

    // The node's view shown at the canvas's top left, so its pins can be clicked and dragged
    private static void Reveal(BehaviourEditorView view, params BlueprintNodeViewModel[] nodes)
    {
        var area = nodes.Select(node => node.Bounds).Aggregate((all, bounds) => all.Union(bounds));
        ShowArea(view, area);
        WaitFor(() => nodes.All(node => Nodes(view).Single(lazy => lazy.Node == node).IsMade));
        Render();
    }

    private Point PinPoint(BehaviourEditorView view, BlueprintPinViewModel pin) => _editors.Middle(ConnectorOf(view, pin));

    private void TypeInto(TextBox box, string text)
    {
        _editors.Click(box);
        box.SelectAll();
        _editors.TypeKeys(text);
    }

    // A number typed into a pin's box is one step once Enter commits it; what doesn't read is said next to it and never committed, Escape
    // puts the value back; a check box, a choice and an instance's property switch are a step each
    [AvaloniaFact]
    public void AValueTypedIntoAPinIsOneStep()
    {
        var (document, session, view, canvas) = Show(Script);
        var command = Node(canvas, "command:Idle/0/0");
        var idle = canvas.StateNode("Idle")!;
        Reveal(view, command, idle);
        var speed = command.PinNamed(BlueprintGraph.ArgumentPin(0))!;
        Assert.Equal(BlueprintPinEditor.Number, speed.EditorKind);
        var editor = EditorOf(view, speed);
        Assert.Equal("1.0", editor.Box!.Text);

        TypeInto(editor.Box, "2.5");
        _editors.Press(Key.Enter);
        Assert.Contains("NowMoveForwards(2.5);", session.Text);
        Assert.Equal(1, Steps(document.History));
        editor = EditorOf(view, speed);
        Assert.Equal("2.5", editor.Box!.Text);

        TypeInto(editor.Box, "fast");
        Assert.NotNull(speed.TypedError);
        Assert.True(editor.Sign is { IsVisible: true });
        Assert.Contains("fast", editor.Sign!.Text);
        _editors.Press(Key.Enter);
        Assert.Contains("NowMoveForwards(2.5);", session.Text);
        Assert.Equal(1, Steps(document.History));
        Assert.Equal("fast", editor.Box.Text);
        _editors.Press(Key.Escape);
        Assert.Equal("2.5", editor.Box.Text);
        Assert.Null(speed.TypedError);
        Assert.False(editor.Sign.IsVisible);

        // An instance's property in place of the value, its index typed
        Assert.True(speed.CanBeProperty);
        _editors.Click(editor.PropertySwitch!);
        Assert.Contains("NowMoveForwards(Prop(0));", session.Text);
        TypeInto(EditorOf(view, speed).Box!, "4");
        _editors.Press(Key.Enter);
        Assert.Contains("NowMoveForwards(Prop(4));", session.Text);

        // A switch and a choice
        var interrupting = idle.PinNamed(BlueprintGraph.Interrupting);
        Assert.NotNull(interrupting);
        canvas.SetUnfolded(idle, true);
        Render();
        _editors.Click(EditorOf(view, idle.PinNamed(BlueprintGraph.Interrupting)!).Check!);
        Assert.Contains("[Interrupting]\n   state Idle()", session.Text);
        var slot = EditorOf(view, idle.PinNamed(BlueprintGraph.Slot)!).ChoiceBox!;
        slot.SelectedItem = "OnSpawn";
        Render();
        Assert.Contains("[UseObjectSlot(OnSpawn)]", session.Text);

        Assert.Equal(6, Steps(document.History));
        while (document.History.CanUndo)
        {
            document.History.Undo();
        }

        Assert.Equal(Script, session.Text);
        Assert.Equal("1.0", EditorOf(view, Node(canvas, "command:Idle/0/0").PinNamed(BlueprintGraph.ArgumentPin(0))!).Box!.Text);
    }

    // A reference's pin picks from a searchable list of its place's none and any and what the project has of its kind, one step, and its
    // button opens what's picked; a state's child behaviour picks from the behaviours in scope, none taking it away; a double click on a
    // state's title types its name over, and Show in code puts the code's caret at a node
    [AvaloniaFact]
    public void ReferencesAreSearchedAndOpened()
    {
        var crate = _editors.Project.Add(new GameObject(), "CRATE", 0x12, _editors.Project.Project.Ps2Package);
        var look = _editors.AddGraph("COM_LOOK", BehaviourGraphData.Template);
        var script = Everything();
        var (document, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;
        var session = editor.Session!;
        var counter = Node(canvas, "command:Idle/1/2");
        Assert.Equal("ModifyCounter", counter.Title);
        canvas.SetUnfolded(counter, true);
        Reveal(view, counter);
        var id = counter.PinNamed(BlueprintGraph.ArgumentPin(2, "id"))!;
        Assert.Equal(BlueprintPinEditor.Reference, id.EditorKind);
        Assert.Equal(BlueprintLook.ObjectReference, BlueprintLook.ColourOf(id.Type));
        Assert.Equal("any", id.ReferenceText);

        // Showing its folded pins it's drawn over the command under it, which it grew onto
        Assert.Equal(1, counter.Layer);
        _editors.Click(EditorOf(view, id).ReferenceButton!);
        var choices = Assert.IsType<BlueprintChoicesViewModel>(canvas.Choices);
        Assert.Same(id, choices.Pin);
        Assert.Equal("any", choices.Shown[0].Text);
        Assert.DoesNotContain(choices.Shown, choice => choice.Text == "none");
        WaitFor(() => view.Blueprint.ChoicesPopup.IsOpen && view.Blueprint.ChoicesList.SearchBox.IsFocused);
        _editors.TypeKeys("crate");
        Assert.StartsWith("CRATE", choices.Highlighted!.Text);
        _editors.Press(Key.Enter);
        Assert.Contains($"ModifyCounter({{counter = 1}}, 2, {{id = {crate.InvariantName}}});", session.Text);
        Assert.Equal(2, Steps(document.History));
        var open = EditorOf(view, counter.PinNamed(BlueprintGraph.ArgumentPin(2, "id"))!).OpenButton!;
        Assert.True(open.IsVisible);
        _editors.Click(open);
        Assert.Same(crate, Assert.Single(_opened).Asset);

        // The child: the behaviours in scope, none taking it away
        var idle = canvas.StateNode("Idle")!;
        Reveal(view, idle);
        var child = idle.PinNamed(BlueprintGraph.Child)!;
        Assert.Equal("COM_LOOK", child.ReferenceText);
        canvas.OpenChild(idle);
        Assert.Same(look, _opened[^1].Asset);
        _editors.Click(EditorOf(view, child).ReferenceButton!);
        Assert.Equal(BlueprintPinViewModel.NothingChoice, canvas.Choices!.Shown[0].Text);
        Assert.Contains(canvas.Choices.Shown, choice => choice.Text == "COM_LOOK");
        canvas.Choices.Pick(canvas.Choices.Shown[0]);
        Assert.Contains("   state Idle() {", session.Text);
        Assert.Equal(3, Steps(document.History));

        // A double click on the title types the name over
        var title = Within<TextBlock>(view, idle, text => text.Name == "Title");
        var place = _editors.Middle(title);
        _editors.Window.MouseMove(place);
        _editors.Window.MouseDown(place, MouseButton.Left);
        _editors.Window.MouseUp(place, MouseButton.Left);
        _editors.Window.MouseDown(place, MouseButton.Left);
        _editors.Window.MouseUp(place, MouseButton.Left);
        Render();
        Assert.True(idle.IsRenaming);
        _editors.Press(Key.Escape);
        Assert.False(idle.IsRenaming);

        // Show in code: the code with its caret at the node
        Choose(_editors.RightClick(view, title), "Show in code");
        Assert.Equal(BehaviourEditorMode.Both, editor.Mode);
        var start = AgentLabScript.Parse(session.Text).Behaviour!.FindState("Idle")!.Span.Start;
        WaitFor(() => view.CodeEditor is { } code && code.CaretOffset == start && code.TextArea.IsKeyboardFocusWithin);
    }

    // A reference left out shows what the game reads there, marked so: the place's none, else its any (ModifyCounter's object has no none);
    // a state without a child behaviour has none
    [AvaloniaFact]
    public void AReferenceLeftOutShowsWhatTheGameReadsThere()
    {
        var (_, _, view, canvas) = Show(Everything().Replace("{id = any}", "{}"));
        var counter = Node(canvas, "command:Idle/1/2");
        canvas.SetUnfolded(counter, true);
        Reveal(view, counter);
        var id = counter.PinNamed(BlueprintGraph.ArgumentPin(2, "id"))!;
        Assert.Null(id.Pin.Value);
        Assert.Equal("any (left out)", id.ReferenceText);
        Assert.False(EditorOf(view, id).OpenButton!.IsVisible);

        var child = canvas.Nodes.First(node => node.Kind == BlueprintNodeKind.State && node.PinNamed(BlueprintGraph.Child)!.Pin.Value == null)
            .PinNamed(BlueprintGraph.Child)!;
        Assert.Equal(BlueprintPinViewModel.NothingChoice, child.ReferenceText);
    }

    // A wire dragged out of a body's Next lights up the In pins it fits and dims the others; let go on a state's In it goes there, one step;
    // let go on a pin it doesn't fit nothing is wired and the status line says why
    [AvaloniaFact]
    public void WiringThatFitsAndThatDoesnt()
    {
        var (document, session, view, canvas) = Show(Script);
        var idle = canvas.StateNode("Idle")!;
        var done = canvas.StateNode("Done")!;
        Reveal(view, idle, done);
        var next = idle.PinNamed(BlueprintGraph.SectionPin(0, "next"))!;
        var target = done.HeaderInput!;

        // Mid-drag: what fits and what doesn't
        var from = PinPoint(view, next);
        var to = PinPoint(view, target);
        _editors.Window.MouseMove(from);
        Render();
        _editors.Window.MouseDown(from, MouseButton.Left);
        _editors.Window.MouseMove(from + (to - from) / 2);
        Render();
        Assert.True(target.LightsUp);
        Assert.True(Node(canvas, "command:Idle/0/0").HeaderOutput!.Dims);
        Assert.Null(next.Fits);
        Assert.Contains("fits", ConnectorOf(view, target).Classes);
        _editors.Window.MouseMove(to);
        _editors.Window.MouseUp(to, MouseButton.Left);
        Render();
        Assert.Null(target.Fits);
        Assert.Contains("execute Done;", session.Text);
        Assert.DoesNotContain("execute Walk;", session.Text);
        Assert.Equal(1, Steps(document.History));
        Assert.Contains(canvas.Connections, wire => wire.From == next && wire.To == done.HeaderInput);

        // A command's output onto a state's In: nothing, said why
        _editors.DragWire(view, Node(canvas, "command:Idle/0/1").HeaderOutput!, PinPoint(view, done.HeaderInput!));
        Assert.Equal("the flow doesn't take a command", canvas.Hint);
        Assert.Equal(1, Steps(document.History));
        Assert.True(view.Blueprint.HintText.IsVisible);
    }

    // A wire dragged out of a body's empty command pin and let go of over the canvas offers the game's commands to search: the one picked is
    // wired into that place, one step, where the wire was let go of; out of a value's pin it offers a const
    [AvaloniaFact]
    public void ACommandMadeFromAnEmptyCommandPinLandsWiredInItsPlace()
    {
        var (document, session, view, canvas) = Show(Script);
        var idle = canvas.StateNode("Idle")!;
        Reveal(view, idle);
        var empty = idle.Pins.Single(pin => pin.Pin.IsEmptySlot && pin.Pin.Section == 0);
        Assert.Equal("3", empty.Label);
        var drop = _editors.EmptyPlace(view, 300, 200);

        _editors.DragWire(view, empty, drop);

        var choices = Assert.IsType<BlueprintChoicesViewModel>(canvas.Choices);
        WaitFor(() => view.Blueprint.ChoicesPopup.IsOpen && view.Blueprint.ChoicesList.SearchBox.IsFocused);
        _editors.TypeKeys("Clear Trail");
        Assert.Equal("ClearTrail", choices.Highlighted!.Text);
        _editors.Press(Key.Enter);
        Assert.Null(canvas.Choices);
        Assert.Contains("         NextKey();\n         ClearTrail();\n         execute Walk;", session.Text);
        Assert.Equal(1, Steps(document.History));
        var made = Node(canvas, "command:Idle/0/2");
        Assert.Same(made, Assert.Single(canvas.Nodes, node => node.IsSelected));
        var dropped = view.Blueprint.Editor.GetLocationInsideEditor(drop - _editors.WindowBounds(view.Blueprint.Editor).TopLeft, view.Blueprint.Editor);
        Assert.InRange(made.Location.X, dropped.X - 16, dropped.X + 16);
        Assert.InRange(made.Location.Y, dropped.Y - 16, dropped.Y + 16);
        Assert.Contains(canvas.Connections, wire => wire.From.Node == made && wire.To.Node == idle);

        // Escape closes the list, nothing made
        _editors.DragWire(view, idle.Pins.Single(pin => pin.Pin.IsEmptySlot && pin.Pin.Section == 0), _editors.EmptyPlace(view, 300, 200));
        WaitFor(() => view.Blueprint.ChoicesPopup.IsOpen && view.Blueprint.ChoicesList.SearchBox.IsFocused);
        _editors.Press(Key.Escape);
        Assert.Null(canvas.Choices);
        Assert.Equal(1, Steps(document.History));

        // A value's pin let go of over the canvas: a const of it
        var speed = Node(canvas, "command:Idle/0/0").PinNamed(BlueprintGraph.ArgumentPin(0))!;
        Reveal(view, speed.Node);
        _editors.DragWire(view, speed, _editors.EmptyPlace(view, 300, 200));
        Choose(view.Blueprint.Menu!, "Make a constant here");
        Assert.Contains("const SPEED = 1.0;", session.Text);
        Assert.Contains("NowMoveForwards(SPEED);", session.Text);
        Assert.Equal(2, Steps(document.History));
    }

    // A const of an enum's header names its enum whole, the longest's too, beside the name a new one gets; a longer title is trimmed
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEnumsConstNamesItsEnumWhole(bool appLook)
    {
        var consts = new Dictionary<string, string>
        {
            ["SPACE"] = "WORLD_SPACE", ["MOTION"] = "SMOOTH_PATH", ["CONTINUOUS_ROTATE"] = "NATURAL_ROLL", ["ACCELERATION_FUNCTION"] = "SMOOTH_CURVE",
            ["AXES"] = "Z_NATURAL", ["ASSIGN_TYPE"] = "GLOBAL_AGENT", ["ACCELERATION_FUNCTION_OF_THE_PACKET"] = "SMOOTH_CURVE"
        };
        var script = Script.Replace("behaviour COM_WALK {\n", "behaviour COM_WALK {\n" + string.Concat(consts.Select(constant => $"   const {constant.Key} = {constant.Value};\n")) + "\n");
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000, appLook);
        var canvas = editor.Blueprint!;
        foreach (var (name, value) in consts)
        {
            var constant = Node(canvas, $"const:{name}");
            Reveal(view, constant);
            var kind = Within<TextBlock>(view, constant, text => text.Classes.Contains("nodeKind"));
            var title = Within<TextBlock>(view, constant, text => text.Name == "Title");
            Assert.Equal($"Const · {canvas.Graph!.Definitions.EnumOf(value)}", kind.Text);
            Assert.DoesNotContain(kind.TextLayout.TextLines, line => line.HasCollapsed);
            Assert.Equal(name.EndsWith("_OF_THE_PACKET", StringComparison.Ordinal), title.TextLayout.TextLines.Any(line => line.HasCollapsed));
        }
    }

    // Every enum a place takes is a const's node type of its own: the canvas's Add const here lists them by name next to the number and bool
    // consts, a new one is named after its enum with what a new packet has there, its header names the enum in its colour and its value is a
    // choice of its values; wired into a packet's setting the script names it there, unwired its value is written back, and a wire let go of
    // over the canvas from an enum's pin makes a const of it, each a step
    [AvaloniaFact]
    public void ConstsOfAnEnumAreNodeTypesOfTheirOwn()
    {
        var (document, session, view, canvas) = Show(Guard());
        var packet = Node(canvas, "packet:ControlPacket_0");
        canvas.SetUnfolded(packet, true);
        Reveal(view, packet);

        var menu = _editors.RightClickAt(view, _editors.EmptyPlace(view, 320, 240));
        Assert.Equal(["Float", "Int", "Hex word", "Bool", "Angle", "Space", "Motion", "ContinuousRotate", "AccelerationFunction", "Axes", "AssignType"],
            ItemOf(menu, "Add const here").ItemsSource!.OfType<MenuItem>().Select(item => item.Header as string));
        Choose(menu, "Add const here", "Space");
        Assert.Contains("   const SPACE = WORLD_SPACE;\n", session.Text);
        var constant = Node(canvas, "const:SPACE");
        Assert.Equal("Const · Space", constant.KindText);
        Assert.Equal(BlueprintLook.EnumConstHeader, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(constant.HeaderBrush).Color);
        Assert.Equal(BlueprintLook.Enum, BlueprintLook.ColourOf(constant.HeaderOutput!.Type));
        Assert.Equal(2, Steps(document.History));

        // Its value one of its enum's
        Reveal(view, constant, packet);
        var value = EditorOf(view, constant.PinNamed(BlueprintGraph.ConstValue)!).ChoiceBox!;
        Assert.Equal(canvas.Graph!.Definitions.EnumValues("Space"), value.Items.Cast<string>());
        value.SelectedItem = "CURRENT_SPACE";
        Render();
        Assert.Contains("   const SPACE = CURRENT_SPACE;\n", session.Text);
        Assert.Equal(3, Steps(document.History));

        // Wired into the packet's Space setting the setting names it, unwired its value is there again
        var space = packet.PinNamed(BlueprintGraph.SettingPin("Space"))!;
        Assert.Contains("Takes a const of its type", space.ToolTip);
        _editors.DragWire(view, constant.HeaderOutput!, PinPoint(view, space));
        Assert.Contains("         Space = SPACE;\n", session.Text);
        Assert.Contains(canvas.Connections, wire => wire.From.Node == constant && wire.To == space);
        Assert.Equal(4, Steps(document.History));
        _editors.Click(ConnectorOf(view, space), modifiers: RawInputModifiers.Alt);
        Assert.Contains("         Space = CURRENT_SPACE;\n", session.Text);
        Assert.DoesNotContain(canvas.Connections, wire => wire.To == space);
        Assert.Equal(5, Steps(document.History));

        // From an enum's pin let go of over the canvas: a const of its value, named after it and wired into it
        var motion = packet.PinNamed(BlueprintGraph.SettingPin("Motion"))!;
        _editors.DragWire(view, motion, _editors.EmptyPlace(view, 320, 200));
        Choose(view.Blueprint.Menu!, "Make a constant here");
        Assert.Contains("   const MOTION = NO_MOTION;\n", session.Text);
        Assert.Contains("         Motion = MOTION;\n", session.Text);
        Assert.Equal("Const · Motion", Node(canvas, "const:MOTION").KindText);
        Assert.Equal(6, Steps(document.History));

        while (document.History.CanUndo)
        {
            document.History.Undo();
        }

        Assert.Equal(Guard(), session.Text);
    }

    // An assigner made from a taken assigner pin's menu goes before the one wired there, the others renumbered, and it's the one picked,
    // where the wire was let go of; so is a condition made from a body's Condition pin's list
    [AvaloniaFact]
    public void ANodeMadeFromAPinIsTheOnePicked()
    {
        var (_, session, view, canvas) = Show(Everything());
        var behaviour = canvas.NodeOf(BlueprintNodeKey.Behaviour)!;
        Reveal(view, behaviour);
        var first = canvas.NodeOf(BlueprintNodeKey.Assigner(0))!;
        var second = canvas.NodeOf(BlueprintNodeKey.Assigner(1))!;
        var taken = behaviour.Pins.First(pin => pin.Type == BlueprintPinType.Assigner && pin.IsConnected);
        var drop = _editors.EmptyPlace(view, 300, 200);

        _editors.DragWire(view, taken, drop);
        Choose(view.Blueprint.Menu!, "New assigner here");

        Assert.Equal(3, session.LastGood!.Behaviour!.Starter!.Assigners.Count);
        Assert.Same(first, canvas.NodeOf(BlueprintNodeKey.Assigner(1)));
        Assert.Same(second, canvas.NodeOf(BlueprintNodeKey.Assigner(2)));
        var made = Assert.Single(canvas.Nodes, node => node.IsSelected);
        Assert.Equal(BlueprintNodeKey.Assigner(0), made.Key);
        var dropped = view.Blueprint.Editor.GetLocationInsideEditor(drop - _editors.WindowBounds(view.Blueprint.Editor).TopLeft, view.Blueprint.Editor);
        Assert.InRange(made.Location.X, dropped.X - 16, dropped.X + 16);
        Assert.InRange(made.Location.Y, dropped.Y - 16, dropped.Y + 16);

        // A condition from an else body's Condition pin: the body an 'if' one, its condition the node picked
        var idle = canvas.StateNode("Idle")!;
        Reveal(view, idle);
        var elseCondition = idle.Sections[2].Condition!;
        _editors.DragWire(view, elseCondition, _editors.EmptyPlace(view, 300, 200));
        WaitFor(() => view.Blueprint.ChoicesPopup.IsOpen && view.Blueprint.ChoicesList.SearchBox.IsFocused);
        _editors.TypeKeys("IsCollidable");
        _editors.Press(Key.Enter);
        var condition = Assert.Single(canvas.Nodes, node => node.IsSelected);
        Assert.Equal(BlueprintNodeKind.Condition, condition.Kind);
        Assert.Equal("IsCollidable", condition.Title);
        Assert.False(condition.IsLoose);
    }

    // Alt and a click on a pin unwires it, on a wire that wire: each a step
    [AvaloniaFact]
    public void AltAndAClickUnwire()
    {
        var (document, session, view, canvas) = Show(Script);
        var idle = canvas.StateNode("Idle")!;
        var walk = canvas.StateNode("Walk")!;
        Reveal(view, idle, walk);
        var next = idle.PinNamed(BlueprintGraph.SectionPin(0, "next"))!;

        _editors.Click(ConnectorOf(view, next), modifiers: RawInputModifiers.Alt);

        Assert.DoesNotContain("execute Walk;", session.Text);
        Assert.Equal(1, Steps(document.History));
        Assert.False(next.IsConnected);

        // The wire of Walk's body back to Idle, clicked where no node is over it
        var wire = canvas.Connections.Single(connection => connection.From.Node == walk && connection.To == idle.HeaderInput);
        _editors.ClickAt(_editors.WirePoint(view, wire), modifiers: RawInputModifiers.Alt);
        Assert.Equal(2, Steps(document.History));
        Assert.Equal(Script.Replace("         execute Walk;\n", string.Empty).Replace("         ClearTrail();\n         execute Idle;\n", "         ClearTrail();\n"), session.Text);
        document.History.Undo();
        document.History.Undo();
        Assert.Equal(Script, session.Text);
    }

    // Which pin of a body's list a command is wired into is its place in the order: a loose command wired into a taken pin goes there and
    // the others a place later; a pin put in before another is an empty place, which a command wired into goes at, and taken out again
    [AvaloniaFact]
    public void TheOrderOfCommandsFollowsThePins()
    {
        // The loose commands under Idle
        var arranged = BehaviourGraphData.LayoutOf(Script);
        var place = BlueprintGraph.Of(AgentLabScript.Parse(Script, "ActionDefinitionsPs2.lab"), arranged).Node(BlueprintNodeKey.State("Idle"))!;
        var below = place.Place.Y + place.Height + 48;
        var layout = arranged.WithLoose(new BlueprintLooseNode("aaaa0001", BlueprintNodeKind.Command, "StopMoving();", place.Place.X, below))
            .WithLoose(new BlueprintLooseNode("aaaa0002", BlueprintNodeKind.Command, "ClearFocus();", place.Place.X + 320, below));
        var (document, session, view, canvas) = Show(Script, layout);
        var idle = canvas.StateNode("Idle")!;
        var stop = Node(canvas, "loose:aaaa0001");
        var focus = Node(canvas, "loose:aaaa0002");
        Assert.True(stop.IsLoose);
        Assert.Contains("not run", stop.KindText);
        Reveal(view, idle, stop, focus);
        var first = idle.PinNamed(BlueprintGraph.CommandPin(0, 0))!;
        Assert.Equal("1", first.Label);

        _editors.DragWire(view, stop.HeaderOutput!, PinPoint(view, first));

        Assert.Contains("         StopMoving();\n         NowMoveForwards(1.0);\n         NextKey();", session.Text);
        Assert.Null(canvas.NodeOf(BlueprintNodeKey.Loose("aaaa0001")));
        Assert.Equal("StopMoving", Node(canvas, "command:Idle/0/0").Title);

        // An empty pin before the third: the third place is empty, the command wired there goes between
        var third = idle.PinNamed(BlueprintGraph.CommandPin(0, 2))!;
        canvas.InsertPin(third);
        var gap = idle.PinNamed(BlueprintGraph.CommandPin(0, 2))!;
        Assert.True(gap.Pin.IsEmptySlot);
        Assert.Equal(5, idle.Pins.Count(pin => pin.Pin.ListIndex >= 0 && pin.Pin.Section == 0));
        Reveal(view, idle, focus);
        _editors.DragWire(view, focus.HeaderOutput!, PinPoint(view, gap));
        Assert.Contains("         StopMoving();\n         NowMoveForwards(1.0);\n         ClearFocus();\n         NextKey();", session.Text);
        Assert.Equal(2, Steps(document.History));

        // An empty pin taken out again, no step
        canvas.InsertPin(idle.PinNamed(BlueprintGraph.CommandPin(0, 1))!);
        Assert.True(idle.PinNamed(BlueprintGraph.CommandPin(0, 1))!.Pin.IsEmptySlot);
        canvas.RemovePin(idle.PinNamed(BlueprintGraph.CommandPin(0, 1))!);
        Assert.False(idle.PinNamed(BlueprintGraph.CommandPin(0, 1))!.Pin.IsEmptySlot);
        Assert.Equal(2, Steps(document.History));

        document.History.Undo();
        document.History.Undo();
        Assert.Equal(Script, session.Text);
        Assert.True(Node(canvas, "loose:aaaa0001").IsLoose);
    }

    // Ctrl and a drag picks a wired pin's wire up and moves its end: a state's In whose execute goes to another state
    [AvaloniaFact]
    public void CtrlAndADragMovesAWiresEnd()
    {
        var (document, session, view, canvas) = Show(Script);
        var walk = canvas.StateNode("Walk")!;
        var done = canvas.StateNode("Done")!;
        var idle = canvas.StateNode("Idle")!;
        Reveal(view, idle, walk, done);
        var next = idle.PinNamed(BlueprintGraph.SectionPin(0, "next"))!;
        Assert.Contains(canvas.Connections, wire => wire.From == next && wire.To == walk.HeaderInput);

        _editors.DragWire(view, walk.HeaderInput!, PinPoint(view, done.HeaderInput!), RawInputModifiers.Control);

        Assert.Contains("execute Done;", session.Text);
        Assert.DoesNotContain("execute Walk;", session.Text);
        Assert.Equal(1, Steps(document.History));
        Assert.StartsWith("Rewired", document.History.Current.Description);
    }

    // A gesture whose edit takes the pin or wire it started on out of the canvas (Alt and a click on a wire or a command's output, a loose
    // command wired in by its output, a command moved by its output, a command's wire picked up with Ctrl) leaves the canvas taking presses:
    // a drag with the right button still moves what it shows
    [AvaloniaFact]
    public void TheCanvasPansAfterGesturesThatTakeTheirPartAway()
    {
        var (_, session, view, canvas) = Show(Script);
        var idle = canvas.StateNode("Idle")!;
        var walk = canvas.StateNode("Walk")!;
        Reveal(view, idle, walk);
        AssertPans(view);

        // Alt and a click on a wire
        var wire = canvas.Connections.Single(connection => connection.From.Node == walk && connection.To == idle.HeaderInput);
        Reveal(view, idle, walk);
        _editors.ClickAt(_editors.WirePoint(view, wire), modifiers: RawInputModifiers.Alt);
        Assert.DoesNotContain(wire, canvas.Connections);
        AssertPans(view);

        // Alt and a click on a command's output: the command loose
        var move = canvas.Nodes.Single(node => node.Title == "NowMoveForwards");
        Reveal(view, move, idle);
        _editors.Click(ConnectorOf(view, move.HeaderOutput!), modifiers: RawInputModifiers.Alt);
        var loose = canvas.Nodes.Single(node => node.Title == "NowMoveForwards");
        Assert.True(loose.IsLoose);
        AssertPans(view);

        // A command's wire picked up by its output with Ctrl and moved to the loose command's: NextKey loose, NowMoveForwards in its place
        var nextKey = canvas.Nodes.Single(node => node.Title == "NextKey");
        Reveal(view, nextKey, loose);
        _editors.DragWire(view, nextKey.HeaderOutput!, PinPoint(view, loose.HeaderOutput!), RawInputModifiers.Control);
        Assert.Contains("      if IsCollidable() > 0.5 {\n         NowMoveForwards(1.0);\n         execute Walk;", session.Text);
        nextKey = canvas.Nodes.Single(node => node.Title == "NextKey");
        Assert.True(nextKey.IsLoose);
        AssertPans(view);

        // The loose command wired in by its output
        Reveal(view, nextKey, walk);
        _editors.DragWire(view, nextKey.HeaderOutput!, PinPoint(view, EmptyCommandPin(walk)));
        Assert.Contains("         ClearTrail();\n         NextKey();\n", session.Text);
        AssertPans(view);

        // A command moved by its output
        var clear = canvas.Nodes.Single(node => node.Title == "ClearTrail");
        Reveal(view, clear, idle);
        _editors.DragWire(view, clear.HeaderOutput!, PinPoint(view, EmptyCommandPin(idle)));
        Assert.Contains("         NowMoveForwards(1.0);\n         ClearTrail();\n         execute Walk;", session.Text);
        AssertPans(view);

        static BlueprintPinViewModel EmptyCommandPin(BlueprintNodeViewModel state) =>
            state.Pins.First(pin => pin.Pin.IsEmptySlot && pin.Type == BlueprintPinType.Command && !pin.Pin.IsFolded);
    }

    // A drag with the right button over an empty place moves what the canvas shows
    private void AssertPans(BehaviourEditorView view)
    {
        var editor = view.Blueprint.Editor;
        var before = editor.ViewportLocation;
        var from = _editors.EmptyPlace(view, 120, 80);
        var to = from + new Vector(60, 40);
        _editors.Window.MouseMove(from);
        Render();
        _editors.Window.MouseDown(from, MouseButton.Right);
        _editors.Window.MouseMove(from + new Vector(30, 20));
        _editors.Window.MouseMove(to);
        _editors.Window.MouseUp(to, MouseButton.Right);
        Render();
        Assert.True(before != editor.ViewportLocation, "A drag with the right button didn't move what the canvas shows");
    }

    // A pin's menu makes a const of its value, named after it and wired into it, one step; a node unfolded shows every pin, folded again its
    // pins at a new node's value go under Show N more
    [AvaloniaFact]
    public void ConstantsAndFolding()
    {
        var script = Script.Replace("         NextKey();\n", "         NextKey();\n         DoAnimation({slotCount = 1}, 0.2, 1.0, 0.0, 0.0, {});\n");
        var (document, session, view, canvas) = Show(script);
        var speed = Pin(canvas, "command:Idle/0/0", BlueprintGraph.ArgumentPin(0));
        Reveal(view, speed.Node);

        Choose(_editors.RightClick(view, ConnectorOf(view, speed)), "Make a constant");

        Assert.Contains("const SPEED = 1.0;", session.Text);
        Assert.Contains("NowMoveForwards(SPEED);", session.Text);
        var constant = Node(canvas, "const:SPEED");
        Assert.Contains(canvas.Connections, wire => wire.From.Node == constant && wire.To == speed);
        Assert.False(speed.ShowsEditor);
        Assert.Equal(1, Steps(document.History));

        // DoAnimation's pins at a new node's value are folded away
        var animation = Node(canvas, "command:Idle/0/2");
        Reveal(view, animation);
        var more = Assert.Single(animation.Rows.OfType<BlueprintMoreRowViewModel>());
        var folded = animation.Node.FoldedCount;
        Assert.True(folded > 3);
        Assert.Equal($"Show {folded} more", more.Text);
        var button = Within<Button>(view, animation, candidate => candidate.DataContext == more);
        _editors.Click(button);
        Assert.True(animation.CanFold);
        Assert.Empty(animation.Rows.OfType<BlueprintMoreRowViewModel>());
        Assert.Equal(animation.Pins.Count(pin => !BlueprintMetrics.InHeader(pin.Pin)), animation.Rows.OfType<BlueprintPinViewModel>().Count());
        WaitFor(() => Within<BlueprintNodeView>(view, animation).Bounds.Height == BlueprintMetrics.Height(animation.Node));
        _editors.Click(Within<Button>(view, animation, candidate => candidate.Name == "Fold"));
        Assert.False(animation.CanFold);
        Assert.Single(animation.Rows.OfType<BlueprintMoreRowViewModel>());
        Assert.Equal(["Made speed the const SPEED", $"Showed every pin of {animation.Title}", $"Folded {animation.Title}'s pins"], StepNames(document.History));
        Assert.Contains("         DoAnimation({slotCount = 1}, 0.2, 1.0, 0.0, 0.0, {});\n", session.Text);
        document.History.Undo();
        document.History.Undo();
        document.History.Undo();
        Assert.Equal(script, session.Text);
        Assert.True(speed.ShowsEditor);
    }

    // A tagged angle argument made a const: its node's value box shows and takes the number of degrees alone, like the argument's box, checked
    // as it's typed (what doesn't read never committed), and the script keeps writing Angle(value)
    [AvaloniaFact]
    public void AnAngleConstShowsAndTakesItsDegrees()
    {
        var script = Script.Replace("         NextKey();\n", "         NextKey();\n         SetCamera({}, 30.0, 0.0);\n");
        var (document, session, view, canvas) = Show(script);
        var pitch = Pin(canvas, "command:Idle/0/2", BlueprintGraph.ArgumentPin(1));
        Reveal(view, pitch.Node);
        Assert.Equal("30.0", EditorOf(view, pitch).Box!.Text);

        Choose(_editors.RightClick(view, ConnectorOf(view, pitch)), "Make a constant");
        Assert.Contains("   const PITCH = Angle(30.0);\n", session.Text);
        Assert.Contains("SetCamera({}, PITCH, 0.0);", session.Text);
        var value = Node(canvas, "const:PITCH").PinNamed(BlueprintGraph.ConstValue)!;
        Reveal(view, value.Node);
        Assert.False(value.CanBeProperty);
        Assert.StartsWith("Angle: In degrees", value.ToolTip);
        var box = EditorOf(view, value).Box!;
        Assert.Equal("30.0", box.Text);

        TypeInto(box, "45");
        _editors.Press(Key.Enter);
        Assert.Contains("   const PITCH = Angle(45.0);\n", session.Text);
        Assert.Equal("45.0", EditorOf(view, value).Box!.Text);
        Assert.Equal(2, Steps(document.History));

        TypeInto(EditorOf(view, value).Box!, "Angle(60)");
        Assert.Equal("Value takes a number of degrees, not Angle(60)", value.TypedError);
        _editors.Press(Key.Enter);
        Assert.Contains("   const PITCH = Angle(45.0);\n", session.Text);
        Assert.Equal(2, Steps(document.History));
        _editors.Press(Key.Escape);
        Assert.Equal("45.0", EditorOf(view, value).Box!.Text);
        TypeInto(EditorOf(view, value).Box!, "45.0");
        _editors.Press(Key.Enter);
        Assert.Equal(2, Steps(document.History));
    }

    // A pin shown stays shown when its value becomes a new node's (its row left from under the pointer, the node shrank): its node can be
    // folded again, by its fold button, which no step takes; a canvas opened again folds it
    [AvaloniaFact]
    public void APinStaysShownUntilItsNodeIsFoldedAgain()
    {
        var (document, session, view, canvas) = Show(Script);
        var move = Node(canvas, "command:Idle/0/0");
        Reveal(view, move);
        var speed = move.PinNamed(BlueprintGraph.ArgumentPin(0))!;
        Assert.Contains(speed, move.Rows);
        Assert.False(move.CanFold);
        var height = move.Size.Height;

        TypeInto(EditorOf(view, speed).Box!, "0.0");
        _editors.Press(Key.Enter);
        Assert.Contains("NowMoveForwards(0.0);", session.Text);
        Assert.True(speed.Pin.IsDefault);
        Assert.Contains(speed, move.Rows);
        Assert.Equal(height, move.Size.Height);
        Assert.True(move.CanFold);
        Assert.Equal(1, Steps(document.History));

        // Another edit keeps it shown
        Assert.True(canvas.Apply(graph => BlueprintGraphEdits.Move(graph, new Dictionary<BlueprintNodeKey, BlueprintPoint> { [move.Key] = new(move.Node.Place.X + 16, move.Node.Place.Y) })));
        Assert.Contains(speed, move.Rows);

        // A canvas opened again folds it
        using (var again = new BlueprintViewModel(session, document, null))
        {
            Assert.True(again.NodeOf(move.Key)!.PinNamed(BlueprintGraph.ArgumentPin(0))!.Pin.IsFolded);
        }

        // Folded again by its button: no step of the history
        var steps = Steps(document.History);
        _editors.Click(Within<Button>(view, move, candidate => candidate.Name == "Fold"));
        Assert.DoesNotContain(speed, move.Rows);
        Assert.True(speed.Pin.IsFolded);
        Assert.False(move.CanFold);
        Assert.Equal(steps, Steps(document.History));
    }

    // The canvas's keys: Delete takes the picked nodes out (the start state after asking), F2 types the picked node's name over, Ctrl+D makes
    // a copy next to it, Home brings the behaviour's node and the start state into view, Escape closes a list; none while a box is typed in
    [AvaloniaFact]
    public void TheCanvasKeys()
    {
        var (document, session, view, canvas) = Show(Script);
        var walk = canvas.StateNode("Walk")!;
        Reveal(view, walk);

        // F2: the name typed, Enter renames
        canvas.SelectOnly([walk]);
        view.Blueprint.Focus();
        _editors.Press(Key.F2);
        Assert.True(walk.IsRenaming);
        var box = Within<TextBox>(view, walk, candidate => candidate.Name == "RenameBox");
        WaitFor(() => box.IsFocused);
        _editors.TypeKeys("Idle");
        Assert.NotNull(walk.RenameError);
        box.SelectAll();
        _editors.TypeKeys("Stroll");
        Assert.Null(walk.RenameError);
        // Delete is the box's while it's typed in
        _editors.Press(Key.Enter);
        Assert.Contains("state Stroll()", session.Text);
        Assert.Same(walk, canvas.StateNode("Stroll"));
        Assert.Equal(1, Steps(document.History));

        // A packet's name is checked the same way, a state's name refused
        Assert.True(canvas.Apply(graph => BlueprintGraphEdits.AddPacket(graph, new BlueprintPoint(0, 600))));
        var packet = canvas.Nodes.Single(node => node.Kind == BlueprintNodeKind.Packet);
        packet.StartRenaming();
        packet.RenameText = "Idle";
        Assert.NotNull(packet.RenameError);
        packet.RenameText = "Walking";
        Assert.Null(packet.RenameError);
        packet.CancelRenaming();
        document.History.Undo();

        // Ctrl+D: a copy of the state next to it
        canvas.SelectOnly([walk]);
        view.Blueprint.Focus();
        _editors.Press(Key.D, RawInputModifiers.Control);
        Assert.Equal(4, canvas.Nodes.Count(node => node.Kind == BlueprintNodeKind.State));
        var copy = canvas.Nodes.Single(node => node.Kind == BlueprintNodeKind.State && node.IsSelected);
        Assert.NotSame(walk, copy);
        Assert.Equal(walk.Location + new Vector(32, 32), copy.Location);
        Assert.Equal(2, Steps(document.History));

        // Delete: the copy, then the start state only once it's said
        view.Blueprint.Focus();
        _editors.Press(Key.Delete);
        Assert.Equal(3, canvas.Nodes.Count(node => node.Kind == BlueprintNodeKind.State));
        Assert.Equal(3, Steps(document.History));
        string? asked = null;
        BlueprintViewModel.Ask = (_, message, _) =>
        {
            asked = message;
            return Task.FromResult<int?>(null);
        };
        canvas.SelectOnly([canvas.StateNode("Idle")!]);
        view.Blueprint.Focus();
        _editors.Press(Key.Delete);
        WaitFor(() => asked != null);
        Assert.StartsWith("Idle is the state the behaviour starts in", asked);
        Assert.NotNull(canvas.StateNode("Idle"));
        Assert.Equal(3, Steps(document.History));
        BlueprintViewModel.Ask = (_, _, _) => Task.FromResult<int?>(0);
        _editors.Press(Key.Delete);
        WaitFor(() => canvas.StateNode("Idle") == null);
        Assert.DoesNotContain("[StartFrom(Idle)]", session.Text);
        Assert.Equal(4, Steps(document.History));

        // Home: the behaviour's node into view
        ShowArea(view, new Rect(5000, 5000, 10, 10));
        view.Blueprint.Focus();
        _editors.Press(Key.Home);
        var behaviour = canvas.NodeOf(BlueprintNodeKey.Behaviour)!;
        WaitFor(() => new Rect(view.Blueprint.Editor.ViewportLocation, view.Blueprint.Editor.ViewportSize).Contains(behaviour.Bounds), "Home didn't bring the behaviour's node into view");

        // Escape: a list closed
        canvas.OpenChoices(canvas.CommandChoices("Add a command", _ => { }, new BlueprintPoint(0, 0)));
        Assert.NotNull(canvas.Choices);
        view.Blueprint.Focus();
        _editors.Press(Key.Escape);
        Assert.Null(canvas.Choices);
    }

    // The menus: the canvas's adds a state (named once it's there), a command and a condition from a searchable list, a const, a packet and
    // an assigner at the place right clicked; a node's replaces a command with another and makes a state the start; a body's head moves it,
    // runs it on completion and takes it out; a pin's unwires it. Each a step
    [AvaloniaFact]
    public void TheMenus()
    {
        var (document, session, view, canvas) = Show(Script);
        var place = _editors.EmptyPlace(view, 320, 240);

        Choose(_editors.RightClickAt(view, place), "Add state here");
        var added = canvas.StateNode("State_3")!;
        Assert.True(added.IsRenaming);
        WaitFor(() => Within<TextBox>(view, added, box => box.Name == "RenameBox").IsFocused);
        _editors.Press(Key.Escape);
        Assert.False(added.IsRenaming);

        Choose(_editors.RightClickAt(view, _editors.EmptyPlace(view, 320, 240)), "Add command here...");
        var choices = canvas.Choices!;
        WaitFor(() => view.Blueprint.ChoicesList.SearchBox.IsFocused);
        _editors.TypeKeys("NextKey");
        _editors.Press(Key.Enter);
        var loose = canvas.Nodes.Single(node => node.IsLoose && node.Kind == BlueprintNodeKind.Command);
        Assert.Equal("NextKey", loose.Title);
        Assert.True(choices.IsClosed);

        Choose(_editors.RightClickAt(view, _editors.EmptyPlace(view, 320, 240)), "Add condition here...");
        WaitFor(() => view.Blueprint.ChoicesList.SearchBox.IsFocused);
        _editors.TypeKeys("IsCollidable");
        _editors.Press(Key.Enter);
        Assert.Single(canvas.Nodes, node => node.IsLoose && node.Kind == BlueprintNodeKind.Condition);

        Choose(_editors.RightClickAt(view, _editors.EmptyPlace(view, 320, 240)), "Add const here", "Float");
        Assert.Contains("const FLOAT = 0.0;", session.Text);
        Choose(_editors.RightClickAt(view, _editors.EmptyPlace(view, 320, 240)), "Add control packet here");
        Assert.Contains("packet ControlPacket_0 {", session.Text);
        Choose(_editors.RightClickAt(view, _editors.EmptyPlace(view, 320, 240)), "Add assigner here");
        Assert.Contains("starter {", session.Text);
        Assert.NotNull(canvas.NodeOf(BlueprintNodeKey.Assigner(0)));
        Assert.Equal(6, Steps(document.History));

        // A node's menu: a command replaced, a state made the start
        var next = Node(canvas, "command:Idle/0/1");
        Reveal(view, next);
        Choose(_editors.RightClick(view, Within<TextBlock>(view, next, text => text.Name == "Title")), "Replace with...");
        WaitFor(() => view.Blueprint.ChoicesList.SearchBox.IsFocused);
        _editors.TypeKeys("ClearFocus");
        _editors.Press(Key.Enter);
        Assert.Contains("         ClearFocus();\n         execute Walk;", session.Text);
        var walk = canvas.StateNode("Walk")!;
        Reveal(view, walk);
        Choose(_editors.RightClick(view, Within<TextBlock>(view, walk, text => text.Name == "Title")), "Make it the start state");
        Assert.Contains("[StartFrom(Walk)]", session.Text);

        // A body's head: Walk's else body runs on completion, Idle's moves down and goes
        Choose(_editors.RightClick(view, Within<TextBlock>(view, walk, text => text.Classes.Contains("sectionTitle"))), "Runs on completion");
        Assert.Contains("   state Walk() {\n      completion {", session.Text);
        var idle = canvas.StateNode("Idle")!;
        Reveal(view, idle);
        Choose(_editors.RightClick(view, Within<TextBlock>(view, idle, text => text.Classes.Contains("sectionTitle"))), "Move down");
        Assert.Contains("   state Idle() {\n      else {\n         execute Idle;\n      }\n      if IsCollidable() > 0.5 {", session.Text);
        Choose(_editors.RightClick(view, Within<TextBlock>(view, idle, text => text.Classes.Contains("sectionTitle") && text.DataContext is BlueprintSectionViewModel { Index: 0 })),
            "Remove body");
        Assert.DoesNotContain("execute Idle;\n      }\n      if", session.Text);

        // A pin's: unwired
        Reveal(view, idle);
        var next0 = idle.PinNamed(BlueprintGraph.SectionPin(0, "next"))!;
        Choose(_editors.RightClick(view, ConnectorOf(view, next0)), "Unwire");
        Assert.DoesNotContain("execute Walk;", session.Text);
        Assert.Equal(12, Steps(document.History));
        while (document.History.CanUndo)
        {
            document.History.Undo();
        }

        Assert.Equal(Script, session.Text);
    }
}
