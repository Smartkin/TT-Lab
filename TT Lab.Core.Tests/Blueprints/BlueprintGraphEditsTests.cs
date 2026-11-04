using TT_Lab.Blueprints;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using static TT_Lab.Blueprints.BlueprintGraphEdits;

namespace TT_Lab.Tests.Blueprints;

// The gestures of a blueprint of nodes: what each makes of the script and the layout, the nodes renumbered keeping their places, the nodes
// unwired kept loose and wired back in
public sealed class BlueprintGraphEditsTests
{
    private static readonly AgentLabScript Script = BlueprintScripts.Parse(BlueprintScripts.Graph);
    private static readonly BlueprintNodeKey Behaviour = BlueprintNodeKey.Behaviour;

    // Every node with a place of its own, so what an edit makes of the places shows
    private static BlueprintGraph Placed() => BlueprintGraph.Of(Script, BlueprintGraph.Of(Script).PlacedLayout());

    [Fact]
    public void TheFlowsWiresAreTheStartStateAndTheBodiesExecutes()
    {
        var graph = BlueprintGraph.Of(Script);

        var start = Wire(graph, Pin(Behaviour, BlueprintGraph.Start), In("Done"));
        Assert.Equal("Done", start.ScriptAfter(graph).Behaviour!.StartFrom!.Value);
        Assert.Equal(start.Change!.NewText, Wire(graph, In("Done"), Pin(Behaviour, BlueprintGraph.Start)).Change!.NewText);
        Assert.Equal(["Done", "Walk", "Idle"], Executes(Wire(graph, Next("Idle", 0), In("Done")).ScriptAfter(graph), "Idle"));

        // Unwired, the first state starts; an input of several wires lets go of each in one edit
        Assert.Null(Unwire(graph, Pin(Behaviour, BlueprintGraph.Start)).ScriptAfter(graph).Behaviour!.StartFrom);
        var intoWalk = Unwire(graph, In("Walk"));
        Assert.Equal([null, null, "Idle"], Executes(intoWalk.ScriptAfter(graph), "Idle"));
        Assert.Equal(2, intoWalk.Change!.Edits.Count);

        // Rewired by either end: to another state, from another body
        Assert.Equal(["Walk", "Done", "Idle"], Executes(Rewire(graph, new BlueprintWire(Next("Idle", 1), In("Walk")), In("Done")).ScriptAfter(graph), "Idle"));
        Assert.Equal([null, "Walk", "Walk"], Executes(Rewire(graph, new BlueprintWire(Next("Idle", 0), In("Walk")), Next("Idle", 2)).ScriptAfter(graph), "Idle"));

        Assert.Equal("the flow doesn't take a control packet",
            Assert.Throws<AgentLabEditException>(() => Wire(graph, Out(BlueprintNodeKey.Packet("ControlPacket_1")), In("Done"))).Message.ToLowerInvariant());
        Assert.Equal("Nothing is wired there", Unwire(graph, In("Done")).Description);
    }

    [Fact]
    public void CommandsGoFromBodyToBodyAndLooseKeepingTheirPlaces()
    {
        var graph = Placed();
        var animation = graph.Node(Command("Idle", 1, 0))!.Place;

        var moved = Wire(graph, Out(Command("Walk", 0, 1)), Commands("Idle", 1, 0));
        var script = moved.ScriptAfter(graph);
        Assert.Equal(["TurnSenseOff(0x00000004);", "DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});", "NextKey();"],
            CommandsOf(script, "Idle", 1));
        Assert.Equal(["SetKey({index = 1});", "NextKey();"], CommandsOf(script, "Walk", 0));
        Assert.Equal(graph.Node(Command("Walk", 0, 1))!.Place, moved.Layout.PositionOf(Command("Idle", 1, 0)));
        Assert.Equal(animation, moved.Layout.PositionOf(Command("Idle", 1, 1)));
        Assert.Equal(graph.Node(Command("Walk", 0, 2))!.Place, moved.Layout.PositionOf(Command("Walk", 0, 1)));
        Assert.Null(moved.Layout.PositionOf(Command("Walk", 0, 2)));

        // Within its body, before the element of the pin (the last pin after the last); onto its own place, nothing
        Assert.Equal(["TurnSenseOff(0x00000004);", "NextKey();", "SetKey({index = 1});"],
            CommandsOf(Wire(graph, Out(Command("Walk", 0, 0)), Commands("Walk", 0, 3)).ScriptAfter(graph), "Walk", 0));
        Assert.Null(Wire(graph, Out(Command("Walk", 0, 0)), Commands("Walk", 0, 1)).Change);

        // Unwired, kept loose with its text and place; wired back, the script and the layout are as they were
        var loose = Unwire(graph, Commands("Idle", 1, 0));
        var node = Assert.Single(loose.Layout.Loose);
        Assert.Equal((BlueprintNodeKind.Command, "DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});", animation),
            (node.Kind, node.Text, node.Place));
        Assert.Equal(["NextKey();"], CommandsOf(loose.ScriptAfter(graph), "Idle", 1));
        Assert.Equal(graph.Node(Command("Idle", 1, 1))!.Place, loose.Layout.PositionOf(Command("Idle", 1, 0)));
        var unwired = loose.GraphAfter(graph);
        Assert.True(unwired.Node(BlueprintNodeKey.Loose(node.Id))!.IsLoose);
        var back = Wire(unwired, Out(BlueprintNodeKey.Loose(node.Id)), Commands("Idle", 1, 0));
        Assert.Equal(BlueprintScripts.Graph, back.ScriptAfter(unwired).Text);
        Assert.Equal(graph.Layout, back.Layout);

        // The output end of its wire to another command: that one takes its place, it goes loose
        var swapped = Rewire(graph, new BlueprintWire(Out(Command("Idle", 1, 0)), Commands("Idle", 1, 0)), Out(Command("Walk", 0, 0)));
        Assert.Equal(["SetKey({index = 1});", "NextKey();"], CommandsOf(swapped.ScriptAfter(graph), "Idle", 1));
        Assert.Equal(["TurnSenseOff(0x00000004);", "NextKey();"], CommandsOf(swapped.ScriptAfter(graph), "Walk", 0));
        Assert.StartsWith("DoAnimation(", Assert.Single(swapped.Layout.Loose).Text);

        // Deleted: loose ones from the layout alone
        Assert.Empty(Delete(unwired, [BlueprintNodeKey.Loose(node.Id)]).Layout.Loose);
        Assert.Null(Delete(unwired, [BlueprintNodeKey.Loose(node.Id)]).Change);
    }

    [Fact]
    public void ConditionsWireIntoBodiesAndGoLooseFromThem()
    {
        var graph = BlueprintGraph.Of(Script);

        // Into an else body: an if body of 0.5, its window kept; the body it came from an else body keeping its threshold
        var moved = Wire(graph, Out(BlueprintNodeKey.Condition("Walk", 0)), Pin(State("Idle"), BlueprintGraph.SectionPin(2, "condition")));
        var idle = moved.ScriptAfter(graph).Behaviour!.FindState("Idle")!.Bodies[2];
        Assert.Equal((BodyKind.If, "CounterValue", "COUNT", false, "0.5", "0.2"),
            (idle.Kind, idle.Condition!.Name, idle.Condition.ParameterText, idle.IsNot, idle.Threshold!.Text, idle.Window!.Text));
        var walk = moved.ScriptAfter(graph).Behaviour!.FindState("Walk")!.Bodies[0];
        Assert.Equal((BodyKind.Else, "0.25"), (walk.Kind, walk.Threshold!.Text));
        Assert.Empty(moved.Layout.Loose);

        // Into an if body: its comparison and threshold stay, its condition before goes loose
        var replaced = Wire(graph, Out(BlueprintNodeKey.Condition("Walk", 0)), Pin(State("Idle"), BlueprintGraph.SectionPin(1, "condition")));
        var body = replaced.ScriptAfter(graph).Behaviour!.FindState("Idle")!.Bodies[1];
        Assert.Equal(("CounterValue", false, "0.5"), (body.Condition!.Name, body.IsNot, body.Threshold!.Text));
        Assert.Equal((BlueprintNodeKind.Condition, "IsCollidable()"), (Assert.Single(replaced.Layout.Loose).Kind, replaced.Layout.Loose[0].Text));

        // Unwired, an else body
        var unwired = Unwire(graph, Pin(State("Walk"), BlueprintGraph.SectionPin(0, "condition")));
        Assert.Equal(BodyKind.Else, unwired.ScriptAfter(graph).Behaviour!.FindState("Walk")!.Bodies[0].Kind);
        Assert.Equal("CounterValue(COUNT)", Assert.Single(unwired.Layout.Loose).Text);

        // A new one wired into a body at the place given
        var at = new BlueprintPoint(10, 70);
        var added = AddCondition(graph, "IsCollidable", at, Pin(State("Idle"), BlueprintGraph.SectionPin(2, "condition")));
        Assert.Equal("IsCollidable", added.ScriptAfter(graph).Behaviour!.FindState("Idle")!.Bodies[2].Condition!.Name);
        Assert.Equal(BlueprintMetrics.Snap(at), added.Layout.PositionOf(BlueprintNodeKey.Condition("Idle", 2)));
        Assert.Empty(added.Layout.Loose);

        // The first body run on completion: its condition goes loose; off, an else body
        var completion = SetValue(graph, Pin(State("Walk"), BlueprintGraph.SectionPin(0, "completion")), "true");
        Assert.Equal(BodyKind.Completion, completion.ScriptAfter(graph).Behaviour!.FindState("Walk")!.Bodies[0].Kind);
        Assert.Equal("CounterValue(COUNT)", Assert.Single(completion.Layout.Loose).Text);
        Assert.Equal(BodyKind.Else, SetValue(graph, Pin(State("Idle"), BlueprintGraph.SectionPin(0, "completion")), "false").ScriptAfter(graph).Behaviour!
            .FindState("Idle")!.Bodies[0].Kind);
    }

