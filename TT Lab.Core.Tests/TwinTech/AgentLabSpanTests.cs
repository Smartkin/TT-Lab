using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.AgentLab.Syntax;
using TokenType = Twinsanity.AgentLab.AgentLabToken.TokenType;

namespace TT_Lab.Tests.TwinTech;

// The tree's nodes are TwinTech's own, these tests reach them by reflection through the public IAgentLabTreeNode
public class AgentLabSpanTests
{
    private const string Script =
        "// A behaviour with every part\n" +
        "[StartFrom(State_0)]\n" +
        "[Priority(1)]\n" +
        "[GraphPriority(3)]\n" +
        "behaviour TEST {\n" +
        "   const LIMIT = (1 + 2) * 3;\n" +
        "   const OTHER = LIMIT - 1 - 2;\n" +
        "   const PICK = TABLE[2];\n" +
        "   starter {\n" +
        "      assigner = {\n" +
        "         AssignType = GLOBAL_AGENT;\n" +
        "         RefListIndex = 19;\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "   packet ControlPacket_0 {\n" +
        "      settings {\n" +
        "         Space = WORLD;\n" +
        "      }\n" +
        "      data {\n" +
        "         MoveSpeed = 2.5;\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "   // Waits\n" +
        "   [ControlPacket(ControlPacket_0)]\n" +
        "   [Interrupting]\n" +
        "   [SkipFirstBody]\n" +
        "   state State_0(COM_CHILD) {\n" +
        "      completion {\n" +
        "         restart = true;\n" +
        "         execute State_0;\n" +
        "      }\n" +
        "      if HeadLookingAtFocus(2) < (0.25) {\n" +
        "         window = 0x1F;\n" +
        "         weight = 8;\n" +
        "         SetShadow({slotCount = 1, joint = -2}, -30.0, Prop(3), \"text\", false); // shadow\n" +
        "         execute State_1;\n" +
        "      }\n" +
        "      else {\n" +
        "         threshold = 1;\n" +
        "         Foo();\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "   [UseObjectSlot(OnTouch)]\n" +
        "   state State_1(\"res://a//b\") {\n" +
        "   }\n" +
        "}\n" +
        "// The end\n";

    private const string Library =
        "[GlobalIndex(3)]\n" +
        "[InstanceType(Crate)]\n" +
        "library LIB {\n" +
        "   behaviour LIN_0 {\n" +
        "      DoIt(1);\n" +
        "   }\n" +
        "   behaviour LIN_1 {\n" +
        "   }\n" +
        "   Make(2);\n" +
        "}\n";

    private const string Actions =
        "// Definitions\n" +
        "~action Gone() : 0;\n" +
        "action DoIt(~float unused0, flags { int count : 4, ~bool unused4, sint rest : 27 } [{ int old : 32 }], tfloat speed) [OldDoIt, OlderDoIt] \"Does it\" : 1;\n" +
        "action Next(bool settings);\n";

    private const string Conditions =
        "condition Else() : 2;\n" +
        "~condition Gone() [OldGone] : 15;\n" +
        "condition HeadLookingAtFocus(int headExitPoint) \"Looks\" : 40;\n";

    private const string Commands = "SetShadow({}, 30.0, 10.0, 0x41200004);\nFoo(Raw(0x12), Int(-3)); // last\n";

    private static readonly string[] AllScripts =
    [
        Script,
        Script.Replace("\n", "\r\n"),
        Library,
        Actions,
        Conditions,
        Commands,
        "behaviour A {}",
        "[Priority(1)] behaviour A { state S() { if X() > 1 { } } }",
        "// nothing but\nbehaviour A { packet P { } packet Q { data { Yaw = 1; } } state S(\"\") { else { execute S; } } }",
    ];

    public static TheoryData<string> Scripts => new(AllScripts);

    [Theory]
    [MemberData(nameof(Scripts))]
    public void EveryNodeSpansItsTokens(string text)
    {
        AssertSpans(text, ParseAny(text));
    }

    // Every kind of node the parser makes is among the scripts above
    [Fact]
    public void TheScriptsHaveEveryKindOfNode()
    {
        var made = AllScripts.SelectMany(text => Nodes(ParseAny(text))).Select(node => node.GetType()).ToHashSet();
        var kinds = typeof(AgentLabParser).Assembly.GetTypes().Where(type => typeof(IAgentLabTreeNode).IsAssignableFrom(type) && type is { IsAbstract: false, IsInterface: false });

        // what nothing makes: the parser negates conditions with < and has no threshold node
        Assert.Empty(kinds.Where(kind => !made.Contains(kind)).Select(kind => kind.Name).Except(["NotNode", "ThresholdNode"]));
    }

    [Fact]
    public void BehavioursAndStatesSpanTheirAttributes()
    {
        var tree = Parse(Script);

        Assert.Equal(Slice(Script, "[StartFrom", "   }\n}"), Text(Script, tree));
        Assert.Equal(("TEST", "{", "}"), (Text(Script, Prop<AgentLabToken>(tree, "Token")), Text(Script, Prop<AgentLabToken>(tree, "OpenBrace")), Text(Script, Prop<AgentLabToken>(tree, "CloseBrace"))));
        Assert.Equal((Script.IndexOf("{\n   const"), Script.LastIndexOf('}')), (Prop<AgentLabToken>(tree, "OpenBrace").Start, Prop<AgentLabToken>(tree, "CloseBrace").Start));
        Assert.Equal(["[StartFrom(State_0)]\n[Priority(1)]\n[GraphPriority(3)]", "[ControlPacket(ControlPacket_0)]\n   [Interrupting]\n   [SkipFirstBody]", "[UseObjectSlot(OnTouch)]"],
            Texts(Script, tree, "AttributeListNode"));
        Assert.Equal(["[StartFrom(State_0)]"], Texts(Script, tree, "StartFromAttributeNode"));
        Assert.Equal(["[Priority(1)]"], Texts(Script, tree, "PriorityAttributeNode"));
        Assert.Equal(["[GraphPriority(3)]"], Texts(Script, tree, "GraphPriorityAttributeNode"));
        Assert.Equal(["[ControlPacket(ControlPacket_0)]"], Texts(Script, tree, "ControlPacketAttributeNode"));
        Assert.Equal(["[Interrupting]"], Texts(Script, tree, "InterruptingAttributeNode"));
        Assert.Equal(["[SkipFirstBody]"], Texts(Script, tree, "SkipFirstBodyAttributeNode"));
        Assert.Equal(["[UseObjectSlot(OnTouch)]"], Texts(Script, tree, "UseObjectSlotAttributeNode"));
        Assert.Equal(["OnTouch"], Texts(Script, tree, "ObjectSlotNameNode"));
        Assert.Equal("State_0", Text(Script, Prop<AgentLabToken>(Single(tree, "StartFromAttributeNode"), "Token")));

        Assert.Equal([Slice(Script, "const LIMIT", "{\n   }")], Texts(Script, tree, "BehaviourBodyNode"));
        Assert.Equal([Slice(Script, "[ControlPacket(ControlPacket_0)]", "{\n   }")], Texts(Script, tree, "StateListNode"));
        Assert.Equal([Slice(Script, "[ControlPacket(ControlPacket_0)]", "      }\n   }"), Slice(Script, "[UseObjectSlot", "{\n   }")], Texts(Script, tree, "StateNode"));
        var state = Nodes(tree).Single(node => node.GetType().Name == "StateNode" && Prop<string>(node, "Name") == "State_0");
        Assert.Equal(["state", "State_0", "(", ")", "{"], new[] { "StateKeyword", "Token", "LeftParen", "RightParen", "OpenBrace" }.Select(name => Text(Script, Prop<AgentLabToken>(state, name))));
        Assert.Equal(Script.IndexOf("}\n\n   [UseObjectSlot"), Prop<AgentLabToken>(state, "CloseBrace").Start);
        Assert.Equal(["COM_CHILD", "\"res://a//b\""], Texts(Script, tree, "ReferenceNode"));
    }

    [Fact]
    public void BodiesKeepTheirHeadsBracesAndStatements()
    {
        var tree = Parse(Script);
        var bodies = Nodes(tree).Where(node => node.GetType().Name == "StateBodyNode").OrderBy(node => node.Span.Start).ToList();

        Assert.Equal([Slice(Script, "completion {", "State_0;\n      }"), Slice(Script, "if Head", "State_1;\n      }"), Slice(Script, "else {", "Foo();\n      }")], bodies.Select(body => Text(Script, body)));
        Assert.Equal([Slice(Script, "completion {", "Foo();\n      }"), ""], Texts(Script, tree, "StateBodyListNode"));
        Assert.Equal([null, "<", null], bodies.Select(body => Prop<AgentLabToken?>(body, "Comparison") is { } comparison ? Text(Script, comparison) : null));
        Assert.All(bodies, body => Assert.Equal(("{", "}"), (Text(Script, Prop<AgentLabToken>(body, "OpenBrace")), Text(Script, Prop<AgentLabToken>(body, "CloseBrace")))));
        Assert.Equal(Script.IndexOf("{\n         window"), Prop<AgentLabToken>(bodies[1], "OpenBrace").Start);

        string? Statement(IAgentLabTreeNode body, string name) => Prop<TextSpan?>(body, name) is { } span ? Text(Script, span) : null;
        Assert.Equal(["restart = true;", null, null, null], new[] { "RestartStatement", "WindowStatement", "WeightStatement", "ThresholdStatement" }.Select(name => Statement(bodies[0], name)));
        Assert.Equal([null, "window = 0x1F;", "weight = 8;", null], new[] { "RestartStatement", "WindowStatement", "WeightStatement", "ThresholdStatement" }.Select(name => Statement(bodies[1], name)));
        Assert.Equal([null, null, null, "threshold = 1;"], new[] { "RestartStatement", "WindowStatement", "WeightStatement", "ThresholdStatement" }.Select(name => Statement(bodies[2], name)));
        // the values are the statements' values, an if's threshold is in its head with the parentheses it's written in
        Assert.Equal(["true", "0x1F", "8", "(0.25)", "1"],
            new[] { (bodies[0], "Restart"), (bodies[1], "Window"), (bodies[1], "Weight"), (bodies[1], "Threshold"), (bodies[2], "Threshold") }.Select(value => Text(Script, Prop<IAgentLabTreeNode>(value.Item1, value.Item2))));
        Assert.Equal(["execute State_0;", "execute State_1;"], Texts(Script, tree, "StateExecuteNode"));
        Assert.Equal(["State_0", "State_1"], Nodes(tree).Where(node => node.GetType().Name == "StateExecuteNode").Select(node => Text(Script, Prop<AgentLabToken>(node, "Token"))));
    }

    // else and completion aren't written with a condition, their keyword stands for the one they run
    [Fact]
    public void ElseAndCompletionConditionsAreTheirKeywords()
    {
        var tree = Parse(Script);
        var conditions = Nodes(tree).Where(node => node.GetType().Name == "ConditionNode").OrderBy(node => node.Span.Start).ToList();

        Assert.Equal(["completion", "HeadLookingAtFocus(2)", "else"], conditions.Select(condition => Text(Script, condition)));
        Assert.Equal(["Next", "HeadLookingAtFocus", "Else"], conditions.Select(condition => Prop<string>(condition, "Name")));
        Assert.Equal([(null, null), ("(", ")"), (null, null)], conditions.Select(condition =>
            (Prop<AgentLabToken?>(condition, "LeftParen") is { } left ? Text(Script, left) : null, Prop<AgentLabToken?>(condition, "RightParen") is { } right ? Text(Script, right) : null)));
        var completion = Prop<AgentLabToken>(conditions[0], "Token");
        Assert.Equal((Script.IndexOf("completion"), "completion".Length, 30, 7), (completion.Start, completion.Length, completion.Line, completion.Column));
    }

    [Fact]
    public void CommandsAndArgumentsSpanTheirText()
    {
        var tree = Parse(Script);

        Assert.Equal(["SetShadow({slotCount = 1, joint = -2}, -30.0, Prop(3), \"text\", false);", "Foo();"], Texts(Script, tree, "ActionNode"));
        Assert.Equal(["SetShadow({slotCount = 1, joint = -2}, -30.0, Prop(3), \"text\", false);", "Foo();"], Texts(Script, tree, "ActionListNode"));
        Assert.Equal(["{slotCount = 1, joint = -2}, -30.0, Prop(3), \"text\", false"], Texts(Script, tree, "ParamListNode"));
        Assert.Equal(["{slotCount = 1, joint = -2}", "-30.0", "Prop(3)", "\"text\"", "false"], Texts(Script, tree, "ParamNode"));
        Assert.Equal(["{slotCount = 1, joint = -2}"], Texts(Script, tree, "FieldGroupNode"));
        Assert.Equal(["-2", "-30.0"], Texts(Script, tree, "UnaryOperationNode"));
        Assert.Equal(["Prop(3)"], Texts(Script, tree, "TaggedLiteralNode"));
        Assert.Equal(["\"text\""], Texts(Script, tree, "StringNode"));
        Assert.Equal(["true", "false"], Texts(Script, tree, "BooleanNode"));
        var foo = Nodes(tree).Single(node => node.GetType().Name == "ActionNode" && Prop<string>(node, "Name") == "Foo");
        Assert.Equal((Script.IndexOf("Foo(") + 3, Script.IndexOf("Foo(") + 4), (Prop<AgentLabToken>(foo, "LeftParen").Start, Prop<AgentLabToken>(foo, "RightParen").Start));

        var commands = ParseCommands(Commands);
        Assert.Equal(["SetShadow({}, 30.0, 10.0, 0x41200004);", "Foo(Raw(0x12), Int(-3));"], Texts(Commands, commands, "ActionNode"));
        Assert.Equal("SetShadow({}, 30.0, 10.0, 0x41200004);\nFoo(Raw(0x12), Int(-3));", Text(Commands, commands));
        Assert.Equal(["{}", "30.0", "10.0", "0x41200004", "Raw(0x12)", "Int(-3)"], Texts(Commands, commands, "ParamNode"));
    }

    [Fact]
    public void PacketsSpanTheirBlocks()
    {
        var tree = Parse(Script);
        var packet = Single(tree, "ControlPacketNode");
        var body = Single(tree, "ControlPacketBodyNode");

        Assert.Equal([Slice(Script, "packet ControlPacket_0", "      }\n   }")], Texts(Script, tree, "ControlPacketListNode"));
        Assert.Equal(Slice(Script, "packet ControlPacket_0", "      }\n   }"), Text(Script, packet));
        Assert.Equal(Slice(Script, "settings {", "MoveSpeed = 2.5;\n      }"), Text(Script, body));
        Assert.Equal(("ControlPacket_0", "{", "}"), (Text(Script, Prop<AgentLabToken>(packet, "Token")), Text(Script, Prop<AgentLabToken>(packet, "OpenBrace")), Text(Script, Prop<AgentLabToken>(packet, "CloseBrace"))));
        Assert.Equal(["settings", "{", "}", "data", "{", "}"],
            new[] { "SettingsKeyword", "SettingsOpenBrace", "SettingsCloseBrace", "DataKeyword", "DataOpenBrace", "DataCloseBrace" }.Select(name => Text(Script, Prop<AgentLabToken?>(body, name)!.Value)));
        Assert.Equal(Script.IndexOf("}\n      data"), Prop<AgentLabToken?>(body, "SettingsCloseBrace")!.Value.Start);
        Assert.Equal(["Space = WORLD;"], Texts(Script, tree, "ControlPacketSettingNode"));
        Assert.Equal(["MoveSpeed = 2.5;"], Texts(Script, tree, "ControlPacketDataNode"));

        // A block not written has no braces, a packet with neither an empty body before its brace
        const string text = "behaviour A { packet P { } packet Q { data { Yaw = 1; } } }";
        var bodies = Nodes(Parse(text)).Where(node => node.GetType().Name == "ControlPacketBodyNode").OrderBy(node => node.Span.Start).ToList();
        Assert.Equal((text.IndexOf("} packet Q"), 0), (bodies[0].Span.Start, bodies[0].Span.Length));
        Assert.Equal("data { Yaw = 1; }", Text(text, bodies[1]));
        Assert.Null(Prop<AgentLabToken?>(bodies[1], "SettingsKeyword"));
        Assert.Null(Prop<AgentLabToken?>(bodies[1], "SettingsOpenBrace"));
        Assert.Equal(text.IndexOf("{ Yaw"), Prop<AgentLabToken?>(bodies[1], "DataOpenBrace")!.Value.Start);
    }

    [Fact]
    public void StartersSpanTheirAssigners()
    {
        var tree = Parse(Script);

        Assert.Equal([Slice(Script, "starter {", "      }\n   }")], Texts(Script, tree, "StarterNode"));
        Assert.Equal([Slice(Script, "assigner = {", "19;\n      }")], Texts(Script, tree, "StarterBodyNode"));
        Assert.Equal([Slice(Script, "assigner = {", "19;\n      }")], Texts(Script, tree, "StarterAssignerNode"));
        Assert.Equal(["AssignType = GLOBAL_AGENT;", "RefListIndex = 19;"], Texts(Script, tree, "StarterAssignNode"));
    }

    // Values keep the parentheses they're written in, no node of their own stands for them
    [Fact]
    public void ConstantsAndExpressionsSpanTheirText()
    {
        var tree = Parse(Script);

        Assert.Equal([Slice(Script, "const LIMIT", "TABLE[2];")], Texts(Script, tree, "ConstDeclarationListNode"));
        Assert.Equal(["const LIMIT = (1 + 2) * 3;", "const OTHER = LIMIT - 1 - 2;", "const PICK = TABLE[2];"], Texts(Script, tree, "ConstDeclarationNode"));
        Assert.Equal(["LIMIT = (1 + 2) * 3", "OTHER = LIMIT - 1 - 2", "PICK = TABLE[2]", "AssignType = GLOBAL_AGENT", "RefListIndex = 19", "Space = WORLD", "MoveSpeed = 2.5"],
            Texts(Script, tree, "AssignNode"));
        Assert.Equal(["(1 + 2) * 3", "(1 + 2)", "LIMIT - 1 - 2", "LIMIT - 1"], Texts(Script, tree, "BinaryOperationNode"));
        Assert.Equal(["TABLE[2]"], Texts(Script, tree, "ArrayNode"));
        Assert.Equal(["LIMIT", "OTHER", "LIMIT", "PICK", "AssignType", "GLOBAL_AGENT", "RefListIndex", "Space", "WORLD", "MoveSpeed"], Texts(Script, tree, "ConstNode"));
        Assert.Equal(["1", "3", "1", "2", "3", "1", "2", "2", "19", "2.5", "2", "(0.25)", "0x1F", "8", "1", "2", "30.0", "3", "1"], Texts(Script, tree, "NumberNode"));
    }

    // a - b - c is (a - b) - c: it was a - c, every operation took the first operand
    [Theory]
    [InlineData("1 - 2 - 3", "1-2-3")]
    [InlineData("1 * 2 / 3 + 4 - 5 * 6", "1*2/3+4-5*6")]
    [InlineData("-(1 - 2) * (3)", "-1-2*3")]
    public void OperationsGroupFromTheLeft(string expression, string operations)
    {
        var text = $"behaviour A {{ const X = {expression}; }}";
        var value = Prop<IAgentLabTreeNode>(Single(Parse(text), "AssignNode"), "Right");

        Assert.Equal(operations, value.ToString());
        Assert.Equal(expression, Text(text, value));
        AssertSpans(text, Parse(text));
    }

    [Fact]
    public void LibrariesSpanTheirBehaviours()
    {
        var tree = Parse(Library);

        Assert.Equal(Library.TrimEnd('\n'), Text(Library, tree));
        Assert.Equal("LIB", Text(Library, Prop<AgentLabToken>(tree, "Token")));
        Assert.Equal("[GlobalIndex(3)]\n[InstanceType(Crate)]", Text(Library, Prop<IAgentLabTreeNode>(tree, "Attributes")));
        Assert.Equal(["[GlobalIndex(3)]"], Texts(Library, tree, "GlobalIndexAttributeNode"));
        Assert.Equal(["[InstanceType(Crate)]"], Texts(Library, tree, "InstanceTypeAttributeNode"));
        Assert.Equal([Slice(Library, "behaviour LIN_0", "LIN_1 {\n   }")], Texts(Library, tree, "LinearBehaviourListNode"));
        Assert.Equal(["behaviour LIN_0 {\n      DoIt(1);\n   }", "behaviour LIN_1 {\n   }"], Texts(Library, tree, "LinearBehaviourNode"));
        Assert.Equal(["LIN_0", "LIN_1"], Nodes(tree).Where(node => node.GetType().Name == "LinearBehaviourNode").Select(node => Text(Library, Prop<AgentLabToken>(node, "Token"))));
        Assert.Equal(["DoIt(1);", "Make(2);"], Texts(Library, tree, "ActionNode"));
    }

    [Fact]
    public void DefinitionsSpanTheirTilde()
    {
        var actions = ParseAny(Actions);
        var conditions = ParseAny(Conditions);

        Assert.Equal(Actions[Actions.IndexOf('~')..].TrimEnd('\n'), Text(Actions, actions));
        Assert.Equal(["~action Gone() : 0;", Actions.Split('\n')[2], "action Next(bool settings);"], Texts(Actions, actions, "ActionDefinitionNode"));
        Assert.Equal(["Gone", "DoIt", "Next"], Nodes(actions).Where(node => node.GetType().Name == "ActionDefinitionNode").Select(node => Text(Actions, Prop<AgentLabToken>(node, "Token"))));
        Assert.Equal(["~float unused0, flags { int count : 4, ~bool unused4, sint rest : 27 } [{ int old : 32 }], tfloat speed", "bool settings"], Texts(Actions, actions, "ParamDefinitionListNode"));
        Assert.Equal(["~float unused0", "flags { int count : 4, ~bool unused4, sint rest : 27 } [{ int old : 32 }]", "tfloat speed", "bool settings"], Texts(Actions, actions, "ParamDefinitionNode"));
        // a packed parameter's type is its fields
        Assert.Equal(["float", "{ int count : 4, ~bool unused4, sint rest : 27 }", "tfloat", "bool"], Texts(Actions, actions, "TypeNode"));
        Assert.Equal(["int count : 4", "~bool unused4", "sint rest : 27", "int old : 32"], Texts(Actions, actions, "FieldDefinitionNode"));
        // a word that's a keyword elsewhere is a name here, where it is in the script
        var settings = Prop<AgentLabToken>(Nodes(actions).Last(node => node.GetType().Name == "ParamDefinitionNode"), "Token");
        Assert.Equal((TokenType.Identifier, "settings", 4, 18), (settings.Type, Text(Actions, settings), settings.Line, settings.Column));
        Assert.Equal(["[OldDoIt, OlderDoIt]"], Texts(Actions, actions, "AliasListNode"));
        Assert.Equal(["OldDoIt", "OlderDoIt"], Texts(Actions, actions, "AliasNode"));
        Assert.Equal(["0", "1"], Texts(Actions, actions, "NumberNode"));

        Assert.Equal(["condition Else() : 2;", "~condition Gone() [OldGone] : 15;", "condition HeadLookingAtFocus(int headExitPoint) \"Looks\" : 40;"],
            Texts(Conditions, conditions, "ConditionDefinitionNode"));
        Assert.Equal(["int headExitPoint"], Texts(Conditions, conditions, "ParamDefinitionNode"));
    }

    // What a node of no tokens stands for is still somewhere: an empty span where it would be
    [Fact]
    public void NodesOfNoTokensAreEmptyWhereTheyWouldBe()
    {
        const string text = "behaviour A { state S() { } }";
        var tree = Parse(text);

        Assert.Equal((text.IndexOf("} }"), 0), (Single(tree, "StateBodyListNode").Span.Start, Single(tree, "StateBodyListNode").Span.Length));
        var stateAttributes = Prop<IAgentLabTreeNode>(Single(tree, "StateNode"), "Attributes");
        Assert.Equal((text.IndexOf("state"), 0), (stateAttributes.Span.Start, stateAttributes.Span.Length));
        Assert.Equal((0, 0), (Prop<IAgentLabTreeNode>(tree, "Attributes").Span.Start, Prop<IAgentLabTreeNode>(tree, "Attributes").Span.Length));
        Assert.Equal((text.IndexOf("} }") + 2, 0), (Single(tree, "ConstDeclarationListNode").Span.Start, Single(tree, "ConstDeclarationListNode").Span.Length));
        Assert.Equal((text.IndexOf("} }") + 2, 0), (Single(tree, "ControlPacketListNode").Span.Start, Single(tree, "ControlPacketListNode").Span.Length));
        var empty = Single(tree, "StateBodyListNode");
        Assert.Equal((0, 0), (empty.FirstToken.Line, empty.LastToken.Line));

        const string nothing = "behaviour A {}";
        Assert.Equal((nothing.Length - 1, 0), (Single(Parse(nothing), "BehaviourBodyNode").Span.Start, Single(Parse(nothing), "BehaviourBodyNode").Span.Length));

        // the definitions' parts left out
        var definitions = ParseAny("action A();");
        Assert.Equal([("NoOpNode", 9), ("NoOpNode", 10), ("NoOpNode", 10)],
            Nodes(definitions).Where(node => node.Span.IsEmpty).Select(node => (node.GetType().Name, node.Span.Start)).OrderBy(node => node.Start));
    }

    // Only what the parser reads is in a span, whatever is around it
    [Fact]
    public void SpansLeaveTheTriviaOut()
    {
        var crlf = Script.Replace("\n", "\r\n").Replace("   ", "\t");
        var tree = Parse(crlf);

        Assert.Equal(Texts(Script, Parse(Script), "ActionNode"), Texts(crlf, tree, "ActionNode"));
        Assert.Equal([Slice(crlf, "[ControlPacket(ControlPacket_0)]", "\t\t}\r\n\t}"), Slice(crlf, "[UseObjectSlot", "{\r\n\t}")], Texts(crlf, tree, "StateNode"));
        // comments between a node's tokens are in it, the ones around it aren't
        Assert.Contains("// shadow", Texts(crlf, tree, "StateBodyNode")[1]);
        Assert.DoesNotContain(Nodes(tree), node => Text(crlf, node) is { Length: > 0 } text && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || text.StartsWith("//")));
    }

