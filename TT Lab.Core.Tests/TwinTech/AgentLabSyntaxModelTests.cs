using System.Text;
using TT_Lab.AssetData.Code.Behaviour;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using CompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Compiler.DefaultGraphResolver;
using DecompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Decompiler.DefaultGraphResolver;

namespace TT_Lab.Tests.TwinTech;

public class AgentLabSyntaxModelTests
{
    // A graph of what the decompiler writes: a starter, packets, a completion and an else body, every value, arguments of every kind
    // it writes, children by name, string and index, an object slot and a state ending the behaviour
    private static readonly Lazy<(PS2BehaviourGraph Graph, string Script)> Decompiled = new(MakeUpGraph);

    private static string Script => Decompiled.Value.Script;

    [Fact]
    public void TheNewGraphsTemplateReadsIntoItsStates()
    {
        var text = BehaviourGraphData.Template;

        var script = AgentLabScript.Parse(text);

        Assert.Null(script.Error);
        var behaviour = script.Behaviour!;
        Assert.Equal("COM_RENAME_ME", behaviour.Name);
        Assert.Equal(["StartingState", "NextState"], behaviour.States.Select(state => state.Name));
        Assert.Equal(("StartingState", "20"), (behaviour.StartFrom!.Value, behaviour.Priority!.Value));
        Assert.Null(behaviour.GraphPriority);
        Assert.Same(behaviour.States[0], behaviour.StartState);
        Assert.StartsWith("starter {", Text(text, behaviour.Starter!.Value));
        Assert.Empty(behaviour.ControlPackets);
        Assert.Empty(behaviour.Consts);

        var start = behaviour.States[0];
        Assert.Equal([BodyKind.If, BodyKind.Else], start.Bodies.Select(body => body.Kind));
        var collidable = start.Bodies[0];
        Assert.Equal(("IsCollidable", null, "0.5", false), (collidable.Condition!.Name, collidable.Condition.ParameterText, collidable.Threshold!.Text, collidable.IsNot));
        Assert.Equal("0.2", collidable.Window!.Text);
        Assert.Equal("window = 0.2;", Text(text, collidable.Window.StatementSpan!.Value));
        Assert.Equal(["DoAnimation"], collidable.Commands.Select(command => command.Name));
        Assert.Equal([ArgumentKind.Fields, ArgumentKind.Number, ArgumentKind.Number, ArgumentKind.Number, ArgumentKind.Number, ArgumentKind.Fields],
            collidable.Commands[0].Arguments.Select(argument => argument.Kind));
        Assert.Equal(["NextState", "NextState"], start.Bodies.Select(body => body.Execute!.Target));
        Assert.Empty(behaviour.States[1].Bodies);
        Assert.Equal((null, true), (behaviour.States[1].Child.Reference, behaviour.States[1].Child.Span.IsEmpty));

        // Comments after something on their line trail it, the others stand alone; a state's own are the lines right above it
        var commented = text.Split('\n').Where(line => line.Contains("//")).ToList();
        Assert.Equal(commented.Select(line => line[line.IndexOf("//")..].TrimEnd('\r')), script.Comments.Select(comment => comment.Text));
        Assert.Equal(commented.Select(line => line[..line.IndexOf("//")].Trim().Length > 0), script.Comments.Select(comment => comment.IsTrailing));
        Assert.Equal(6, script.Comments.Count(comment => comment.IsTrailing));
        Assert.Empty(start.LeadingComments);
        Assert.Equal(["// A state without bodies ends the behaviour"], behaviour.States[1].LeadingComments.Select(comment => comment.Text));

        Assert.Equal(text.Contains("\r\n") ? "\r\n" : "\n", script.NewLine);
        // Its 4 spaces stay 4 (the design's decision 6): the step from a state's line to its bodies'
        var lines = text.Split('\n');
        var stateLine = lines.Single(line => line.TrimStart().StartsWith("state StartingState"));
        var bodyLine = lines.Single(line => line.TrimStart().StartsWith("if IsCollidable"));
        Assert.Equal("    ", script.IndentUnit);
        Assert.Equal(Indent(bodyLine), Indent(stateLine) + script.IndentUnit);
        AssertModel(script);
        // a checkout of either end of line
        foreach (var newLine in new[] { "\n", "\r\n" })
        {
            var again = AgentLabScript.Parse(text.ReplaceLineEndings(newLine));
            Assert.Equal((Describe(script), script.Comments.Count, newLine, script.IndentUnit), (Describe(again), again.Comments.Count, again.NewLine, again.IndentUnit));
        }
    }