    // Into an if body of <: its comparison and threshold stay whatever condition goes in, a new one, one moved or one wired by its wire's end
    [Fact]
    public void AConditionWiredIntoABodyKeepsItsComparisonAndThreshold()
    {
        var graph = BlueprintGraph.Of(Script);
        var walk = Pin(State("Walk"), BlueprintGraph.SectionPin(0, "condition"));

        void AssertKept(BlueprintEdit edit, string condition)
        {
            var body = edit.ScriptAfter(graph).Behaviour!.FindState("Walk")!.Bodies[0];
            Assert.Equal((BodyKind.If, condition, true, "0.25"), (body.Kind, body.Condition!.Name, body.IsNot, body.Threshold!.Text));
            Assert.Contains($"if {condition}(", edit.ScriptAfter(graph).Text);
            Assert.Contains(") < 0.25 {", edit.ScriptAfter(graph).Text);
        }

        AssertKept(Wire(graph, Out(BlueprintNodeKey.Condition("Idle", 1)), walk), "IsCollidable");
        AssertKept(AddCondition(graph, "IsCollidable", default, walk), "IsCollidable");
        AssertKept(Rewire(graph, new BlueprintWire(Out(BlueprintNodeKey.Condition("Walk", 0)), walk), Out(BlueprintNodeKey.Condition("Idle", 1))), "IsCollidable");
        // The one there before is kept loose, the body it came from an else one
        var moved = Wire(graph, Out(BlueprintNodeKey.Condition("Idle", 1)), walk);
        Assert.Equal("CounterValue(COUNT)", Assert.Single(moved.Layout.Loose).Text);
        Assert.Equal(BodyKind.Else, moved.ScriptAfter(graph).Behaviour!.FindState("Idle")!.Bodies[1].Kind);
    }

    // A const the code put where a value of another type goes (the compiler takes an integer where a float goes) is wired and marked; no
    // gesture makes such a wire, and it's unwired by its ends
    [Fact]
    public void AConstsWireIntoAPinOfAnotherTypeIsMarked()
    {
        var text = BlueprintScripts.Graph.Replace("         window = 0.2;\n", "         window = COUNT;\n");
        Assert.False(AgentLabCompiler.Diagnose(text, BlueprintScripts.Definitions).HasErrors);
        var graph = BlueprintGraph.Of(BlueprintScripts.Parse(text));
        var window = Pin(State("Idle"), BlueprintGraph.SectionPin(2, "window"));

        var wire = Assert.Single(graph.WiresOf(window));
        Assert.Equal("COUNT is an integer, Window takes a float", wire.Mismatch);
        Assert.All(graph.Wires.Where(other => other != wire), other => Assert.Null(other.Mismatch));
        Assert.Equal(wire.Mismatch, graph.CanWire(Out(BlueprintNodeKey.Const("COUNT")), window));
        Assert.Equal("3.0", ValueSites.TextOf(Unwire(graph, new BlueprintWire(wire.From, wire.To)).ScriptAfter(graph), ValueSite.OfBody(ValueSiteKind.Window, "Idle", 2)));
    }

    // Every const of every kind wired into every pin of a value it fits: the script compiles; the tagged ones only where tagged values go
    [Fact]
    public void ConstsGoOnlyWhereTheCompilerTakesThem()
    {
        var text = BlueprintScripts.Graph
            .Replace("   const COUNT = 3;\n", "   const COUNT = 3;\n   const HALF = 0.75;\n   const MASK = 0x4;\n   const ON = true;\n   const TAGGED = Float(1.5);\n" +
                                            "   const COUNTED = Int(2);\n   const TURN = Angle(90.0);\n   const SUM = 1 + 2;\n   const PLACE = CURRENT_SPACE;\n" +
                                            "   const ROLL = NATURAL_ROLL;\n   const WHO = HUMAN_PLAYER;\n")
            .Replace("         NextKey();\n         execute Walk;", "         NextKey();\n         SetCounter({}, 0);\n         SetCamera({}, 0.0, 0.0);\n         AddLives(1);\n" +
                                                               "         execute Walk;");
        Assert.False(AgentLabCompiler.Diagnose(text, BlueprintScripts.Definitions).HasErrors);
        var graph = BlueprintGraph.Of(BlueprintScripts.Parse(text));
        var consts = graph.Nodes.Where(node => node.Kind == BlueprintNodeKind.Const).ToList();
        var values = graph.Nodes.Where(node => node.Kind != BlueprintNodeKind.Const).SelectMany(node => node.AllPins)
            .Where(pin => pin is { Site: not null, TakesConstants: true } && graph.WiresOf(pin.Key).Count == 0).ToList();
        var wired = new HashSet<string>();
        foreach (var pin in values)
        {
            foreach (var constant in consts.Where(constant => graph.CanWire(Out(constant.Key), pin.Key) == null))
            {
                var script = Wire(graph, Out(constant.Key), pin.Key).ScriptAfter(graph).Text;
                var diagnosed = AgentLabCompiler.Diagnose(script, BlueprintScripts.Definitions);
                Assert.False(diagnosed.HasErrors, $"{constant.Title} into {pin.Key}: {diagnosed.FirstError?.Message}");
                wired.Add(constant.Title);
            }
        }

        Assert.Equal(["COUNT", "COUNTED", "HALF", "MASK", "ON", "PLACE", "ROLL", "SPEED", "SUM", "TAGGED", "TURN", "WHO"], wired.Order());
        Assert.Equal("TAGGED is a tagged float, startPosition takes a plain number", graph.CanWire(Out(BlueprintNodeKey.Const("TAGGED")), Pin(Command("Idle", 1, 0), "arg:4")));
        Assert.Equal("TAGGED is a tagged float, Threshold takes a plain number",
            graph.CanWire(Out(BlueprintNodeKey.Const("TAGGED")), Pin(State("Walk"), BlueprintGraph.SectionPin(0, "threshold"))));
        Assert.Equal("COUNTED is a tagged integer, RefListIndex takes a plain number",
            graph.CanWire(Out(BlueprintNodeKey.Const("COUNTED")), Pin(BlueprintNodeKey.Assigner(1), "RefListIndex")));
        Assert.Null(graph.CanWire(Out(BlueprintNodeKey.Const("TAGGED")), Pin(Command("Idle", 1, 0), "arg:1")));
        Assert.Null(graph.CanWire(Out(BlueprintNodeKey.Const("SPEED")), Pin(Command("Idle", 1, 0), "arg:1")));
    }