    [Theory]
    [InlineData("behaviour {", 10, 1, 1, 11)]
    [InlineData("behaviour A {", 13, 0, 1, 14)]
    [InlineData("SetShadow({}, 99999999999, 10.0, 0);", 14, 11, 1, 15)]
    [InlineData("behaviour A {\n   state S() {\n      if Else() >= 0.5 {\n", 45, 2, 3, 17)]
    [InlineData("behaviour A {\n   state S(-5) { }\n}", 25, 1, 2, 12)]
    [InlineData("behaviour A {\n   [UseObjectSlot(5)]\n   state S() { }\n}", 32, 1, 2, 19)]
    public void SyntaxErrorsKnowTheirSpan(string text, int offset, int length, int line, int column)
    {
        var parser = new AgentLabParser(new AgentLabLexer(text));

        var error = Assert.Throws<AgentLabSyntaxException>(() => text.StartsWith("SetShadow") ? parser.ParseCommands() : parser.Parse());

        Assert.Equal((offset, length, line, column), (error.Offset, error.Length, error.Line, error.Column));
        Assert.Equal(new TextSpan(offset, length), error.Span);
    }

    // The errors visitors throw are where the node they were visiting is: its name where it has one, all of it otherwise
    [Theory]
    [InlineData("behaviour A {\n   state S() {\n      else {\n         execute Missing;\n      }\n   }\n}\n", "Missing", "Undefined state Missing")]
    [InlineData("behaviour A {\n   state S() {\n   }\n   state S() {\n   }\n}\n", "S()", "State S redefinition", 1, 1)]
    [InlineData("[StartFrom(Nowhere)]\nbehaviour A {\n   state S() {\n   }\n}\n", "Nowhere", "Undefined state Nowhere")]
    [InlineData("behaviour A {\n   [ControlPacket(NoPacket)]\n   state S() {\n   }\n}\n", "NoPacket", "Undefined ControlPacket NoPacket")]
    [InlineData("behaviour A {\n   state S() {\n      if Else() > NOPE {\n      }\n   }\n}\n", "NOPE", "Undefined const NOPE")]
    [InlineData("behaviour A {\n   state S() {\n      else {\n         window = (1 + \"text\");\n      }\n   }\n}\n", "(1 + \"text\")", "Binary operation")]
    [InlineData("behaviour A {\n   const X = 1;\n   const X = 2;\n   state S() {\n   }\n}\n", "X = 2", "Const X redefinition", 0, 1)]
    public void ErrorsOfTheTreeAreWhereTheirNodeIs(string text, string at, string message, int occurrence = 0, int length = -1)
    {
        var tree = Parse(text);
        var builder = new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildActions("ActionDefinitionsPs2.lab").BuildConditions();

        var error = Assert.Throws<AgentLabSyntaxException>(() => builder.BuildFromAst(tree));

        var offset = Enumerable.Range(0, occurrence + 1).Aggregate(-1, (from, _) => text.IndexOf(at, from + 1, StringComparison.Ordinal));
        Assert.Contains(message, error.Message);
        Assert.Equal((offset, length < 0 ? at.Length : length), (error.Offset, error.Length));
        var lines = text[..offset].Split('\n');
        Assert.Equal((lines.Length, lines[^1].Length + 1), (error.Line, error.Column));
    }