    [Fact]
    public void DecompiledGraphsReadIntoWhatTheBytecodeHas()
    {
        var graph = Decompiled.Value.Graph;

        var script = AgentLabScript.Parse(Script);

        Assert.Null(script.Error);
        var behaviour = script.Behaviour!;
        Assert.Equal(("TEST", "State_1", "1", "3"), (behaviour.Name, behaviour.StartFrom!.Value, behaviour.Priority!.Value, behaviour.GraphPriority!.Value));
        Assert.Same(behaviour.States[1], behaviour.StartState);
        Assert.Equal("starter {", Text(Script, behaviour.Starter!.Value).Split('\n')[0]);
        Assert.Equal(graph.ScriptStates.Count, behaviour.States.Count);
        Assert.Equal(graph.ScriptStates.Select((_, i) => $"State_{i}"), behaviour.States.Select(state => state.Name));
        Assert.Equal(Enumerable.Range(0, 4), behaviour.States.Select(state => state.Index));
        Assert.Equal(graph.ScriptStates.Select(state => state.Bodies.Count), behaviour.States.Select(state => state.Bodies.Count));
        Assert.Equal(graph.ScriptStates.SelectMany(state => state.Bodies).Select(body => body.Commands.Count), behaviour.States.SelectMany(state => state.Bodies).Select(body => body.Commands.Count));
        Assert.Equal(graph.ScriptStates.Count(state => state.ControlPacket != null), behaviour.ControlPackets.Count);

        // Children by name, string and index, an object slot and attributes
        var states = behaviour.States;
        Assert.Equal([("COM_CHILD", true), (null, false), ("res://Global PS2/BehaviourGraph/COM_OTHER", false), ("5", false)],
            states.Select(state => ((string?)state.Child.Reference, state.Child.IsName)));
        Assert.Equal(["COM_CHILD", "()", "\"res://Global PS2/BehaviourGraph/COM_OTHER\"", "\"5\""],
            states.Select(state => state.Child.Reference == null ? Text(Script, state.Child.ParenSpan!.Value) : Text(Script, state.Child.Span)));
        Assert.Equal([null, "OnTouch", null, null], states.Select(state => state.ObjectSlot?.Value));
        Assert.Equal(["ControlPacket_0", null, "ControlPacket_2", null], states.Select(state => state.ControlPacket?.Value));
        Assert.Equal([true, false, false, false], states.Select(state => state.Interrupting != null));
        Assert.All(states, state => Assert.Null(state.SkipFirstBody));
        Assert.Equal([AttributeKind.ControlPacket, AttributeKind.Interrupting], states[0].Attributes.Select(attribute => attribute.Kind));
        Assert.Equal("state State_0(COM_CHILD)", Text(Script, states[0].HeaderSpan));
        Assert.Equal(["{", "}"], new[] { states[0].OpenBrace, states[0].CloseBrace }.Select(brace => Text(Script, brace)));

        // Packets: their settings and data as they're written, and the states using them
        Assert.Equal(["ControlPacket_0", "ControlPacket_2"], behaviour.ControlPackets.Select(packet => packet.Name));
        var packet = behaviour.FindPacket("ControlPacket_0")!;
        Assert.Equal(19, packet.Settings.Count);
        Assert.Equal(("Translates", "true"), (packet.Settings[4].Name, packet.Settings[4].ValueText));
        Assert.Equal([("MoveSpeed", "2.5"), ("Yaw", "InstanceFloat[3]")], packet.Data.Select(value => (value.Name, value.ValueText)));
        Assert.Equal(["State_0"], packet.UsedBy);
        Assert.Equal(["State_2"], behaviour.FindPacket("ControlPacket_2")!.UsedBy);
        Assert.StartsWith("{", Text(Script, packet.SettingsBraces!.Value));
        Assert.EndsWith("}", Text(Script, packet.DataBraces!.Value));
        Assert.Null(behaviour.FindPacket("ControlPacket_1"));

        // Bodies: completion and else are their keyword, an if its condition; values in the head or as statements, verbatim
        var bodies = states[0].Bodies;
        Assert.Equal([BodyKind.Completion, BodyKind.If, BodyKind.Else], bodies.Select(body => body.Kind));
        Assert.Equal(["completion", "if IsCollidable() > -0.0", "else"], bodies.Select(body => Text(Script, body.HeadSpan)));
        Assert.Null(bodies[0].Condition);
        Assert.Null(bodies[0].ComparisonSpan);
        Assert.Equal(("true", "restart = true;"), (bodies[0].Restart!.Text, Text(Script, bodies[0].Restart!.StatementSpan!.Value)));
        Assert.Equal(("-0.0", true), (bodies[1].Threshold!.Text, bodies[1].Threshold!.InHead));
        Assert.Equal((">", false), (Text(Script, bodies[1].ComparisonSpan!.Value), bodies[1].IsNot));
        Assert.Equal(("1.0", false, "threshold = 1.0;"), (bodies[2].Threshold!.Text, bodies[2].Threshold!.InHead, Text(Script, bodies[2].Threshold!.StatementSpan!.Value)));
        Assert.Equal("0.2", bodies[2].Window!.Text);
        Assert.Null(bodies[2].Weight);
        Assert.Equal(["State_0", null, "State_1"], bodies.Select(body => body.Execute?.Target));
        Assert.Equal("execute State_0;", Text(Script, bodies[0].Execute!.Span));
        var random = states[1].Bodies[0];
        Assert.Equal(("Random", true, "<", "0.25", "1E+30"), (random.Condition!.Name, random.IsNot, Text(Script, random.ComparisonSpan!.Value), random.Threshold!.Text, random.Weight!.Text));
        var looking = states[1].Bodies[1].Condition!;
        Assert.Equal(("HeadLookingAtFocus", "2", "HeadLookingAtFocus(2)"), (looking.Name, looking.ParameterText, Text(Script, looking.CallSpan)));
        Assert.Equal(new TextSpan(random.Condition.CallSpan.End - 1, 0), random.Condition.ParameterSpan);
        Assert.Equal([0, 1], states[1].Bodies.Select(body => body.Index));

        // Commands and their arguments as they're written
        var commands = bodies[1].Commands;
        Assert.Equal(["DoAnimation", "SetKey", "NextKey", "PositionWarp", "AddLives"], commands.Select(command => command.Name));
        Assert.Equal("DoAnimation({slotCount = 1}, 1.5, Prop(3), Raw(0x12345678), 2.0, {slots0 = 7});", commands[0].Text);
        Assert.Equal([(ArgumentKind.Fields, "{slotCount = 1}"), (ArgumentKind.Number, "1.5"), (ArgumentKind.Tagged, "Prop(3)"), (ArgumentKind.Tagged, "Raw(0x12345678)"),
            (ArgumentKind.Number, "2.0"), (ArgumentKind.Fields, "{slots0 = 7}")], commands[0].Arguments.Select(argument => (argument.Kind, argument.Text)));
        Assert.Empty(commands[2].Arguments);
        Assert.Equal(["{}", "-30.0", "-0.0", "1E+30", "0x7FC00000"], commands[3].Arguments.Select(argument => argument.Text));
        Assert.All(commands[3].Arguments.Skip(1), argument => Assert.Equal(ArgumentKind.Number, argument.Kind));
        Assert.Equal((ArgumentKind.Number, "0x80000000"), (commands[4].Arguments[0].Kind, commands[4].Arguments[0].Text));
        Assert.Equal("AddLives", Text(Script, commands[4].NameSpan));

        Assert.Equal("\n", script.NewLine);
        Assert.Equal("   ", script.IndentUnit);
        Assert.Empty(script.Comments);
        AssertModel(script);
    }

    // The decompiler writes a packet per state, a packet two states name is used by both
    [Fact]
    public void SharedPacketsAreUsedByEveryStateNamingThem()
    {
        var text = Script.Replace("[ControlPacket(ControlPacket_2)]", "[ControlPacket(ControlPacket_0)]");

        var behaviour = AgentLabScript.Parse(text).Behaviour!;

        Assert.Equal(["State_0", "State_2"], behaviour.FindPacket("ControlPacket_0")!.UsedBy);
        Assert.Empty(behaviour.FindPacket("ControlPacket_2")!.UsedBy);
    }

    [Fact]
    public void CommentsAreKeptWithTheStatesTheyreAbove()
    {
        var text = Script
            .Replace("   [ControlPacket(ControlPacket_0)]\n", "   // Moves\n   // and waits\n   [ControlPacket(ControlPacket_0)]\n")
            .Replace("   [UseObjectSlot(OnTouch)]\n", "   // Not about State_1\n\n   [UseObjectSlot(OnTouch)]\n")
            .Replace("execute State_0;\n      }\n      if IsCollidable()", "execute State_0; // jumps\n      }\n      if IsCollidable()")
            .Replace("if Random() < 0.25 {\n", "if Random() < 0.25 { // head\n");

        var script = AgentLabScript.Parse(text);

        Assert.Null(script.Error);
        Assert.Equal([("// Moves", false), ("// and waits", false), ("// jumps", true), ("// Not about State_1", false), ("// head", true)],
            script.Comments.Select(comment => (comment.Text, comment.IsTrailing)));
        Assert.All(script.Comments, comment => Assert.Equal(comment.Text, Text(text, comment.Span)));
        var states = script.Behaviour!.States;
        Assert.Equal(["// Moves", "// and waits"], states[0].LeadingComments.Select(comment => comment.Text));
        Assert.Same(script.Comments[0], states[0].LeadingComments[0]);
        // a blank line between a comment and a state makes the comment the state's no more
        Assert.Empty(states[1].LeadingComments);
        Assert.Equal(Describe(AgentLabScript.Parse(Script)), Describe(script));
        AssertModel(script);

        // and they change nothing it compiles to
        Assert.Equal(Compiled(Script), Compiled(text));
    }

    [Fact]
    public void CrLfScriptsReadTheSame()
    {
        var text = Script.Replace("\n", "\r\n");

        var script = AgentLabScript.Parse(text);

        Assert.Null(script.Error);
        Assert.Equal("\r\n", script.NewLine);
        Assert.Equal("   ", script.IndentUnit);
        Assert.Equal(Describe(AgentLabScript.Parse(Script)), Describe(script));
        AssertModel(script);
        var lines = text.Split("\r\n");
        var state = script.Behaviour!.States[2];
        Assert.Equal(state.NameSpan.Start, script.OffsetOf(LineOf(lines, "state State_2") + 1, lines[LineOf(lines, "state State_2")].IndexOf("State_2") + 1));
    }

    // Two states of a name are both there, the compiler is the one to turn them down
    [Fact]
    public void DuplicateStatesAreKept()
    {
        const string text = "behaviour A {\n   [ControlPacket(P)]\n   state S() {\n      else {\n         execute S;\n      }\n   }\n\n   [ControlPacket(P)]\n" +
                            "   state S(COM_X) {\n   }\n\n   packet P {\n   }\n}\n";

        var script = AgentLabScript.Parse(text);

        Assert.Null(script.Error);
        var behaviour = script.Behaviour!;
        Assert.Equal([("S", 0), ("S", 1)], behaviour.States.Select(state => (state.Name, state.Index)));
        Assert.Same(behaviour.States[0], behaviour.FindState("S"));
        Assert.Same(behaviour.States[0], behaviour.StartState);
        Assert.Equal("COM_X", behaviour.States[1].Child.Reference);
        Assert.Equal(["S", "S"], behaviour.FindPacket("P")!.UsedBy);
        Assert.Null(behaviour.FindState("T"));
        // a packet with neither block has no braces of either
        Assert.Equal((null, null), (behaviour.ControlPackets[0].SettingsBraces, behaviour.ControlPackets[0].DataBraces));
        AssertModel(script);
    }

