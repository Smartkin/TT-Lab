using System.Text.RegularExpressions;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.AgentLabObjectDescs.Xbox;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using CompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Compiler.DefaultGraphResolver;
using DecompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Decompiler.DefaultGraphResolver;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox.Items.RMX.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using TokenType = Twinsanity.AgentLab.AgentLabToken.TokenType;

namespace TT_Lab.Tests.TwinTech;

public class AgentLabTests
{
    private const string ActionDefinitions = "ActionDefinitionsPs2.lab";

    private static string Behaviour(string actions = "         DestroyMe({mode = 2});\n         execute State_1;\n") =>
        "[StartFrom(State_0)]\n" +
        "[Priority(1)]\n" +
        "behaviour TEST_BEHAVIOUR {\n" +
        "   [Interrupting]\n" +
        "   state State_0() {\n" +
        "      if Else() > 0.5 {\n" +
        "         window = 0;\n" +
        "         restart = false;\n" +
        actions +
        "      }\n" +
        "   }\n" +
        "\n" +
        "   state State_1() {\n" +
        "   }\n" +
        "}\n";

    [Fact]
    public void LexerTracksLinesAndColumns()
    {
        using var lexer = new AgentLabLexer("behaviour A {\n  state S() {\n\tif Else(0) >= 0.5 { }\n}");

        var tokens = new List<(TokenType, int, int)>();
        for (var token = lexer.GetNextToken(); token.Type != TokenType.Eof; token = lexer.GetNextToken())
        {
            tokens.Add((token.Type, token.Line, token.Column));
        }

        Assert.Equal(
        [
            (TokenType.Behaviour, 1, 1), (TokenType.Identifier, 1, 11), (TokenType.OpenBracket, 1, 13),
            (TokenType.State, 2, 3), (TokenType.Identifier, 2, 9), (TokenType.LeftParen, 2, 10), (TokenType.RightParen, 2, 11), (TokenType.OpenBracket, 2, 13),
            (TokenType.If, 3, 2), (TokenType.Identifier, 3, 5), (TokenType.LeftParen, 3, 9), (TokenType.Integer, 3, 10), (TokenType.RightParen, 3, 11),
            (TokenType.GreaterEqual, 3, 13), (TokenType.FloatingPoint, 3, 16), (TokenType.OpenBracket, 3, 20), (TokenType.CloseBracket, 3, 22),
            (TokenType.CloseBracket, 4, 1)
        ], tokens);
    }

    // Big floats print with the exponent's sign, 1E+30 used to come back as infinity
    [Theory]
    [InlineData("1E+30", 1e30f)]
    [InlineData("1E-05", 1e-5f)]
    [InlineData("2.5E+38", 2.5e38f)]
    public void FloatsWithExponentsAreRead(string text, float value)
    {
        using var lexer = new AgentLabLexer(text);

        var token = lexer.GetNextToken();

        Assert.Equal(TokenType.FloatingPoint, token.Type);
        Assert.Equal(value, token.GetValue<float>());
        Assert.Equal(TokenType.Eof, lexer.GetNextToken().Type);
    }

    [Fact]
    public void ParserThrowsSyntaxErrorWithPosition()
    {
        using var parser = new AgentLabParser(new AgentLabLexer("behaviour {"));

        var exception = Assert.Throws<AgentLabSyntaxException>(() => parser.Parse());

        Assert.Equal(1, exception.Line);
        Assert.Equal(11, exception.Column);
        Assert.StartsWith("(1:11) ", exception.ToString());
    }

    [Fact]
    public void ValidBehaviourPassesTheCheck()
    {
        var status = AgentLabCompiler.Check(Behaviour(), ActionDefinitions);

        Assert.False(status.IsError, status.Message);
        Assert.Equal(0, status.Line);
    }

    [Fact]
    public void BehaviourWithoutActionDefinitionsStillParses()
    {
        var status = AgentLabCompiler.Check(Behaviour("         execute State_1;\n"), "");

        Assert.False(status.IsError, status.Message);
    }