    // A const of a tagged literal (Angle(x), Float(x), Int(x)) shows and takes its number alone, an angle's in degrees, checked like a tagged
    // argument's number, and the script keeps the literal: typed into it, made of a tagged angle argument, a new angle const's, a copy's. Its
    // type and wiring stay its tag's
    [Fact]
    public void ATaggedConstsValueIsItsNumber()
    {
        var text = BlueprintScripts.Graph
            .Replace("   const COUNT = 3;\n", "   const COUNT = 3;\n   const TURN = Angle(90.0);\n   const TAGGED = Float(1.5);\n   const COUNTED = Int(2);\n")
            .Replace("         NextKey();\n         execute Walk;", "         NextKey();\n         SetCamera({}, 30.0, 0.0);\n         execute Walk;");
        var graph = BlueprintGraph.Of(BlueprintScripts.Parse(text));
        BlueprintPin ValuePin(BlueprintGraph of, string name) => of.Pin(Pin(BlueprintNodeKey.Const(name), BlueprintGraph.ConstValue))!;
        string Written(BlueprintEdit edit, BlueprintGraph of, string name) => edit.ScriptAfter(of).Behaviour!.FindConst(name)!.ValueText;

        Assert.Equal(("90.0", "Angle", BlueprintPinEditor.Number), (ValuePin(graph, "TURN").Value, ValuePin(graph, "TURN").Tag, ValuePin(graph, "TURN").Editor));
        Assert.Equal(("1.5", "Float"), (ValuePin(graph, "TAGGED").Value, ValuePin(graph, "TAGGED").Tag));
        Assert.Equal(("2", "Int"), (ValuePin(graph, "COUNTED").Value, ValuePin(graph, "COUNTED").Tag));
        Assert.Equal(("2.5", null), (ValuePin(graph, "SPEED").Value, ValuePin(graph, "SPEED").Tag));
        Assert.StartsWith("In degrees", ValuePin(graph, "TURN").Description);

        var turn = ValuePin(graph, "TURN").Key;
        Assert.Equal("Angle(45.0)", Written(SetValue(graph, turn, "45"), graph, "TURN"));
        Assert.Equal("Angle(-12.5)", Written(SetValue(graph, turn, " -12.5 "), graph, "TURN"));
        Assert.Equal("Value takes a number of degrees, not ninety", Assert.Throws<AgentLabEditException>(() => SetValue(graph, turn, "ninety")).Message);
        Assert.Equal("Value takes a number of degrees, not Angle(45.0)", Assert.Throws<AgentLabEditException>(() => SetValue(graph, turn, "Angle(45.0)")).Message);
        Assert.Equal("Value needs a value", Assert.Throws<AgentLabEditException>(() => SetValue(graph, turn, "")).Message);
        Assert.Equal("Float(0.25)", Written(SetValue(graph, ValuePin(graph, "TAGGED").Key, ".25"), graph, "TAGGED"));
        Assert.Equal("Int(16)", Written(SetValue(graph, ValuePin(graph, "COUNTED").Key, "0x10"), graph, "COUNTED"));
        Assert.Equal("Value takes -268435456 to 268435455, not 268435456",
            Assert.Throws<AgentLabEditException>(() => SetValue(graph, ValuePin(graph, "COUNTED").Key, "268435456")).Message);
        Assert.Equal("Value takes an integer, not 1.5", Assert.Throws<AgentLabEditException>(() => SetValue(graph, ValuePin(graph, "COUNTED").Key, "1.5")).Message);

        // A tagged angle wires only into a tagged angle argument, the type and wiring of before
        var output = graph.Pin(Out(BlueprintNodeKey.Const("TURN")))!;
        Assert.Equal((new BlueprintPinType(BlueprintPinKind.Angle), true), (output.Type, output.IsTagged));
        var pitch = Pin(Command("Idle", 1, 2), BlueprintGraph.ArgumentPin(1));
        Assert.Null(graph.CanWire(output.Key, pitch));
        Assert.Contains("SetCamera({}, TURN, 0.0);", Wire(graph, output.Key, pitch).ScriptAfter(graph).Text);

        // Made of a tagged angle argument, a new angle const, a copy: the literal written, the number shown
        var made = MakeConstant(graph, pitch);
        Assert.Equal("Angle(30.0)", Written(made, graph, "PITCH"));
        Assert.Equal(("30.0", "Angle"), (ValuePin(made.GraphAfter(graph), "PITCH").Value, ValuePin(made.GraphAfter(graph), "PITCH").Tag));
        var added = AddConst(graph, new BlueprintPinType(BlueprintPinKind.Angle), default);
        Assert.Equal("Angle(0.0)", Written(added, graph, "ANGLE"));
        Assert.Equal("0.0", ValuePin(added.GraphAfter(graph), "ANGLE").Value);
        Assert.Equal("Angle(90.0)", Written(Duplicate(graph, [BlueprintNodeKey.Const("TURN")]), graph, "TURN_2"));
    }