    [Fact]
    public void ElementsAreFoundByWhereTheyAre()
    {
        var script = AgentLabScript.Parse(Script);
        var behaviour = script.Behaviour!;

        foreach (var state in behaviour.States)
        {
            Assert.Equal((state, null, null), script.ElementAt(state.NameSpan.Start));
            Assert.Equal((state, null, null), script.ElementAt(state.Span.Start));
            Assert.Equal((state, null, null), script.ElementAt(state.CloseBrace.Start));
            // right after the state is still the state, like a caret after it
            Assert.Equal((state, null, null), script.ElementAt(state.Span.End));
            foreach (var body in state.Bodies)
            {
                Assert.Equal((state, body, null), script.ElementAt(body.HeadSpan.Start));
                Assert.Equal((state, body, null), script.ElementAt(body.Span.End));
                foreach (var command in body.Commands)
                {
                    Assert.Equal((state, body, command), script.ElementAt(command.Span.Start));
                    Assert.Equal((state, body, command), script.ElementAt(command.Span.End - 1));
                    Assert.Equal((state, body, command), script.ElementAt(command.Span.End));
                }
            }
        }

        Assert.Equal(default, script.ElementAt(behaviour.ControlPackets[0].Span.Start));
        Assert.Equal(default, script.ElementAt(0));
        Assert.Equal(default, script.ElementAt(-1));
        Assert.Equal(default, script.ElementAt(Script.Length + 5));
        // the blank lines between two states are neither's
        Assert.Equal(default, script.ElementAt(behaviour.States[0].Span.End + 1));
        // of two elements one after the other, the one with the character there
        var both = AgentLabScript.Parse("behaviour A {\n   state S() {\n      else {\n         A();B();\n      }\n   }\n}\n");
        var commands = both.Behaviour!.States[0].Bodies[0].Commands;
        Assert.Same(commands[1], both.ElementAt(commands[0].Span.End).Command);
        Assert.Equal(default, AgentLabScript.Parse("Foo();").ElementAt(0));
    }