    [Theory]
    [InlineData("         DestroyMe({mode = 2})\n         execute State_1;\n", 10, 10, "expected Semicolon")]
    [InlineData("         NoSuchAction();\n         execute State_1;\n", 9, 10, "Undefined action call NoSuchAction")]
    [InlineData("         DestroyMe({mode = 2}, 5);\n         execute State_1;\n", 9, 10, "Expected 1 parameters for DestroyMe but got 2")]
    [InlineData("         DestroyMe({mode = 2});\n         execute Missing;\n", 10, 18, "Undefined state Missing")]
    public void ErrorsPointAtTheirPlaceInTheScript(string actions, int line, int column, string message)
    {
        var status = AgentLabCompiler.Check(Behaviour(actions), ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Equal(line, status.Line);
        Assert.Equal(column, status.Column);
        Assert.Contains(message, status.Message);
    }

    [Fact]
    public void UndefinedConditionIsAnError()
    {
        var status = AgentLabCompiler.Check(Behaviour().Replace("if Else()", "if NoSuchCondition(0)"), ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Equal((6, 10), (status.Line, status.Column));
        Assert.Contains("Undefined condition call NoSuchCondition", status.Message);
    }

    [Fact]
    public void UndefinedStartingStateIsAnError()
    {
        var status = AgentLabCompiler.Check(Behaviour().Replace("[StartFrom(State_0)]", "[StartFrom(Nowhere)]"), ActionDefinitions);

        Assert.True(status.IsError);
        Assert.True(status.Line > 0);
        Assert.Contains("Undefined state Nowhere", status.Message);
    }

    // Checks run on a background thread while the editor stays usable, so they must not share state
    // Objects' command packs can only be a list of commands, most objects have none
    [Theory]
    [InlineData("")]
    [InlineData("  \n\n")]
    [InlineData("// Nothing yet\n")]
    [InlineData("SetSurface({surface = 8, allHulls = true, hull = 255});\nSetShadow({}, 30.0, 10.0, 0x41200004);\n")]
    public void CommandListsPassTheCheck(string script)
    {
        var status = AgentLabCompiler.CheckCommands(script, ActionDefinitions);

        Assert.False(status.IsError, status.Message);
    }

    [Fact]
    public void OnlyCommandsCanBeInACommandList()
    {
        var status = AgentLabCompiler.CheckCommands("SetSurface({surface = 8});\n" + Behaviour(), ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Contains("Only commands can be written here", status.Message);
        Assert.Equal((2, 1), (status.Line, status.Column));
        Assert.True(AgentLabCompiler.CheckCommands(Behaviour(), ActionDefinitions).IsError);
        Assert.True(AgentLabCompiler.CheckCommands("NotACommand(0);", ActionDefinitions).IsError);
    }

    [Fact]
    public void CommandListsCompileToAPack()
    {
        var options = new AgentLabCompiler.CompilerOptions { Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), ActionDefinitionsFile = ActionDefinitions };

        var empty = AgentLabCompiler.CompileCommands("// Nothing yet\n", options);
        var pack = AgentLabCompiler.CompileCommands("SetSurface({surface = 8, allHulls = true, hull = 255});\nSetShadow({}, 30.0, 10.0, 0x41200004);\n", options);

        Assert.Empty(empty.Get<ITwinBehaviourCommandPack>().Commands);
        Assert.Equal(2, pack.Get<ITwinBehaviourCommandPack>().Commands.Count);
    }

    [Fact]
    public void ChecksCanRunInParallel()
    {
        var scripts = Enumerable.Range(0, 32).Select(i => i % 2 == 0 ? Behaviour() : Behaviour("         NoSuchAction();\n")).ToList();

        var statuses = scripts.AsParallel().Select(script => AgentLabCompiler.Check(script, ActionDefinitions)).ToList();

        for (var i = 0; i < statuses.Count; i++)
        {
            Assert.Equal(i % 2 != 0, statuses[i].IsError);
        }
    }

    private static AgentLabCompiler.CompilerOptions Ps2Options(string graphName = null, short graphId = 0)
    {
        var graphResolver = new CompilerGraphResolver();
        if (graphName != null)
        {
            graphResolver.AddNewGraphRef(graphName, graphId);
        }

        return new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = ActionDefinitions, Resolver = new DefaultCompilerResolver(graphResolver)
        };
    }

    private static AgentLabCompiler.CompilerOptions XboxOptions() => new()
    {
        Command = new XboxCommandDesc(), CommandPack = new XboxCommandPackDesc(), ActionDefinitionsFile = "ActionDefinitionsXbox.lab"
    };

    // A packed argument's fields go to their bits, the ones left out are 0 and the ones the game never reads the filler's bits
    [Fact]
    public void PackedArgumentsCompileToTheirBits()
    {
        var result = AgentLabCompiler.CompileCommands("DoAnimation({slotCount = 2, joint = 3, speedGiven = true}, 1, 1, 1, 1, {slots0 = 8, slots3 = 255});\nDoSound({slotCount = 1}, {soundSlots0 = 0xFFFF, soundSlots1 = 5}, {}, {}, {}, 1, 1, 0, 0, 0, 0, 0, 0);", Ps2Options());

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var commands = result.Get<ITwinBehaviourCommandPack>().Commands;
        // DoAnimation's bits 26 to 31 are never read
        Assert.Equal(2u | 3u << 4 | 1u << 14 | 0xCDCDCDCDu & 0xFC000000u, commands[0].Arguments[0]);
        Assert.Equal(8u | 255u << 24, commands[0].Arguments[5]);
        Assert.Equal(0x0005FFFFu, commands[1].Arguments[1]);
        Assert.Equal(0u, commands[1].Arguments[2]);
        var script = AgentLabDecompiler.Decompile(result.Get<ITwinBehaviourCommandPack>());
        Assert.Contains("DoAnimation({slotCount = 2, joint = 3, speedGiven = true}, 1.0, 1.0, 1.0, 1.0, {slots0 = 8, slots3 = 255});", script);
        Assert.Contains("DoSound({slotCount = 1}, {soundSlots0 = 65535, soundSlots1 = 5}, {}, {}, {}, 1.0, 1.0, 0.0, ", script);
        Assert.False(AgentLabCompiler.CheckCommands(script, ActionDefinitions).IsError);
    }

    // Scripts don't have the words the game never reads, the filler goes there
    [Fact]
    public void UnreadValuesAreTheFiller()
    {
        var result = AgentLabCompiler.CompileCommands("DoSound({slotCount = 1}, {}, {}, {}, {}, 1, 0.5, 0, 0, 7, 0, 0, 0);", Ps2Options());

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var arguments = result.Get<ITwinBehaviourCommandPack>().Commands[0].Arguments;
        Assert.Equal(15, arguments.Count);
        Assert.Equal(AgentLabDefs.Filler, arguments[6]);
        Assert.Equal(AgentLabDefs.Filler, arguments[10]);
        Assert.Equal(BitConverter.SingleToUInt32Bits(0.5f), arguments[7]);
        Assert.Equal(BitConverter.SingleToUInt32Bits(7.0f), arguments[11]);
    }

    [Theory]
    [InlineData("DoSound({slotCount = 1}, {}, {}, {}, {}, 1, 0.5, 1, 0, 0, 7, 1, 0, 0, 0);", "Expected 13 parameters for DoSound but got 15, the ones the game never reads aren't written any more (unused7, unused11)")]
    [InlineData("DoSound({slotCount = 1}, {}, {}, {}, {}, 1, 0.5, 1, 0, 0, 1, 0, 0, 0);", "Expected 13 parameters for DoSound but got 14")]
    [InlineData("DoAnimation({}, 1, 1, 1, 1);", "Expected 6 parameters for DoAnimation but got 5")]
    public void UnreadValuesAreNotWritten(string command, string message)
    {
        var status = AgentLabCompiler.CheckCommands(command, ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Contains(message, status.Message);
    }

    // The fields the game never reads aren't the scripts' to give
    [Fact]
    public void UnreadFieldsAreErrors()
    {
        var status = AgentLabCompiler.CheckCommands("DoAnimation({slotCount = 1, unused26 = 0}, 1, 1, 1, 1, {});", ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Equal((1, 29), (status.Line, status.Column));
        Assert.Contains("The game never reads field unused26 of flags of DoAnimation, leave it out", status.Message);
    }

    // The fields arguments had before get an error naming the field of their bits now
    [Theory]
    [InlineData("DoAnimation({slotCount = 2, layer = 3}, 1, 1, 1, 1, {});", "Field layer of flags of DoAnimation was renamed to joint")]
    [InlineData("DoAnimation({}, 1, 1, 1, 1, {slot1 = 8});", "Field slot1 of slots of DoAnimation was renamed to slots0")]
    [InlineData("DoAnimation({unused2 = 1}, 1, 1, 1, 1, {});", "Field unused2 is of an old layout of flags of DoAnimation, its fields are now slotCount, joint, loops")]
    [InlineData("DoSound({slotCount = 1}, {slotA = -1}, {}, {}, {}, 1, 0.5, 0, 0, 0, 0, 0, 0);", "Field slotA of soundSlots1 of DoSound was renamed to soundSlots0")]
    [InlineData("SetMagnet(1, 1, {mode = 1}, 0);", "Parameter magnetWay of SetMagnet is a value now, not fields")]
    public void OldFieldLayoutsAreErrors(string command, string message)
    {
        var status = AgentLabCompiler.CheckCommands(command, ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Contains(message, status.Message);
    }

    // A packed parameter took its whole dword before its fields were known, the error says what that dword is the way the decompiler
    // writes it (the tools' bytes the Xbox's own layouts keep in hex)
    [Theory]
    [InlineData("DoAnimation(0x4032, 1, 1, 1, 1, {});", ActionDefinitions, "Parameter flags of DoAnimation takes its fields, {name = value, ...}, 0x4032 is {slotCount = 2, joint = 3, speedGiven = true}")]
    [InlineData("SetSurface(8);", ActionDefinitions, "Parameter request of SetSurface takes its fields, {name = value, ...}, 8 is {surface = 8}")]
    [InlineData("SendUserMessage(0xCDFB010B, 0, 0, 0, 0);", "ActionDefinitionsXbox.lab", "0xCDFB010B is {message = 267, recipient = 251, unused24 = 0xCD}")]
    public void WholeValuesOfPackedParametersAreErrors(string command, string definitions, string message)
    {
        var status = AgentLabCompiler.CheckCommands(command, definitions);

        Assert.True(status.IsError);
        Assert.Contains(message, status.Message);
    }

    // A condition takes its parameter where the game reads it, the others are written with 0
    [Fact]
    public void ConditionsTakeTheirParameterWhereTheGameReadsIt()
    {
        var actions = "      }\n      if IsCollidable() > 0.5 {\n      }\n      if Random() > 0.5 {\n      }\n      if HeadLookingAtFocus(2) > 0.5 {\n         execute State_1;\n";
        var result = AgentLabCompiler.Compile(Behaviour(actions), Ps2Options("TEST_BEHAVIOUR", 12));

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var bodies = result.Get<ITwinBehaviourGraph>().ScriptStates[0].Bodies;
        Assert.Equal([0, 0, 0, 2], bodies.Select(body => (int)body.Condition.Parameter));

        var missing = AgentLabCompiler.Check(Behaviour("      }\n      if HeadLookingAtFocus() > 0.5 {\n"), ActionDefinitions);
        Assert.True(missing.IsError);
        Assert.Contains("HeadLookingAtFocus takes its parameter headExitPoint", missing.Message);
        var unread = AgentLabCompiler.Check(Behaviour("      }\n      if Random(5) > 0.5 {\n"), ActionDefinitions);
        Assert.True(unread.IsError);
        Assert.Equal((10, 17), (unread.Line, unread.Column));
        Assert.Contains("Random takes no parameter, the game never reads one", unread.Message);
    }

    // What the game has no class for, and the names TT Lab 1.x gave the indexes, are errors saying what they are
    [Theory]
    [InlineData("         MakeInert();\n", "The game has no command MakeInert")]
    [InlineData("         MakeInert_DELETED();\n", "The game has no command MakeInert")]
    [InlineData("         AUnknown_700();\n", "The game has no command 700")]
    [InlineData("         AUnknown_5();\n", "AUnknown_5 is NextKey now, check its arguments")]
    [InlineData("         AttachLinkedObject({}, 0, 0, 0, 0, 0, 0, 0);\n", "AttachLinkedObject was renamed to AttachFocusObject3, check its arguments")]
    [InlineData("      }\n      if HitUnloadedZone() > 0.5 {\n", "The game has no condition HitUnloadedZone")]
    [InlineData("      }\n      if Unknown_98_DELETED() > 0.5 {\n", "The game has no condition 98")]
    [InlineData("      }\n      if Unknown_94() > 0.5 {\n", "Unknown_94 is HeadYawBelowLimit now")]
    [InlineData("      }\n      if TouchingTerrain(1) > 0.5 {\n", "TouchingTerrain was renamed to TouchingAnything")]
    public void OldAndDeletedNamesAreErrors(string actions, string message)
    {
        var status = AgentLabCompiler.Check(Behaviour(actions), ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Contains(message, status.Message);
        Assert.True(status.Line > 0);
    }

    // The spellings the language had before 2.0.0 get an error naming the one it has
    [Theory]
    [InlineData("   [Interrupting]\n", "   [NonBlocking]\n", 4, 5, "[NonBlocking] was renamed, write [Interrupting]")]
    [InlineData("   [Interrupting]\n", "   [Unknown(0x40)]\n   [Interrupting]\n", 4, 5, "[Unknown(n)] held state bits the game never reads, remove it")]
    [InlineData("if Else() > 0.5", "if Else() >= 0.5", 6, 17, "Write >, the game only compares greater than")]
    [InlineData("if Else() > 0.5", "if Else() <= 0.5", 6, 17, "Write <, the game only compares less than")]
    [InlineData("window = 0;", "interval = 0;", 7, 10, "interval was renamed, write window")]
    [InlineData("restart = false;", "unknown = false;", 8, 10, "unknown was renamed, write restart")]
    public void OldSpellingsAreErrors(string spelling, string oldSpelling, int line, int column, string message)
    {
        var status = AgentLabCompiler.Check(Behaviour().Replace(spelling, oldSpelling), ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Equal((line, column), (status.Line, status.Column));
        Assert.Contains(message, status.Message);
    }

    [Fact]
    public void GlobalObjectIdIsAnError()
    {
        const string script = "behaviour B {\n   starter {\n      assigner = {\n         AssignType = GLOBAL_AGENT;\n         GlobalObjectId = \"res://x\";\n      }\n   }\n   state S() {\n   }\n}\n";

        var status = AgentLabCompiler.Check(script, ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Equal((5, 10), (status.Line, status.Column));
        Assert.Contains("GlobalObjectId was renamed, write RefListIndex", status.Message);
    }

    // Older scripts had property references printed as the denormal float their bits make, 4.06E-44 is Prop(3) of a tfloat
    [Fact]
    public void PropertyReferencesPrintedAsFloatsAreErrors()
    {
        var status = AgentLabCompiler.CheckCommands("DoAnimation({}, 4.06E-44, 1.5000005, 1, 0, {});", ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Equal((1, 17), (status.Line, status.Column));
        Assert.Contains("write Prop(n)", status.Message);
    }

    // The words the game never reads are dropped from the game's scripts, whatever its files left there
    [Fact]
    public void UnreadLeftoversDontComeBack()
    {
        var pack = new PS2BehaviourCommandPack();
        pack.Commands.Add(new PS2BehaviourCommand { CommandIndex = 11, Arguments = [0xFFFFFFF1u, 0u, 0u, 0u, 0u, 0x3F800004u, 0x12345678u, 0x3F800000u, 0u, 0u, 0x9ABCDEF0u, 0u, 0u, 0u, 0u] });

        var script = AgentLabDecompiler.Decompile(pack);
        var again = AgentLabCompiler.CompileCommands(script, Ps2Options());

        Assert.False(again.CompilerStatus.IsError, again.CompilerStatus.Message + "\n" + script);
        Assert.DoesNotContain("0x12345678", script);
        Assert.DoesNotContain("unused", script);
        var arguments = again.Get<ITwinBehaviourCommandPack>().Commands[0].Arguments;
        // flags' read fields stay, its unread bits (4-7, 13, 24-31) and the unread words are the filler
        Assert.Equal(0xFFFFFFF1u & ~0xFF0020F0u | AgentLabDefs.Filler & 0xFF0020F0u, arguments[0]);
        Assert.Equal(AgentLabDefs.Filler, arguments[6]);
        Assert.Equal(AgentLabDefs.Filler, arguments[10]);
        Assert.Equal(0x3F800000u, arguments[7]);
    }

    // The Xbox's commands of the PS2's layout are the PS2's, those of its own layout keep every word
    [Fact]
    public void XboxCommandsFollowTheirLayout()
    {
        var result = AgentLabCompiler.CompileCommands("UnlinkFromTarget(0xCDCDCDDF, 0xCDCDCDC0);\nDoSound({slotCount = 1}, {}, {}, {}, {}, 1, 0.5, 0, 0, 0, 0, 0, 0);", XboxOptions());

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var commands = result.Get<ITwinBehaviourCommandPack>().Commands;
        Assert.Equal([0xCDCDCDDFu, 0xCDCDCDC0u], commands[0].Arguments);
        Assert.Equal(15, commands[1].Arguments.Count);
        Assert.Equal(AgentLabDefs.Filler, commands[1].Arguments[6]);
        var script = AgentLabDecompiler.Decompile(result.Get<ITwinBehaviourCommandPack>());
        Assert.Contains("UnlinkFromTarget(0xCDCDCDDF, 0xCDCDCDC0);", script);
        Assert.True(AgentLabCompiler.CheckCommands("UnlinkFromTarget({designatorOrIndex = 1});", "ActionDefinitionsXbox.lab").IsError);
        Assert.False(AgentLabCompiler.CheckCommands("UnlinkFromTarget({designatorOrIndex = 1});", ActionDefinitions).IsError);
    }

    // Every command of both versions keeps what the game reads of made-up words and gets the filler for the rest: the decompiler
    // leaves out what AgentLabDefs*.json marks unread and the compiler fills what the generated .lab marks with ~, so the JSON
    // changed without running LabActionGenerator.py fails here
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryCommandKeepsWhatTheGameReads(bool xbox)
    {
        var defs = xbox ? XboxBehaviourGraph.GetAgentLabDefs() : PS2BehaviourGraph.GetAgentLabDefs();
        var pack = xbox ? new XboxBehaviourCommandPack() : new PS2BehaviourCommandPack();
        var random = new Random(0x2000);
        for (var index = 0; index < defs.CommandSizes.Count; index++)
        {
            var size = Convert.ToInt32(defs.CommandSizes[index], 16);
            if (size == 0 || !defs.CommandMap.TryGetValue(index.ToString(), out var def) || def.Deleted)
            {
                continue;
            }

            // every bit set, none, and made-up ones
            foreach (var fill in new uint?[] { uint.MaxValue, 0u, null, null })
            {
                var arguments = Enumerable.Range(0, (size - 0xC) / 4).Select(_ => fill ?? (uint)random.NextInt64(1L << 32)).ToList();
                pack.Commands.Add(xbox ? new XboxBehaviourCommand { CommandIndex = (ushort)index, Arguments = arguments } : new PS2BehaviourCommand { CommandIndex = (ushort)index, Arguments = arguments });
            }
        }

        var script = AgentLabDecompiler.Decompile(pack);
        var result = AgentLabCompiler.CompileCommands(script, xbox ? XboxOptions() : Ps2Options());

        Assert.False(result.CompilerStatus.IsError, $"{result.CompilerStatus.Message}\n{LineOf(script, result.CompilerStatus.Line)}");
        var compiled = result.Get<ITwinBehaviourCommandPack>().Commands;
        Assert.Equal(pack.Commands.Count, compiled.Count);
        for (var i = 0; i < compiled.Count; i++)
        {
            var command = pack.Commands[i];
            var def = defs.CommandMap[command.CommandIndex.ToString()];
            var expected = command.Arguments.Select((word, argument) => WhatTheGameReads(def, argument, word)).ToList();
            Assert.True(compiled[i].CommandIndex == command.CommandIndex && expected.SequenceEqual(compiled[i].Arguments),
                $"{def.Name} ({command.CommandIndex}) came back as {string.Join(", ", compiled[i].Arguments.Select(word => $"0x{word:X8}"))}, not {string.Join(", ", expected.Select(word => $"0x{word:X8}"))}\n{LineOf(script, i + 1)}");
        }

        // Every value the decompiler asks the name of named kind_value, the names compile back through a table of them to the same words
        var asked = new TableReferenceNames();
        Assert.Equal(script, AgentLabDecompiler.Decompile(pack, asked));
        var (names, table) = NamesOf(asked);
        var named = AgentLabDecompiler.Decompile(pack, names);
        var options = xbox ? XboxOptions() : Ps2Options();
        options.Resolver = new DefaultCompilerResolver(new CompilerGraphResolver(), table);
        var namedResult = AgentLabCompiler.CompileCommands(named, options);

        Assert.False(namedResult.CompilerStatus.IsError, $"{namedResult.CompilerStatus.Message}\n{LineOf(named, namedResult.CompilerStatus.Line)}");
        Assert.All(new[] { "object_", "particle_", "surface_" }, name => Assert.Contains(name, named));
        Assert.Equal(PackBytes(result.Get<ITwinBehaviourCommandPack>()), PackBytes(namedResult.Get<ITwinBehaviourCommandPack>()));
    }

    // Every value a decompile asked the name of and was told nothing has (its Unresolved) named kind_value (object_12, particle_3), with a
    // table looking those names up
    private static (TableReferenceNames Names, TableReferenceResolver Table) NamesOf(TableReferenceNames asked)
    {
        var names = new TableReferenceNames();
        var table = new TableReferenceResolver();
        foreach (var (kind, value) in asked.Unresolved.Distinct())
        {
            var name = $"{AgentLabReferenceSpec.KindName(kind)}_{value}";
            names.Add(kind, value, name);
            table.Add(kind, name, value);
        }

        return (names, table);
    }

    // Every condition keeps a parameter its check reads and gets 0 for one it doesn't (both versions have the PS2 definitions')
    [Fact]
    public void EveryConditionKeepsWhatTheGameReads()
    {
        var defs = PS2BehaviourGraph.GetAgentLabDefs();
        var random = new Random(0x2001);
        var conditions = defs.Conditions.Where(entry => !entry.Value.Deleted).Select(entry => new TwinBehaviourCondition
        {
            // inverted, the fallback and the completion's conditions are written like the others
            ConditionIndex = ushort.Parse(entry.Key), Parameter = (ushort)random.Next(1, 0x8000), Threshold = 0.5f, Weight = 2.0f, NotGate = true
        }).ToList();
        var graph = new PS2BehaviourGraph { Name = "TEST", StartState = 0, Priority = 1 };
        graph.SetID(12);
        // a state has 31 bodies at most
        graph.ScriptStates = conditions.Chunk(30).Select(part => (ITwinBehaviourState)new PS2BehaviourState
        {
            Bodies = part.Select(condition => (ITwinBehaviourStateBody)new PS2BehaviourStateBody { Condition = condition }).ToList()
        }).ToList();
        // read from its bytes like the game's, which numbers the states
        var bytes = Bytes(graph);
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);

        var script = AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(null, null)));
        var result = AgentLabCompiler.Compile(script, Ps2Options("TEST", 12));

        Assert.False(result.CompilerStatus.IsError, $"{result.CompilerStatus.Message}\n{LineOf(script, result.CompilerStatus.Line)}");
        var compiled = result.Get<ITwinBehaviourGraph>().ScriptStates.SelectMany(state => state.Bodies).Select(body => body.Condition).ToList();
        Assert.Equal(conditions.Count, compiled.Count);
        for (var i = 0; i < compiled.Count; i++)
        {
            var def = defs.GetCondition(conditions[i].ConditionIndex);
            var expected = def.Parameter != null ? conditions[i].Parameter : TwinBehaviourCondition.UnreadParameterFiller;
            Assert.True(compiled[i].ConditionIndex == conditions[i].ConditionIndex && compiled[i].Parameter == expected,
                $"{def.Name} ({conditions[i].ConditionIndex}) came back as {compiled[i].ConditionIndex} with {compiled[i].Parameter}, not {expected}");
        }

        // A parameter referring to an object named kind_value compiles back through a table of the names to the same graph
        var asked = new TableReferenceNames();
        Assert.Equal(script, AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(null, null), asked)));
        var (names, table) = NamesOf(asked);
        var named = AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(null, null), names));
        var options = Ps2Options("TEST", 12);
        options.Resolver = new DefaultCompilerResolver(options.Resolver.GetGraphResolver(), table);
        var namedResult = AgentLabCompiler.Compile(named, options);

        Assert.False(namedResult.CompilerStatus.IsError, $"{namedResult.CompilerStatus.Message}\n{LineOf(named, namedResult.CompilerStatus.Line)}");
        Assert.Equal(3, Regex.Matches(named, @"ActorEquals\(object_\d+\)").Count);
        Assert.Equal(Bytes(result.Get<ITwinBehaviourGraph>()), Bytes(namedResult.Get<ITwinBehaviourGraph>()));
    }

    // A motion block's kind is the script's (its motion bits) and picks the layout its first 15 words are read by (FollowMotionBlock),
    // so every command carrying one keeps what any kind reads
    [Theory]
    [InlineData("SetWobble", 0)]
    [InlineData("SetContactSpringy", 0)]
    [InlineData("SetContactSpringy2", 0)]
    [InlineData("LaunchAgentRef2", 5)]
    [InlineData("AttachMotionBlock", 1)]
    [InlineData("SetMotion", 0)]
    public void MotionBlocksKeepWhatEveryKindReads(string name, int block)
    {
        foreach (var defs in new[] { PS2BehaviourGraph.GetAgentLabDefs(), XboxBehaviourGraph.GetAgentLabDefs() })
        {
            var def = defs.CommandMap.Values.Single(command => command.Name == name);
            for (var word = block; word < block + 15; word++)
            {
                Assert.False(def.IsUnread(word) || def.GetFields(word)?.Any(field => field.Unread) == true, $"{name} leaves out word {word}");
            }
        }
    }

    // Every retail AttachMotionBlock is a cycles block (named so), whose duration a fading block ends after; a body's centre of mass
    // in SetWobble's words and the cycles' duration in SetMotion's compile where the game reads them
    [Fact]
    public void MotionBlockWordsOfEveryKindCompile()
    {
        var result = AgentLabCompiler.CompileCommands(
            "AttachMotionBlock(7, 0, 0, 0, 1, 1, 1, 0, 0, 0, 0, 0.5, 2.0, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, {}, 0, 0, {fades = true}, {}, 0, 0, 0, 0, {});\n" +
            "SetWobble(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x3F800000, 1.5, 2.5, 0, 0, 0, 0, 0, 0, 0, 0, {}, 0, 0, {kind = 2}, {hasCenterOfMass = true}, 0, 0, 0, 0, {});\n" +
            "SetMotion(0x3F800000, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3.0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, {}, 0, 0, {fades = true}, {}, 0, 0, 0, 0, {});", Ps2Options());

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var commands = result.Get<ITwinBehaviourCommandPack>().Commands;
        Assert.Equal([0x40000000u, 0xFFu, 0u, 0u], commands[0].Arguments.Skip(12).Take(4));
        Assert.Equal([0x3F800000u, 0x3FC00000u, 0x40200000u], commands[1].Arguments.Skip(12).Take(3));
        Assert.Equal((0x3F800000u, 0x40400000u), (commands[2].Arguments[0], commands[2].Arguments[11]));
        // what the NTSC tools left there (the retail blocks are cycles) is written as the filler it is
        commands[1].Arguments[12] = 0xCDCDCDFF;
        commands[1].Arguments[13] = AgentLabDefs.Filler;
        Assert.Contains("0.0, 0xCDCDCDFF, 0xCDCDCDCD, 2.5, 0.0,", AgentLabDecompiler.Decompile(result.Get<ITwinBehaviourCommandPack>()));
    }

    // What the game reads of an argument, the filler where it reads nothing
    private static uint WhatTheGameReads(AgentLabCommandDef def, int argument, uint word)
    {
        if (def.IsUnread(argument))
        {
            return AgentLabDefs.Filler;
        }

        var unread = def.GetFields(argument)?.Where(field => field.Unread).Aggregate(0u, (mask, field) => mask | field.Mask) ?? 0u;
        return word & ~unread | AgentLabDefs.Filler & unread;
    }

    private static string LineOf(string script, int line) => line > 0 ? script.Split('\n').ElementAtOrDefault(line - 1) ?? "" : "";

    private static byte[] Bytes(ITwinItem item)
    {
        item.Compile();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        return stream.ToArray();
    }

    private static byte[] PackBytes(ITwinBehaviourCommandPack pack)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        pack.Write(writer);
        return stream.ToArray();
    }

