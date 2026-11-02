using TT_Lab.Blueprints;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.Blueprints;

// A behaviour's blueprint of nodes: the nodes the script's elements are, the pins typed by the definitions, the wires the script makes, what
// fits where, the loose nodes the layout keeps, and every node's place
public sealed class BlueprintGraphTests
{
    private static readonly AgentLabScript Script = BlueprintScripts.Parse(BlueprintScripts.Graph);

    [Fact]
    public void TheScriptsElementsAreNodes()
    {
        var graph = BlueprintGraph.Of(Script);

        Assert.Equal(["behaviour", "assigner:0", "assigner:1", "const:SPEED", "const:COUNT", "packet:ControlPacket_1", "state:Idle", "condition:Idle/1",
                "command:Idle/1/0", "command:Idle/1/1", "state:Walk", "condition:Walk/0", "command:Walk/0/0", "command:Walk/0/1", "command:Walk/0/2", "state:Done"],
            graph.Nodes.Select(node => node.Key.ToString()));
        Assert.Equal(["TEST", "Assigner", "Assigner", "SPEED", "COUNT", "ControlPacket_1", "Idle", "IsCollidable", "DoAnimation", "NextKey", "Walk", "CounterValue",
            "SetKey", "TurnSenseOff", "NextKey", "Done"], graph.Nodes.Select(node => node.Title));
        Assert.All(graph.Nodes, node => Assert.Same(node, graph.Node(node.Key)));
        Assert.Equal("DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});",
            Script.Text.Substring(graph.Node(BlueprintNodeKey.Command("Idle", 1, 0))!.Span!.Value.Start, graph.Node(BlueprintNodeKey.Command("Idle", 1, 0))!.Span!.Value.Length));

        // Keys read back from their text
        Assert.All(graph.Nodes, node => Assert.Equal(node.Key, BlueprintNodeKey.Parse(node.Key.ToString())));
        Assert.Equal(BlueprintNodeKey.Command("State_1", 12, 3), BlueprintNodeKey.Parse("command:State_1/12/3"));
        Assert.Null(BlueprintNodeKey.Parse("command:Idle/x/3"));
        Assert.Null(BlueprintNodeKey.Parse("nothing:1"));
        Assert.Null(BlueprintNodeKey.Parse("state:"));

        // Nothing of a script that doesn't parse, or isn't a behaviour's
        Assert.Empty(BlueprintGraph.Of(BlueprintScripts.Parse("behaviour B { state A(")).Nodes);
        Assert.Empty(BlueprintGraph.Of(BlueprintScripts.Parse("NextKey();")).Nodes);
    }