    [Fact]
    public void ErrorsAreMadeOfTokensOrPlaces()
    {
        var tokens = AgentLabLexer.Tokenize("Foo(1, 2);").Tokens;

        var one = new AgentLabSyntaxException("one", tokens[2]);
        var several = new AgentLabSyntaxException("several", tokens[2], tokens[4]);
        var place = new AgentLabSyntaxException("place", 3, 4);
        var madeUp = new AgentLabSyntaxException("made up", new AgentLabToken(TokenType.Identifier, "x"));

        Assert.Equal((4, 1, 1, 5), (one.Offset, one.Length, one.Line, one.Column));
        Assert.Equal((4, 4, new TextSpan(4, 4)), (several.Offset, several.Length, several.Span));
        Assert.Equal((-1, 0, (TextSpan?)null, 3, 4), (place.Offset, place.Length, place.Span, place.Line, place.Column));
        Assert.Equal((-1, (TextSpan?)null), (madeUp.Offset, madeUp.Span));
        Assert.Equal("(1:5) one", one.ToString());
    }

    [Fact]
    public void SpansAreRangesOfCharacters()
    {
        var span = TextSpan.FromBounds(3, 7);

        Assert.Equal((3, 4, 7, false), (span.Start, span.Length, span.End, span.IsEmpty));
        Assert.True(span.Contains(3) && span.Contains(6) && !span.Contains(7) && !span.Contains(2));
        Assert.True(span.Contains(new TextSpan(4, 2)) && span.Contains(new TextSpan(7, 0)) && !span.Contains(new TextSpan(6, 2)));
        Assert.True(new TextSpan(5, 0).IsEmpty);
        Assert.Equal(new TextSpan(3, 4), span);
        Assert.True(span == new TextSpan(3, 4) && span != new TextSpan(3, 5));
        Assert.Equal("[3..7)", span.ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => new TextSpan(-1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TextSpan(1, -2));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextSpan.FromBounds(5, 4));
    }