    // Slots 9 and 10 were OnPhysicsCollision and OnUnknownCollision until what starts them was known (the decomp's AgentBehaviourSlot):
    // nothing starts 9, a character thrown at the object starts 10. The old names get an error naming the new ones
    [Fact]
    public void TheObjectSlotsOldNamesAreErrors()
    {
        var old = AgentLabCompiler.Check(Behaviour().Replace("   [Interrupting]\n", "   [Interrupting]\n   [UseObjectSlot(OnUnknownCollision)]\n"), ActionDefinitions);
        Assert.True(old.IsError);
        Assert.Equal((5, 19), (old.Line, old.Column));
        Assert.Contains("Object slot OnUnknownCollision was renamed to OnGettingThrownAttacked", old.Message);

        var script = Behaviour().Replace("   [Interrupting]\n", "   [Interrupting]\n   [UseObjectSlot(Slot_9)]\n")
            .Replace("   state State_1() {\n", "   [UseObjectSlot(OnGettingThrownAttacked)]\n   state State_1() {\n");

        var result = AgentLabCompiler.Compile(script, Ps2Options());

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var graph = result.Get<ITwinBehaviourGraph>();
        Assert.Equal([(true, (short)9), (true, (short)10)], graph.ScriptStates.Select(state => (state.UsesObjectSlot, state.BehaviourIndexOrSlot)));
        // Decompiled as the game's file has it
        var bytes = Bytes(graph);
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        var starter = new TwinBehaviourStarter { Priority = 1 };
        starter.Assigners.Add(new TwinBehaviourAssigner { AssignType = TwinBehaviourAssigner.AssignTypeID.ORIGINATOR });
        var decompiled = AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(starter, null)));
        Assert.Contains("[UseObjectSlot(Slot_9)]", decompiled);
        Assert.Contains("[UseObjectSlot(OnGettingThrownAttacked)]", decompiled);
        var again = AgentLabCompiler.Compile(decompiled, Ps2Options("TEST_BEHAVIOUR", 12));
        Assert.False(again.CompilerStatus.IsError, again.CompilerStatus.Message + "\n" + decompiled);
        Assert.Equal([9, 10], again.Get<ITwinBehaviourGraph>().ScriptStates.Select(state => (int)state.BehaviourIndexOrSlot));
    }

    [Fact]
    public void ElseAndCompletionBlocksCompileToTheGamesConditions()
    {
        var script = "[StartFrom(State_0)]\nbehaviour B {\n   state State_0() {\n      completion {\n         restart = true;\n         execute State_0;\n      }\n" +
                     "      if IsCollidable() < 0.25 {\n         window = 0.2;\n         weight = 8;\n         execute State_1;\n      }\n      else {\n         threshold = 1;\n         execute State_1;\n      }\n   }\n   state State_1() {\n   }\n}\n";

        var result = AgentLabCompiler.Compile(script, Ps2Options());

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var state = result.Get<ITwinBehaviourGraph>().ScriptStates[0];
        Assert.True(state.HasCompletionBody);
        var completion = state.Bodies[0];
        Assert.Equal((TwinBehaviourCondition.NextConditionIndex, 0.5f, 2.0f, 0.0f, false), (completion.Condition.ConditionIndex, completion.Condition.Threshold, completion.Condition.Weight, completion.Condition.TimeWindow, completion.Condition.NotGate));
        Assert.True(completion.RestartsState);
        Assert.Equal(0, completion.JumpToState);
        var inverted = state.Bodies[1].Condition;
        Assert.Equal((0.25f, 0.2f, 8.0f, true), (inverted.Threshold, inverted.TimeWindow, inverted.Weight, inverted.NotGate));
        var fallback = state.Bodies[2].Condition;
        Assert.Equal((TwinBehaviourCondition.ElseConditionIndex, 1.0f, 1.0f), (fallback.ConditionIndex, fallback.Threshold, fallback.Weight));
    }

    [Fact]
    public void CompletionBlockHasToBeTheFirstBody()
    {
        var script = "[StartFrom(State_0)]\nbehaviour B {\n   state State_0() {\n      else {\n      }\n      completion {\n      }\n   }\n}\n";

        var status = AgentLabCompiler.Check(script, ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Equal((6, 7), (status.Line, status.Column));
        Assert.Contains("first body", status.Message);
    }

    // The game never evaluates the condition of a state's first body run on completion (state bit 10): whatever the bytes hold there (an
    // if of a parameter, an else, an inverted condition), the body is a completion block of its threshold, window and weight, which
    // compiles back to the always passing condition. A state without bodies has none to write the bit with, it's left out
    [Fact]
    public void FirstBodiesRunOnCompletionAreCompletionBlocksWhateverTheirCondition()
    {
        var graph = new PS2BehaviourGraph { Name = "TEST" };
        graph.SetID(12);
        var conditions = new[]
        {
            new TwinBehaviourCondition { ConditionIndex = 40, Parameter = 2, NotGate = true, Threshold = 0.25f, Weight = 8.0f, TimeWindow = 0.2f },
            new TwinBehaviourCondition { ConditionIndex = TwinBehaviourCondition.ElseConditionIndex, Threshold = 1.0f, Weight = 1.0f },
            new TwinBehaviourCondition { ConditionIndex = TwinBehaviourCondition.NextConditionIndex, NotGate = true, Threshold = 0.5f, Weight = 2.0f },
            new TwinBehaviourCondition { ConditionIndex = 1, Threshold = 0.5f, Weight = 2.0f, TimeWindow = 1.5f }
        };
        graph.ScriptStates = conditions.Select((condition, i) => (ITwinBehaviourState)new PS2BehaviourState
        {
            HasCompletionBody = true,
            Bodies =
            [
                new PS2BehaviourStateBody { Condition = condition, RestartsState = i == 0, HasStateJump = true, JumpToState = (i + 1) % conditions.Length },
                new PS2BehaviourStateBody { Condition = new TwinBehaviourCondition { ConditionIndex = 1, NotGate = true, Threshold = 0.5f, Weight = 2.0f } }
            ]
        }).Append(new PS2BehaviourState { HasCompletionBody = true }).ToList();
        var bytes = Bytes(graph);
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);

        var script = AgentLabDecompiler.Decompile(read).ReplaceLineEndings("\n");

        Assert.Contains("   state State_0() {\n      completion {\n         threshold = 0.25;\n         window = 0.2;\n         weight = 8.0;\n         restart = true;\n" +
                        "         execute State_1;\n      }\n      if IsCollidable() < 0.5 {\n      }\n   }\n", script);
        Assert.Contains("   state State_1() {\n      completion {\n         threshold = 1.0;\n         execute State_2;\n      }\n", script);
        Assert.Contains("   state State_2() {\n      completion {\n         execute State_3;\n      }\n", script);
        Assert.Contains("   state State_3() {\n      completion {\n         window = 1.5;\n         execute State_0;\n      }\n", script);
        Assert.Contains("   state State_4() {\n   }\n", script);
        Assert.DoesNotContain("[", script.Replace("[StartFrom(State_0)]\n[Priority(0)]\n", ""));
        var result = AgentLabCompiler.Compile(script, Ps2Options("TEST", 12));
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message + "\n" + script);
        var compiled = result.Get<ITwinBehaviourGraph>();
        compiled.SetID(12);
        // What the bytes are with the conditions the game never evaluates made the completion block's, and the bit of no body left out
        foreach (var state in read.ScriptStates.Take(conditions.Length))
        {
            var condition = state.Bodies[0].Condition;
            (condition.ConditionIndex, condition.Parameter, condition.NotGate) = (TwinBehaviourCondition.NextConditionIndex, 0, false);
        }

        read.ScriptStates.Last().HasCompletionBody = false;
        read.SetID(12);
        Assert.Equal(Bytes(read), Bytes(compiled));
        Assert.Equal(conditions.Select(condition => (condition.Threshold, condition.TimeWindow, condition.Weight)),
            compiled.ScriptStates.Take(conditions.Length).Select(state => (state.Bodies[0].Condition.Threshold, state.Bodies[0].Condition.TimeWindow, state.Bodies[0].Condition.Weight)));
    }

    // DoAnimation is (flags, tfloat, tfloat, tfloat, float, slots): tagged values are a literal of their type or Prop(index) of the instance's properties
    [Fact]
    public void ArgumentsAreEncodedByTheParametersType()
    {
        var options = Ps2Options();

        var pack = AgentLabCompiler.CompileCommands("DoAnimation({slotCount = 1}, 1.5, Prop(3), Raw(0x12345678), 2, {slots0 = 7});\nDoAnimation({}, 2, Int(-3), Angle(90), 0x3F800000, {});\n", options);

        Assert.False(pack.CompilerStatus.IsError, pack.CompilerStatus.Message);
        var commands = pack.Get<ITwinBehaviourCommandPack>().Commands;
        // flags' bits 26 to 31 are never read
        Assert.Equal([1u | 0xCC000000u, 0x3FC00004u, 0x1Du, 0x12345678u, 0x40000000u, 7u], commands[0].Arguments);
        Assert.Equal([0xCC000000u, 0x40000004u, unchecked((uint)(-3 << 3)), TaggedValue.FromAngle(90.0f), 0x3F800000u, 0u], commands[1].Arguments);
        Assert.Equal(TaggedValue.TypeAngle, TaggedValue.TypeOf(commands[1].Arguments[3]));
    }

    // The game's scripts hold floats no literal writes: negative zero, NaN, denormal leftovers, and int.MinValue, whose magnitude the lexer can't read
    [Fact]
    public void AwkwardArgumentBitsRoundTrip()
    {
        var pack = new PS2BehaviourCommandPack();
        // DoSound is (flags, 4 slot pairs, tfloat, unread, float, float, float, unread, float...): -0.0 and NaN floats, denormals; the unread bits are the filler
        pack.Commands.Add(new PS2BehaviourCommand { CommandIndex = 11, Arguments = [1u | AgentLabDefs.Filler & 0xFF0020F0u, 0u, 0u, 0u, 0u, 0x00000014u, AgentLabDefs.Filler, 0x7FC00000u, 0x3E4CCCCDu, 0x80000000u, AgentLabDefs.Filler, 0x0046A190u, 0u, 0x00000010u, 0x7F800000u] });
        // AddLives is (int32): int.MinValue
        pack.Commands.Add(new PS2BehaviourCommand { CommandIndex = 92, Arguments = [0x80000000u] });
        var bytes = PackBytes(pack);

        var script = AgentLabDecompiler.Decompile(pack);
        var again = AgentLabCompiler.CompileCommands(script, Ps2Options());

        Assert.False(again.CompilerStatus.IsError, again.CompilerStatus.Message + "\n" + script);
        Assert.Contains("Raw(0x00000014)", script);
        Assert.Contains("0x80000000", script);
        Assert.Equal(bytes, PackBytes(again.Get<ITwinBehaviourCommandPack>()));
    }

    [Theory]
    [InlineData("DoAnimation(1.5, 1, 1, 1, 1, {});", "Parameter flags of DoAnimation takes its fields, {name = value, ...}")]
    [InlineData("DoAnimation({}, Prop(1.5), 1, 1, 1, {});", "Prop() takes an integer")]
    [InlineData("DoAnimation({}, 1, 1, 1, 1, Prop(1));", "Parameter slots of DoAnimation takes its fields")]
    [InlineData("DoAnimation({slotCount = 16}, 1, 1, 1, 1, {});", "Field slotCount takes 0 to 15, not 16")]
    [InlineData("DoAnimation({loop = true}, 1, 1, 1, 1, {});", "Parameter flags of DoAnimation has no field loop, it has slotCount, joint, loops")]
    [InlineData("DoAnimation({slotCount = 1, slotCount = 2}, 1, 1, 1, 1, {});", "Field slotCount is given twice")]
    [InlineData("DoAnimation({speedGiven = 1.5}, 1, 1, 1, 1, {});", "Field speedGiven takes a bool")]
    [InlineData("DoAnimation({}, {slotCount = 1}, 1, 1, 1, {});", "Parameter blendTime of DoAnimation is a value, not fields")]
    public void ArgumentTypeMismatchesAreErrors(string command, string message)
    {
        var status = AgentLabCompiler.CheckCommands(command, ActionDefinitions);

        Assert.True(status.IsError);
        Assert.Contains(message, status.Message);
        Assert.Equal(1, status.Line);
    }

    // What the game's bytes decompile to has to compile back to the same bytes
    [Fact]
    public void ScriptsRoundTripThroughTheDecompiler()
    {
        var graph = new PS2BehaviourGraph { Name = "TEST", StartState = 1, Priority = 3 };
        graph.SetID(12);
        var completion = new PS2BehaviourStateBody { Condition = new TwinBehaviourCondition { ConditionIndex = 0, Threshold = 0.5f, Weight = 2.0f }, RestartsState = true, HasStateJump = true, JumpToState = 0 };
        var collidable = new PS2BehaviourStateBody { Condition = new TwinBehaviourCondition { ConditionIndex = 1, Threshold = 0.5f, Weight = 2.0f } };
        // The bits the game never reads hold the filler: DoAnimation's flags' 26 to 31, SetKey's key's 24 and 29 to 31
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 9, Arguments = [1u | AgentLabDefs.Filler & 0xFC000000u, 0x3FC00004u, 0x1Du, 0x12345678u, 0x40000000u, 7u] });
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 4, Arguments = [3u | AgentLabDefs.Filler & 0xE1000000u] });
        collidable.Commands.Add(new PS2BehaviourCommand { CommandIndex = 5, Arguments = [] });
        var fallback = new PS2BehaviourStateBody { Condition = new TwinBehaviourCondition { ConditionIndex = 2, Threshold = 0.5f, Weight = 2.0f, TimeWindow = 0.2f }, HasStateJump = true, JumpToState = 1 };
        var state0 = new PS2BehaviourState { HasCompletionBody = true, Interrupting = true, Bodies = [completion, collidable, fallback] };
        var random = new PS2BehaviourStateBody { Condition = new TwinBehaviourCondition { ConditionIndex = 3, Threshold = 0.25f, Weight = 1e30f, NotGate = true }, HasStateJump = true, JumpToState = 0 };
        var looking = new PS2BehaviourStateBody { Condition = new TwinBehaviourCondition { ConditionIndex = 40, Parameter = 2, Threshold = 0.5f, Weight = 2.0f } };
        var state1 = new PS2BehaviourState { UsesObjectSlot = true, BehaviourIndexOrSlot = 3, Bodies = [random, looking] };
        graph.ScriptStates = [state0, state1];
        var starter = new TwinBehaviourStarter { Priority = 1 };
        starter.SetID(11);
        starter.Assigners.Add(new TwinBehaviourAssigner { AssignType = TwinBehaviourAssigner.AssignTypeID.GLOBAL_AGENT, RefListIndex = 19 });
        starter.Assigners.Add(new TwinBehaviourAssigner { AssignType = TwinBehaviourAssigner.AssignTypeID.ORIGINATOR });
        var graphBytes = Bytes(graph);
        var starterBytes = Bytes(starter);
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(graphBytes)), graphBytes.Length);

        var script = AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(starter, null)));
        var result = AgentLabCompiler.Compile(script, Ps2Options("TEST", 12));

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message + "\n" + script);
        Assert.Contains("completion {", script);
        Assert.Contains("restart = true;", script);
        Assert.Contains("if IsCollidable() > 0.5 {", script);
        Assert.Contains("DoAnimation({slotCount = 1}, 1.5, Prop(3), Raw(0x12345678), 2.0, {slots0 = 7});", script);
        Assert.Contains("SetKey({index = 3});", script);
        Assert.Contains("else {", script);
        Assert.Contains("window = 0.2;", script);
        Assert.Contains("if Random() < 0.25 {", script);
        Assert.Contains("if HeadLookingAtFocus(2) > 0.5 {", script);
        Assert.Contains("weight = 1E+30;", script);
        Assert.Contains("[UseObjectSlot(OnTouch)]", script);
        Assert.Contains("RefListIndex = 19;", script);
        Assert.DoesNotContain("AssignLocality", script);
        var compiled = result.Get<ITwinBehaviourGraph>();
        compiled.SetID(12);
        Assert.True(graphBytes.SequenceEqual(Bytes(compiled)), "The graph changed:\n" + script);
        var compiledStarter = result.Get<TwinBehaviourStarter>();
        compiledStarter.SetID(11);
        Assert.True(starterBytes.SequenceEqual(Bytes(compiledStarter)), "The starter changed:\n" + script);
    }

    // A state names the behaviour it runs: a name, a string (a URI, or a name that isn't an identifier) or its number
    [Fact]
    public void StatesNameTheirChildBehaviour()
    {
        var options = Ps2Options();
        var behaviours = new TableReferenceResolver()
            .Add(AgentLabReferenceKind.Behaviour, "COM_CHILD", 7)
            .Add(AgentLabReferenceKind.Behaviour, "COM_OTHER", 9, "res://Global PS2/BehaviourGraph/COM_OTHER");
        options.Resolver = new DefaultCompilerResolver(options.Resolver.GetGraphResolver(), behaviours);
        var result = AgentLabCompiler.Compile("behaviour A {\n   state S(COM_CHILD) {\n   }\n   state T(12) {\n   }\n   state U(\"res://Global PS2/BehaviourGraph/COM_OTHER\") {\n   }\n}\n", options);
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var graph = result.Get<ITwinBehaviourGraph>();
        Assert.Equal([7, 12, 9], graph.ScriptStates.Select(state => (int)state.BehaviourIndexOrSlot));

        // read from its bytes like the game's, which numbers the states; nothing names 12, it's written as its number
        var bytes = Bytes(graph);
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        var names = new TableReferenceNames().Add(AgentLabReferenceKind.Behaviour, 7, "COM_CHILD").Add(AgentLabReferenceKind.Behaviour, 9, "res://Global PS2/BehaviourGraph/COM_OTHER");
        var script = AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(null, null), names));
        Assert.True(script.Contains("state State_0(COM_CHILD) {"), script);
        Assert.True(script.Contains("state State_1(12) {"), script);
        Assert.True(script.Contains("state State_2(\"res://Global PS2/BehaviourGraph/COM_OTHER\") {"), script);
        Assert.Equal([(AgentLabReferenceKind.Behaviour, 12L)], names.Unresolved);
        var again = AgentLabCompiler.Compile(script, options);
        Assert.False(again.CompilerStatus.IsError, again.CompilerStatus.Message);
        Assert.Equal([7, 12, 9], again.Get<ITwinBehaviourGraph>().ScriptStates.Select(state => (int)state.BehaviourIndexOrSlot));

        var unknown = AgentLabCompiler.Compile("behaviour A {\n   state S(COM_UNKNOWN) {\n   }\n}\n", options);
        Assert.True(unknown.CompilerStatus.IsError);
        Assert.Equal(2, unknown.CompilerStatus.Line);
        Assert.Contains("COM_UNKNOWN", unknown.CompilerStatus.Message);
    }

    // The editor's check knows which behaviours exist, without that the references pass
    [Fact]
    public void CheckReportsBehavioursThatDontExist()
    {
        const string script = "behaviour A {\n   state S(COM_KNOWN) {\n   }\n   state T(COM_OTHER) {\n   }\n}\n";
        Assert.False(AgentLabCompiler.Check(script, ActionDefinitions).IsError);
        var both = new TableReferenceResolver().Add(AgentLabReferenceKind.Behaviour, "COM_KNOWN", 1).Add(AgentLabReferenceKind.Behaviour, "COM_OTHER", 3);
        Assert.False(AgentLabCompiler.Check(script, ActionDefinitions, both).IsError);
        var status = AgentLabCompiler.Check(script, ActionDefinitions, new TableReferenceResolver().Add(AgentLabReferenceKind.Behaviour, "COM_KNOWN", 1));
        Assert.True(status.IsError);
        Assert.Equal(4, status.Line);
        Assert.Contains("COM_OTHER", status.Message);
    }

    // Names the lexer keeps for itself can't be written bare, the decompiler writes those as strings
    [Fact]
    public void ReservedWordsArentIdentifiers()
    {
        Assert.True(AgentLabLexer.IsReservedKeyword("state"));
        Assert.True(AgentLabLexer.IsReservedKeyword("Priority"));
        Assert.True(AgentLabLexer.IsReservedKeyword("action"));
        // a reference's special values, written bare where something refers
        Assert.True(AgentLabLexer.IsReservedKeyword("none"));
        Assert.True(AgentLabLexer.IsReservedKeyword("any"));
        Assert.False(AgentLabLexer.IsReservedKeyword("None"));
        Assert.False(AgentLabLexer.IsReservedKeyword("COM_NINA_LIFE_CRATE_BREAK"));
        Assert.True(AgentLabLexer.IsIdentifier("_a1"));
        Assert.False(AgentLabLexer.IsIdentifier("1a"));
        Assert.False(AgentLabLexer.IsIdentifier("res://a/b"));
    }
}