    [Fact]
    public void EveryValueTheGameReadsIsAPinOfItsType()
    {
        var graph = BlueprintGraph.Of(Script);
        var animation = graph.Node(BlueprintNodeKey.Command("Idle", 1, 0))!;

        var pins = animation.Pins.ToDictionary(pin => pin.Key.Name);
        Assert.Equal((BlueprintPinDirection.Out, BlueprintPinType.Command), (pins["out"].Direction, pins["out"].Type));
        // A packed argument is its fields' pins, the ones the game reads
        Assert.Equal(["out", "arg:0.slotCount", "arg:0.joint", "arg:0.loops", "arg:0.blendTimeGiven", "arg:0.speedGiven", "arg:0.speedIsDuration", "arg:0.speedRandomGiven",
            "arg:0.startsPartWay", "arg:0.continues", "arg:0.backward", "arg:0.queuedAlways", "arg:0.shadowGiven", "arg:0.shadowSlot", "arg:1", "arg:2", "arg:3", "arg:4",
            "arg:5.slots0", "arg:5.slots1", "arg:5.slots2", "arg:5.slots3"], animation.Pins.Select(pin => pin.Key.Name));
        Assert.Equal(("slotCount", "flags", new BlueprintPinType(BlueprintPinKind.Int), BlueprintPinEditor.Number, "1"),
            (pins["arg:0.slotCount"].Label, pins["arg:0.slotCount"].Group, pins["arg:0.slotCount"].Type, pins["arg:0.slotCount"].Editor, pins["arg:0.slotCount"].Value));
        Assert.Equal((BlueprintPinType.Bool, BlueprintPinEditor.CheckBox, null), (pins["arg:0.loops"].Type, pins["arg:0.loops"].Editor, pins["arg:0.loops"].Value));
        Assert.Equal((new BlueprintPinType(BlueprintPinKind.Float), "0.2", AgentLabPropertyForm.Prop), (pins["arg:1"].Type, pins["arg:1"].Value, pins["arg:1"].Slot!.PropertyForm));
        Assert.Equal(ValueSite.OfField("Idle", 1, 0, 0, "slotCount"), pins["arg:0.slotCount"].Site);
        Assert.Equal(ValueSite.OfArgument("Idle", 1, 0, 2), pins["arg:2"].Site);

        // Folded: at what a new node has and wired to nothing; the const's pin, a value of its own and the structure's never
        Assert.Equal(["arg:0.joint", "arg:0.loops", "arg:0.speedGiven", "arg:0.speedIsDuration", "arg:0.speedRandomGiven", "arg:0.startsPartWay", "arg:0.continues",
                "arg:0.backward", "arg:0.queuedAlways", "arg:0.shadowGiven", "arg:0.shadowSlot", "arg:3", "arg:4", "arg:5.slots0", "arg:5.slots2", "arg:5.slots3"],
            animation.Pins.Where(pin => pin.IsFolded).Select(pin => pin.Key.Name));
        Assert.Equal(16, animation.FoldedCount);
        Assert.True(pins["arg:3"].IsDefault && !pins["arg:2"].IsDefault);
        var unfolded = BlueprintGraph.Of(Script, BlueprintLayout.Empty.WithUnfolded(animation.Key, true)).Node(animation.Key)!;
        Assert.True(unfolded.IsUnfolded);
        Assert.Equal(0, unfolded.FoldedCount);
        Assert.Equal(0, unfolded.KeptCount);

        // Kept shown by the canvas: shown, as tall as it takes, folding the node folds it
        var kept = BlueprintGraph.Of(Script, kept: new HashSet<BlueprintPinKey> { new(animation.Key, "arg:3") }).Node(animation.Key)!;
        Assert.Equal((false, true), (kept.AllPins.Single(pin => pin.Key.Name == "arg:3").IsFolded, kept.AllPins.Single(pin => pin.Key.Name == "arg:3").IsKept));
        Assert.Equal((15, 1), (kept.FoldedCount, kept.KeptCount));
        Assert.Equal(BlueprintMetrics.Height(animation) + BlueprintMetrics.PinRowHeight, kept.Height);
        Assert.False(animation.AllPins.Any(pin => pin.IsKept));

        var sense = graph.Node(BlueprintNodeKey.Command("Walk", 0, 1))!.Pins.Single(pin => pin.Key.Name == "arg:0");
        Assert.Equal((new BlueprintPinType(BlueprintPinKind.Hex), BlueprintPinEditor.Hex, "0x00000004"), (sense.Type, sense.Editor, sense.Value));

        var counter = graph.Node(BlueprintNodeKey.Condition("Walk", 0))!;
        Assert.Equal(["out", "parameter"], counter.Pins.Select(pin => pin.Key.Name));
        Assert.Equal(("counter", new BlueprintPinType(BlueprintPinKind.Int), "COUNT", true), (counter.Pins[1].Label, counter.Pins[1].Type, counter.Pins[1].Value, counter.Pins[1].TakesConstants));
        Assert.Single(graph.Node(BlueprintNodeKey.Condition("Idle", 1))!.Pins);

        var packet = graph.Node(BlueprintNodeKey.Packet("ControlPacket_1"))!;
        Assert.Equal(1 + 19 + 23, packet.Pins.Count);
        var space = packet.Pins.Single(pin => pin.Key.Name == "setting:Space");
        Assert.Equal((new BlueprintPinType(BlueprintPinKind.Enum, "Space"), BlueprintPinEditor.Choices, null, true, true),
            (space.Type, space.Editor, space.Value, space.IsFolded, space.TakesConstants));
        Assert.Contains("CURRENT_SPACE", space.Choices);
        var moveSpeed = packet.Pins.Single(pin => pin.Key.Name == "data:MoveSpeed");
        Assert.Equal(("2.5", false, AgentLabPropertyForm.InstanceFloat), (moveSpeed.Value, moveSpeed.IsFolded, moveSpeed.Slot!.PropertyForm));
        Assert.Equal(41, packet.FoldedCount);

        var global = graph.Node(BlueprintNodeKey.Assigner(1))!;
        Assert.Equal(["out", "AssignType", "RefListIndex"], global.Pins.Select(pin => pin.Key.Name));
        Assert.Equal(("GLOBAL_AGENT", true, "3", false), (global.Pins[1].Value, global.Pins[1].TakesConstants, global.Pins[2].Value, global.Pins[2].IsGrayed));
        Assert.True(graph.Node(BlueprintNodeKey.Assigner(0))!.Pins[2].IsGrayed);

        var speed = graph.Node(BlueprintNodeKey.Const("SPEED"))!;
        Assert.Equal((new BlueprintPinType(BlueprintPinKind.Float), "2.5", int.MaxValue), (speed.Pins[1].Type, speed.Pins[0].Value, speed.Pins[1].MostWires));
        Assert.False(speed.Pins[0].TakesConstants);
    }