    [Fact]
    public void LinesAndColumnsAreTheLexers()
    {
        var text = Script.Replace("\n", "\r\n").Replace("   [Interrupting]\r\n", "\t[Interrupting]\r\r\n");
        var script = AgentLabScript.Parse(text);

        foreach (var token in AgentLabLexer.Tokenize(text).Tokens)
        {
            Assert.Equal(token.Start, script.OffsetOf(token.Line, token.Column));
            Assert.Equal((token.Line, token.Column), script.PositionOf(token.Start));
        }

        // A column past its line's end is the end of the line, a line past the text's end the text's end
        Assert.Equal(text.IndexOf("\r\n"), script.OffsetOf(1, 1000));
        Assert.Equal(text.Length, script.OffsetOf(1000, 1));
        Assert.Equal((1, 1), script.PositionOf(-5));
        Assert.Throws<ArgumentOutOfRangeException>(() => script.OffsetOf(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => script.OffsetOf(1, 0));
        var lone = AgentLabScript.Parse("a\rb\nc");
        Assert.Equal((2, (1, 3), 4, 3), (lone.OffsetOf(1, 3), lone.PositionOf(2), lone.OffsetOf(2, 1), lone.OffsetOf(1, 9)));
    }

    // A state's first body starting its own line past its state's line first, where edits nest (the first case is the new graph
    // template's layout); else the first state or other member past the behaviour's line; else 3 spaces
    [Theory]
    [InlineData("behaviour A {\n     state S() {\n         else {\n         }\n     }\n}\n", "    ")]
    [InlineData("behaviour A {\n  state S() { else { } }\n  state T() {\n      else {\n      }\n  }\n}\n", "    ")]
    [InlineData("behaviour A {\n  [Interrupting]\n  state S() {\n        else {\n        }\n  }\n}\n", "      ")]
    [InlineData("behaviour A {\n\tstate S() {\n    else {\n    }\n\t}\n}\n", "\t")]
    [InlineData("behaviour A { state S() {\n      else {\n      }\n   }\n}\n", "   ")]
    [InlineData("behaviour A {\n\tstate S() {\n\t}\n}\n", "\t")]
    [InlineData("  behaviour A {\n      state S() {\n      }\n  }\n", "    ")]
    [InlineData("[Priority(1)]\nbehaviour A {\n  starter {\n  }\n}\n", "  ")]
    [InlineData("behaviour A {\n     packet P {\n     }\n\n     state S() {\n     }\n}\n", "     ")]
    [InlineData("behaviour A { state S() { } }", "   ")]
    [InlineData("behaviour A {\n  packet P { }  state S() {\n  }\n}\n", "   ")]
    [InlineData("\tbehaviour A {\n  state S() {\n  }\n}\n", "   ")]
    [InlineData("behaviour A {\n}\n", "   ")]
    [InlineData("[GlobalIndex(3)]\n[InstanceType(Crate)]\nlibrary L {\n  behaviour B {\n  }\n  Make(2);\n}\n", "   ")]
    [InlineData("behaviour {", "   ")]
    public void TheIndentUnitIsTheScripts(string text, string unit)
    {
        Assert.Equal(unit, AgentLabScript.Parse(text).IndentUnit);
    }

    [Fact]
    public void ScriptsOfOtherThingsHaveNoBehaviour()
    {
        var library = AgentLabScript.Parse("[GlobalIndex(3)]\n[InstanceType(Crate)]\nlibrary L {\n   behaviour B {\n      DoIt(1); // one\n   }\n   Make(2);\n}\n");
        var commands = AgentLabScript.Parse("Foo(1);\n// two\nBar();\n");
        var definitions = AgentLabScript.Parse("action A(int a) : 1;\n");

        Assert.All(new[] { library, commands, definitions }, script =>
        {
            Assert.Null(script.Error);
            Assert.Null(script.Behaviour);
        });
        Assert.Equal([("// one", true)], library.Comments.Select(comment => (comment.Text, comment.IsTrailing)));
        Assert.Equal([("// two", false)], commands.Comments.Select(comment => (comment.Text, comment.IsTrailing)));
    }

    [Theory]
    [InlineData("behaviour A {\n   state S() {\n      if Else() >= 0.5 {\n", 45, 2, 3, 17, "Write >, the game only compares greater than")]
    [InlineData("// what it does\nbehaviour {", 26, 1, 2, 11, "expected Identifier")]
    [InlineData("behaviour A {", 13, 0, 1, 14, "Unexpected token type Eof")]
    [InlineData("SetShadow({}, 99999999999, 10.0, 0);", 14, 11, 1, 15, "Invalid number 99999999999")]
    [InlineData("", 0, 0, 1, 1, "expected Library")]
    [InlineData(null, 0, 0, 1, 1, "expected Library")]
    public void ScriptsThatDontParseHaveTheirError(string? text, int offset, int length, int line, int column, string message)
    {
        var script = AgentLabScript.Parse(text!);

        Assert.Null(script.Behaviour);
        var error = script.Error!;
        Assert.Equal((offset, length, line, column), (error.Offset, error.Length, error.Line, error.Column));
        Assert.Equal(new TextSpan(offset, length), error.Span);
        Assert.Contains(message, error.Message);
        Assert.Equal($"({line}:{column}) {error.Message}", error.ToString());
        Assert.Equal(text ?? "", script.Text);
        Assert.Equal(text?.StartsWith("//") == true ? 1 : 0, script.Comments.Count);
        Assert.Equal((null, null, null), script.ElementAt(offset));
    }

    // The error is the one the compiler's checks give, what the code editor shows: a character no token is made of named
    [Theory]
    [InlineData("behaviour A {\n   state S() {\n      else {\n         X(@);\n      }\n   }\n}\n", "Unknown character '@'")]
    [InlineData("behaviour A {\n   state S() {\n      if Random() > 0.5 # {\n      }\n   }\n}\n", "Unknown character '#'")]
    [InlineData("Foo(1);\nBar(x.y);\n", "Unknown character '.'")]
    [InlineData("SetShadow({}, 1.0,\u200B 10.0, 0);", "Unknown character U+200B")]
    [InlineData("behaviour A {\n   state S() {\n      if Else() >= 0.5 {\n", "Write >, the game only compares greater than")]
    [InlineData("SetShadow({}, 99999999999, 10.0, 0);", "Invalid number 99999999999")]
    [InlineData("behaviour A {", "Unexpected token type Eof")]
    public void ErrorsAreTheChecks(string text, string message)
    {
        var error = AgentLabScript.Parse(text).Error!;
        var checks = AgentLabCompiler.Diagnose(text, "ActionDefinitionsPs2.lab").SyntaxError!;

        Assert.Contains(message, error.Message);
        Assert.Equal((checks.Message, checks.Line, checks.Column, checks.Offset, checks.Length, checks.ToString()),
            (error.Message, error.Line, error.Column, error.Offset, error.Length, error.ToString()));
    }

    // The model is the parser's: what it takes of a behaviour's attributes (the first of each) and of a state's (the compiler the last)
    [Fact]
    public void AttributesAreTakenLikeTheParserAndCompilerTakeThem()
    {
        const string text = "[Priority(1)]\n[StartFrom(T)]\n[Priority(2)]\n[StartFrom(S)]\nbehaviour A {\n   const X = 1;\n   const Y = (X + 1) * 2;\n" +
                            "   [ControlPacket(P)]\n   [UseObjectSlot(OnSpawn)]\n   [ControlPacket(Q)]\n   [UseObjectSlot(OnTouch)]\n   [SkipFirstBody]\n" +
                            "   state S(COM_X) {\n   }\n   state T('single') {\n   }\n   packet P {\n      data {\n         Yaw = 1;\n      }\n   }\n}\n";

        var script = AgentLabScript.Parse(text);

        var behaviour = script.Behaviour!;
        Assert.Equal(("1", "T"), (behaviour.Priority!.Value, behaviour.StartFrom!.Value));
        Assert.Same(behaviour.States[1], behaviour.StartState);
        Assert.Equal(4, behaviour.Attributes.Count);
        var state = behaviour.States[0];
        Assert.Equal(("Q", "OnTouch"), (state.ControlPacket!.Value, state.ObjectSlot!.Value));
        Assert.Equal("[SkipFirstBody]", Text(text, state.SkipFirstBody!.Span));
        Assert.Null(state.SkipFirstBody.ValueSpan);
        Assert.Equal(("single", false, "'single'"), (behaviour.States[1].Child.Reference, behaviour.States[1].Child.IsName, Text(text, behaviour.States[1].Child.Span)));
        Assert.Equal([("X", "1", "const X = 1;"), ("Y", "(X + 1) * 2", "const Y = (X + 1) * 2;")],
            behaviour.Consts.Select(constant => (constant.Name, constant.ValueText, Text(text, constant.Span))));
        Assert.Null(behaviour.ControlPackets[0].SettingsBraces);
        Assert.Equal("{\n         Yaw = 1;\n      }", Text(text, behaviour.ControlPackets[0].DataBraces!.Value));
        Assert.Null(behaviour.Starter);
        // a [StartFrom] of no state starts nowhere
        Assert.Null(AgentLabScript.Parse("[StartFrom(Nowhere)]\nbehaviour A {\n   state S() {\n   }\n}\n").Behaviour!.StartState);
        AssertModel(script);
    }

    // Arguments of every kind the grammar has, written by hand: the decompiler only writes numbers, tagged literals and fields
    [Fact]
    public void ArgumentsKnowWhatTheyreWrittenAs()
    {
        const string text = "behaviour A {\n   state S() {\n      else {\n         Foo(NAME, true, \"text\", (1 + 2), TABLE[1], -X, +-(3), (4), Angle(90.0), {});\n      }\n   }\n}\n";

        var arguments = AgentLabScript.Parse(text).Behaviour!.States[0].Bodies[0].Commands[0].Arguments;

        Assert.Equal([(ArgumentKind.Const, "NAME"), (ArgumentKind.Bool, "true"), (ArgumentKind.String, "\"text\""), (ArgumentKind.Expression, "(1 + 2)"),
                (ArgumentKind.Expression, "TABLE[1]"), (ArgumentKind.Expression, "-X"), (ArgumentKind.Number, "+-(3)"), (ArgumentKind.Number, "(4)"),
                (ArgumentKind.Tagged, "Angle(90.0)"), (ArgumentKind.Fields, "{}")],
            arguments.Select(argument => (argument.Kind, argument.Text)));
    }

    [Fact]
    public void TheModelCantBeChanged()
    {
        var behaviour = AgentLabScript.Parse(Script).Behaviour!;

        Assert.Throws<NotSupportedException>(() => ((IList<StateSyntax>)behaviour.States).Add(behaviour.States[0]));
        Assert.Throws<NotSupportedException>(() => ((IList<CommandSyntax>)behaviour.States[0].Bodies[1].Commands).RemoveAt(0));
    }

    [Theory]
    [InlineData("-0.0", ArgumentKind.Number, "-0.0")]
    [InlineData(" 0x3F800000 ", ArgumentKind.Number, "0x3F800000")]
    [InlineData("Prop(3)", ArgumentKind.Tagged, "Prop(3)")]
    [InlineData("(1 + 2) // sum", ArgumentKind.Expression, "(1 + 2)")]
    [InlineData("LIMIT", ArgumentKind.Const, "LIMIT")]
    [InlineData("false", ArgumentKind.Bool, "false")]
    public void ValuesAreFragments(string text, ArgumentKind kind, string value)
    {
        var fragment = AgentLabFragment.Parse(FragmentKind.Factor, text);

        Assert.Null(fragment.Error);
        Assert.Equal((FragmentKind.Factor, text), (fragment.Kind, fragment.Text));
        Assert.Equal((kind, value, value), (fragment.Value!.Kind, fragment.Value.Text, Text(text, fragment.Value.Span)));
        Assert.Null(fragment.Condition);
        Assert.Empty(fragment.Commands);
        Assert.Null(fragment.Reference);
    }

    [Fact]
    public void ConditionsCommandsAndReferencesAreFragments()
    {
        var call = AgentLabFragment.Parse(FragmentKind.ConditionCall, "HeadLookingAtFocus( 2 )");
        Assert.Equal(("HeadLookingAtFocus", "2", new TextSpan(20, 1), new TextSpan(0, 23)), (call.Condition!.Name, call.Condition.ParameterText, call.Condition.ParameterSpan, call.Condition.CallSpan));
        var none = AgentLabFragment.Parse(FragmentKind.ConditionCall, "Random()").Condition!;
        Assert.Equal((null, new TextSpan(7, 0)), (none.ParameterText, none.ParameterSpan));

        const string commandsText = "A();\n// b\nB({x = 1}, Prop(2));";
        var commands = AgentLabFragment.Parse(FragmentKind.Commands, commandsText);
        Assert.Null(commands.Error);
        Assert.Equal(["A();", "B({x = 1}, Prop(2));"], commands.Commands.Select(command => command.Text));
        Assert.Equal([ArgumentKind.Fields, ArgumentKind.Tagged], commands.Commands[1].Arguments.Select(argument => argument.Kind));
        Assert.Equal("B", Text(commandsText, commands.Commands[1].NameSpan));

        var name = AgentLabFragment.Parse(FragmentKind.BehaviourReference, " COM_X ").Reference!;
        Assert.Equal(("COM_X", true, new TextSpan(1, 5), (TextSpan?)null), (name.Reference, name.IsName, name.Span, name.ParenSpan));
        var uri = AgentLabFragment.Parse(FragmentKind.BehaviourReference, "'res://a'").Reference!;
        Assert.Equal(("res://a", false, new TextSpan(0, 9)), (uri.Reference, uri.IsName, uri.Span));
        var empty = AgentLabFragment.Parse(FragmentKind.BehaviourReference, "  ");
        Assert.Null(empty.Error);
        Assert.Equal((null, false, new TextSpan(2, 0)), (empty.Reference!.Reference, empty.Reference.IsName, empty.Reference.Span));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentLabFragment.Parse((FragmentKind)42, "1"));
    }