    // Parts of a script parsed on their own go through the grammar's own productions
    [Theory]
    [InlineData("ParseFactor", "-0.5", "UnaryOperationNode", "-0.5")]
    [InlineData("ParseFactor", "Prop(3)", "TaggedLiteralNode", "Prop(3)")]
    [InlineData("ParseFactor", " (1 + 2) ", "BinaryOperationNode", "(1 + 2)")]
    [InlineData("ParseCondition", "HeadLookingAtFocus(2)", "ConditionNode", "HeadLookingAtFocus(2)")]
    [InlineData("ParseActionList", "A();\n// b\nB({x = 1});", "ActionListNode", "A();\n// b\nB({x = 1});")]
    [InlineData("ParseBehaviourReference", "COM_X", "ReferenceNode", "COM_X")]
    [InlineData("ParseBehaviourReference", "'res://a'", "ReferenceNode", "'res://a'")]
    [InlineData("ParseBehaviourReference", "12", "ReferenceNode", "12")]
    [InlineData("ParseBehaviourReference", "  ", null, null)]
    public void FragmentsAreReadByTheGrammar(string entry, string text, string? kind, string? span)
    {
        var node = (IAgentLabTreeNode?)Fragment(entry, text);

        Assert.Equal(kind, node?.GetType().Name);
        if (node != null)
        {
            Assert.Equal(span, Text(text, node));
            AssertSpans(text, node);
        }
    }