    // RefListIndex is read only for a GLOBAL_AGENT assigner, a const of GLOBAL_AGENT (through another const too) one, a loose assigner's too
    [Fact]
    public void RefListIndexIsGreyedByTheTypeTheAssignerHas()
    {
        var text = BlueprintScripts.Graph.Replace("   const COUNT = 3;\n", "   const COUNT = 3;\n   const WHO = GLOBAL_AGENT;\n   const SAME = WHO;\n   const ME_TOO = ME;\n")
            .Replace("         AssignType = GLOBAL_AGENT;\n", "         AssignType = SAME;\n");
        var layout = BlueprintLayout.Empty
            .WithLoose(new BlueprintLooseNode("c0ffee01", BlueprintNodeKind.Assigner, "assigner = {\n   AssignType = WHO;\n   RefListIndex = 2;\n}", 500, 200))
            .WithLoose(new BlueprintLooseNode("c0ffee02", BlueprintNodeKind.Assigner, "assigner = {\n   AssignType = ME_TOO;\n   RefListIndex = 2;\n}", 700, 200));
        var graph = BlueprintGraph.Of(BlueprintScripts.Parse(text), layout);

        bool Greyed(BlueprintNodeKey key) => graph.Node(key)!.Pins.Single(pin => pin.Key.Name == BlueprintGraph.RefListIndex).IsGrayed;
        Assert.False(Greyed(BlueprintNodeKey.Assigner(1)));
        Assert.True(Greyed(BlueprintNodeKey.Assigner(0)));
        Assert.False(Greyed(BlueprintNodeKey.Loose("c0ffee01")));
        Assert.True(Greyed(BlueprintNodeKey.Loose("c0ffee02")));

        // A const made of a GLOBAL_AGENT assigner's type leaves its RefListIndex read
        var plain = BlueprintGraph.Of(Script);
        var made = BlueprintGraphEdits.MakeConstant(plain, new BlueprintPinKey(BlueprintNodeKey.Assigner(1), BlueprintGraph.AssignType)).GraphAfter(plain);
        Assert.False(made.Node(BlueprintNodeKey.Assigner(1))!.Pins.Single(pin => pin.Key.Name == BlueprintGraph.RefListIndex).IsGrayed);
    }

    [Fact]
    public void AStateIsItsPinsAndABodyItsSection()
    {
        var graph = BlueprintGraph.Of(Script);
        var idle = graph.Node(BlueprintNodeKey.State("Idle"))!;

        Assert.Equal(["in", "packet", "child", "slot", "interrupting"], idle.Pins.Select(pin => pin.Key.Name));
        Assert.Equal(("true", false), (idle.Pins[4].Value, idle.Pins[4].IsFolded));
        Assert.True(idle.Pins[2].IsFolded && idle.Pins[3].IsFolded);
        Assert.Equal([BodyKind.Completion, BodyKind.If, BodyKind.Else], idle.Sections.Select(section => section.Kind));
        Assert.Equal(["completion", "if", "else"], idle.Sections.Select(section => section.Title));
        // The completion body has no condition's pin, only the first body can run on completion
        Assert.Equal(["section:0/completion", "section:0/threshold", "section:0/window", "section:0/weight", "section:0/restart", "section:0/command:0", "section:0/next"],
            idle.Sections[0].Pins.Select(pin => pin.Key.Name));
        Assert.Equal(["section:1/condition", "section:1/comparison", "section:1/threshold", "section:1/window", "section:1/weight", "section:1/restart",
            "section:1/command:0", "section:1/command:1", "section:1/command:2", "section:1/next"], idle.Sections[1].Pins.Select(pin => pin.Key.Name));
        Assert.Equal(["section:2/condition", "section:2/threshold", "section:2/window", "section:2/weight", "section:2/restart", "section:2/command:0", "section:2/next"],
            idle.Sections[2].Pins.Select(pin => pin.Key.Name));
        var window = idle.Sections[2].Pins.Single(pin => pin.Key.Name == "section:2/window");
        Assert.Equal(("0.2", false), (window.Value, window.IsFolded));
        Assert.True(idle.Sections[2].Pins.Single(pin => pin.Key.Name == "section:2/weight").IsGrayed);
        // A completion body's values the game never reads, kept where they're written
        var completion = idle.Sections[0].Pins.Where(pin => pin.Key.Name is "section:0/threshold" or "section:0/window" or "section:0/weight").ToList();
        Assert.Equal(3, completion.Count);
        Assert.All(completion, pin => Assert.Equal("The game never reads a completion body's threshold, window or weight", pin.WhyGrayed));
        Assert.Equal("0.2", idle.Sections[2].Pins.Single(pin => pin.Key.Name == "section:2/window").Value);
        Assert.False(idle.Sections[1].Pins.Single(pin => pin.Key.Name == "section:1/threshold").IsGrayed);
        var written = BlueprintGraph.Of(BlueprintScripts.Parse(BlueprintScripts.Graph.Replace("      completion {\n", "      completion {\n         window = 0.3;\n")))
            .Node(BlueprintNodeKey.State("Idle"))!.Sections[0].Pins.Single(pin => pin.Key.Name == "section:0/window");
        Assert.Equal(("0.3", true), (written.Value, written.IsGrayed));
        Assert.True(idle.Sections[1].Pins.Single(pin => pin.Key.Name == "section:1/threshold").IsFolded);

        // A list of commands is numbered from 1 with an empty pin at its end
        var commands = idle.Sections[1].Pins.Where(pin => pin.Type == BlueprintPinType.Command).ToList();
        Assert.Equal(["1", "2", "3"], commands.Select(pin => pin.Label));
        Assert.Equal([0, 1, -1], commands.Select(pin => pin.Element));
        Assert.Equal([0, 1, 2], commands.Select(pin => pin.InsertAt));
        Assert.True(commands[2].IsEmptySlot);

        var walk = graph.Node(BlueprintNodeKey.State("Walk"))!;
        var comparison = walk.Sections[0].Pins.Single(pin => pin.Key.Name == "section:0/comparison");
        Assert.Equal(("<", false, BlueprintPinEditor.Choices), (comparison.Value, comparison.IsFolded, comparison.Editor));
        Assert.Equal(["section:0/condition", "section:0/completion", "section:0/comparison"], walk.Sections[0].Pins.Take(3).Select(pin => pin.Key.Name));
        Assert.Empty(graph.Node(BlueprintNodeKey.State("Done"))!.Sections);

        var behaviour = graph.Node(BlueprintNodeKey.Behaviour)!;
        Assert.Equal(["start", "priority", "graphPriority", "starter", "assigner:0", "assigner:1", "assigner:2"], behaviour.Pins.Select(pin => pin.Key.Name));
        Assert.Equal(("1", "true", false), (behaviour.Pins[1].Value, behaviour.Pins[3].Value, behaviour.Pins[3].IsFolded));
        Assert.True(behaviour.Pins[2].IsFolded);
    }

