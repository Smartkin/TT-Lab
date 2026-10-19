using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Tests.TwinTech;

public class AgentLabFormatTests
{
    // The decompiler's text of the made-up graph: a starter, packets of float, integer and an instance's float data, a completion body
    // with values, an inverted if with a weight, a condition's parameter, an else body with its threshold and window, an object slot,
    // [SkipFirstBody], children by name, a reserved word and a reference with a double quote. It's what the decompiler wrote before it
    // went through AgentLabFormat but for State_3's reference: that was "a"b", a string that doesn't read, and is in single quotes
    // since (AgentLabFormat.Reference). The round trip harness showed the retail scripts' text didn't change (the hashes of every script
    // lossless --save-scripts writes of the three discs, before and after); this text only pins what the decompiler writes now
    private static readonly string Decompiled = """
        [StartFrom(State_1)]
        [Priority(1)]
        [GraphPriority(3)]
        behaviour TEST {

           starter {
              assigner = {
                 AssignType = GLOBAL_AGENT;
                 RefListIndex = 19;
              }
           }
           packet ControlPacket_0 {
              settings {
                 Space = WORLD_SPACE;
                 Motion = NO_MOTION;
                 ContinuousRotate = NO_CONT_ROTATION;
                 AccelerationFunction = NO_ACCEL;
                 Translates = true;
                 Rotates = false;
                 TranslationContinues = false;
                 TracksDestination = false;
                 InterpolatesAngles = false;
                 YawFaces = true;
                 PitchFaces = false;
                 OrientsPredicts = false;
                 KeyIsLocal = false;
                 UsesRotator = false;
                 UsesInterpolator = false;
                 UsesPhysics = false;
                 ContinuouslyRotatesInWorldSpace = false;
                 Axes = NO_NATURAL;
                 Stalls = false;
              }
              data {
                 MoveSpeed = 2.5;
                 Selector = 5;
                 Yaw = InstanceFloat[3];
              }
           }

           [ControlPacket(ControlPacket_0)]
           [Interrupting]
           state State_0(COM_CHILD) {
              completion {
                 threshold = 0.75;
                 weight = 2.0;
                 restart = true;
                 execute State_0;
              }
              if IsCollidable() > -0.0 {
                 NextKey();
              }
              else {
                 threshold = 1.0;
                 window = 0.2;
                 execute State_1;
              }
           }


           [UseObjectSlot(OnTouch)]
           state State_1() {
              if Random() < 0.25 {
                 weight = 1E+30;
                 execute State_0;
              }
              if HeadLookingAtFocus(2) > 0.5 {
              }
           }

           packet ControlPacket_2 {
              settings {
                 Space = WORLD_SPACE;
                 Motion = NO_MOTION;
                 ContinuousRotate = NO_CONT_ROTATION;
                 AccelerationFunction = NO_ACCEL;
                 Translates = true;
                 Rotates = false;
                 TranslationContinues = false;
                 TracksDestination = false;
                 InterpolatesAngles = false;
                 YawFaces = true;
                 PitchFaces = false;
                 OrientsPredicts = false;
                 KeyIsLocal = false;
                 UsesRotator = false;
                 UsesInterpolator = false;
                 UsesPhysics = false;
                 ContinuouslyRotatesInWorldSpace = false;
                 Axes = NO_NATURAL;
                 Stalls = false;
              }
              data {
                 MoveSpeed = -1;
                 Yaw = InstanceFloat[0];
              }
           }

           [ControlPacket(ControlPacket_2)]
           [SkipFirstBody]
           state State_2("state") {
              if IsCollidable() > 0.5 {
                 execute State_3;
              }
           }


           state State_3('a"b') {
           }


           state State_4() {
           }

        }

        """.ReplaceLineEndings("\n");

    // The children's names by their behaviours' IDs (State_0 runs 7, State_2 9 and State_3 5)
    private static readonly Dictionary<short, string> ChildNames = new() { [7] = "COM_CHILD", [9] = "state", [5] = "a\"b" };