    // Where a const doesn't go the code, the edits and the canvas say so in the same words: each describes its own kinds (the compiler's
    // types, the edits' value kinds, the pins' types), which have to keep in step
    [Theory]
    [InlineData("Space", "COUNT")]
    [InlineData("Space", "SPEED")]
    [InlineData("Space", "ON")]
    [InlineData("Space", "MOVING")]
    [InlineData("Motion", "PLACE")]
    [InlineData("Translates", "PLACE")]
    [InlineData("MoveSpeed", "PLACE")]
    public void TheCodeTheEditsAndTheCanvasRefuseAConstAlike(string place, string constant)
    {
        var text = BlueprintScripts.Graph.Replace("   const COUNT = 3;\n", "   const COUNT = 3;\n   const ON = true;\n   const PLACE = CURRENT_SPACE;\n   const MOVING = SMOOTH_PATH;\n");
        var isData = place == "MoveSpeed";
        var written = text.Replace("      data {\n         MoveSpeed = 2.5;\n      }", isData
            ? $"      data {{\n         MoveSpeed = {constant};\n      }}"
            : $"      settings {{\n         {place} = {constant};\n      }}\n      data {{\n         MoveSpeed = 2.5;\n      }}");
        Assert.NotEqual(text, written);
        var compiled = AgentLabCompiler.Diagnose(written, BlueprintScripts.Definitions).FirstError?.Message;

        var script = BlueprintScripts.Parse(text);
        var site = isData ? ValueSite.OfPacketData("ControlPacket_1", place) : ValueSite.OfPacketSetting("ControlPacket_1", place);
        var edited = Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, site, constant)).Message;
        var pin = Pin(BlueprintNodeKey.Packet("ControlPacket_1"), isData ? BlueprintGraph.DataPin(place) : BlueprintGraph.SettingPin(place));
        var wired = BlueprintGraph.Of(script).CanWire(Out(BlueprintNodeKey.Const(constant)), pin);
        Assert.NotNull(compiled);
        Assert.Equal((compiled, compiled), (edited, wired));
    }

    [Fact]
    public void ValuesAreTypedWhereTheyreWrittenAndConstsWiredIntoThem()
    {
        var graph = BlueprintGraph.Of(Script);
        var animation = Command("Idle", 1, 0);

        Assert.Equal("1.5", ValueSites.TextOf(SetValue(graph, Pin(animation, "arg:3"), "1.5").ScriptAfter(graph), ValueSite.OfArgument("Idle", 1, 0, 3)));
        Assert.Contains("DoAnimation({slotCount = 1, loops = true, blendTimeGiven = true}",
            SetValue(graph, Pin(animation, "arg:0.loops"), "true").ScriptAfter(graph).Text);
        Assert.Throws<AgentLabEditException>(() => SetValue(graph, Pin(animation, "arg:0.slotCount"), "99"));

        // A const made of a value is named after it, wired into it and left of its node
        var made = MakeConstant(graph, Pin(animation, "arg:1"));
        var script = made.ScriptAfter(graph);
        Assert.Equal("0.2", script.Behaviour!.FindConst("BLEND_TIME")!.ValueText);
        Assert.Equal("BLEND_TIME", ValueSites.TextOf(script, ValueSite.OfArgument("Idle", 1, 0, 1)));
        // Its right a column's gap left of the node, its output within half a grid cell of the pin's height
        var constPlace = made.Layout.PositionOf(BlueprintNodeKey.Const("BLEND_TIME"))!.Value;
        var node = graph.Node(animation)!;
        Assert.InRange(node.Place.X - BlueprintMetrics.ColumnGap - (constPlace.X + BlueprintMetrics.Width(BlueprintNodeKind.Const)), -BlueprintMetrics.GridSize / 2,
            BlueprintMetrics.GridSize / 2);
        var constNode = made.GraphAfter(graph).Node(BlueprintNodeKey.Const("BLEND_TIME"))!;
        Assert.InRange(constPlace.Y + BlueprintMetrics.PinOffset(constNode, Out(BlueprintNodeKey.Const("BLEND_TIME")))!.Value - (node.Place.Y + BlueprintMetrics.PinOffset(node, Pin(animation, "arg:1"))!.Value),
            -BlueprintMetrics.GridSize / 2, BlueprintMetrics.GridSize / 2);
        Assert.Contains(new BlueprintWire(Out(BlueprintNodeKey.Const("BLEND_TIME")), Pin(animation, "arg:1")), made.GraphAfter(graph).WiresOf(Pin(animation, "arg:1")));
        Assert.Equal("Made blendTime the const BLEND_TIME", made.Description);
        Assert.Throws<AgentLabEditException>(() => MakeConstant(graph, Pin(animation, "arg:2")));
        Assert.Equal("A reference takes no const: name what it refers to",
            Assert.Throws<AgentLabEditException>(() => MakeConstant(graph, Pin(State("Done"), BlueprintGraph.Child))).Message);

        // Wired, the value names the const; unwired, its value is written there, every wire of its output in one edit
        var wired = Wire(graph, Out(BlueprintNodeKey.Const("SPEED")), Pin(animation, "arg:3"));
        Assert.Equal("SPEED", ValueSites.TextOf(wired.ScriptAfter(graph), ValueSite.OfArgument("Idle", 1, 0, 3)));
        var both = wired.GraphAfter(graph);
        Assert.Contains("DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, 2.5, 2.5, 0.0, {slots1 = 255});",
            Unwire(both, Out(BlueprintNodeKey.Const("SPEED"))).ScriptAfter(both).Text);
        Assert.Contains("0.2, 2.5, 0.0, SPEED, {slots1 = 255}",
            Rewire(graph, new BlueprintWire(Out(BlueprintNodeKey.Const("SPEED")), Pin(animation, "arg:2")), Pin(animation, "arg:4")).ScriptAfter(graph).Text);
        Assert.Equal("SPEED is a float, counter takes an integer",
            Assert.Throws<AgentLabEditException>(() => Wire(graph, Out(BlueprintNodeKey.Const("SPEED")), Pin(BlueprintNodeKey.Condition("Walk", 0), "parameter"))).Message);

        // Renamed with its uses, its place following; deleted, its value written where it was used
        var renamed = Rename(Placed(), BlueprintNodeKey.Const("SPEED"), "VELOCITY");
        Assert.Equal("VELOCITY", ValueSites.TextOf(renamed.ScriptAfter(graph), ValueSite.OfArgument("Idle", 1, 0, 2)));
        Assert.Equal(Placed().Node(BlueprintNodeKey.Const("SPEED"))!.Place, renamed.Layout.PositionOf(BlueprintNodeKey.Const("VELOCITY")));
        Assert.Equal("3", ValueSites.TextOf(Delete(graph, [BlueprintNodeKey.Const("COUNT")]).ScriptAfter(graph), ValueSite.OfConditionParameter("Walk", 0)));

        // One of an operation is written out in parentheses
        var sum = BlueprintGraph.Of(BlueprintScripts.Parse(BlueprintScripts.Graph.Replace("const COUNT = 3;", "const COUNT = 1 + 2;")));
        Assert.Contains("CounterValue((1 + 2))", Delete(sum, [BlueprintNodeKey.Const("COUNT")]).ScriptAfter(sum).Text);
        Assert.Contains("CounterValue((1 + 2))", Unwire(sum, Out(BlueprintNodeKey.Const("COUNT"))).ScriptAfter(sum).Text);

        // A value of another kind than its uses take is refused, saying where
        Assert.StartsWith("COUNT can't be 2.5, where it's used: ",
            Assert.Throws<AgentLabEditException>(() => SetValue(graph, Pin(BlueprintNodeKey.Const("COUNT"), BlueprintGraph.ConstValue), "2.5")).Message);
        Assert.Equal("4", SetValue(graph, Pin(BlueprintNodeKey.Const("COUNT"), BlueprintGraph.ConstValue), "4").ScriptAfter(graph).Behaviour!.FindConst("COUNT")!.ValueText);

        // New ones of a type's value
        Assert.Equal("0.0", AddConst(graph, new BlueprintPinType(BlueprintPinKind.Float), default).ScriptAfter(graph).Behaviour!.FindConst("FLOAT")!.ValueText);

        // Into a pin, its output where the wire was let go of, no nearer the pin's node than a column's gap
        var target = graph.Node(BlueprintNodeKey.Command("Idle", 1, 0))!;
        var far = new BlueprintPoint(target.Place.X - 400, target.Place.Y + 40);
        var intoFar = AddConst(graph, new BlueprintPinType(BlueprintPinKind.Float), far, Pin(target.Key, "arg:1"));
        var farPlace = intoFar.Layout.PositionOf(BlueprintNodeKey.Const("BLEND_TIME"))!.Value;
        Assert.InRange(farPlace.X + BlueprintMetrics.Width(BlueprintNodeKind.Const) - far.X, -BlueprintMetrics.GridSize / 2, BlueprintMetrics.GridSize / 2);
        var near = AddConst(graph, new BlueprintPinType(BlueprintPinKind.Float), new BlueprintPoint(target.Place.X - 10, target.Place.Y), Pin(target.Key, "arg:1"));
        Assert.True(near.Layout.PositionOf(BlueprintNodeKey.Const("BLEND_TIME"))!.Value.X + BlueprintMetrics.Width(BlueprintNodeKind.Const)
                    <= target.Place.X - BlueprintMetrics.ColumnGap + BlueprintMetrics.GridSize / 2);
        Assert.Equal("Angle(0.0)", AddConst(graph, new BlueprintPinType(BlueprintPinKind.Angle), default).ScriptAfter(graph).Behaviour!.FindConst("ANGLE")!.ValueText);
    }

    // Every enum a place takes is a const's type of its own: a new one named after its enum and holding what a new packet or assigner has
    // there, its node wider with its value a choice of the enum's and its output typed by the enum, wired only into its enum's places (its
    // name written there, its value back once it's unwired or deleted). The comparison is syntax and attributes take literals: no consts
    [Fact]
    public void ConstsOfAnEnumAreNodesOfTheirOwnType()
    {
        var graph = BlueprintGraph.Of(Script);
        Assert.Equal(["Space", "Motion", "ContinuousRotate", "AccelerationFunction", "Axes", "AssignType"], BlueprintGraph.ConstEnums(graph.Definitions));
        var packet = BlueprintNodeKey.Packet("ControlPacket_1");
        var setting = Pin(packet, BlueprintGraph.SettingPin("Space"));
        var spaceSite = ValueSite.OfPacketSetting("ControlPacket_1", "Space");

        var added = AddConst(graph, Enum("Space"), new BlueprintPoint(-640, 0));
        Assert.Equal("WORLD_SPACE", added.ScriptAfter(graph).Behaviour!.FindConst("SPACE")!.ValueText);
        Assert.Equal(new BlueprintPoint(-640, 0), added.Layout.PositionOf(BlueprintNodeKey.Const("SPACE")));
        var withSpace = added.GraphAfter(graph);
        Assert.Equal("WORLD_SPACE", AddConst(withSpace, Enum("Space"), default).ScriptAfter(withSpace).Behaviour!.FindConst("SPACE_2")!.ValueText);
        Assert.Equal("ME", AddConst(graph, Enum("AssignType"), default).ScriptAfter(graph).Behaviour!.FindConst("ASSIGN_TYPE")!.ValueText);
        Assert.Equal("NO_ACCEL", AddConst(graph, Enum("AccelerationFunction"), default).ScriptAfter(graph).Behaviour!.FindConst("ACCELERATION_FUNCTION")!.ValueText);
        Assert.Throws<AgentLabEditException>(() => AddConst(graph, Enum("ObjectBehaviourSlot"), default));
        Assert.Throws<AgentLabEditException>(() => AddConst(graph, Enum("Comparison"), default));

        var node = withSpace.Node(BlueprintNodeKey.Const("SPACE"))!;
        Assert.Equal(("Space", Enum("Space"), BlueprintPinEditor.Choices, Enum("Space")), (node.ConstEnum, node.Pins[0].Type, node.Pins[0].Editor, node.Pins[1].Type));
        Assert.Equal(graph.Definitions.EnumValues("Space"), node.Pins[0].Choices);
        Assert.True(node.Width > BlueprintMetrics.Width(BlueprintNodeKind.Const));
        Assert.Equal(BlueprintMetrics.Width(node), node.Width);
        Assert.Null(withSpace.Node(BlueprintNodeKey.Const("COUNT"))!.ConstEnum);

        // Wired into its enum's place it's named there and compiles; unwired or deleted, its value is written back
        var wired = Wire(withSpace, Out(BlueprintNodeKey.Const("SPACE")), setting);
        var named = wired.ScriptAfter(withSpace);
        Assert.Equal("SPACE", ValueSites.TextOf(named, spaceSite));
        Assert.False(AgentLabCompiler.Diagnose(named.Text, BlueprintScripts.Definitions).HasErrors);
        var after = wired.GraphAfter(withSpace);
        Assert.Contains(new BlueprintWire(Out(BlueprintNodeKey.Const("SPACE")), setting), after.WiresOf(setting));
        Assert.Equal("WORLD_SPACE", ValueSites.TextOf(Unwire(after, setting).ScriptAfter(after), spaceSite));
        var deleted = Delete(after, [BlueprintNodeKey.Const("SPACE")]).ScriptAfter(after);
        Assert.Equal("WORLD_SPACE", ValueSites.TextOf(deleted, spaceSite));
        Assert.Null(deleted.Behaviour!.FindConst("SPACE"));
        // One naming another const unwired writes the value it holds there, which no wire goes to
        var again = BlueprintGraph.Of(BlueprintScripts.Parse(named.Text.Replace("   const SPACE = WORLD_SPACE;\n", "   const SPACE = WORLD_SPACE;\n   const AGAIN = SPACE;\n")
            .Replace("Space = SPACE;", "Space = AGAIN;")));
        Assert.Contains(again.WiresOf(setting), wire => wire.From == Out(BlueprintNodeKey.Const("AGAIN")));
        var unwired = Unwire(again, setting).GraphAfter(again);
        Assert.Equal("WORLD_SPACE", ValueSites.TextOf(unwired.Script, spaceSite));
        Assert.Empty(unwired.WiresOf(setting));
        // Its value picked on the node: one of its enum's
        var value = Pin(BlueprintNodeKey.Const("SPACE"), BlueprintGraph.ConstValue);
        Assert.Equal("CURRENT_SPACE", SetValue(after, value, "CURRENT_SPACE").ScriptAfter(after).Behaviour!.FindConst("SPACE")!.ValueText);
        Assert.StartsWith("SPACE can't be NO_MOTION, where it's used: ", Assert.Throws<AgentLabEditException>(() => SetValue(after, value, "NO_MOTION")).Message);

        // Only into its own enum's places
        var space = Out(BlueprintNodeKey.Const("SPACE"));
        Assert.Equal("SPACE is a value of Space, Motion takes a value of Motion", withSpace.CanWire(space, Pin(packet, BlueprintGraph.SettingPin("Motion"))));
        Assert.Equal("SPACE is a value of Space, Assign type takes a value of AssignType", withSpace.CanWire(space, Pin(BlueprintNodeKey.Assigner(1), "AssignType")));
        Assert.Equal("SPACE is a value of Space, blendTime takes a float", withSpace.CanWire(space, Pin(Command("Idle", 1, 0), "arg:1")));
        Assert.Equal("SPACE is a value of Space, Translates takes true or false", withSpace.CanWire(space, Pin(packet, BlueprintGraph.SettingPin("Translates"))));
        Assert.Equal("COUNT is an integer, Space takes a value of Space", withSpace.CanWire(Out(BlueprintNodeKey.Const("COUNT")), setting));
        var comparison = Pin(State("Walk"), BlueprintGraph.SectionPin(0, "comparison"));
        Assert.Equal(withSpace.Pin(comparison)!.WhyNoConstants, withSpace.CanWire(space, comparison));
        Assert.Contains("no const there", withSpace.CanWire(space, Pin(State("Idle"), BlueprintGraph.Slot)));
        Assert.Contains("no const there", withSpace.CanWire(space, Pin(Behaviour, BlueprintGraph.GraphPriority)));
        Assert.Equal(withSpace.Pin(comparison)!.WhyNoConstants, Assert.Throws<AgentLabEditException>(() => MakeConstant(withSpace, comparison)).Message);

        // Made of an enum's pin: named after the place, wired into it, its right edge a column's gap left of the node as wide as it is
        var made = MakeConstant(graph, Pin(BlueprintNodeKey.Assigner(1), "AssignType"));
        var script = made.ScriptAfter(graph);
        Assert.Equal("GLOBAL_AGENT", script.Behaviour!.FindConst("ASSIGN_TYPE")!.ValueText);
        Assert.Equal("ASSIGN_TYPE", ValueSites.TextOf(script, ValueSite.OfAssignerField(1, "AssignType")));
        var assigner = graph.Node(BlueprintNodeKey.Assigner(1))!;
        var madePlace = made.Layout.PositionOf(BlueprintNodeKey.Const("ASSIGN_TYPE"))!.Value;
        Assert.InRange(assigner.Place.X - BlueprintMetrics.ColumnGap - (madePlace.X + made.GraphAfter(graph).Node(BlueprintNodeKey.Const("ASSIGN_TYPE"))!.Width),
            -BlueprintMetrics.GridSize / 2, BlueprintMetrics.GridSize / 2);
    }

    [Fact]
    public void SwitchesAndAttributesAreValuesOfTheirNodes()
    {
        var graph = BlueprintGraph.Of(Script);

        Assert.Null(SetValue(graph, Pin(State("Idle"), BlueprintGraph.Interrupting), "false").ScriptAfter(graph).Behaviour!.FindState("Idle")!.Interrupting);
        Assert.Equal("3", SetValue(graph, Pin(Behaviour, BlueprintGraph.Priority), "3").ScriptAfter(graph).Behaviour!.Priority!.Value);
        Assert.Equal("COM_X", SetValue(graph, Pin(State("Done"), BlueprintGraph.Child), "COM_X").ScriptAfter(graph).Behaviour!.FindState("Done")!.Child.Reference);
        Assert.Contains("state Done(12) {", SetValue(graph, Pin(State("Done"), BlueprintGraph.Child), "12").ScriptAfter(graph).Text);
        Assert.Contains("state Done(\"res://a b\") {", SetValue(graph, Pin(State("Done"), BlueprintGraph.Child), "\"res://a b\"").ScriptAfter(graph).Text);
        var slot = graph.Definitions.ObjectSlots[3];
        Assert.Equal(slot, SetValue(graph, Pin(State("Done"), BlueprintGraph.Slot), slot).ScriptAfter(graph).Behaviour!.FindState("Done")!.ObjectSlot!.Value);
    }

    [Fact]
    public void TheStartersAssignersAreAListOfNodes()
    {
        var graph = Placed();

        var moved = Wire(graph, Out(BlueprintNodeKey.Assigner(0)), Pin(Behaviour, BlueprintGraph.AssignerPin(2)));
        Assert.Equal(["GLOBAL_AGENT", "ME"], AssignTypes(moved.ScriptAfter(graph)));
        Assert.Equal(graph.Node(BlueprintNodeKey.Assigner(0))!.Place, moved.Layout.PositionOf(BlueprintNodeKey.Assigner(1)));
        Assert.Equal(graph.Node(BlueprintNodeKey.Assigner(1))!.Place, moved.Layout.PositionOf(BlueprintNodeKey.Assigner(0)));

        // Unwired, loose and its values edited in its text; wired back, as it was
        var loose = Unwire(graph, Pin(Behaviour, BlueprintGraph.AssignerPin(1)));
        Assert.Equal(["ME"], AssignTypes(loose.ScriptAfter(graph)));
        var node = Assert.Single(loose.Layout.Loose);
        Assert.Equal("assigner = {\n   AssignType = GLOBAL_AGENT;\n   RefListIndex = 3;\n}", node.Text);
        var unwired = loose.GraphAfter(graph);
        Assert.Equal("assigner = {\n   AssignType = GLOBAL_AGENT;\n   RefListIndex = 5;\n}",
            Assert.Single(SetValue(unwired, Pin(BlueprintNodeKey.Loose(node.Id), "RefListIndex"), "5").Layout.Loose).Text);
        Assert.Equal(BlueprintScripts.Graph, Wire(unwired, Out(BlueprintNodeKey.Loose(node.Id)), Pin(Behaviour, BlueprintGraph.AssignerPin(1))).ScriptAfter(unwired).Text);

        Assert.Equal(["ME", "ME", "GLOBAL_AGENT"], AssignTypes(AddAssigner(graph, default, Pin(Behaviour, BlueprintGraph.AssignerPin(0))).ScriptAfter(graph)));
        // Indented the script's way, loose too
        var tabs = BlueprintGraph.Of(BlueprintScripts.Parse("behaviour B {\n\tstarter {\n\t\tassigner = {\n\t\t\tAssignType = ME;\n\t\t}\n\t}\n\tstate A() {\n\t}\n}\n"));
        Assert.Equal("assigner = {\n\tAssignType = ME;\n}", Assert.Single(AddAssigner(tabs, default).Layout.Loose).Text);
        Assert.Contains("\t\tassigner = {\n\t\t\tAssignType = ME;\n\t\t}\n\t\tassigner", AddAssigner(tabs, default, Pin(Behaviour, BlueprintGraph.AssignerPin(0))).ScriptAfter(tabs).Text);

        // The starter switched off keeps its assigners loose; on, it has one, the object itself
        var off = SetValue(graph, Pin(Behaviour, BlueprintGraph.StarterSwitch), "false");
        Assert.Null(off.ScriptAfter(graph).Behaviour!.Starter);
        Assert.Equal([graph.Node(BlueprintNodeKey.Assigner(0))!.Place, graph.Node(BlueprintNodeKey.Assigner(1))!.Place], off.Layout.Loose.Select(assigner => assigner.Place));
        Assert.DoesNotContain(off.Layout.Nodes.Keys, key => key.StartsWith("assigner"));
        var offGraph = off.GraphAfter(graph);
        Assert.Equal(["ME"], AssignTypes(SetValue(offGraph, Pin(Behaviour, BlueprintGraph.StarterSwitch), "true").ScriptAfter(offGraph)));
    }

    // The game reads every starter's first assigner: the only one isn't unwired, deleted or taken out with its pin; another takes its place
    // by its wire's end, wired in before it goes loose
    [Fact]
    public void TheStartersOnlyAssignerStays()
    {
        var script = BlueprintScripts.Parse("behaviour TEST {\n   starter {\n      assigner = {\n         AssignType = ME;\n      }\n   }\n   state A() {\n   }\n}\n");
        var layout = BlueprintLayout.Empty.WithLoose(new BlueprintLooseNode("aaaaaaaa", BlueprintNodeKind.Assigner,
            "assigner = {\n   AssignType = GLOBAL_AGENT;\n   RefListIndex = 3;\n}", -400, 0));
        var graph = BlueprintGraph.Of(script, layout);
        const string Why = "The starter's only assigner stays: turn Starts on its own off to take the starter out";

        Assert.Equal(Why, Assert.Throws<AgentLabEditException>(() => Unwire(graph, Out(BlueprintNodeKey.Assigner(0)))).Message);
        Assert.Equal(Why, Assert.Throws<AgentLabEditException>(() => Delete(graph, [BlueprintNodeKey.Assigner(0)])).Message);
        Assert.Equal(Why, Assert.Throws<AgentLabEditException>(() => RemovePin(graph, Pin(Behaviour, BlueprintGraph.AssignerPin(0)))).Message);
        Assert.Equal(Why, Assert.Throws<AgentLabEditException>(() => Delete(Placed(), [BlueprintNodeKey.Assigner(0), BlueprintNodeKey.Assigner(1)])).Message);

        var rewired = Rewire(graph, new BlueprintWire(Out(BlueprintNodeKey.Assigner(0)), Pin(Behaviour, BlueprintGraph.AssignerPin(0))),
            Out(BlueprintNodeKey.Loose("aaaaaaaa")));
        Assert.Equal(["GLOBAL_AGENT"], AssignTypes(rewired.ScriptAfter(graph)));
        Assert.Equal("assigner = {\n   AssignType = ME;\n}", Assert.Single(rewired.Layout.Loose).Text);
        Assert.Null(SetValue(graph, Pin(Behaviour, BlueprintGraph.StarterSwitch), "false").ScriptAfter(graph).Behaviour!.Starter);
    }

    [Fact]
    public void NodesAreAddedDeletedDuplicatedRenamedAndReplaced()
    {
        var graph = Placed();
        var at = new BlueprintPoint(100, 200);
        var snapped = BlueprintMetrics.Snap(at);

        var state = AddState(graph, at);
        Assert.Equal("State_3", state.ScriptAfter(graph).Behaviour!.States[^1].Name);
        Assert.Equal(snapped, state.Layout.PositionOf("State_3"));

        var loose = AddCommand(graph, "NowMoveForwards", at);
        Assert.Null(loose.Change);
        Assert.Equal(("NowMoveForwards(0.0);", snapped), (Assert.Single(loose.Layout.Loose).Text, loose.Layout.Loose[0].Place));
        var wired = AddCommand(graph, "NextKey", at, Commands("Idle", 2, 0));
        Assert.Equal(["NextKey();"], CommandsOf(wired.ScriptAfter(graph), "Idle", 2));
        Assert.Equal(snapped, wired.Layout.PositionOf(Command("Idle", 2, 0)));
        Assert.Empty(wired.Layout.Loose);
        Assert.Throws<AgentLabEditException>(() => AddCommand(graph, "NoSuchCommand", at));

        // A packet into a state without one declared right above it; else one no state uses
        var packet = AddPacket(graph, at, Pin(State("Idle"), BlueprintGraph.PacketPin));
        var idlePacket = packet.ScriptAfter(graph).Behaviour!.FindState("Idle")!.ControlPacket!.Value;
        Assert.Equal(snapped, packet.Layout.PositionOf(BlueprintNodeKey.Packet(idlePacket)));
        Assert.Contains($"   packet {idlePacket} {{", packet.ScriptAfter(graph).Text);
        Assert.Equal(2, AddPacket(graph, at).ScriptAfter(graph).Behaviour!.ControlPackets.Count);
        // Into a state that has one, it's the state's from then on
        var walkPacket = AddPacket(graph, at, Pin(State("Walk"), BlueprintGraph.PacketPin)).ScriptAfter(graph).Behaviour!;
        Assert.Equal((2, walkPacket.ControlPackets[0].Name), (walkPacket.ControlPackets.Count, walkPacket.FindState("Walk")!.ControlPacket!.Value));
        Assert.Throws<AgentLabEditException>(() => AddPacket(graph, at, Pin(State("Walk"), BlueprintGraph.Child)));

        // Deleted: commands from the last on, the places following; a state with what's in it, its packet staying a node of its own
        var commands = Delete(graph, [Command("Walk", 0, 0), Command("Walk", 0, 2)]);
        Assert.Equal(["TurnSenseOff(0x00000004);"], CommandsOf(commands.ScriptAfter(graph), "Walk", 0));
        Assert.Equal(graph.Node(Command("Walk", 0, 1))!.Place, commands.Layout.PositionOf(Command("Walk", 0, 0)));
        var walk = Delete(graph, [State("Walk"), Command("Walk", 0, 1)]);
        var behaviour = walk.ScriptAfter(graph).Behaviour!;
        Assert.Null(behaviour.FindState("Walk"));
        Assert.NotNull(behaviour.FindPacket("ControlPacket_1"));
        Assert.Equal([null, null, "Idle"], Executes(walk.ScriptAfter(graph), "Idle"));
        Assert.DoesNotContain(walk.Layout.Nodes.Keys, key => key.Contains("Walk"));
        Assert.Null(walk.Layout.PositionOf("Walk"));
        Assert.Throws<AgentLabEditException>(() => Delete(graph, [Behaviour]));

        // Duplicated: a command loose, a state with its bodies under a new name, a const of its own
        var copies = Duplicate(graph, [Command("Idle", 1, 1), State("Walk"), Command("Walk", 0, 0), BlueprintNodeKey.Const("SPEED")]);
        var copied = copies.ScriptAfter(graph).Behaviour!;
        Assert.Equal("NextKey();", Assert.Single(copies.Layout.Loose).Text);
        Assert.Equal(CommandsOf(Script, "Walk", 0), CommandsOf(copies.ScriptAfter(graph), "State_3", 0));
        Assert.Equal("ControlPacket_1", copied.FindState("State_3")!.ControlPacket!.Value);
        Assert.Equal("2.5", copied.FindConst("SPEED_2")!.ValueText);
        Assert.Equal(Offset(graph.Node(State("Walk"))!.Place), copies.Layout.PositionOf("State_3"));
        Assert.Equal(Offset(graph.Node(Command("Walk", 0, 2))!.Place), copies.Layout.PositionOf(Command("State_3", 0, 2)));
        Assert.Equal(Offset(graph.Node(BlueprintNodeKey.Const("SPEED"))!.Place), copies.Layout.PositionOf(BlueprintNodeKey.Const("SPEED_2")));

        // Renamed: states and packets with what names them, the places following
        var renamed = Rename(graph, State("Walk"), "Run");
        Assert.Equal(["Run", "Run", "Idle"], Executes(renamed.ScriptAfter(graph), "Idle"));
        Assert.Equal(graph.Node(State("Walk"))!.Place, renamed.Layout.PositionOf("Run"));
        Assert.Equal(graph.Node(Command("Walk", 0, 2))!.Place, renamed.Layout.PositionOf(Command("Run", 0, 2)));
        Assert.Equal("Moving", Rename(graph, BlueprintNodeKey.Packet("ControlPacket_1"), "Moving").ScriptAfter(graph).Behaviour!.FindState("Walk")!.ControlPacket!.Value);
        Assert.Throws<AgentLabEditException>(() => Rename(graph, Command("Walk", 0, 0), "Other"));

        // Replaced, keeping the values of the pins of the same names and types
        Assert.Equal("DoAnimation2({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});",
            CommandsOf(Replace(graph, Command("Idle", 1, 0), "DoAnimation2").ScriptAfter(graph), "Idle", 1).First());
        Assert.Equal("TurnSenseOn(0x00000004);", CommandsOf(Replace(graph, Command("Walk", 0, 1), "TurnSenseOn").ScriptAfter(graph), "Walk", 0).ElementAt(1));
        Assert.Equal("NowMoveForwards(0.0);", CommandsOf(Replace(graph, Command("Walk", 0, 0), "NowMoveForwards").ScriptAfter(graph), "Walk", 0).First());
        var condition = Replace(graph, BlueprintNodeKey.Condition("Walk", 0), "CounterValueEqualsThreshold").ScriptAfter(graph).Behaviour!.FindState("Walk")!.Bodies[0];
        Assert.Equal(("CounterValueEqualsThreshold", "COUNT", true, "0.25"), (condition.Condition!.Name, condition.Condition.ParameterText, condition.IsNot, condition.Threshold!.Text));
        Assert.Contains("if IsCollidable() < 0.25 {", Replace(graph, BlueprintNodeKey.Condition("Walk", 0), "IsCollidable").ScriptAfter(graph).Text);
    }

    [Fact]
    public void BodiesAreAddedMovedAndRemovedWithTheirNodesPlaces()
    {
        var graph = Placed();

        Assert.Equal([BodyKind.Else], AddBody(graph, "Done").ScriptAfter(graph).Behaviour!.FindState("Done")!.Bodies.Select(body => body.Kind));

        var moved = MoveBody(graph, "Idle", 2, 1);
        Assert.Equal([BodyKind.Completion, BodyKind.Else, BodyKind.If], moved.ScriptAfter(graph).Behaviour!.FindState("Idle")!.Bodies.Select(body => body.Kind));
        Assert.Equal(graph.Node(Command("Idle", 1, 1))!.Place, moved.Layout.PositionOf(Command("Idle", 2, 1)));
        Assert.Equal(graph.Node(BlueprintNodeKey.Condition("Idle", 1))!.Place, moved.Layout.PositionOf(BlueprintNodeKey.Condition("Idle", 2)));
        Assert.Null(moved.Layout.PositionOf(BlueprintNodeKey.Condition("Idle", 1)));

        var removed = RemoveBody(graph, "Idle", 1);
        Assert.Equal([BodyKind.Completion, BodyKind.Else], removed.ScriptAfter(graph).Behaviour!.FindState("Idle")!.Bodies.Select(body => body.Kind));
        Assert.Null(removed.Layout.PositionOf(Command("Idle", 1, 0)));
        Assert.Null(removed.Layout.PositionOf(BlueprintNodeKey.Condition("Idle", 1)));
    }

    [Fact]
    public void EmptyPinsGoIntoListsAndANodeWiredIntoOneTakesItsPlace()
    {
        var graph = BlueprintGraph.Of(Script);

        var gap = InsertPin(graph, Commands("Idle", 1, 1));
        Assert.Null(gap.Change);
        Assert.Equal([new BlueprintGap("Idle", 1, 1)], gap.Gaps);
        var withGap = gap.GraphAfter(graph);
        var pins = withGap.Node(State("Idle"))!.Sections[1].Pins.Where(pin => pin.ListIndex >= 0).ToList();
        Assert.Equal([0, -1, 1, -1], pins.Select(pin => pin.Element));
        Assert.Equal((true, 1), (pins[1].IsEmptySlot, pins[1].InsertAt));

        // A command wired into it goes there, taking it
        var wired = Wire(withGap, Out(Command("Walk", 0, 0)), pins[1].Key);
        Assert.Equal(["DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});", "SetKey({index = 1});", "NextKey();"],
            CommandsOf(wired.ScriptAfter(withGap), "Idle", 1));
        Assert.Empty(wired.Gaps);

        // Taken out again; the list's last pin stays
        Assert.Empty(RemovePin(withGap, pins[1].Key).Gaps);
        Assert.Equal(gap.Gaps, RemovePin(withGap, pins[3].Key).Gaps);

        // It follows the elements around it, and goes with its body
        var walkGap = InsertPin(graph, Commands("Walk", 0, 2)).GraphAfter(graph);
        Assert.Equal([new BlueprintGap("Walk", 0, 1)], Unwire(walkGap, Commands("Walk", 0, 0)).Gaps);
        Assert.Equal([new BlueprintGap("Run", 0, 2)], Rename(walkGap, State("Walk"), "Run").Gaps);
        Assert.Empty(Delete(walkGap, [State("Walk")]).Gaps);
        Assert.Empty(RemoveBody(walkGap, "Walk", 0).Gaps);
    }

    [Fact]
    public void ALooseNodesValuesAndConstsAreItsText()
    {
        var graph = BlueprintGraph.Of(Script);
        var unwired = Unwire(graph, Commands("Idle", 1, 0));
        var loose = BlueprintNodeKey.Loose(Assert.Single(unwired.Layout.Loose).Id);
        var shown = unwired.GraphAfter(graph);

        var typed = SetValue(shown, Pin(loose, "arg:3"), "1.5");
        Assert.Null(typed.Change);
        Assert.Equal("DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 1.5, 0.0, {slots1 = 255});", Assert.Single(typed.Layout.Loose).Text);

        var wired = Wire(shown, Out(BlueprintNodeKey.Const("SPEED")), Pin(loose, "arg:4"));
        Assert.Null(wired.Change);
        Assert.Equal("DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, SPEED, {slots1 = 255});", Assert.Single(wired.Layout.Loose).Text);
        var both = wired.GraphAfter(shown);
        Assert.Equal(2, both.WiresOf(Out(BlueprintNodeKey.Const("SPEED"))).Count(wire => wire.To.Node == loose));

        // The const renamed or deleted, the text follows; unwired, its value is written there
        Assert.Equal("DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, VELOCITY, 0.0, VELOCITY, {slots1 = 255});",
            Assert.Single(Rename(both, BlueprintNodeKey.Const("SPEED"), "VELOCITY").Layout.Loose).Text);
        Assert.Equal("DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, 2.5, 0.0, 2.5, {slots1 = 255});",
            Assert.Single(Delete(both, [BlueprintNodeKey.Const("SPEED")]).Layout.Loose).Text);
        Assert.Equal("DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, 2.5, {slots1 = 255});",
            Assert.Single(Unwire(both, new BlueprintWire(Out(BlueprintNodeKey.Const("SPEED")), Pin(loose, "arg:4"))).Layout.Loose).Text);

        // Named within an operation, unwired, the same
        var operation = BlueprintGraph.Of(Script, BlueprintLayout.Empty.WithLoose(new BlueprintLooseNode("aaaaaaaa", BlueprintNodeKind.Command, "SetKey({index = COUNT + 1});", 0, 0)));
        Assert.Equal("SetKey({index = NUMBER + 1});", Assert.Single(Rename(operation, BlueprintNodeKey.Const("COUNT"), "NUMBER").Layout.Loose).Text);
        var withoutCount = Delete(operation, [BlueprintNodeKey.Const("COUNT")]);
        Assert.Equal("SetKey({index = 3 + 1});", Assert.Single(withoutCount.Layout.Loose).Text);
        var wiredIn = Wire(withoutCount.GraphAfter(operation), Out(BlueprintNodeKey.Loose("aaaaaaaa")), Commands("Walk", 0, 0));
        Assert.False(AgentLabCompiler.Diagnose(wiredIn.ScriptAfter(withoutCount.GraphAfter(operation)).Text, BlueprintScripts.Definitions).HasErrors);

        // Its comments go with it, and come back with it; edited loose, it keeps them
        var commented = BlueprintGraph.Of(BlueprintScripts.Parse(BlueprintScripts.Graph.Replace("         SetKey({index = 1});\n",
            "         // the key\n         SetKey({index = 1}); // after\n")));
        var keyLoose = Unwire(commented, Commands("Walk", 0, 0));
        Assert.Equal("// the key\nSetKey({index = 1}); // after", Assert.Single(keyLoose.Layout.Loose).Text);
        var keyGraph = keyLoose.GraphAfter(commented);
        var keyNode = BlueprintNodeKey.Loose(keyLoose.Layout.Loose[0].Id);
        Assert.Equal("// the key\nSetKey({index = 2}); // after", Assert.Single(SetValue(keyGraph, Pin(keyNode, "arg:0.index"), "2").Layout.Loose).Text);
        Assert.Equal(commented.Script.Text, Wire(keyGraph, Out(keyNode), Commands("Walk", 0, 0)).ScriptAfter(keyGraph).Text);

        // Kept by the layout's file
        var read = BlueprintLayoutFile.Parse(BlueprintLayoutFile.ToText(wired.Layout));
        Assert.Equal(wired.Layout.Loose, read.Loose);
        var node = BlueprintGraph.Of(shown.Script, read).Node(loose)!;
        Assert.Equal(("DoAnimation", "SPEED"), (node.Title, node.Pins.Single(pin => pin.Key.Name == "arg:4").Value));
    }

    // A node of the script given a place of its own makes every node's place as it's shown the layout's: among places worked out, it
    // would move the others
    [Fact]
    public void PlacingANodeKeepsTheOthersWhereTheyAreShown()
    {
        var graph = BlueprintGraph.Of(Script);
        var shown = graph.PlacedLayout();

        var added = AddState(graph, new BlueprintPoint(-800, -800));
        Assert.All(graph.Nodes, node => Assert.Equal(node.Place, added.Layout.PositionOf(node.Key)));
        var after = added.GraphAfter(graph);
        Assert.All(graph.Nodes, node => Assert.Equal(node.Place, after.Node(node.Key)!.Place));

        var loose = AddCommand(graph, "NextKey", new BlueprintPoint(-800, -800));
        var wired = Wire(loose.GraphAfter(graph), Out(BlueprintNodeKey.Loose(loose.Layout.Loose[0].Id)), Commands("Idle", 2, 0));
        var wiredGraph = wired.GraphAfter(loose.GraphAfter(graph));
        Assert.All(graph.Nodes, node => Assert.Equal(node.Place, wiredGraph.Node(node.Key)!.Place));

        // A gesture of the script alone keeps the layout as it was
        Assert.Equal(graph.Layout, SetValue(graph, Pin(Command("Idle", 1, 0), "arg:3"), "1.5").Layout);
        Assert.NotEqual(graph.Layout, shown);
    }

    [Fact]
    public void FoldingAndMovingAreTheLayoutsAlone()
    {
        var graph = BlueprintGraph.Of(Script);

        var unfolded = SetUnfolded(graph, Command("Idle", 1, 0), true);
        Assert.Null(unfolded.Change);
        Assert.Equal(0, unfolded.GraphAfter(graph).Node(Command("Idle", 1, 0))!.FoldedCount);
        Assert.Equal(graph.Layout, SetUnfolded(unfolded.GraphAfter(graph), Command("Idle", 1, 0), false).Layout);

        // Moved, every node has its place from then on
        var at = new BlueprintPoint(-320, 640);
        var moved = Move(graph, new Dictionary<BlueprintNodeKey, BlueprintPoint> { [State("Done")] = at });
        Assert.Null(moved.Change);
        Assert.Equal(at, moved.Layout.PositionOf("Done"));
        Assert.All(graph.Nodes.Where(node => node.Key != State("Done")), node => Assert.Equal(node.Place, moved.Layout.PositionOf(node.Key)));
    }

    // Auto-arrange lays the script's nodes out again and the loose ones in a row under them; placing what has no place keeps off them too
    [Fact]
    public void AutoArrangeKeepsTheLooseNodesClear()
    {
        var layout = BlueprintLayout.Empty.WithLoose(new BlueprintLooseNode("aaaaaaaa", BlueprintNodeKind.Command, "NextKey();", 0, 0))
            .WithLoose(new BlueprintLooseNode("bbbbbbbb", BlueprintNodeKind.Condition, "IsCollidable()", 400, 0));
        var graph = BlueprintGraph.Of(Script, layout);
        BlueprintGraphTests.AssertNoOverlaps(graph);

        var arranged = AutoArrange(graph);
        Assert.Null(arranged.Change);
        var after = arranged.GraphAfter(graph);
        BlueprintGraphTests.AssertNoOverlaps(after);
        var bottom = after.Nodes.Where(node => !node.IsLoose).Max(node => node.Place.Y + node.Height);
        var first = after.Node(BlueprintNodeKey.Loose("aaaaaaaa"))!;
        var second = after.Node(BlueprintNodeKey.Loose("bbbbbbbb"))!;
        Assert.True(first.Place.Y > bottom && first.Place.Y == second.Place.Y && first.Place.X + first.Width < second.Place.X);
        Assert.Equal(new BlueprintPoint(0, 0), after.Node(Behaviour)!.Place);
        Assert.All(after.Nodes, node => Assert.Equal(BlueprintMetrics.Snap(node.Place), node.Place));
        Assert.Equal(BlueprintAutoLayout.Layout(BlueprintGraph.Of(Script)).Nodes, arranged.Layout.Nodes);
    }

    private static BlueprintPoint Offset(BlueprintPoint place) => new(place.X + BlueprintMetrics.GridSize * 2, place.Y + BlueprintMetrics.GridSize * 2);

    private static BlueprintNodeKey State(string state) => BlueprintNodeKey.State(state);

    private static BlueprintPinType Enum(string name) => new(BlueprintPinKind.Enum, name);

    private static BlueprintNodeKey Command(string state, int body, int index) => BlueprintNodeKey.Command(state, body, index);

    private static BlueprintPinKey Pin(BlueprintNodeKey node, string name) => new(node, name);

    private static BlueprintPinKey Out(BlueprintNodeKey node) => new(node, BlueprintGraph.Out);

    private static BlueprintPinKey In(string state) => new(State(state), BlueprintGraph.In);

    private static BlueprintPinKey Next(string state, int body) => new(State(state), BlueprintGraph.SectionPin(body, "next"));

    private static BlueprintPinKey Commands(string state, int body, int place) => new(State(state), BlueprintGraph.CommandPin(body, place));

    private static IEnumerable<string> CommandsOf(AgentLabScript script, string state, int body) =>
        script.Behaviour!.FindState(state)!.Bodies[body].Commands.Select(command => command.Text).ToList();

    private static IEnumerable<string?> Executes(AgentLabScript script, string state) => script.Behaviour!.FindState(state)!.Bodies.Select(body => body.Execute?.Target).ToList();

    private static IEnumerable<string> AssignTypes(AgentLabScript script) =>
        script.Behaviour!.Starter!.Assigners.Select(assigner => assigner.FindField("AssignType")!.ValueText).ToList();
}