    [Fact]
    public void TheScriptsWiresAreTheGraphs()
    {
        var graph = BlueprintGraph.Of(Script);

        Assert.Equal(new[]
        {
            "assigner:0#out -> behaviour#assigner:0", "assigner:1#out -> behaviour#assigner:1",
            "condition:Idle/1#out -> state:Idle#section:1/condition", "command:Idle/1/0#out -> state:Idle#section:1/command:0",
            "command:Idle/1/1#out -> state:Idle#section:1/command:1", "packet:ControlPacket_1#out -> state:Walk#packet", "state:Idle#section:0/next -> state:Walk#in",
            "state:Idle#section:1/next -> state:Walk#in", "state:Idle#section:2/next -> state:Idle#in", "condition:Walk/0#out -> state:Walk#section:0/condition",
            "command:Walk/0/0#out -> state:Walk#section:0/command:0", "command:Walk/0/1#out -> state:Walk#section:0/command:1",
            "command:Walk/0/2#out -> state:Walk#section:0/command:2", "state:Walk#section:0/next -> state:Idle#in", "behaviour#start -> state:Idle#in",
            "const:SPEED#out -> command:Idle/1/0#arg:2", "const:COUNT#out -> condition:Walk/0#parameter"
        }.Order(), graph.Wires.Select(wire => $"{wire.From} -> {wire.To}").Order());
        Assert.Equal(2, graph.WiresOf(new BlueprintPinKey(BlueprintNodeKey.State("Walk"), "in")).Count);
        Assert.Empty(graph.WiresOf(new BlueprintPinKey(BlueprintNodeKey.State("Done"), "in")));

        // Gaps put empty pins into a list, its elements after them a place later
        var gapped = BlueprintGraph.Of(Script, null, [new BlueprintGap("Idle", 1, 1), BlueprintGap.OfAssigners(0)]);
        var commands = gapped.Node(BlueprintNodeKey.State("Idle"))!.Sections[1].Pins.Where(pin => pin.Type == BlueprintPinType.Command).ToList();
        Assert.Equal([0, -1, 1, -1], commands.Select(pin => pin.Element));
        Assert.Equal([0, 1, 1, 2], commands.Select(pin => pin.InsertAt));
        Assert.Contains(gapped.Wires, wire => wire.From.Node == BlueprintNodeKey.Command("Idle", 1, 1) && wire.To.Name == "section:1/command:2");
        Assert.Contains(gapped.Wires, wire => wire.From.Node == BlueprintNodeKey.Assigner(0) && wire.To.Name == "assigner:1");
    }