    [Fact]
    public void TheDecompilerWritesTheMadeUpGraphsText()
    {
        var (graph, starter) = MakeUpGraph();

        Assert.Equal(Decompiled, Decompile(graph, starter));
    }

    // Each state's text made of the formatter's pieces from the bytecode is the decompiler's, packet and blank lines included
    [Fact]
    public void EveryStateIsWhatTheFormatterMakesOfItsBytecode()
    {
        var (graph, starter) = MakeUpGraph();
        var text = Decompile(graph, starter);
        var script = AgentLabScript.Parse(text);
        var behaviour = script.Behaviour!;

        for (var i = 0; i < graph.ScriptStates.Count; i++)
        {
            var state = (PS2BehaviourState)graph.ScriptStates[i];
            var syntax = behaviour.States[i];
            // The decompiler's unit of a state: its packet, a blank line, the state and a blank line after it
            var packet = state.ControlPacket == null ? null : behaviour.FindPacket(AgentLabFormat.ControlPacketName(i));
            var start = packet != null ? LineStart(text, packet.Span.Start) : LineStart(text, LineStart(text, syntax.Span.Start) - 1);
            var end = text.IndexOf('\n', text.IndexOf('\n', syntax.Span.End) + 1) + 1;
            var commands = syntax.Bodies.Select(body => body.Commands.Select(command => command.Text).ToList()).ToList();

            Assert.Equal(text[start..end], AgentLabFormat.Text(StateLines(state, i, ChildNames.GetValueOrDefault(state.BehaviourIndexOrSlot), commands), "   ", "   ", "\n"));
        }

        var head = AgentLabFormat.Text([new FormattedLine(0, AgentLabFormat.StartFromAttribute(AgentLabFormat.StateName(graph.StartState))),
            new FormattedLine(0, AgentLabFormat.PriorityAttribute(starter.Priority)), new FormattedLine(0, AgentLabFormat.GraphPriorityAttribute(graph.Priority)),
            new FormattedLine(0, AgentLabFormat.BehaviourHeader(graph.Name))], "", "   ", "\n");
        Assert.StartsWith(head, text);
        Assert.EndsWith("\n" + AgentLabFormat.CloseBrace + "\n", text);
    }

    // The lines of a state as the decompiler writes them, made of the formatter's pieces; the commands as they're decompiled
    private static List<FormattedLine> StateLines(PS2BehaviourState state, int index, string? child, List<List<string>> commands)
    {
        var lines = new List<FormattedLine>();
        var packet = state.ControlPacket == null ? null : AgentLabFormat.ControlPacketName(index);
        if (packet != null)
        {
            lines.AddRange(AgentLabFormat.ControlPacket(packet, state.ControlPacket!));
        }

        lines.Add(new FormattedLine(0, ""));
        var firstIsCompletion = state.Bodies.Count > 0 && (state.Bodies[0].Condition == null || state.Bodies[0].Condition.IsPlainNext);
        var slot = state.UsesObjectSlot ? ((ITwinBehaviourState.ObjectBehaviourSlots)state.BehaviourIndexOrSlot).ToString() : null;
        lines.AddRange(AgentLabFormat.StateAttributes(packet, slot, state.Interrupting, state.HasCompletionBody && !firstIsCompletion).Select(attribute => new FormattedLine(0, attribute)));
        lines.Add(new FormattedLine(0, AgentLabFormat.StateHeader(AgentLabFormat.StateName(index), state.UsesObjectSlot ? null : AgentLabFormat.ChildReference(state.BehaviourIndexOrSlot, child))));
        for (var j = 0; j < state.Bodies.Count; j++)
        {
            var body = state.Bodies[j];
            var condition = body.Condition;
            if (state.HasCompletionBody && j == 0 && condition.IsPlainNext)
            {
                lines.Add(new FormattedLine(1, AgentLabFormat.CompletionHead));
                lines.AddRange(AgentLabFormat.BodyValues(condition.Threshold, condition.TimeWindow, condition.Weight, body.RestartsState, true).Select(value => new FormattedLine(2, value)));
            }
            else if (condition.IsPlainElse)
            {
                lines.Add(new FormattedLine(1, AgentLabFormat.ElseHead));
                lines.AddRange(AgentLabFormat.BodyValues(condition.Threshold, condition.TimeWindow, condition.Weight, body.RestartsState, true).Select(value => new FormattedLine(2, value)));
            }
            else
            {
                var name = PS2BehaviourGraph.GetAgentLabDefs().GetCondition(condition.ConditionIndex).Name;
                lines.Add(new FormattedLine(1, AgentLabFormat.IfHead(name, condition.ReadsParameter ? condition.Parameter.ToString() : "", condition.NotGate, condition.Threshold)));
                lines.AddRange(AgentLabFormat.BodyValues(condition.Threshold, condition.TimeWindow, condition.Weight, body.RestartsState, false).Select(value => new FormattedLine(2, value)));
            }

            lines.AddRange(commands[j].Select(command => new FormattedLine(2, command)));
            if (body.HasStateJump)
            {
                lines.Add(new FormattedLine(2, AgentLabFormat.Execute(AgentLabFormat.StateName(body.JumpToState))));
            }

            lines.Add(new FormattedLine(1, AgentLabFormat.CloseBrace));
        }

        lines.Add(new FormattedLine(0, AgentLabFormat.CloseBrace));
        lines.Add(new FormattedLine(0, ""));
        return lines;
    }