    // A fragment's error is at its place in the fragment
    [Theory]
    [InlineData(FragmentKind.Factor, "0.5 x", 4, 1, 1, 5)]
    [InlineData(FragmentKind.Factor, "1 + 2", 2, 1, 1, 3)]
    [InlineData(FragmentKind.Factor, "", 0, 0, 1, 1)]
    [InlineData(FragmentKind.Factor, "99999999999", 0, 11, 1, 1)]
    [InlineData(FragmentKind.ConditionCall, "Random() > 0.5", 9, 1, 1, 10)]
    [InlineData(FragmentKind.Commands, "A();\nstate", 5, 5, 2, 1)]
    [InlineData(FragmentKind.Commands, "", 0, 0, 1, 1)]
    [InlineData(FragmentKind.BehaviourReference, ")", 0, 1, 1, 1)]
    [InlineData(FragmentKind.BehaviourReference, "-5", 0, 1, 1, 1)]
    public void FragmentsThatDontParseHaveTheirError(FragmentKind kind, string text, int offset, int length, int line, int column)
    {
        var fragment = AgentLabFragment.Parse(kind, text);

        var error = fragment.Error!;
        Assert.Equal((offset, length, line, column), (error.Offset, error.Length, error.Line, error.Column));
        Assert.Equal((null, null, null), (fragment.Value, fragment.Condition, fragment.Reference));
        Assert.Empty(fragment.Commands);
    }

    // A fragment names a character no token is made of like a script does
    [Theory]
    [InlineData(FragmentKind.Commands, "X(@);", 2, "'@'")]
    [InlineData(FragmentKind.Factor, "0.5 #", 4, "'#'")]
    [InlineData(FragmentKind.ConditionCall, "Random(\u200B)", 7, "U+200B")]
    [InlineData(FragmentKind.BehaviourReference, "COM_X.Y", 5, "'.'")]
    public void FragmentsNameUnknownCharacters(FragmentKind kind, string text, int offset, string named)
    {
        var error = AgentLabFragment.Parse(kind, text).Error!;

        Assert.Equal(($"Unknown character {named}", offset, 1, 1, offset + 1), (error.Message, error.Offset, error.Length, error.Line, error.Column));
    }

    // R4: read with its definitions a script's values are what the compiler binds them as: where something is referred to an argument, a
    // field's value or a condition's parameter is a reference, of a command given its count of arguments; a const's name there is one too
    // (the check refuses it), an expression isn't
    private static readonly string ReferencesScript =
        "behaviour REFS {\n" +
        "   const SPEED = 2;\n" +
        "   state S(COM_CHILD) {\n" +
        "      if FocusActorEquals(CRATE) > 0.5 {\n" +
        "         SendUserMessage({message = 3}, {object = 'a crate', byIndex = true}, 0, 0);\n" +
        "         AddTrail({}, {}, -1, {system = (SPARKS)}, {}, {}, {}, {}, {}, " + string.Join(", ", Enumerable.Repeat("0", 17)) + ");\n" +
        "         SetSurface({surface = \"res://Global PS2/CollisionSurface/SURF_ICE\"});\n" +
        "         SetSurface({surface = none}, 1);\n" +
        "         Foo({object = X});\n" +
        "         SendUserMessage({}, {object = 1 + 2}, 0, 0);\n" +
        "         SendUserMessage({}, { object = SPEED }, 0, 0);\n" +
        "      }\n" +
        "   }\n" +
        "   state T(\"res://PS2/BehaviourGraph/COM_OTHER\") {\n" +
        "      if AgentRef1ActorEquals(0x12) > 0.5 {\n" +
        "      }\n" +
        "   }\n" +
        "   state U() {\n" +
        "   }\n" +
        "}\n";

    private const string Definitions = "ActionDefinitionsPs2.lab";

    private static string References(AgentLabScript script) =>
        string.Join("\n", script.References.Select(site => $"{site.Kind} {site.Form} {site.Text} '{Text(script.Text, site.Span)}' {site.Owner}.{site.Parameter}.{site.Field}"));

    [Fact]
    public void ReferencesAreReadWithTheDefinitions()
    {
        var script = AgentLabScript.Parse(ReferencesScript, Definitions);

        Assert.Null(script.Error);
        Assert.Equal(Definitions, script.ActionDefinitionsFile);
        Assert.Equal(
            "Behaviour Name COM_CHILD 'COM_CHILD' S..\n" +
            "Object Name CRATE 'CRATE' FocusActorEquals.objectId.\n" +
            "Object String a crate ''a crate'' SendUserMessage.flags.object\n" +
            "CollisionSurface Number -1 '-1' AddTrail.surface.\n" +
            "ParticleSystem Name SPARKS '(SPARKS)' AddTrail.systemAndSounds.system\n" +
            "CollisionSurface String res://Global PS2/CollisionSurface/SURF_ICE '\"res://Global PS2/CollisionSurface/SURF_ICE\"' SetSurface.request.surface\n" +
            "Object Name SPEED 'SPEED' SendUserMessage.flags.object\n" +
            "Behaviour String res://PS2/BehaviourGraph/COM_OTHER '\"res://PS2/BehaviourGraph/COM_OTHER\"' T..\n" +
            "Object Number 0x12 '0x12' AgentRef1ActorEquals.objectId.", References(script));

        var states = script.Behaviour!.States;
        Assert.Equal([AgentLabReferenceForm.Name, AgentLabReferenceForm.String, null], states.Select(state => state.Child.Form));
        var condition = states[0].Bodies[0].Condition!.Parameter!;
        Assert.Equal((ArgumentKind.Reference, AgentLabReferenceKind.Object, "CRATE"), (condition.Kind, condition.ReferenceKind, condition.Text));
        Assert.Same(script.References[1], condition.Reference);

        var commands = states[0].Bodies[0].Commands;
        var flags = commands[0].Arguments[1];
        Assert.Equal([(ArgumentKind.Fields, null), (ArgumentKind.Fields, null), (ArgumentKind.Number, null), (ArgumentKind.Number, null)],
            commands[0].Arguments.Select(argument => (argument.Kind, argument.ReferenceKind)));
        Assert.Equal([("object", ArgumentKind.Reference, "'a crate'", "object = 'a crate'"), ("byIndex", ArgumentKind.Bool, "true", "byIndex = true")],
            flags.Fields.Select(field => (field.Name, field.Value.Kind, field.Value.Text, Text(script.Text, field.Span))));
        Assert.Equal(AgentLabReferenceSpec.Of(new() { Kind = "object", None = "0xFF" }).ToString(), flags.Fields[0].Value.Reference!.Spec.ToString());
        Assert.Equal((ArgumentKind.Reference, AgentLabReferenceKind.CollisionSurface, "-1"), (commands[1].Arguments[2].Kind, commands[1].Arguments[2].ReferenceKind, commands[1].Arguments[2].Text));
        Assert.Equal((AgentLabReferenceKind.ParticleSystem, "(SPARKS)"), (commands[1].Arguments[3].Fields[0].Value.ReferenceKind, commands[1].Arguments[3].Fields[0].Value.Text));
        Assert.Equal(ArgumentKind.Reference, commands[2].Arguments[0].Fields[0].Value.Kind);
        // not bound: another count of arguments, a command the definitions don't have, an expression
        Assert.Equal(ArgumentKind.Const, commands[3].Arguments[0].Fields[0].Value.Kind);
        Assert.Equal(ArgumentKind.Const, commands[4].Arguments[0].Fields[0].Value.Kind);
        Assert.Equal(ArgumentKind.Expression, commands[5].Arguments[1].Fields[0].Value.Kind);
        Assert.Equal((ArgumentKind.Reference, "object = SPEED"), (commands[6].Arguments[1].Fields[0].Value.Kind, Text(script.Text, commands[6].Arguments[1].Fields[0].Span)));
        AssertModel(script);

        // the references Find finds
        Assert.Equal(script.References.Select(site => site.ToString()), AgentLabReferences.Find(ReferencesScript, Definitions).Select(site => site.ToString()));
    }