    [Fact]
    public void WiresGoOnlyBetweenPinsOfOneType()
    {
        var graph = BlueprintGraph.Of(Script);
        var animation = BlueprintNodeKey.Command("Idle", 1, 0);
        BlueprintPinKey Pin(BlueprintNodeKey node, string name) => new(node, name);

        Assert.Null(graph.CanWire(Pin(BlueprintNodeKey.Const("SPEED"), "out"), Pin(animation, "arg:1")));
        // Either way round
        Assert.Null(graph.CanWire(Pin(animation, "arg:3"), Pin(BlueprintNodeKey.Const("SPEED"), "out")));
        Assert.Null(graph.CanWire(Pin(BlueprintNodeKey.Const("COUNT"), "out"), Pin(animation, "arg:0.slotCount")));
        Assert.Null(graph.CanWire(Pin(animation, "out"), Pin(BlueprintNodeKey.State("Walk"), "section:0/command:3")));
        Assert.Null(graph.CanWire(Pin(BlueprintNodeKey.State("Idle"), "section:1/next"), Pin(BlueprintNodeKey.State("Done"), "in")));
        Assert.Null(graph.CanWire(Pin(BlueprintNodeKey.State("Idle"), "section:1/next"), Pin(BlueprintNodeKey.State("Idle"), "in")));
        Assert.Null(graph.CanWire(Pin(BlueprintNodeKey.Packet("ControlPacket_1"), "out"), Pin(BlueprintNodeKey.State("Done"), "packet")));
        Assert.Null(graph.CanWire(Pin(BlueprintNodeKey.Condition("Walk", 0), "out"), Pin(BlueprintNodeKey.State("Idle"), "section:2/condition")));
        Assert.Null(graph.CanWire(Pin(BlueprintNodeKey.Assigner(1), "out"), Pin(BlueprintNodeKey.Behaviour, "assigner:0")));

        Assert.Equal("COUNT is an integer, blendTime takes a float", graph.CanWire(Pin(BlueprintNodeKey.Const("COUNT"), "out"), Pin(animation, "arg:1")));
        Assert.Equal("COUNT is an integer, Space takes a value of Space", graph.CanWire(Pin(BlueprintNodeKey.Const("COUNT"), "out"),
            Pin(BlueprintNodeKey.Packet("ControlPacket_1"), "setting:Space")));
        Assert.Equal("COUNT is an integer, Assign type takes a value of AssignType", graph.CanWire(Pin(BlueprintNodeKey.Const("COUNT"), "out"),
            Pin(BlueprintNodeKey.Assigner(0), "AssignType")));
        Assert.Contains("switch", graph.CanWire(Pin(BlueprintNodeKey.Const("COUNT"), "out"), Pin(BlueprintNodeKey.State("Idle"), "interrupting")));
        Assert.Equal("a condition doesn't take a command", graph.CanWire(Pin(animation, "out"), Pin(BlueprintNodeKey.State("Idle"), "section:2/condition")));
        Assert.Equal("Two inputs don't wire together", graph.CanWire(Pin(animation, "arg:1"), Pin(animation, "arg:2")));
        Assert.Equal("Two outputs don't wire together", graph.CanWire(Pin(animation, "out"), Pin(BlueprintNodeKey.Const("SPEED"), "out")));
        Assert.Equal("a float doesn't take a condition", graph.CanWire(Pin(BlueprintNodeKey.Condition("Walk", 0), "out"), Pin(animation, "arg:1")));
        Assert.Equal("The blueprint has no such pin", graph.CanWire(Pin(animation, "arg:9"), Pin(BlueprintNodeKey.Const("SPEED"), "out")));
        Assert.Contains("typed on it", graph.CanWire(Pin(BlueprintNodeKey.Const("SPEED"), "out"), Pin(BlueprintNodeKey.Const("COUNT"), "value")));
    }