    // A new packet's text is the decompiler's of a packet made anew
    [Fact]
    public void ANewControlPacketIsTheDecompilersOfOneMadeAnew()
    {
        var (graph, starter) = MakeUpGraph();
        graph.ScriptStates[4].ControlPacket = new TwinBehaviourControlPacket();
        var text = Decompile(Read(Bytes(graph)), starter);
        var packet = AgentLabScript.Parse(text).Behaviour!.FindPacket("ControlPacket_4")!;

        var expected = AgentLabFormat.Text(AgentLabFormat.NewControlPacket("ControlPacket_4"), "   ", "   ", "\n");

        Assert.Equal(expected, text[LineStart(text, packet.Span.Start)..(text.IndexOf('\n', packet.Span.End) + 1)]);
        Assert.Contains("      data {\n      }\n", expected);
        Assert.Equal(19, AgentLabFormat.PacketSettings(new TwinBehaviourControlPacket()).Count);
        Assert.All(AgentLabFormat.PacketSettings(new TwinBehaviourControlPacket()), setting => Assert.True(setting.Value is "false" || setting.Value.StartsWith("NO_") || setting.Value == "WORLD_SPACE", setting.Value));
    }

    [Theory]
    [InlineData("COM_X", "COM_X")]
    [InlineData("_a1", "_a1")]
    [InlineData("state", "\"state\"")]
    [InlineData("Priority", "\"Priority\"")]
    [InlineData("eof", "\"eof\"")]
    [InlineData("threshold", "\"threshold\"")]
    [InlineData("res://Global PS2/BehaviourGraph/COM_X", "\"res://Global PS2/BehaviourGraph/COM_X\"")]
    [InlineData("12", "\"12\"")]
    [InlineData("1a", "\"1a\"")]
    [InlineData("", "\"\"")]
    [InlineData("a\"b", "'a\"b'")]
    [InlineData("it's", "\"it's\"")]
    public void ReferencesAreBareWhenTheyCanBeAndQuotedOtherwise(string reference, string written)
    {
        Assert.Equal(written, AgentLabFormat.Reference(reference));
        // and they read back as what they are, in a state's parentheses
        var child = AgentLabFragment.Parse(FragmentKind.BehaviourReference, written).Reference!;
        Assert.Equal((reference, AgentLabLexer.IsIdentifier(written)), (child.Reference, child.IsName));
    }

    [Fact]
    public void ReferencesOfBothQuotesCantBeWritten()
    {
        Assert.Throws<ArgumentException>(() => AgentLabFormat.Reference("a\"b'c"));
        Assert.Throws<ArgumentNullException>(() => AgentLabFormat.Reference(null!));
    }