    // Without definitions only the states' children are references: a name is a const's, a string a string, a number a number
    [Fact]
    public void WithoutDefinitionsOnlyChildrenAreReferences()
    {
        var withDefinitions = AgentLabScript.Parse(ReferencesScript, Definitions);
        foreach (var script in new[] { AgentLabScript.Parse(ReferencesScript), AgentLabScript.Parse(ReferencesScript, "NoSuchDefinitions.lab") })
        {
            Assert.Null(script.Error);
            Assert.Null(script.ActionDefinitionsFile);
            Assert.Equal(withDefinitions.References.Where(site => site.Kind == AgentLabReferenceKind.Behaviour).Select(site => site.ToString()),
                script.References.Select(site => site.ToString()));
            var commands = script.Behaviour!.States[0].Bodies[0].Commands;
            Assert.Equal([ArgumentKind.String, ArgumentKind.Bool], commands[0].Arguments[1].Fields.Select(field => field.Value.Kind));
            Assert.Equal((ArgumentKind.Number, (AgentLabReferenceKind?)null), (commands[1].Arguments[2].Kind, commands[1].Arguments[2].ReferenceKind));
            Assert.Equal(ArgumentKind.Const, commands[1].Arguments[3].Fields[0].Value.Kind);
            Assert.Equal(ArgumentKind.Const, script.Behaviour.States[0].Bodies[0].Condition!.Parameter!.Kind);
            // the rest of the model is the same
            Assert.Equal(Untyped(Describe(withDefinitions)), Untyped(Describe(script)));
            AssertModel(script);
        }
    }

    // What Describe says of a script without its arguments' kinds
    private static string Untyped(string described) =>
        System.Text.RegularExpressions.Regex.Replace(described, @"\b(Number|Bool|String|Const|Tagged|Fields|Expression|Reference) ", "");

    // A library's and a list of commands' references are the script's too, they have no behaviour
    [Fact]
    public void LibrariesAndCommandListsHaveTheirReferences()
    {
        var library = AgentLabScript.Parse("[GlobalIndex(3)]\n[InstanceType(Crate)]\nlibrary L {\n   behaviour B {\n      SetSurface({surface = SURF_ICE});\n   }\n" +
                                           "   SendUserMessage({}, {object = 7}, 0, 0);\n}\n", Definitions);
        Assert.Null(library.Behaviour);
        Assert.Equal("CollisionSurface Name SURF_ICE 'SURF_ICE' SetSurface.request.surface\nObject Number 7 '7' SendUserMessage.flags.object", References(library));

        var commands = AgentLabScript.Parse("SetSurface({surface = 'ice'});\nBecomeSticky(0, 1.0, {object = any}, 0);\n", Definitions);
        Assert.Null(commands.Behaviour);
        Assert.Equal("CollisionSurface String ice ''ice'' SetSurface.request.surface\nObject Any any 'any' BecomeSticky.object.object", References(commands));
        // a script that doesn't parse has none
        Assert.Empty(AgentLabScript.Parse("SetSurface({surface = 'ice'});\nBecomeSticky(", Definitions).References);
    }

    // Fields' places, the parser's own whatever the definitions say
    [Fact]
    public void FieldsAreWhereTheyreWritten()
    {
        const string text = "behaviour A {\n   state S() {\n      else {\n         Foo({a = 1, b=(2 + 3) ,c = X}, {}, 4);\n      }\n   }\n}\n";

        var script = AgentLabScript.Parse(text, Definitions);

        var arguments = script.Behaviour!.States[0].Bodies[0].Commands[0].Arguments;
        Assert.Equal([("a", "a = 1", "1", ArgumentKind.Number), ("b", "b=(2 + 3)", "(2 + 3)", ArgumentKind.Expression), ("c", "c = X", "X", ArgumentKind.Const)],
            arguments[0].Fields.Select(field => (field.Name, Text(text, field.Span), field.Value.Text, field.Value.Kind)));
        Assert.Equal("a", Text(text, arguments[0].Fields[0].NameSpan));
        Assert.Empty(arguments[1].Fields);
        Assert.Empty(arguments[2].Fields);
        Assert.Equal($"b = (2 + 3) {arguments[0].Fields[1].Span}", arguments[0].Fields[1].ToString());
        Assert.Throws<NotSupportedException>(() => ((IList<FieldSyntax>)arguments[0].Fields).RemoveAt(0));
        Assert.Throws<NotSupportedException>(() => ((IList<AgentLabReferenceSite>)AgentLabScript.Parse(ReferencesScript, Definitions).References).RemoveAt(0));
        AssertModel(script);
    }

    // What an edit makes of a script read with definitions is read with them too, its references bound like the script's (R4 review)
    [Fact]
    public void AnEditReadsItsResultWithTheScriptsDefinitions()
    {
        const string text = "behaviour TEST {\n   state S(COM_A) {\n      if FocusActorEquals(CRATE) > 0.5 {\n         SendUserMessage({}, {object = X}, 0, 0);\n" +
                            "      }\n   }\n   state T() {\n   }\n}\n";
        var script = AgentLabScript.Parse(text, Definitions);
        Assert.Equal(3, script.References.Count);

        var edited = BehaviourEdits.SetInterrupting(script, "T", true).NewScript;

        Assert.Equal(Definitions, edited.ActionDefinitionsFile);
        Assert.Equal(AgentLabScript.Parse(edited.Text, Definitions).References.Select(site => site.ToString()), edited.References.Select(site => site.ToString()));
        Assert.Equal(3, edited.References.Count);
        var body = edited.Behaviour!.States[0].Bodies[0];
        Assert.Equal((ArgumentKind.Reference, ArgumentKind.Reference), (body.Condition!.Parameter!.Kind, body.Commands[0].Arguments[1].Fields[0].Value.Kind));
        AssertModel(edited);
        // read without them, it stays without them
        var unbound = BehaviourEdits.SetInterrupting(AgentLabScript.Parse(text), "T", true).NewScript;
        Assert.Equal(((string?)null, 1, ArgumentKind.Const), (unbound.ActionDefinitionsFile, unbound.References.Count, unbound.Behaviour!.States[0].Bodies[0].Condition!.Parameter!.Kind));
    }

    // A script that doesn't parse keeps the definitions it was read with, so its text read again with them once it's fixed is bound
    [Fact]
    public void AScriptThatDoesntParseKeepsItsDefinitions()
    {
        var broken = AgentLabScript.Parse("behaviour T {\n   state S(", Definitions);

        Assert.NotNull(broken.Error);
        Assert.Equal(Definitions, broken.ActionDefinitionsFile);
        Assert.Empty(broken.References);
        Assert.Null(AgentLabScript.Parse("behaviour T {\n   state S(", "NoSuchDefinitions.lab").ActionDefinitionsFile);
        var repaired = AgentLabScript.Parse("behaviour T {\n   state S() {\n      else {\n         SetSurface({surface = SURF_ICE});\n      }\n   }\n}\n",
            broken.ActionDefinitionsFile);
        Assert.Equal(ArgumentKind.Reference, repaired.Behaviour!.States[0].Bodies[0].Commands[0].Arguments[0].Fields[0].Value.Kind);
    }