    [Fact]
    public void LooseNodesAreTheLayoutsWithPinsOfTheirOwnScripts()
    {
        var layout = BlueprintLayout.Empty
            .WithLoose(new BlueprintLooseNode("c0ffee01", BlueprintNodeKind.Command, "NowMoveForwards(SPEED);", 100, 200))
            .WithLoose(new BlueprintLooseNode("c0ffee02", BlueprintNodeKind.Condition, "CounterValue(COUNT)", 300, 200, true))
            .WithLoose(new BlueprintLooseNode("c0ffee03", BlueprintNodeKind.Assigner, "assigner = {\n   AssignType = HUMAN_PLAYER;\n}", 500, 200))
            .WithLoose(new BlueprintLooseNode("c0ffee04", BlueprintNodeKind.Command, "NextKey(", 700, 200));

        var graph = BlueprintGraph.Of(Script, layout);

        var command = graph.Node(BlueprintNodeKey.Loose("c0ffee01"))!;
        Assert.Equal((BlueprintNodeKind.Command, "NowMoveForwards", true, null, new BlueprintPoint(100, 200), true),
            (command.Kind, command.Title, command.IsLoose, command.Problem, command.Place, command.HasOwnPlace));
        Assert.Equal(["out", "arg:0"], command.Pins.Select(pin => pin.Key.Name));
        Assert.Equal(ValueSite.OfArgument(BlueprintGraph.LooseState, 0, 0, 0), command.Pins[1].Site);
        Assert.Contains(graph.Wires, wire => wire.From == new BlueprintPinKey(BlueprintNodeKey.Const("SPEED"), "out") && wire.To == command.Pins[1].Key);
        Assert.Empty(graph.WiresOf(command.Pins[0].Key));
        Assert.Equal("NowMoveForwards(SPEED);", command.Script!.Text.Substring(command.Span!.Value.Start, command.Span.Value.Length));

        var condition = graph.Node(BlueprintNodeKey.Loose("c0ffee02"))!;
        Assert.Equal(("CounterValue", true, "COUNT"), (condition.Title, condition.IsUnfolded, condition.Pins[1].Value));
        var assigner = graph.Node(BlueprintNodeKey.Loose("c0ffee03"))!;
        Assert.Equal((BlueprintNodeKind.Assigner, "HUMAN_PLAYER"), (assigner.Kind, assigner.Pins[1].Value));
        var broken = graph.Node(BlueprintNodeKey.Loose("c0ffee04"))!;
        Assert.NotNull(broken.Problem);
        Assert.Equal(["out"], broken.Pins.Select(pin => pin.Key.Name));
        Assert.StartsWith("The node doesn't read", graph.CanWire(broken.Pins[0].Key, new BlueprintPinKey(BlueprintNodeKey.State("Walk"), "section:0/command:0")));
        Assert.Null(graph.CanWire(command.Pins[0].Key, new BlueprintPinKey(BlueprintNodeKey.State("Walk"), "section:0/command:0")));
    }

    [Fact]
    public void EveryNodeHasAPlaceAndASize()
    {
        var graph = BlueprintGraph.Of(Script);

        Assert.All(graph.Nodes, node =>
        {
            Assert.False(node.HasOwnPlace);
            Assert.Equal(BlueprintMetrics.Width(node), node.Width);
            Assert.Equal(BlueprintMetrics.Height(node), node.Height);
            Assert.Equal(0, node.Height % 8);
            Assert.Equal(BlueprintMetrics.Snap(node.Place), node.Place);
        });
        AssertNoOverlaps(graph);
        Assert.Equal(new BlueprintPoint(0, 0), graph.Node(BlueprintNodeKey.Behaviour)!.Place);
        var placed = graph.PlacedLayout();
        Assert.Equal(graph.Nodes.Count, placed.States.Count + placed.Nodes.Count);
        Assert.Equal(graph.Nodes.Select(node => node.Place), graph.Nodes.Select(node => placed.PositionOf(node.Key)!.Value));

        // A node's height goes by the pins it shows
        var animation = graph.Node(BlueprintNodeKey.Command("Idle", 1, 0))!;
        var shown = animation.Pins.Count(pin => !pin.IsFolded && pin.Key.Name != "out");
        Assert.Equal(2 * BlueprintMetrics.NodePadding + BlueprintMetrics.NodeHeaderHeight + shown * BlueprintMetrics.PinRowHeight + 2 * BlueprintMetrics.GroupRowHeight +
                     BlueprintMetrics.MoreRowHeight, animation.Height);
        Assert.Equal(BlueprintMetrics.NodePadding + BlueprintMetrics.NodeHeaderHeight / 2, BlueprintMetrics.PinOffset(animation, new BlueprintPinKey(animation.Key, "out")));
        Assert.Equal(BlueprintMetrics.NodePadding + BlueprintMetrics.NodeHeaderHeight + BlueprintMetrics.GroupRowHeight + BlueprintMetrics.PinRowHeight / 2,
            BlueprintMetrics.PinOffset(animation, new BlueprintPinKey(animation.Key, "arg:0.slotCount")));
        Assert.Null(BlueprintMetrics.PinOffset(animation, new BlueprintPinKey(animation.Key, "arg:3")));
    }

