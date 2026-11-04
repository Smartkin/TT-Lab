using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;
using Nodify;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Blueprints;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Xunit.Abstractions;
using static TT_Lab.Tests.Support.BlueprintEditors;

namespace TT_Lab.Tests.Editor;

// A behaviour graph's blueprint of nodes in its editor's side pane: a node per element of the script, its pins typed and coloured by what they
// take, wired the way the script wires them, following the document's session of the script (typing, undo, the blueprint's own edits) with
// the nodes kept by their keys, locked read-only on the last model that parsed while the script doesn't, what's wrong marked on the node and
// pin it's in, picking scrolling the code and the code's caret highlighting, nodes dragged on the grid, their views made as the canvas shows them
[Collection(ProjectCollection.Name)]
public sealed class BlueprintViewTests(ITestOutputHelper output) : IDisposable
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
    private readonly bool _snaps = Preferences.GetPreference<bool>(UiPreferences.BlueprintSnap);

    public void Dispose()
    {
        Preferences.SetPreference(UiPreferences.BlueprintSnap, _snaps);
        _editors.Dispose();
    }

    private static BlueprintNodeViewModel Node(BlueprintViewModel canvas, string key) => canvas.NodeOf(BlueprintNodeKey.Parse(key)!.Value)!;

    private static BlueprintPinViewModel Pin(BlueprintViewModel canvas, string node, string pin) => Node(canvas, node).PinNamed(pin)!;

    // Every element of the script a node and every wire of the script one between the pins it joins, coloured by the output's type; the pins
    // typed, shaped and coloured by what they take, the ones at a new node's value folded away; the nodes where the graph places them and as
    // big as the metrics make them, their pins' anchors where the metrics put them before their views are made
    [AvaloniaFact]
    public void NodesPinsAndWiresMatchTheScript()
    {
        _editors.AddGraph("COM_LOOK", BehaviourGraphData.Template);
        var script = Guard();
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor);
        var canvas = editor.Blueprint!;
        var graph = canvas.Graph!;

        Assert.Equal("COM_GUARD: 3 states", canvas.Status);
        Assert.Equal(graph.Nodes.Select(node => node.Key), canvas.Nodes.Select(node => node.Key));
        Assert.Equal(["behaviour", "packet:ControlPacket_0", "state:Idle", "condition:Idle/0", "command:Idle/0/0", "state:Walk", "command:Walk/0/0",
            "command:Walk/0/1", "command:Walk/0/2", "command:Walk/0/3", "command:Walk/0/4", "state:Done"], canvas.Nodes.Select(node => node.Key.ToString()));
        var idle = Node(canvas, "state:Idle");
        Assert.Equal("Idle", idle.Title);
        Assert.Equal("State", idle.KindText);
        Assert.Equal(2, idle.Sections.Count);
        Assert.Equal(["If", "Else"], idle.Sections.Select(section => section.Title));
        Assert.Equal("On completion", Node(canvas, "state:Walk").Sections.Single().Title);
        Assert.Equal("COM_LOOK", idle.PinNamed(BlueprintGraph.Child)!.ReferenceText);
        Assert.Equal("Command", Node(canvas, "command:Idle/0/0").KindText);
        Assert.Contains("NextKey", Node(canvas, "command:Idle/0/0").Title);

        // The pins' types, their shapes and colours
        var input = idle.PinNamed(BlueprintGraph.In)!;
        Assert.Same(input, idle.HeaderInput);
        Assert.Equal(BlueprintPinShape.Arrow, input.Shape);
        Assert.Equal(BlueprintLook.BrushOf(BlueprintPinType.Flow), input.Brush);
        var packetPin = idle.PinNamed(BlueprintGraph.PacketPin)!;
        Assert.Equal(BlueprintPinShape.Square, packetPin.Shape);
        Assert.Equal(BlueprintLook.Packet, ((Avalonia.Media.ISolidColorBrush)packetPin.Brush).Color);
        var weight = idle.PinNamed(BlueprintGraph.SectionPin(0, "weight"))!;
        Assert.Equal(BlueprintPinShape.Circle, weight.Shape);
        Assert.Equal(BlueprintLook.Float, ((Avalonia.Media.ISolidColorBrush)weight.Brush).Color);
        Assert.Equal("2.0", weight.Text);
        var slot = Pin(canvas, "state:Walk", BlueprintGraph.Slot);
        Assert.Equal(BlueprintLook.Enum, ((Avalonia.Media.ISolidColorBrush)slot.Brush).Color);
        Assert.StartsWith("Enum ObjectBehaviourSlot", slot.ToolTip);
        Assert.Equal("OnSpawn", slot.SelectedChoice);
        Assert.Equal("true", Pin(canvas, "state:Walk", BlueprintGraph.Interrupting).Pin.Value);
        Assert.True(Pin(canvas, "state:Walk", BlueprintGraph.Interrupting).IsChecked);

        // A completion body's values greyed, the game never reads them: why in their tooltip
        var completionWeight = Pin(canvas, "state:Walk", BlueprintGraph.SectionPin(0, "weight"));
        Assert.True(completionWeight.IsGrayed);
        Assert.Contains("never reads a completion body's", completionWeight.ToolTip);

        // Folded pins aren't rows; a state's restart of an else body is shown, its window isn't written
        var restart = idle.PinNamed(BlueprintGraph.SectionPin(1, "restart"))!;
        Assert.Contains(restart, idle.Rows);
        Assert.True(restart.IsChecked);
        Assert.DoesNotContain(idle.PinNamed(BlueprintGraph.SectionPin(1, "window")), idle.Rows);
        Assert.Contains(idle.Rows, row => row is BlueprintMoreRowViewModel);
        Assert.Equal(graph.Node(idle.Key)!.FoldedCount, idle.Node.FoldedCount);

        // The script's wires: the start, the executes, the packet, the condition and the commands
        Assert.Equal(graph.Wires.Count, canvas.Connections.Count);
        Assert.Contains(canvas.Connections, wire => wire.From.Key.Name == BlueprintGraph.Start && wire.To == input);
        Assert.Contains(canvas.Connections, wire => wire.From.Node.Key == BlueprintNodeKey.Packet("ControlPacket_0") && wire.To == packetPin);
        Assert.All(canvas.Connections, wire => Assert.Equal(wire.From.Brush, wire.Brush));
        Assert.Equal(ReachableWires(view), DrawnWires(view));
        Assert.All(canvas.Connections, wire => Assert.True(wire.From.IsConnected && wire.To.IsConnected));

        // Where the graph places them, as big as the metrics make them, their pins' anchors where the metrics put them
        foreach (var node in canvas.Nodes)
        {
            var model = graph.Node(node.Key)!;
            Assert.Equal(new Point(model.Place.X, model.Place.Y), ContainerOf(view, node).Location);
            var nodeView = ViewOf(view, node);
            Assert.Equal(BlueprintMetrics.Height(model), nodeView.Bounds.Height);
            Assert.Equal(BlueprintMetrics.Width(model), nodeView.Bounds.Width);
        }

        var anchors = canvas.Nodes.SelectMany(node => node.Pins).Where(pin => pin.IsConnected).ToDictionary(pin => pin, pin => pin.Anchor);
        foreach (var node in canvas.Nodes)
        {
            LazyNode.PlaceAnchors(node);
        }

        Assert.All(anchors, pair => Assert.Equal(pair.Value, pair.Key.Anchor));
        var wire = view.GetVisualDescendants().OfType<Connection>().Single(connection => ((BlueprintWireViewModel)connection.DataContext!).To == packetPin);
        Assert.Equal(packetPin.Anchor, wire.Target);
        Assert.True(packetPin.Anchor.X < ContainerOf(view, idle).Location.X + 16);

        // Every node framed, every wire is drawn
        Assert.True(DrawnWires(view).Count < canvas.Connections.Count);
        canvas.FitCommand.Execute().Subscribe();
        WaitFor(() => DrawnWires(view).Count == canvas.Connections.Count, "Framing every node didn't draw every wire");
    }

    // The wires go under the nodes: where one passes under a node, a press there is the node's
    [AvaloniaFact]
    public void TheWiresGoUnderTheNodes()
    {
        var script = Guard();
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;
        var wire = canvas.Connections.First(connection => connection.IsFlow);
        var point = _editors.WirePoint(view, wire);
        var canvasView = view.Blueprint.Editor;
        var onCanvas = canvasView.ViewportLocation + _editors.Window.TranslatePoint(point, canvasView)!.Value / canvasView.ViewportZoom;

        var node = canvas.Nodes.First(candidate => candidate.Kind == BlueprintNodeKind.Command && candidate != wire.From.Node && candidate != wire.To.Node);
        node.Location = new Point(onCanvas.X - 40, onCanvas.Y - 12);
        WaitFor(() => Nodes(view).Single(lazy => lazy.Node == node).IsMade);
        Render();

        var hit = _editors.Window.InputHitTest(point) as Visual;
        Assert.True(hit != null && ContainerOf(view, node).IsVisualAncestorOf(hit), $"A press where {wire} passes under {node} hit {hit}");
    }

    // A const's wire the code made into a pin of another type (an integer const where a float goes, which the compiler takes) is shown dashed,
    // why in its tooltip; the canvas makes no such wire
    [AvaloniaFact]
    public void AConstsWireIntoAPinOfAnotherTypeIsDashed()
    {
        var script = Walk.Replace("behaviour COM_WALK {\n", "behaviour COM_WALK {\n   const COUNT = 3;\n   const SPEED = 2.5;\n\n")
            .Replace("         execute Walk;\n", "         NowMoveForwards(COUNT);\n         NowStrafeLeft(SPEED);\n         execute Walk;\n");
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;

        var count = canvas.Connections.Single(wire => wire.From.Node.Key == BlueprintNodeKey.Const("COUNT"));
        var speed = canvas.Connections.Single(wire => wire.From.Node.Key == BlueprintNodeKey.Const("SPEED"));
        Assert.True(count.IsMismatched);
        Assert.False(speed.IsMismatched);
        var drawn = view.GetVisualDescendants().OfType<Connection>().Single(connection => connection.DataContext == count);
        Assert.Contains("mismatch", drawn.Classes);
        Assert.NotNull(drawn.StrokeDashArray);
        Assert.Equal(count.Mismatch, ToolTip.GetTip(drawn));
        Assert.Null(view.GetVisualDescendants().OfType<Connection>().Single(connection => connection.DataContext == speed).StrokeDashArray);
        Assert.NotNull(canvas.Graph!.CanWire(count.From.Key, count.To.Key));
    }

    // The pins' colours are told apart on TT Lab's dark look, every pair of them by more than the least difference the eye notices well, the
    // command's sky blue from the object reference's blue and the int's cyan from the enums' teal especially, each standing out from a node's
    // body
    [Fact]
    public void ThePinsColoursAreToldApart()
    {
        var colours = new Dictionary<string, Avalonia.Media.Color>
        {
            ["flow"] = BlueprintLook.Flow, ["command"] = BlueprintLook.Command, ["condition"] = BlueprintLook.Condition, ["packet"] = BlueprintLook.Packet,
            ["assigner"] = BlueprintLook.Assigner, ["float"] = BlueprintLook.Float, ["int"] = BlueprintLook.Int, ["bool"] = BlueprintLook.Bool,
            ["angle"] = BlueprintLook.Angle, ["hex"] = BlueprintLook.Hex, ["enum"] = BlueprintLook.Enum, ["object"] = BlueprintLook.ObjectReference,
            ["surface"] = BlueprintLook.SurfaceReference, ["particle"] = BlueprintLook.ParticleReference, ["behaviour"] = BlueprintLook.BehaviourReference,
            ["text"] = BlueprintLook.Text
        };
        foreach (var (first, one) in colours)
        {
            Assert.True(Contrast(one, BlueprintLook.NodeBody) >= 3, $"{first} doesn't stand out from a node's body");
            foreach (var (second, other) in colours.Where(pair => string.CompareOrdinal(pair.Key, first) > 0))
            {
                Assert.True(Distance(one, other) >= 0.1, $"{first} and {second} are {Distance(one, other):0.000} apart");
            }
        }

        Assert.True(Distance(BlueprintLook.Command, BlueprintLook.ObjectReference) >= 0.2);
        Assert.True(Distance(BlueprintLook.Int, BlueprintLook.Enum) >= 0.2);
        Assert.Equal(BlueprintLook.Enum, BlueprintLook.ColourOf(new BlueprintPinType(BlueprintPinKind.Enum, "Space")));
        Assert.Equal(BlueprintLook.ObjectReference, BlueprintLook.ColourOf(new BlueprintPinType(BlueprintPinKind.Reference, nameof(AgentLabReferenceKind.Object))));
        Assert.Equal(BlueprintLook.SurfaceReference, BlueprintLook.ColourOf(new BlueprintPinType(BlueprintPinKind.Reference, nameof(AgentLabReferenceKind.CollisionSurface))));
        Assert.Equal(BlueprintLook.ParticleReference, BlueprintLook.ColourOf(new BlueprintPinType(BlueprintPinKind.Reference, nameof(AgentLabReferenceKind.ParticleSystem))));

        // OKLab, the eye's evenly spaced colours
        static double Distance(Avalonia.Media.Color one, Avalonia.Media.Color other)
        {
            var (l1, a1, b1) = OkLab(one);
            var (l2, a2, b2) = OkLab(other);
            return Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));
        }

        static (double L, double A, double B) OkLab(Avalonia.Media.Color colour)
        {
            var (r, g, b) = (Linear(colour.R), Linear(colour.G), Linear(colour.B));
            var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
            var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
            var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
            return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        }

        static double Contrast(Avalonia.Media.Color one, Avalonia.Media.Color other)
        {
            var (lighter, darker) = (Luminance(one), Luminance(other));
            if (lighter < darker)
            {
                (lighter, darker) = (darker, lighter);
            }

            return (lighter + 0.05) / (darker + 0.05);
        }

        static double Luminance(Avalonia.Media.Color colour) => 0.2126 * Linear(colour.R) + 0.7152 * Linear(colour.G) + 0.0722 * Linear(colour.B);

        static double Linear(byte channel)
        {
            var c = channel / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
    }

    // Typing in the code: a state typed in is a node more, a rename typed keeps the node (its view model) where it was, and what typing
    // renumbers keeps its place too (a command typed above another); undo and redo follow the history the same way
    [AvaloniaFact]
    public void TheNodesFollowTypingAndUndo()
    {
        var script = Guard();
        var (document, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        _editors.Show(editor, BehaviourEditorMode.Both);
        var canvas = editor.Blueprint!;
        var session = editor.Session!;
        var walk = Node(canvas, "state:Walk");
        var walkPlace = walk.Location;
        var nextKey = Node(canvas, "command:Idle/0/0");
        var nextKeyPlace = nextKey.Location;

        var added = script.Replace("   state Done() {\n   }\n", "   state Done() {\n   }\n\n\n   state Run() {\n   }\n");
        Type(document, added);
        WaitFor(() => canvas.StateNode("Run") != null);
        Assert.Same(walk, Node(canvas, "state:Walk"));
        document.History.CloseStep();

        var renamed = added.Replace("state Walk()", "state Stroll()").Replace("execute Walk", "execute Stroll");
        Type(document, renamed);
        WaitFor(() => canvas.StateNode("Stroll") != null);
        Assert.Same(walk, canvas.StateNode("Stroll"));
        Assert.Equal(walkPlace, walk.Location);
        Assert.Equal(walkPlace, new Point(session.Layout!.PositionOf("Stroll")!.Value.X, session.Layout.PositionOf("Stroll")!.Value.Y));
        Assert.Contains(canvas.Connections, wire => wire.To == walk.HeaderInput && wire.From.Node.Key == BlueprintNodeKey.State("Idle"));
        document.History.CloseStep();

        // A command typed above NextKey: NextKey is the body's second command now, its node where it was
        var typedAbove = renamed.Replace("         NextKey();\n         execute Stroll;", "         ClearTrail();\n         NextKey();\n         execute Stroll;");
        Type(document, typedAbove);
        WaitFor(() => canvas.NodeOf(BlueprintNodeKey.Command("Idle", 0, 1)) != null);
        Assert.Same(nextKey, Node(canvas, "command:Idle/0/1"));
        Assert.Equal(nextKeyPlace, nextKey.Location);
        Assert.Equal("ClearTrail", Node(canvas, "command:Idle/0/0").Title);

        document.History.Undo();
        Assert.Equal(renamed, session.Text);
        Assert.Same(nextKey, Node(canvas, "command:Idle/0/0"));
        Assert.Equal(nextKeyPlace, nextKey.Location);
        document.History.Undo();
        Assert.Equal(added, session.Text);
        Assert.Same(walk, Node(canvas, "state:Walk"));
        Assert.Equal(walkPlace, walk.Location);
        document.History.Redo();
        Assert.Same(walk, Node(canvas, "state:Stroll"));
    }

    // A state renamed from the code (F2 there: the session's RenameState) keeps its node, the same view model still picked, never drawn
    // anywhere else meanwhile; so does the undo of it
    [AvaloniaFact]
    public void AStateRenamedFromTheCodeKeepsItsNode()
    {
        var script = Guard();
        var (document, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        _editors.Show(editor, BehaviourEditorMode.Both);
        var canvas = editor.Blueprint!;
        var walk = Node(canvas, "state:Walk");
        var place = walk.Location;
        walk.IsSelected = true;
        var places = new List<Point>();
        walk.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BlueprintNodeViewModel.Location))
            {
                places.Add(walk.Location);
            }
        };

        editor.Session!.RenameState("Walk", "Stroll");
        Assert.Same(walk, canvas.StateNode("Stroll"));
        Assert.True(walk.IsSelected);
        Assert.Equal(place, walk.Location);
        Assert.Empty(places);

        document.History.Undo();
        Assert.Same(walk, canvas.StateNode("Walk"));
        Assert.Equal(place, walk.Location);
        Assert.Empty(places);
    }

    // A script that doesn't parse locks the blueprint on the last model that did: the banner says where it stopped, nothing can be dragged,
    // wired or typed, and Show in code shows the code with its caret at the error
    [AvaloniaFact]
    public void AScriptThatDoesntParseLocksTheBlueprint()
    {
        var (document, editor) = _editors.Open(Walk, BehaviourGraphData.LayoutOf(Walk));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint);
        var canvas = editor.Blueprint!;
        var broken = Walk.Replace("execute Walk;", "execute Walk");

        Type(document, broken);

        WaitFor(() => canvas.IsReadOnly);
        Assert.StartsWith("Line 6, column", canvas.Banner);
        Assert.EndsWith("The blueprint shows the script as it last parsed.", canvas.Banner);
        Assert.NotNull(canvas.StateNode("Walk"));
        WaitFor(() => view.Blueprint.Banner.IsVisible);
        Assert.All(Containers(view), container => Assert.False(container.IsDraggable));
        Assert.All(view.GetVisualDescendants().OfType<Connector>(), connector => Assert.False(connector.IsEnabled));
        Assert.All(view.GetVisualDescendants().OfType<PinEditor>(), pinEditor => Assert.False(pinEditor.IsEnabled));

        _editors.Click(view.Blueprint.ShowInCode);

        Assert.Equal(BehaviourEditorMode.Both, editor.Mode);
        var error = AgentLabScript.Parse(broken).Error!;
        WaitFor(() => view.CodeEditor is { } code && code.CaretOffset == error.Offset && code.TextArea.IsKeyboardFocusWithin);

        Type(document, Walk);
        WaitFor(() => !canvas.IsReadOnly);
        Assert.Null(canvas.Banner);
        Assert.All(Containers(view), container => Assert.True(container.IsDraggable));
        Assert.All(view.GetVisualDescendants().OfType<PinEditor>(), pinEditor => Assert.True(pinEditor.IsEnabled));
    }

    // What's wrong with a script that parses marks the node it's in and the pin or body: a command the game hasn't got, an execute to a state
    // there isn't, a child nothing has; what's in no node is the canvas's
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
        var idle = Node(canvas, "state:Idle");
        var unknown = Node(canvas, "command:Idle/0/1");

        WaitFor(() => unknown.HasErrors && idle.HasErrors && idle.Sections[0].HasErrors);
        Assert.False(Node(canvas, "command:Idle/0/0").HasErrors);
        Assert.Contains("NoSuchCommand", unknown.Problems);
        Assert.Contains("NoSuchCommand", unknown.TitleTip);
        Assert.Contains("Lost", idle.Sections[0].Problems);
        Assert.Contains("Lost", idle.Sections[0].Tip);
        Assert.Contains("COM_NOWHERE", idle.Problems);
        var child = idle.PinNamed(BlueprintGraph.Child)!;
        Assert.Null(child.Problems);
        Assert.Contains("Nowhere", Node(canvas, "const:Speed").Problems);
        WaitFor(() => Within<BlueprintNodeView>(view, unknown).GetVisualDescendants().OfType<Border>().Any(border => border.Classes.Contains("blueprintMark")
            && border.Classes.Contains("error")));
    }

    // Picking a node scrolls the code to it, the code's caret and focus staying where they are; the caret put in a command highlights it, and
    // put in a body its state and the body's section
    [AvaloniaFact]
    public void PickingScrollsTheCodeAndTheCaretHighlights()
    {
        var script = Largest(30);
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Both, 1200, 700);
        var canvas = editor.Blueprint!;
        WaitFor(() => view.CodeEditor is { } code && code.TextArea.TextView.VisualLinesValid);
        var code = view.CodeEditor!;
        var top = code.TextArea.TextView.VerticalOffset;
        var far = canvas.StateNode("State_29")!;

        canvas.SelectOnly([far]);

        var state = AgentLabScript.Parse(script).Behaviour!.FindState("State_29")!;
        var line = code.Document.GetLineByOffset(state.Span.Start).LineNumber;
        WaitFor(() => code.TextArea.TextView.VerticalOffset > top + 100 && code.TextArea.TextView.VisualLinesValid &&
                      code.TextArea.TextView.VisualLines[0].FirstDocumentLine.LineNumber <= line && line <= code.TextArea.TextView.VisualLines[^1].LastDocumentLine.LineNumber,
            "The code didn't scroll to the state picked");
        Assert.Equal(0, code.CaretOffset);
        Assert.False(code.TextArea.IsKeyboardFocusWithin);

        // The pick by a click on the node's title
        var near = canvas.StateNode("State_0")!;
        ShowArea(view, near.Bounds);
        _editors.ClickAt(_editors.NodePlace(view, near));
        Assert.True(near.IsSelected);
        WaitFor(() => code.TextArea.TextView.VerticalOffset < top + 50);

        var third = AgentLabScript.Parse(script).Behaviour!.FindState("State_2")!;
        code.CaretOffset = third.Bodies[1].Commands[0].Span.Start;
        var command = Node(canvas, "command:State_2/1/0");
        Assert.True(command.IsHighlighted);
        Assert.Equal(1, canvas.Nodes.Count(other => other.IsHighlighted));
        code.CaretOffset = third.Bodies[1].Execute!.Span.Start;
        var state2 = canvas.StateNode("State_2")!;
        Assert.True(state2.IsHighlighted);
        Assert.True(state2.Sections[1].IsHighlighted);
        Assert.False(state2.Sections[0].IsHighlighted);
        Assert.False(command.IsHighlighted);
        code.CaretOffset = 0;
        Assert.False(state2.IsHighlighted);
    }

    // Dragging a node writes its place into the layout once the drag ends, one step of the history, on the grid: with Ctrl held it goes where
    // it's let go of, and so it does with snapping off. Undo takes the node back
    [AvaloniaFact]
    public void ADraggedNodeIsOneLayoutStepOnTheGrid()
    {
        Preferences.SetPreference(UiPreferences.BlueprintSnap, true);
        var layout = BehaviourGraphData.LayoutOf(Walk);
        var (document, editor) = _editors.Open(Walk, layout);
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint);
        var canvas = editor.Blueprint!;
        var walk = canvas.StateNode("Walk")!;
        var from = walk.Location;
        Assert.True(canvas.Snaps);
        Assert.True(view.Blueprint.Snap.IsChecked);
        ShowArea(view, walk.Bounds);

        _editors.Drag(_editors.NodePlace(view, walk), _editors.NodePlace(view, walk) + new Vector(83, 61));

        Assert.NotEqual(from, walk.Location);
        Assert.Equal(0, walk.Location.X % BlueprintMetrics.GridSize);
        Assert.Equal(0, walk.Location.Y % BlueprintMetrics.GridSize);
        Assert.Equal(1, Steps(document.History));
        Assert.Equal("Moved Walk", document.History.Current.Description);
        Assert.Equal(BlueprintViewModel.Round(walk.Location), editor.Session!.Layout!.PositionOf("Walk"));
        Assert.Equal(Walk, editor.Session.Text);

        // Ctrl held: where it's let go of, by whole pixels
        var snapped = walk.Location;
        _editors.Drag(_editors.NodePlace(view, walk), _editors.NodePlace(view, walk) + new Vector(37, 23), RawInputModifiers.Control);
        Assert.NotEqual(snapped, walk.Location);
        Assert.False(walk.Location.X % BlueprintMetrics.GridSize == 0 && walk.Location.Y % BlueprintMetrics.GridSize == 0, $"{walk.Location} is on the grid");
        Assert.Equal(2, Steps(document.History));

        // Snapping off: the same
        _editors.Click(view.Blueprint.Snap);
        Assert.False(Preferences.GetPreference<bool>(UiPreferences.BlueprintSnap));
        var free = walk.Location;
        _editors.Drag(_editors.NodePlace(view, walk), _editors.NodePlace(view, walk) + new Vector(53, 41));
        Assert.NotEqual(free, walk.Location);
        Assert.False(walk.Location.X % BlueprintMetrics.GridSize == 0 && walk.Location.Y % BlueprintMetrics.GridSize == 0, $"{walk.Location} is on the grid");

        document.History.Undo();
        document.History.Undo();
        document.History.Undo();
        Assert.Equal(from, walk.Location);
        Assert.Equal(layout, editor.Session.Layout);
        Render();
        Assert.Equal(from, ContainerOf(view, walk).Location);
    }

    // Ctrl pressed or let go of during a drag switches its snapping: pressed halfway, the node goes on freely and lands where it's let go of;
    // let go of halfway, it lands on the grid
    [AvaloniaFact]
    public void CtrlSwitchesSnappingDuringADrag()
    {
        Preferences.SetPreference(UiPreferences.BlueprintSnap, true);
        var (_, editor) = _editors.Open(Walk, BehaviourGraphData.LayoutOf(Walk));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint);
        var walk = editor.Blueprint!.StateNode("Walk")!;
        ShowArea(view, walk.Bounds);

        DragSwitchingCtrl(_editors.NodePlace(view, walk), new Vector(40, 30), new Vector(77, 53), true);
        Assert.False(walk.Location.X % BlueprintMetrics.GridSize == 0 && walk.Location.Y % BlueprintMetrics.GridSize == 0, $"{walk.Location} is on the grid");

        // Pressed away from the last press, it's no double click typing the name over
        ShowArea(view, walk.Bounds);
        DragSwitchingCtrl(_editors.NodePlace(view, walk) + new Vector(40, 0), new Vector(36, 28), new Vector(91, 67), false);
        Assert.Equal(0, walk.Location.X % BlueprintMetrics.GridSize);
        Assert.Equal(0, walk.Location.Y % BlueprintMetrics.GridSize);

        // A drag from the place by the first move, Ctrl pressed (or let go of) and the second move, let go of there
        void DragSwitchingCtrl(Point from, Vector first, Vector second, bool pressing)
        {
            var window = _editors.Window;
            var before = pressing ? RawInputModifiers.None : RawInputModifiers.Control;
            var after = pressing ? RawInputModifiers.Control : RawInputModifiers.None;
            window.MouseMove(from, before);
            Render();
            window.MouseDown(from, MouseButton.Left, before);
            window.MouseMove(from + first, before);
            Render();
            if (pressing)
            {
                window.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft, null);
            }
            else
            {
                window.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
            }

            window.MouseMove(from + second, after);
            Render();
            window.MouseUp(from + second, MouseButton.Left, after);
            if (pressing)
            {
                window.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
            }

            Render();
        }
    }

    // The grid under the canvas: its lines every 16 units (darker every 128) follow the panning and the zoom, only those in view drawn, the
    // closest of them left out zoomed far out
    [AvaloniaFact]
    public void TheGridFollowsTheCanvas()
    {
        var (_, editor) = _editors.Open(Walk, BehaviourGraphData.LayoutOf(Walk));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1200, 900);
        var grid = view.Blueprint.GridLines;
        var canvas = view.Blueprint.Editor;
        WaitFor(() => grid.Drawn.Minor > 0);
        Assert.Equal(canvas.Bounds.Size, grid.Bounds.Size);
        Assert.Equal(canvas.ViewportLocation, grid.ViewportLocation);
        var (minor, major) = grid.Drawn;
        var lines = (grid.Bounds.Width + grid.Bounds.Height) / BlueprintMetrics.GridSize;
        Assert.InRange(minor + major, lines - 4, lines + 8);

        canvas.ViewportZoom = 0.25;
        WaitFor(() => grid.ViewportZoom == 0.25 && grid.Drawn.Minor == 0);
        Assert.True(grid.Drawn.Major > 0);

        canvas.ViewportZoom = 2;
        canvas.ViewportLocation = new Point(3000, -2000);
        WaitFor(() => grid.ViewportLocation == new Point(3000, -2000) && grid.ViewportZoom == 2);
        Render();
        Assert.InRange(grid.Drawn.Minor + grid.Drawn.Major, (grid.Bounds.Width + grid.Bounds.Height) / 32 - 4, (grid.Bounds.Width + grid.Bounds.Height) / 32 + 8);
    }

    // Showing the blueprint (its nodes and pins of every editor, a list open, frames, notes, a node's name typed over), switching modes and
    // locking it log no binding warnings
    [AvaloniaFact]
    public void TheBlueprintShowsWithoutBindingErrors()
    {
        var script = Everything();
        var layout = BehaviourGraphData.LayoutOf(script) with
        {
            Groups = [new BlueprintGroup("frame", "Patrol", -40, -60, 420, 320)],
            Comments = [new BlueprintComment("note", "Watch the gate", 900, 0, 220)]
        };
        var (document, editor) = _editors.Open(script, layout);
        var sink = Logger.Sink;
        var window = new Window { Width = 1600, Height = 1000 };
        var errors = new BindingErrors(window);
        Logger.Sink = errors;
        try
        {
            window.Content = new ContentControl { Content = editor };
            window.Show();
            var canvas = editor.Blueprint!;
            WaitFor(() => window.GetVisualDescendants().OfType<ItemContainer>().Count() == canvas.Items.Count);
            WaitFor(() => window.GetVisualDescendants().OfType<LazyNode>().All(node => node.IsMade));
            foreach (var node in canvas.Nodes.Where(node => node.Node.FoldedCount > 0).ToList())
            {
                canvas.SetUnfolded(node, true);
            }

            Render();
            var idle = canvas.StateNode("Idle")!;
            idle.StartRenaming();
            Render();
            idle.CancelRenaming();
            canvas.OpenReferenceChoices(idle.PinNamed(BlueprintGraph.Child)!);
            Render();
            canvas.CloseChoices();
            canvas.Frames[0].StartRenaming();
            canvas.Notes[0].StartEditing();
            Render();
            canvas.Notes[0].CancelEditing();
            canvas.Frames[0].CancelRenaming();
            editor.Mode = BehaviourEditorMode.Blueprint;
            Render();
            Type(document, document.PropertyGraph.Find("Root.AssetData.Graph")!.GetValue<string>()!.Replace("execute Walk;", "execute Walk"));
            WaitFor(() => editor.Blueprint!.IsReadOnly);
            Type(document, document.PropertyGraph.Find("Root.AssetData.Graph")!.GetValue<string>()!.Replace("execute Walk\n", "execute Walk;\n"));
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

    // A node's view is made once the canvas shows the node, the others a few at a time while the UI thread is idle: Nodify measures every
    // item. Until then a node is as big as the metrics make it, its pins' anchors where its connectors put them once it's made, and a node
    // moved meanwhile takes them along. Only the wires whose curves can reach what the canvas shows (or a quarter of the view past it) are
    // drawn, the others once the view comes near them: Nodify makes a control of every wire
    [AvaloniaFact]
    public void NodesAreMadeOnceTheCanvasShowsThem()
    {
        var script = Sized(59, 173, 28);
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.ShowFirstLayout(editor, BehaviourEditorMode.Blueprint);
        var canvas = editor.Blueprint!;
        var shown = new Rect(view.Blueprint.Editor.ViewportLocation, view.Blueprint.Editor.ViewportSize);
        var made = Nodes(view).Where(node => node.IsMade).Select(node => node.Node!).ToList();

        Assert.Equal(canvas.Nodes.Count, Nodes(view).Count());
        Assert.InRange(made.Count, 1, canvas.Nodes.Count / 3);
        Assert.All(canvas.Nodes, node => Assert.Equal(node.Bounds.Intersects(shown), made.Contains(node)));
        Assert.All(Nodes(view).Where(node => !node.IsMade), node => Assert.Equal(node.Node!.Size, node.Bounds.Size));
        var drawn = DrawnWires(view);
        Assert.InRange(drawn.Count, 1, canvas.Connections.Count / 3);
        Assert.Equal(ReachableWires(view), drawn);
        var farWire = canvas.Connections.First(wire => !drawn.Contains(wire));
        var estimated = Anchors(canvas);

        WaitFor(() => Nodes(view).All(node => node.IsMade));
        Assert.Equal(estimated, Anchors(canvas));

        var far = canvas.Nodes.Last(node => node.Kind == BlueprintNodeKind.State);
        view = _editors.ShowFirstLayout(editor, BehaviourEditorMode.Blueprint);
        Assert.False(Nodes(view).Single(node => node.Node == far).IsMade);
        far.Location += new Vector(48, 32);
        estimated = Anchors(canvas);
        WaitFor(() => Nodes(view).All(node => node.IsMade));
        Assert.Equal(estimated, Anchors(canvas));

        // A wire too far to be drawn is once the view comes to it
        Assert.DoesNotContain(farWire, DrawnWires(view));
        ShowArea(view, farWire.From.Node.Bounds);
        Assert.Contains(farWire, DrawnWires(view));
        Assert.Equal(ReachableWires(view), DrawnWires(view));

        // The wired pins' anchors, by their keys
        static Dictionary<string, Point> Anchors(BlueprintViewModel canvas) =>
            canvas.Nodes.SelectMany(node => node.Pins).Where(pin => pin.IsConnected).ToDictionary(pin => pin.Key.ToString(), pin => pin.Anchor);
    }

    // What Avalonia's compositor goes over every frame (every visual of the window, hidden ones too) stays what the canvas shows while it pans
    // across a graph of the game's largest size whose every node's view is made: a made view farther from what the canvas shows than half of
    // it around is taken out of the canvas, and put back before the canvas comes to it, the same view
    // The minimap draws its items again only when they change or their mapping does (the view left their area): moving the view within it only
    // moves the outline, drawing every item at every move of a pan was a third of what the pan allocated
    [AvaloniaFact]
    public void PanningMovesTheMinimapsOutlineAlone()
    {
        var script = Sized(59, 173, 28);
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;
        canvas.ShowsMinimap = true;
        var minimap = view.Blueprint.Minimap;
        var canvasView = view.Blueprint.Editor;
        var graph = canvas.Nodes.Select(node => node.Bounds).Aggregate((all, bounds) => all.Union(bounds));
        canvasView.ViewportLocation = new Point(graph.Center.X - canvasView.ViewportSize.Width / 2, graph.Center.Y - canvasView.ViewportSize.Height / 2);
        Render();
        var draws = minimap.ItemDraws;
        Assert.True(draws > 0, "The minimap drew nothing");
        for (var i = 0; i < 5; i++)
        {
            var outline = minimap.ShownOutline;
            canvasView.ViewportLocation += new Vector(40, 25);
            Render();
            Assert.NotEqual(outline, minimap.ShownOutline);
        }

        Assert.Equal(draws, minimap.ItemDraws);

        canvasView.ViewportLocation = new Point(graph.Right + 5000, graph.Bottom + 5000);
        Render();
        Assert.True(minimap.ItemDraws > draws, "The view leaving the items' area didn't draw them again at their new scale");
    }

    // The views the idle making made are collected once every one is made and the canvas is left alone: the Server GC TT Lab runs with promoted
    // them all at its next collection, a fifth of a second's pause in the middle of a pan. A pan going on puts it off
    [AvaloniaFact]
    public async Task TheViewsMadeWhileIdleAreCollectedWhileTheCanvasIsLeftAlone()
    {
        var script = Sized(59, 173, 28);
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var blueprint = view.Blueprint;
        WaitFor(() => Nodes(view).All(node => node.IsMade), "The idle making didn't make every view");

        // Held through a pan, nothing's collected. Waited for awaiting: a dispatcher timer only ticks while the dispatcher runs
        var place = _editors.EmptyPlace(view, 80, 60);
        _editors.Window.MouseMove(place);
        _editors.Window.MouseDown(place, MouseButton.Right);
        _editors.Window.MouseMove(place + new Vector(30, 20), RawInputModifiers.RightMouseButton);
        var held = Stopwatch.StartNew();
        while (held.Elapsed < TimeSpan.FromSeconds(2))
        {
            Render();
            await Task.Delay(20);
        }

        Assert.Equal(0, blueprint.Settles);

        _editors.Window.MouseUp(place + new Vector(30, 20), MouseButton.Right);
        var left = Stopwatch.StartNew();
        while (blueprint.Settles == 0)
        {
            Assert.True(left.Elapsed < TimeSpan.FromSeconds(10), "The views made while idle weren't collected once the canvas was left alone");
            Render();
            await Task.Delay(20);
        }

        Assert.Equal(1, blueprint.Settles);
    }

    [AvaloniaFact]
    public void MadeViewsFarFromWhatTheCanvasShowsLeaveIt()
    {
        var script = Sized(59, 173, 28);
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;
        var canvasView = view.Blueprint.Editor;
        var nodes = Nodes(view).ToList();
        Render();
        var made = nodes.ToDictionary(node => node.Node!, node => node.View!);
        // What the canvas had every view in it: its visuals but the views', and every view's
        var everyView = Visuals(canvasView) - nodes.Where(node => node.IsShown).Sum(node => Visuals(node.View!)) + made.Values.Sum(Visuals);

        var graph = canvas.Nodes.Select(node => node.Bounds).Aggregate((all, bounds) => all.Union(bounds));
        var size = canvasView.ViewportSize;
        var (most, mostShown, steps) = (0, 0, 0);
        for (var y = graph.Top - size.Height / 2; y < graph.Bottom; y += size.Height)
        {
            for (var x = graph.Left - size.Width / 2; x < graph.Right; x += size.Width)
            {
                canvasView.ViewportLocation = new Point(x, y);
                Render();
                steps++;
                var shown = new Rect(canvasView.ViewportLocation, canvasView.ViewportSize);
                var far = shown.Inflate(new Thickness(shown.Width / 2, shown.Height / 2));
                foreach (var node in nodes)
                {
                    var bounds = node.Node!.Bounds;
                    Assert.True(!bounds.Intersects(shown) || node.IsShown, $"{node.Node} is in view at {shown} but its view isn't in the canvas");
                    Assert.True(bounds.Intersects(far) || !node.IsShown, $"{node.Node} is far from {shown} but its view is in the canvas");
                }

                var visuals = Visuals(canvasView);
                Assert.Equal(visuals, CompositionVisuals(canvasView));
                most = Math.Max(most, visuals);
                mostShown = Math.Max(mostShown, nodes.Count(node => node.IsShown));
            }
        }

        output.WriteLine($"{steps} places: at most {mostShown} of {nodes.Count} views and {most} visuals in the canvas, {everyView} with every view in it");
        Assert.True(most < everyView / 2, $"The canvas had {most} visuals, {everyView} with every view in it");
        Assert.All(nodes, node => Assert.Same(made[node.Node!], node.View));
    }

    // A view out of the canvas keeps its wires at its pins: its connectors, which have no place in the canvas then, don't put its anchors at
    // its container's corner when a pin of it gets wired, an edit moving it (a move, its undo, arranging every node) moves them, and once it's
    // back its connectors put them where the metrics did
    [AvaloniaFact]
    public void AViewOutOfTheCanvasKeepsItsWiresAtItsPins()
    {
        var script = Sized(59, 173, 28);
        var (document, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;
        var packet = canvas.NodeOf(BlueprintNodeKey.Packet("ControlPacket_27"))!;
        ShowArea(view, canvas.StateNode("State_0")!.Bounds);
        var lazy = Nodes(view).Single(node => node.Node == packet);
        Assert.True(lazy is { IsMade: true, IsShown: false });

        // Its MoveSpeed made a const and wired to it
        var speed = packet.PinNamed(BlueprintGraph.DataPin("MoveSpeed"))!;
        Assert.False(speed.IsConnected);
        Assert.True(canvas.Apply(graph => BlueprintGraphEdits.MakeConstant(graph, speed.Key)));
        Render();
        Assert.True(speed.IsConnected);
        Assert.False(lazy.IsShown);
        Assert.Equal(Placed(packet), Anchors(packet));

        // Moved, the move undone, every node arranged anew
        var before = Anchors(packet);
        var to = new BlueprintPoint((int)packet.Location.X + 160, (int)packet.Location.Y + 64);
        Assert.True(canvas.Apply(graph => BlueprintGraphEdits.Move(graph, new Dictionary<BlueprintNodeKey, BlueprintPoint> { [packet.Key] = to })));
        Render();
        Assert.False(lazy.IsShown);
        Assert.Equal(before.ToDictionary(pair => pair.Key, pair => pair.Value + new Vector(160, 64)), Anchors(packet));
        Assert.Equal(Placed(packet), Anchors(packet));
        document.History.Undo();
        Render();
        Assert.Equal(before, Anchors(packet));
        Assert.True(canvas.Apply(BlueprintGraphEdits.AutoArrange));
        Render();
        Assert.False(lazy.IsShown);
        Assert.Equal(Placed(packet), Anchors(packet));
        Assert.All(Nodes(view).Where(node => node is { IsMade: true, IsShown: false }), node => Assert.Equal(Placed(node.Node!), Anchors(node.Node!)));

        // Back in the canvas, its connectors put its anchors where the metrics did
        var placed = Anchors(packet);
        ShowArea(view, packet.Bounds);
        WaitFor(() => lazy.IsShown);
        Render();
        Assert.Equal(placed, Anchors(packet));
        Assert.Contains(canvas.Connections, wire => wire.To == speed);

        // The wired pins' anchors as they are, and as the metrics put them
        static Dictionary<string, Point> Anchors(BlueprintNodeViewModel node) =>
            node.Pins.Where(pin => pin.IsConnected).ToDictionary(pin => pin.Key.ToString(), pin => pin.Anchor);

        static Dictionary<string, Point> Placed(BlueprintNodeViewModel node)
        {
            var anchors = Anchors(node);
            LazyNode.PlaceAnchors(node);
            var placed = Anchors(node);
            foreach (var pin in node.Pins.Where(pin => pin.IsConnected))
            {
                pin.PlaceAnchor(anchors[pin.Key.ToString()]);
            }

            return placed;
        }
    }

    // A view typed in stays in the canvas wherever it goes, with what's typed; once the focus left it, it's taken out when the canvas goes on
    [AvaloniaFact]
    public void AViewTypedInStaysInTheCanvasWhereverItGoes()
    {
        var script = Everything();
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;
        var canvasView = view.Blueprint.Editor;
        var animation = canvas.NodeOf(BlueprintNodeKey.Command("Idle", 1, 0))!;
        ShowArea(view, animation.Bounds);
        var lazy = Nodes(view).Single(node => node.Node == animation);
        var nodeView = lazy.View;
        var box = EditorOf(view, animation.PinNamed(BlueprintGraph.ArgumentPin(1))!).Box!;
        box.Focus();
        box.SelectAll();
        _editors.TypeKeys("0.75");

        canvasView.ViewportLocation += new Vector(20000, 12000);
        Render();
        Assert.True(lazy.IsShown);
        Assert.True(box.IsFocused);
        Assert.Equal("0.75", box.Text);

        view.Blueprint.Focus();
        canvasView.ViewportLocation += new Vector(16, 0);
        Render();
        Assert.False(box.IsFocused);
        Assert.False(lazy.IsShown);
        ShowArea(view, animation.Bounds);
        Assert.True(lazy.IsShown);
        Assert.Same(nodeView, lazy.View);
        Assert.Equal("0.75", box.Text);
    }

    // Putting a made view back in the canvas costs less than making it: made, templated and measured once, it's only measured and drawn again
    [AvaloniaFact]
    public void PuttingAViewBackCostsLessThanMakingIt()
    {
        var script = Sized(59, 173, 28);
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.ShowFirstLayout(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        RenderFirstFrame(view);
        var canvasView = view.Blueprint.Editor;
        var shown = new Rect(canvasView.ViewportLocation, canvasView.ViewportSize);
        var away = shown.Inflate(new Thickness(shown.Width / 2, shown.Height / 2));
        var far = Nodes(view).Where(node => !node.IsMade && !node.Node!.Bounds.Intersects(away)).Take(60).ToList();
        Assert.Equal(60, far.Count);

        var watch = Stopwatch.StartNew();
        foreach (var node in far)
        {
            node.Make();
        }

        RenderFirstFrame(view);
        var making = watch.Elapsed;
        Assert.All(far, node => Assert.True(node is { IsMade: true, IsShown: false }));

        watch.Restart();
        foreach (var node in far)
        {
            node.Show();
        }

        RenderFirstFrame(view);
        var putting = watch.Elapsed;
        Assert.All(far, node => Assert.False(node.IsShown));
        output.WriteLine($"Making 60 views {making.TotalMilliseconds:0} ms, putting them back {putting.TotalMilliseconds:0} ms");
        Assert.True(putting < making, $"Putting 60 views back took {putting.TotalMilliseconds} ms, making them {making.TotalMilliseconds} ms");
    }

    // The visuals under one, and what the compositor goes over under it: its composition visual's children, theirs and so on
    private static int Visuals(Visual visual) => 1 + visual.GetVisualDescendants().Count();

    private static int CompositionVisuals(Visual visual) => Count(ElementComposition.GetElementVisual(visual));

    private static int Count(CompositionVisual? visual) => 1 + (visual is CompositionContainerVisual container ? container.Children.Sum(Count) : 0);

    // Fit frames a graph of the game's largest size whole, zoomed out past Nodify's least zoom: the nodes coming into view then aren't made
    // at once but drawn as boxes until the UI thread is idle, and the grid draws a line every 1024 units
    [AvaloniaFact]
    public void FitFramesTheLargestGraphWhole()
    {
        var script = Sized(59, 173, 28);
        var (_, editor) = _editors.Open(script, BehaviourGraphData.LayoutOf(script));
        var view = _editors.ShowFirstLayout(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;
        var made = Nodes(view).Count(node => node.IsMade);

        canvas.FitCommand.Execute().Subscribe();
        RenderFirstFrame(view);
        var editorView = view.Blueprint.Editor;
        var shown = new Rect(editorView.ViewportLocation, editorView.ViewportSize);
        Assert.InRange(editorView.ViewportZoom, BlueprintCanvas.LeastZoom, 0.1);
        Assert.All(canvas.Nodes, node => Assert.True(shown.Contains(node.Bounds), $"{node} is out of view after Fit"));
        Assert.Equal(made, Nodes(view).Count(node => node.IsMade));
        Assert.True(view.Blueprint.GridLines.Drawn.Major > 0);
        Assert.Equal(canvas.Connections.Count, DrawnWires(view).Count);
        WaitFor(() => Nodes(view).All(node => node.IsMade));
    }

    // The game's largest graph's blueprint (59 states, 173 commands, 28 packets) shows warm within 500 ms and a median one's (5 states, 6
    // commands, a packet) within 150 ms (twice that in a Debug build, three times on CI's runners, which are slower and shared): the canvas's
    // view model made of the session's model (its graph, nodes, pins and wires), the canvas in a window, its first layout, which makes the
    // nodes the canvas shows and the wires that can reach it, and its first frame, the other nodes made once the UI thread is idle after it.
    // The best of three after a first, so the collections and the machine's other work one of them waits for don't count. And an edit's round
    // trip (the edit, the script set, its model, the graph shown) within 500 ms
    [AvaloniaFact]
    public void GraphsOfRetailSizesShowQuickly()
    {
#if DEBUG
        var slower = 2;
#else
        var slower = 1;
#endif
        if (Environment.GetEnvironmentVariable("CI") == "true")
        {
            slower *= 3;
        }

        var largest = Sized(59, 173, 28);
        var median = Sized(5, 6, 1);
        Measure(largest);
        Measure(median);
        var largestTime = Enumerable.Range(0, 3).Min(_ => Measure(largest));
        var medianTime = Enumerable.Range(0, 3).Min(_ => Measure(median));
        output.WriteLine($"Largest {largestTime.TotalMilliseconds:0} ms, median {medianTime.TotalMilliseconds:0} ms");
        Assert.True(largestTime < TimeSpan.FromMilliseconds(500 * slower), $"The largest graph took {largestTime.TotalMilliseconds} ms to show");
        Assert.True(medianTime < TimeSpan.FromMilliseconds(150 * slower), $"A median graph took {medianTime.TotalMilliseconds} ms to show");

        var (_, editor) = _editors.Open(largest, BehaviourGraphData.LayoutOf(largest));
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        var canvas = editor.Blueprint!;
        var state = canvas.StateNode("State_30")!;
        var watch = Stopwatch.StartNew();
        Assert.True(canvas.Apply(graph => BlueprintGraphEdits.AddCommand(graph, "ClearFocus", new BlueprintPoint(0, 0),
            graph.Node(state.Key)!.Sections[0].Pins.First(pin => pin.IsEmptySlot).Key)));
        Render();
        var edited = watch.Elapsed;
        output.WriteLine($"An edit's round trip {edited.TotalMilliseconds:0} ms");
        Assert.Same(state, canvas.StateNode("State_30"));
        Assert.True(edited < TimeSpan.FromMilliseconds(500 * slower), $"An edit's round trip took {edited.TotalMilliseconds} ms");
        Assert.Equal(canvas.Nodes.Count, Nodes(view).Count());

        // The canvas of the script's document opened in a window of its own, to its first frame
        TimeSpan Measure(string script)
        {
            var graph = _editors.AddGraph($"COM_SIZE_{Guid.NewGuid():N}"[..20], script, BehaviourGraphData.LayoutOf(script));
            var (_, opened) = _editors.Open(graph);
            _ = opened.Session;
            var watch = Stopwatch.StartNew();
            var blueprint = opened.Blueprint!;
            var window = new Window { Width = 1600, Height = 1000, Content = new BlueprintView { DataContext = blueprint } };
            try
            {
                window.Show();
                RenderFirstFrame((Control)window.Content);
                var time = watch.Elapsed;
                Assert.Equal(AgentLabScript.Parse(script).Behaviour!.States.Count, blueprint.Nodes.Count(node => node.Kind == BlueprintNodeKind.State));
                Assert.Contains(Nodes(window), node => node.IsMade);
                return time;
            }
            finally
            {
                window.Close();
            }
        }
    }
}