    [Theory]
    [InlineData(0.5f, "0.5")]
    [InlineData(2.0f, "2.0")]
    [InlineData(-0.0f, "-0.0")]
    [InlineData(1e30f, "1E+30")]
    [InlineData(-30.0f, "-30.0")]
    [InlineData(float.NaN, "NaN")]
    [InlineData(float.PositiveInfinity, "Infinity")]
    [InlineData(1e-40f, "1E-40")]
    public void FloatsAreTheirLiteralsOrTheirRoundTripText(float value, string written)
    {
        Assert.Equal(written, AgentLabFormat.Float(value));
    }

    // Threshold (else and completion only, when not 0.5), window (when not 0), weight (when not 1 / threshold), restart (when set)
    [Theory]
    [InlineData(0.5f, 0.0f, 2.0f, false, true, new string[0])]
    [InlineData(0.25f, 0.2f, 1.0f, true, true, new[] { "threshold = 0.25;", "window = 0.2;", "weight = 1.0;", "restart = true;" })]
    [InlineData(0.25f, 0.2f, 1.0f, true, false, new[] { "window = 0.2;", "weight = 1.0;", "restart = true;" })]
    [InlineData(0.25f, 0.0f, 4.0f, false, true, new[] { "threshold = 0.25;" })]
    [InlineData(0.0f, -0.0f, 1e30f, false, false, new string[0])]
    public void BodyValuesAreTheDecompilersInItsOrder(float threshold, float window, float weight, bool restart, bool thresholdStatement, string[] values)
    {
        Assert.Equal(values, AgentLabFormat.BodyValues(threshold, window, weight, restart, thresholdStatement));
    }

    [Fact]
    public void HeadsAndLinesAreTheDecompilers()
    {
        Assert.Equal("if Random() < 0.25 {", AgentLabFormat.IfHead("Random", "", true, 0.25f));
        Assert.Equal("if HeadLookingAtFocus(2) > 0.5", AgentLabFormat.IfCondition("HeadLookingAtFocus", "2", false, "0.5"));
        Assert.Equal(("else {", "completion {", "execute State_3;"), (AgentLabFormat.ElseHead, AgentLabFormat.CompletionHead, AgentLabFormat.Execute("State_3")));
        Assert.Equal("state S(\"res://a\") {", AgentLabFormat.StateHeader("S", AgentLabFormat.Reference("res://a")));
        Assert.Equal("state S() {", AgentLabFormat.StateHeader("S", null));
        // a child is the writing rule's: a name or URI, its number when nothing names it, none for -1
        Assert.Equal(("COM_X", "12", "\"state\"", (string?)null), (AgentLabFormat.ChildReference(12, "COM_X"), AgentLabFormat.ChildReference(12, null),
            AgentLabFormat.ChildReference(3, "state"), AgentLabFormat.ChildReference(AgentLabFormat.NoChild, "COM_X")));
        Assert.Equal("state S(12) {", AgentLabFormat.StateHeader("S", AgentLabFormat.ChildReference(12, null)));
        Assert.Equal(["[ControlPacket(P)]", "[UseObjectSlot(OnTouch)]", "[Interrupting]", "[SkipFirstBody]"], AgentLabFormat.StateAttributes("P", "OnTouch", true, true));
        Assert.Empty(AgentLabFormat.StateAttributes(null, null, false, false));
        Assert.Equal(("State_3", "ControlPacket_3", "restart = false;"), (AgentLabFormat.StateName(3), AgentLabFormat.ControlPacketName(3), AgentLabFormat.RestartStatement(false)));
        // a line's indent is its depth's units past the one given, an empty line has none
        Assert.Equal("\tA {\r\n\r\n\t    B;\r\n", AgentLabFormat.Text([new FormattedLine(0, "A {"), new FormattedLine(3, ""), new FormattedLine(2, "B;")], "\t", "  ", "\r\n"));
    }