    [Theory]
    [InlineData("ParseFactor", "0.5 x", 4)]
    [InlineData("ParseCondition", "Random() > 0.5", 9)]
    [InlineData("ParseActionList", "A(); state", 5)]
    [InlineData("ParseBehaviourReference", ")", 0)]
    [InlineData("ParseBehaviourReference", "-5", 0)]
    public void FragmentsAreWholeProductions(string entry, string text, int offset)
    {
        var error = Assert.Throws<AgentLabSyntaxException>(() => Fragment(entry, text));

        Assert.Equal(offset, error.Offset);
    }

    private static object? Fragment(string entry, string text)
    {
        var parser = new AgentLabParser(new AgentLabLexer(text));
        try
        {
            return typeof(AgentLabParser).GetMethod(entry, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(parser, null);
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            throw e.InnerException;
        }
    }

    private static IAgentLabTreeNode Parse(string text) => new AgentLabParser(new AgentLabLexer(text)).Parse();

    private static IAgentLabTreeNode ParseCommands(string text) => new AgentLabParser(new AgentLabLexer(text)).ParseCommands();

    private static IAgentLabTreeNode ParseAny(string text) => text.TrimStart().StartsWith("SetShadow") ? ParseCommands(text) : Parse(text);

    // Every node a node holds, through its properties
    private static IEnumerable<IAgentLabTreeNode> Children(IAgentLabTreeNode node)
    {
        return node.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(property => property.GetIndexParameters().Length == 0)
            .SelectMany(property => NodesIn(property.GetValue(node)));
    }