    // MSAGL lays the behaviour's and the states' clusters out left to right: each state's conditions and commands in a column on its left
    // under its packets, whose right edges are a column's gap left of it (their wires run right into its Control packet pin), consts next to
    // their first use, the assigners left of the behaviour; nothing overlaps, everything on the grid, the same every time
    [Fact]
    public void AutoArrangeLaysTheClustersOut()
    {
        var graph = BlueprintGraph.Of(Script);
        var arranged = BlueprintAutoLayout.Arrange(graph);
        BlueprintPoint At(BlueprintNodeKey key) => arranged[key];

        Assert.Equal(graph.Nodes.Select(node => node.Key.ToString()).Order(), arranged.Keys.Select(key => key.ToString()).Order());
        Assert.Equal(new BlueprintPoint(0, 0), At(BlueprintNodeKey.Behaviour));
        Assert.True(At(BlueprintNodeKey.Assigner(0)).X < 0 && At(BlueprintNodeKey.Assigner(1)).X == At(BlueprintNodeKey.Assigner(0)).X);
        Assert.True(At(BlueprintNodeKey.Assigner(1)).Y > At(BlueprintNodeKey.Assigner(0)).Y);
        var idle = At(BlueprintNodeKey.State("Idle"));
        Assert.True(idle.X > 0);
        Assert.True(At(BlueprintNodeKey.Command("Idle", 1, 0)).X < idle.X && At(BlueprintNodeKey.Condition("Idle", 1)).X == At(BlueprintNodeKey.Command("Idle", 1, 0)).X);
        Assert.True(At(BlueprintNodeKey.Condition("Idle", 1)).Y < At(BlueprintNodeKey.Command("Idle", 1, 0)).Y &&
                    At(BlueprintNodeKey.Command("Idle", 1, 0)).Y < At(BlueprintNodeKey.Command("Idle", 1, 1)).Y);
        var walk = At(BlueprintNodeKey.State("Walk"));
        Assert.True(walk.X > idle.X);
        var packet = At(BlueprintNodeKey.Packet("ControlPacket_1"));
        Assert.Equal(walk.X - BlueprintMetrics.ColumnGap, packet.X + BlueprintMetrics.Width(BlueprintNodeKind.Packet));
        Assert.Equal(walk.Y, packet.Y);
        Assert.True(packet.Y < At(BlueprintNodeKey.Condition("Walk", 0)).Y);
        // SPEED's first use is in Idle's column, COUNT's in Walk's
        Assert.True(At(BlueprintNodeKey.Const("SPEED")).X < At(BlueprintNodeKey.Command("Idle", 1, 0)).X && At(BlueprintNodeKey.Const("SPEED")).X > 0);
        Assert.True(At(BlueprintNodeKey.Const("COUNT")).X < At(BlueprintNodeKey.Condition("Walk", 0)).X && At(BlueprintNodeKey.Const("COUNT")).X > idle.X);
        Assert.Equal(BlueprintLayoutFile.ToText(BlueprintAutoLayout.Layout(graph)), BlueprintLayoutFile.ToText(BlueprintAutoLayout.Layout(BlueprintGraph.Of(Script))));

        var random = new Random(5);
        for (var i = 0; i < 60; i++)
        {
            var text = BlueprintScripts.Random(random);
            var randomGraph = BlueprintGraph.Of(BlueprintScripts.Parse(text));
            Assert.All(randomGraph.Nodes, node => Assert.Equal(BlueprintMetrics.Snap(node.Place), node.Place));
            AssertNoOverlaps(randomGraph);
            Assert.Equal(BlueprintLayoutFile.ToText(BlueprintAutoLayout.Layout(randomGraph)),
                BlueprintLayoutFile.ToText(BlueprintAutoLayout.Layout(BlueprintGraph.Of(BlueprintScripts.Parse(text)))));
        }
    }

    // A PAL disc has 1,841 graphs, each laid out while it's unpacked, and Auto-arrange lays out the largest one, 59 states, while the user
    // waits: what the cards' arrangement took (BlueprintLayoutTests.GraphsOfRetailSizesAreLaidOutQuickly), the nodes read with the definitions
    [Fact]
    public void GraphsOfRetailSizesAreLaidOutQuickly()
    {
        var random = new Random(3);
        var scripts = Enumerable.Range(0, 1841).Select(_ => BlueprintScripts.Random(random)).ToList();
        var largest = BlueprintScripts.Random(new Random(4), 59);
        BehaviourGraphDataLayout(largest);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var laid = BehaviourGraphDataLayout(largest);
        var largestTime = watch.Elapsed;
        watch.Restart();
        foreach (var script in scripts)
        {
            BehaviourGraphDataLayout(script);
        }

        var allTime = watch.Elapsed;
        Assert.Equal(59, laid.States.Count);
        Assert.True(largestTime < TimeSpan.FromSeconds(1), $"59 states took {largestTime}");
        Assert.True(allTime < TimeSpan.FromSeconds(30), $"{scripts.Count} graphs took {allTime}");

        // Its graph made again for a model of its script, as the canvas does for every edit: a fraction of the 500 ms it opens in
        var parsed = BlueprintScripts.Parse(largest);
        BlueprintGraph.Of(parsed, laid);
        watch.Restart();
        var graph = BlueprintGraph.Of(parsed, laid);
        var graphTime = watch.Elapsed;
        Assert.True(graph.Nodes.Count(node => node.Kind == BlueprintNodeKind.Command) > 150);
        Assert.True(graphTime < TimeSpan.FromMilliseconds(100), $"The graph of 59 states took {graphTime}");

        static BlueprintLayout BehaviourGraphDataLayout(string script) => TT_Lab.AssetData.Code.Behaviour.BehaviourGraphData.LayoutOf(script, BlueprintScripts.Definitions);
    }