    internal static (PS2BehaviourGraph Graph, TwinBehaviourStarter Starter) MakeUpGraph()
    {
        var graph = new PS2BehaviourGraph { Name = "TEST", StartState = 1, Priority = 3 };
        graph.SetID(12);
        var completion = new PS2BehaviourStateBody { Condition = Condition(0, 0.75f, 2.0f), RestartsState = true, HasStateJump = true, JumpToState = 0 };
        var collidable = new PS2BehaviourStateBody { Condition = Condition(1, -0.0f, 1e30f) };
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 5, Arguments = [] });
        var fallback = new PS2BehaviourStateBody { Condition = Condition(2, 1.0f, 1.0f, window: 0.2f), HasStateJump = true, JumpToState = 1 };
        // a selector (integer data) in the second float slot
        var packet = Packet(2.5f, 3);
        packet.Bytes[0] = 1;
        packet.Floats.Add(5);
        var state0 = new PS2BehaviourState { HasCompletionBody = true, Interrupting = true, BehaviourIndexOrSlot = 7, ControlPacket = packet, Bodies = [completion, collidable, fallback] };
        var random = new PS2BehaviourStateBody { Condition = Condition(3, 0.25f, 1e30f, notGate: true), HasStateJump = true, JumpToState = 0 };
        var looking = new PS2BehaviourStateBody { Condition = new TwinBehaviourCondition { ConditionIndex = 40, Parameter = 2, Threshold = 0.5f, Weight = 2.0f } };
        var state1 = new PS2BehaviourState { UsesObjectSlot = true, BehaviourIndexOrSlot = 3, Bodies = [random, looking] };
        // a first body run on completion that isn't a completion block
        var skipped = new PS2BehaviourStateBody { Condition = Condition(1, 0.5f, 2.0f), HasStateJump = true, JumpToState = 3 };
        var state2 = new PS2BehaviourState { HasCompletionBody = true, BehaviourIndexOrSlot = 9, ControlPacket = Packet(-1.0f, 0), Bodies = [skipped] };
        var state3 = new PS2BehaviourState { BehaviourIndexOrSlot = 5 };
        var state4 = new PS2BehaviourState();
        graph.ScriptStates = [state0, state1, state2, state3, state4];
        var starter = new TwinBehaviourStarter { Priority = 1 };
        starter.SetID(11);
        starter.Assigners.Add(new TwinBehaviourAssigner { AssignType = TwinBehaviourAssigner.AssignTypeID.GLOBAL_AGENT, RefListIndex = 19 });
        // read from its bytes like the game's, which numbers the states and packets
        return (Read(Bytes(graph)), starter);
    }

    internal static PS2BehaviourGraph Read(byte[] bytes)
    {
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        return read;
    }

    // The children by name, a reserved word and a reference with a double quote, by their behaviours' IDs
    internal static string Decompile(PS2BehaviourGraph graph, TwinBehaviourStarter starter)
    {
        var names = new TableReferenceNames();
        foreach (var (id, name) in ChildNames)
        {
            names.Add(AgentLabReferenceKind.Behaviour, id, name);
        }

        return AgentLabDecompiler.Decompile(graph, new DefaultGraphResolver(new DefaultStarterResolver(starter, null), names)).ReplaceLineEndings("\n");
    }

    private static TwinBehaviourCondition Condition(ushort index, float threshold, float weight, float window = 0.0f, bool notGate = false)
    {
        return new TwinBehaviourCondition { ConditionIndex = index, Threshold = threshold, Weight = weight, TimeWindow = window, NotGate = notGate };
    }

    // MoveSpeed in the first float slot, Yaw an instance's float
    private static TwinBehaviourControlPacket Packet(float moveSpeed, byte instanceFloat)
    {
        var packet = new TwinBehaviourControlPacket { Translates = true, YawFaces = true };
        packet.Bytes.AddRange([0xFF, 0xFF, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, (byte)(0x80 + instanceFloat)]);
        packet.Floats.Add(BitConverter.SingleToUInt32Bits(moveSpeed));
        return packet;
    }

    internal static byte[] Bytes(ITwinItem item)
    {
        item.Compile();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        return stream.ToArray();
    }

    private static int LineStart(string text, int offset) => offset <= 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
}