    private static IEnumerable<IAgentLabTreeNode> NodesIn(object? value)
    {
        return value switch
        {
            IAgentLabTreeNode node => [node],
            string => [],
            ITuple tuple => Enumerable.Range(0, tuple.Length).SelectMany(i => NodesIn(tuple[i])),
            IEnumerable items => items.Cast<object?>().SelectMany(NodesIn),
            _ => []
        };
    }

    // Every node of the tree once, each before the ones it holds
    private static List<IAgentLabTreeNode> Nodes(IAgentLabTreeNode root)
    {
        var nodes = new List<IAgentLabTreeNode>();
        var seen = new HashSet<IAgentLabTreeNode>(ReferenceEqualityComparer.Instance);
        void Walk(IAgentLabTreeNode node)
        {
            if (!seen.Add(node))
            {
                return;
            }

            nodes.Add(node);
            foreach (var child in Children(node))
            {
                Walk(child);
            }
        }

        Walk(root);
        return nodes;
    }

    private static IAgentLabTreeNode Single(IAgentLabTreeNode root, string kind) => Nodes(root).Single(node => node.GetType().Name == kind);

    // The texts of the nodes of a kind, in the script's order (an outer node before the one it holds)
    private static List<string> Texts(string text, IAgentLabTreeNode root, string kind)
    {
        return Nodes(root).Where(node => node.GetType().Name == kind).OrderBy(node => node.Span.Start).ThenByDescending(node => node.Span.Length).Select(node => Text(text, node)).ToList();
    }