    // A layout's places stay; what has none goes where the arrangement has it from what it's laid out by, a column's node from its state,
    // a missing state next to its neighbours, all of it down past what's in its way
    [Fact]
    public void WhatHasNoPlaceGoesNextToWhatItsLaidOutBy()
    {
        var arranged = BlueprintGraph.Of(Script).PlacedLayout();
        var walkKey = BlueprintNodeKey.State("Walk");
        var moved = arranged.WithPosition(walkKey, new BlueprintPoint(4000, 3008)).WithoutPosition(BlueprintNodeKey.Command("Walk", 0, 1))
            .WithoutPosition(BlueprintNodeKey.Packet("ControlPacket_1"));

        var graph = BlueprintGraph.Of(Script, moved);

        var walk = graph.Node(walkKey)!;
        Assert.True(walk.HasOwnPlace);
        var command = graph.Node(BlueprintNodeKey.Command("Walk", 0, 1))!;
        Assert.False(command.HasOwnPlace);
        var was = arranged.PositionOf(BlueprintNodeKey.Command("Walk", 0, 1))!.Value;
        var wasWalk = arranged.PositionOf(walkKey)!.Value;
        Assert.Equal(new BlueprintPoint(4000 + was.X - wasWalk.X, 3008 + was.Y - wasWalk.Y), command.Place);
        var wasPacket = arranged.PositionOf(BlueprintNodeKey.Packet("ControlPacket_1"))!.Value;
        Assert.Equal(new BlueprintPoint(4000 + wasPacket.X - wasWalk.X, 3008 + wasPacket.Y - wasWalk.Y), graph.Node(BlueprintNodeKey.Packet("ControlPacket_1"))!.Place);
        Assert.True(graph.Node(BlueprintNodeKey.Packet("ControlPacket_1"))!.Place.X + BlueprintMetrics.Width(BlueprintNodeKind.Packet) < walk.Place.X);

        // In the way of a node placed, it goes down past it (what the user placed may overlap, that's theirs)
        var blocker = arranged.WithPosition(BlueprintNodeKey.Command("Walk", 0, 0), arranged.PositionOf(BlueprintNodeKey.Command("Walk", 0, 1))!.Value)
            .WithoutPosition(BlueprintNodeKey.Command("Walk", 0, 1));
        var blocked = BlueprintGraph.Of(Script, blocker);
        var worked = blocked.Node(BlueprintNodeKey.Command("Walk", 0, 1))!;
        Assert.True(worked.Place.Y > arranged.PositionOf(BlueprintNodeKey.Command("Walk", 0, 1))!.Value.Y);
        Assert.All(blocked.Nodes.Where(node => node != worked), node => Assert.False(Overlap(node, worked), $"{node.Key} overlaps it"));

        // A state of none goes right of the state jumping to it
        var done = arranged.WithoutPosition(BlueprintNodeKey.State("Walk"));
        var placedWalk = BlueprintGraph.Of(Script, done).Node(walkKey)!.Place;
        Assert.True(placedWalk.X > arranged.PositionOf(BlueprintNodeKey.State("Idle"))!.Value.X);
        AssertNoOverlaps(BlueprintGraph.Of(Script, done));

        // Most states missing are laid out together below what's placed
        var few = BlueprintLayout.Empty.WithPosition(BlueprintNodeKey.State("Done"), new BlueprintPoint(-2000, -2000));
        var together = BlueprintGraph.Of(Script, few);
        Assert.All(together.States.Where(state => state.Key.Name != "Done"), state => Assert.True(state.Place.Y > -2000 + 200));
        AssertNoOverlaps(together);
    }

    internal static void AssertNoOverlaps(BlueprintGraph graph)
    {
        var nodes = graph.Nodes;
        for (var a = 0; a < nodes.Count; a++)
        {
            for (var b = a + 1; b < nodes.Count; b++)
            {
                var (first, second) = (nodes[a], nodes[b]);
                Assert.False(Overlap(first, second), $"{first.Key} at {first.Place} ({first.Width}x{first.Height}) and {second.Key} at {second.Place} ({second.Width}x{second.Height}) overlap");
            }
        }
    }

    private static bool Overlap(BlueprintNode first, BlueprintNode second)
    {
        return first.Place.X < second.Place.X + second.Width && second.Place.X < first.Place.X + first.Width && first.Place.Y < second.Place.Y + second.Height &&
               second.Place.Y < first.Place.Y + first.Height;
    }
}