    private static (PS2BehaviourGraph Graph, string Script) MakeUpGraph()
    {
        var graph = new PS2BehaviourGraph { Name = "TEST", StartState = 1, Priority = 3 };
        graph.SetID(12);
        var completion = new PS2BehaviourStateBody { Condition = Condition(0, 0.5f, 2.0f), RestartsState = true, HasStateJump = true, JumpToState = 0 };
        var collidable = new PS2BehaviourStateBody { Condition = Condition(1, -0.0f, 1e30f) };
        // DoAnimation, SetKey, NextKey, PositionWarp and AddLives: fields, tagged literals, negative floats, -0.0, an exponent, bits no
        // literal reproduces
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 9, Arguments = [1u | AgentLabDefs.Filler & 0xFC000000u, 0x3FC00004u, 0x1Du, 0x12345678u, 0x40000000u, 7u] });
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 4, Arguments = [3u | AgentLabDefs.Filler & 0xE1000000u] });
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 5, Arguments = [] });
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 3, Arguments = [AgentLabDefs.Filler & 0xFE100000u, Bits(-30.0f), Bits(-0.0f), Bits(1e30f), 0x7FC00000u] });
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 92, Arguments = [0x80000000u] });
        var fallback = new PS2BehaviourStateBody { Condition = Condition(2, 1.0f, 1.0f, window: 0.2f), HasStateJump = true, JumpToState = 1 };
        var state0 = new PS2BehaviourState { HasCompletionBody = true, Interrupting = true, BehaviourIndexOrSlot = 7, ControlPacket = Packet(2.5f, 3), Bodies = [completion, collidable, fallback] };
        var random = new PS2BehaviourStateBody { Condition = Condition(3, 0.25f, 1e30f, notGate: true), HasStateJump = true, JumpToState = 0 };
        var looking = new PS2BehaviourStateBody { Condition = new TwinBehaviourCondition { ConditionIndex = 40, Parameter = 2, Threshold = 0.5f, Weight = 2.0f } };
        var state1 = new PS2BehaviourState { UsesObjectSlot = true, BehaviourIndexOrSlot = 3, Bodies = [random, looking] };
        var state2 = new PS2BehaviourState { BehaviourIndexOrSlot = 9, ControlPacket = Packet(-1.0f, 0) };
        var state3 = new PS2BehaviourState { BehaviourIndexOrSlot = 5 };
        graph.ScriptStates = [state0, state1, state2, state3];
        var starter = new TwinBehaviourStarter { Priority = 1 };
        starter.SetID(11);
        starter.Assigners.Add(new TwinBehaviourAssigner { AssignType = TwinBehaviourAssigner.AssignTypeID.GLOBAL_AGENT, RefListIndex = 19 });
        // read from its bytes like the game's, which numbers the states and packets
        var bytes = Bytes(graph);
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);

        var states = new DefaultStateResolversList(new DefaultStateResolver("COM_CHILD"), new DefaultStateResolver(null), new DefaultStateResolver("res://Global PS2/BehaviourGraph/COM_OTHER"),
            new DefaultStateResolver(null));
        // The decompiler writes the system's ends of lines, the tests make their \r\n themselves
        return (read, AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(starter, null), states)).ReplaceLineEndings("\n"));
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
        packet.Floats.Add(Bits(moveSpeed));
        return packet;
    }

    private static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);

    private static byte[] Bytes(ITwinItem item)
    {
        item.Compile();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        return stream.ToArray();
    }

    // The made-up graph's children by name and URI, strings of digits are indexes like the default resolver's
    private sealed class ChildResolver(ICompilerResolver resolver) : ICompilerResolver, IReferenceResolver
    {
        public IGraphResolver GetGraphResolver() => resolver.GetGraphResolver();

        public IReferenceResolver GetReferenceResolver() => this;

        public AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName) => text switch
        {
            "COM_CHILD" => AgentLabReferenceLookup.Found(7),
            "res://Global PS2/BehaviourGraph/COM_OTHER" => AgentLabReferenceLookup.Found(9),
            _ => resolver.GetReferenceResolver().Lookup(kind, text, isName)
        };

        public string? CheckNumber(AgentLabReferenceKind kind, long value) => null;
    }

    // The graph and starter a script compiles to
    private static string Compiled(string script)
    {
        var graphResolver = new CompilerGraphResolver();
        graphResolver.AddNewGraphRef("TEST", 12);
        var result = AgentLabCompiler.Compile(script, new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = "ActionDefinitionsPs2.lab", Resolver = new ChildResolver(new DefaultCompilerResolver(graphResolver))
        });
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var graph = result.Get<ITwinBehaviourGraph>();
        graph.SetID(12);
        var starter = result.Get<TwinBehaviourStarter>();
        starter.SetID(11);
        return Convert.ToHexString(Bytes(graph)) + " " + Convert.ToHexString(Bytes(starter));
    }

    // What the model says of the script, its places left out
    private static string Describe(AgentLabScript script)
    {
        var text = new StringBuilder();
        var behaviour = script.Behaviour!;
        text.AppendLine($"behaviour {behaviour.Name} start {behaviour.StartState?.Name} starter {behaviour.Starter != null}");
        foreach (var attribute in behaviour.Attributes)
        {
            text.AppendLine($" [{attribute.Kind}({attribute.Value})]");
        }

        foreach (var constant in behaviour.Consts)
        {
            text.AppendLine($" const {constant.Name} = {constant.ValueText}");
        }

        foreach (var packet in behaviour.ControlPackets)
        {
            text.AppendLine($" packet {packet.Name} used by {string.Join(", ", packet.UsedBy)}");
            foreach (var value in packet.Settings.Concat(packet.Data))
            {
                text.AppendLine($"  {value.Name} = {value.ValueText}");
            }
        }

        foreach (var state in behaviour.States)
        {
            text.AppendLine($" state {state.Index} {state.Name} child {state.Child.Reference} {state.Child.IsName}");
            foreach (var attribute in state.Attributes)
            {
                text.AppendLine($"  [{attribute.Kind}({attribute.Value})]");
            }

            foreach (var body in state.Bodies)
            {
                text.AppendLine($"  body {body.Index} {body.Kind} {body.Condition?.Name}({body.Condition?.ParameterText}) {body.IsNot} threshold {body.Threshold?.Text} {body.Threshold?.InHead} " +
                                $"window {body.Window?.Text} weight {body.Weight?.Text} restart {body.Restart?.Text} execute {body.Execute?.Target}");
                foreach (var command in body.Commands)
                {
                    text.AppendLine($"   {command.Name}: {string.Join(", ", command.Arguments.Select(argument => $"{argument.Kind} {argument.Text}"))}");
                }
            }
        }

        return text.ToString();
    }

    // Every place of the model against the text: names, values, braces and keywords where the model says they are; states, bodies and
    // commands lexing to the script's tokens there; every element within what holds it and after the one before it
    private static void AssertModel(AgentLabScript script)
    {
        var text = script.Text;
        var tokens = AgentLabLexer.Tokenize(text).Tokens;
        var behaviour = script.Behaviour!;
        AssertIs(behaviour.Name, behaviour.NameSpan);
        AssertIs("{", behaviour.OpenBrace);
        AssertIs("}", behaviour.CloseBrace);
        AssertWithin(behaviour.Span, behaviour.NameSpan, behaviour.OpenBrace, behaviour.CloseBrace);
        AssertAttributes(behaviour.Attributes, behaviour.Span);
        foreach (var constant in behaviour.Consts)
        {
            AssertIs(constant.Name, constant.NameSpan);
            AssertIs(constant.ValueText, constant.ValueSpan);
            Assert.StartsWith("const ", Text(text, constant.Span));
            AssertWithin(behaviour.Span, constant.Span);
        }

        foreach (var packet in behaviour.ControlPackets)
        {
            AssertIs(packet.Name, packet.NameSpan);
            AssertIs("{", packet.OpenBrace);
            AssertIs("}", packet.CloseBrace);
            Assert.StartsWith("packet ", Text(text, packet.Span));
            AssertWithin(behaviour.Span, packet.Span);
            foreach (var value in packet.Settings.Concat(packet.Data))
            {
                AssertIs(value.Name, value.NameSpan);
                AssertIs(value.ValueText, value.ValueSpan);
                Assert.EndsWith(";", Text(text, value.Span));
                AssertWithin(packet.Span, value.Span);
            }
        }

        StateSyntax? previousState = null;
        foreach (var state in behaviour.States)
        {
            AssertLexes(state.Span);
            AssertWithin(behaviour.Span, state.Span);
            Assert.True(previousState == null || state.Span.Start >= previousState.Span.End);
            previousState = state;
            AssertIs(state.Name, state.NameSpan);
            AssertIs("{", state.OpenBrace);
            AssertIs("}", state.CloseBrace);
            Assert.StartsWith("state ", Text(text, state.HeaderSpan));
            Assert.EndsWith(")", Text(text, state.HeaderSpan));
            AssertWithin(state.Span, state.HeaderSpan, state.OpenBrace, state.CloseBrace);
            Assert.Equal(state.Span.End, state.CloseBrace.End);
            AssertAttributes(state.Attributes, state.Span);
            var parens = Text(text, state.Child.ParenSpan!.Value);
            Assert.True(parens.StartsWith('(') && parens.EndsWith(')'), parens);
            AssertWithin(state.Child.ParenSpan.Value, state.Child.Span);
            if (state.Child.Reference != null)
            {
                Assert.Equal(state.Child.Reference, state.Child.IsName ? Text(text, state.Child.Span) : Text(text, state.Child.Span)[1..^1]);
            }

            // a child is a reference whatever the script is read with
            Assert.Equal(state.Child.Reference == null, state.Child.Form == null);
            Assert.Equal(state.Child.Form == AgentLabReferenceForm.String, state.Child.Form != null && !state.Child.IsName);
            if (state.Child.Form != null)
            {
                Assert.Contains(script.References, site => site.Span == state.Child.Span && site.Kind == AgentLabReferenceKind.Behaviour && site.Owner == state.Name);
            }

            foreach (var comment in state.LeadingComments)
            {
                Assert.Contains(comment, script.Comments);
                Assert.True(comment.Span.End <= state.Span.Start && !comment.IsTrailing);
            }

            BodySyntax? previousBody = null;
            foreach (var body in state.Bodies)
            {
                AssertLexes(body.Span);
                AssertWithin(state.Span, body.Span);
                Assert.True(previousBody == null || body.Span.Start >= previousBody.Span.End);
                previousBody = body;
                Assert.Equal(body.Span.Start, body.HeadSpan.Start);
                AssertIs("{", body.OpenBrace);
                AssertIs("}", body.CloseBrace);
                Assert.Equal(body.Span.End, body.CloseBrace.End);
                AssertWithin(body.Span, body.HeadSpan);
                Assert.True(body.HeadSpan.End <= body.OpenBrace.Start);
                if (body.Condition != null)
                {
                    AssertIs(body.Condition.Name, body.Condition.NameSpan);
                    AssertIs(body.Condition.ParameterText ?? "", body.Condition.ParameterSpan);
                    Assert.Equal(body.Condition.ParameterText, body.Condition.Parameter?.Text);
                    if (body.Condition.Parameter != null)
                    {
                        Assert.Equal(body.Condition.ParameterSpan, body.Condition.Parameter.Span);
                        AssertArgument(body.Condition.Parameter, body.Condition.CallSpan);
                    }
                    AssertWithin(body.HeadSpan, body.Condition.CallSpan, body.ComparisonSpan!.Value, body.Threshold!.ValueSpan);
                    AssertIs(body.IsNot ? "<" : ">", body.ComparisonSpan.Value);
                }

                foreach (var (value, keyword) in new[] { (body.Threshold, "threshold"), (body.Window, "window"), (body.Weight, "weight"), (body.Restart, "restart") })
                {
                    if (value == null)
                    {
                        continue;
                    }

                    AssertIs(value.Text, value.ValueSpan);
                    if (value.StatementSpan is { } statement)
                    {
                        Assert.StartsWith(keyword, Text(text, statement));
                        Assert.EndsWith(";", Text(text, statement));
                        AssertWithin(body.Span, statement);
                        AssertWithin(statement, value.ValueSpan);
                    }
                }

                CommandSyntax? previousCommand = null;
                foreach (var command in body.Commands)
                {
                    AssertLexes(command.Span);
                    AssertWithin(body.Span, command.Span);
                    Assert.True(previousCommand == null || command.Span.Start >= previousCommand.Span.End);
                    previousCommand = command;
                    AssertIs(command.Text, command.Span);
                    AssertIs(command.Name, command.NameSpan);
                    Assert.EndsWith(";", command.Text);
                    foreach (var argument in command.Arguments)
                    {
                        AssertArgument(argument, command.Span);
                    }
                }

                if (body.Execute != null)
                {
                    AssertIs(body.Execute.Target, body.Execute.TargetSpan);
                    Assert.StartsWith("execute ", Text(text, body.Execute.Span));
                    AssertWithin(body.Span, body.Execute.Span);
                    Assert.True(previousCommand == null || body.Execute.Span.Start >= previousCommand.Span.End);
                }
            }
        }

        foreach (var comment in script.Comments)
        {
            AssertIs(comment.Text, comment.Span);
            Assert.StartsWith("//", comment.Text);
        }

        // every reference where the script writes it, in its order
        Assert.Equal(script.References.OrderBy(site => site.Span.Start), script.References);
        foreach (var site in script.References)
        {
            var written = Text(text, site.Span);
            Assert.True(written.Contains(site.Text.TrimStart('-'), StringComparison.OrdinalIgnoreCase), $"{site} in {written}");
            AssertWithin(behaviour.Span, site.Span);
        }

        // An argument (a field's value, a condition's parameter) where it's written, its fields within it in their order, a reference the
        // script's own
        void AssertArgument(ArgumentSyntax argument, TextSpan holder)
        {
            AssertIs(argument.Text, argument.Span);
            AssertWithin(holder, argument.Span);
            Assert.Equal(argument.Kind == ArgumentKind.Reference, argument.Reference != null);
            Assert.Equal(argument.Reference?.Kind, argument.ReferenceKind);
            if (argument.Reference != null)
            {
                Assert.Equal(argument.Span, argument.Reference.Span);
                Assert.Contains(argument.Reference, script.References);
            }

            Assert.True(argument.Kind == ArgumentKind.Fields || argument.Fields.Count == 0, argument.ToString());
            FieldSyntax? previousField = null;
            foreach (var field in argument.Fields)
            {
                AssertIs(field.Name, field.NameSpan);
                Assert.Equal((field.NameSpan.Start, field.Value.Span.End), (field.Span.Start, field.Span.End));
                Assert.Matches($"^{field.Name}\\s*=", Text(text, field.Span));
                Assert.True(previousField == null || field.Span.Start >= previousField.Span.End);
                previousField = field;
                AssertArgument(field.Value, field.Span);
            }
        }

        void AssertAttributes(IReadOnlyList<AttributeSyntax> attributes, TextSpan holder)
        {
            foreach (var attribute in attributes)
            {
                var written = Text(text, attribute.Span);
                Assert.True(written.StartsWith('[') && written.EndsWith(']'), written);
                AssertWithin(holder, attribute.Span);
                Assert.Equal(attribute.Value == null, attribute.ValueSpan == null);
                if (attribute.ValueSpan is { } value)
                {
                    AssertIs(attribute.Value!, value);
                    AssertWithin(attribute.Span, value);
                }
            }
        }

        void AssertIs(string expected, TextSpan span) => Assert.Equal(expected, Text(text, span));

        // An element's text lexes to the script's tokens within it
        void AssertLexes(TextSpan span)
        {
            var own = AgentLabLexer.Tokenize(Text(text, span)).Tokens.SkipLast(1).Select(token => $"{token.Type} {token}");
            var scripts = tokens.Where(token => token.Start >= span.Start && token.End <= span.End && token.Length > 0).Select(token => $"{token.Type} {token}");
            Assert.Equal(scripts, own);
            Assert.Contains(tokens, token => token.Start == span.Start && token.Length > 0);
            Assert.Contains(tokens, token => token.End == span.End && token.Length > 0);
        }
    }

    private static void AssertWithin(TextSpan holder, params TextSpan[] spans)
    {
        foreach (var span in spans)
        {
            Assert.True(holder.Contains(span), $"{span} is outside {holder}");
        }
    }

    private static int LineOf(string[] lines, string what) => Array.FindIndex(lines, line => line.Contains(what));

    private static string Indent(string line) => line[..(line.Length - line.TrimStart().Length)];

    private static string Text(string text, TextSpan span) => text.Substring(span.Start, span.Length);
}