    private static string Text(string text, IAgentLabTreeNode node) => Text(text, node.Span);

    private static string Text(string text, TextSpan span) => text.Substring(span.Start, span.Length);

    private static string Text(string text, AgentLabToken token) => text.Substring(token.Start, token.Length);

    private static T Prop<T>(object node, string name) => (T)node.GetType().GetProperty(name)!.GetValue(node)!;

    // The script from the first place of what it starts with to the end of what it ends with after it (the last one's when asked)
    private static string Slice(string text, string from, string to, bool last = false)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        var end = last ? text.LastIndexOf(to, StringComparison.Ordinal) : text.IndexOf(to, start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end >= start, $"No {from} ... {to}");
        return text[start..(end + to.Length)];
    }

    // Every node against the script's tokens: one that covers tokens spans from its first token's start to its last token's end, both
    // the script's, and its text lexes to the script's tokens there; one that covers none is empty where a token starts; nodes are
    // within the node holding them and a list's elements one after the other; the tree covers every token
    private static void AssertSpans(string text, IAgentLabTreeNode root)
    {
        var tokens = AgentLabLexer.Tokenize(text).Tokens;
        var starts = tokens.ToDictionary(token => token.Start, token => token);
        Assert.Equal((tokens[0].Start, tokens.Count > 1 ? tokens[^2].End : 0), (root.Span.Start, root.Span.End));
        Check(root, null);

        void Check(IAgentLabTreeNode node, IAgentLabTreeNode? holder)
        {
            var name = $"{node.GetType().Name} {node.Span}";
            if (node.FirstToken.Line > 0)
            {
                Assert.Equal((node.FirstToken.Start, node.LastToken.End), (node.Span.Start, node.Span.End));
                Assert.True(starts.TryGetValue(node.FirstToken.Start, out var first) && first.Equals(node.FirstToken), $"{name}: its first token isn't the script's");
                Assert.True(tokens.Any(token => token.Equals(node.LastToken)), $"{name}: its last token isn't the script's");
                Assert.False(node.Span.IsEmpty, name);
                var own = AgentLabLexer.Tokenize(Text(text, node)).Tokens.SkipLast(1).Select(token => $"{token.Type} {token}");
                var script = tokens.Where(token => token.Start >= node.Span.Start && token.End <= node.Span.End && token.Length > 0).Select(token => $"{token.Type} {token}");
                Assert.Equal(script, own);
                if (holder != null)
                {
                    Assert.True(holder.Span.Contains(node.Span), $"{name} is outside {holder.GetType().Name} {holder.Span}");
                }
            }
            else
            {
                Assert.True(node.Span.IsEmpty, name);
                Assert.True(starts.ContainsKey(node.Span.Start), $"{name}: empty where no token starts");
            }

            var children = Children(node).Distinct(ReferenceEqualityComparer.Instance).Cast<IAgentLabTreeNode>().ToList();
            if (node.GetType().GetInterface("IAgentLabListNode") != null)
            {
                var elements = children.Where(child => child.FirstToken.Line > 0).ToList();
                for (var i = 1; i < elements.Count; i++)
                {
                    Assert.True(elements[i].Span.Start >= elements[i - 1].Span.End, $"{name}: element {i} isn't after the one before");
                }
            }

            foreach (var child in children)
            {
                Check(child, node);
            }
        }
    }
}
