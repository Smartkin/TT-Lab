using System.Text;
using System.Text.Json;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox.Items.RMX.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using CompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Compiler.DefaultGraphResolver;

namespace TT_Lab.Tests.TwinTech;

// LabDefinitionsWriter writes what LabActionGenerator.py writes, and definitions registered under a name of their texts' hash (a
// project's PS2 definitions with what its engine changes add) are what the compiler, completion and hover read by that name
public class LabDefinitionsTests
{
    private const string Ps2Actions = "ActionDefinitionsPs2.lab";
    private const string Source = "AgentLabDefsPS2.json and engine/agentlab.json";

    private const string Script =
        "[StartFrom(State_0)]\n" +
        "[Priority(1)]\n" +
        "behaviour TEST_BEHAVIOUR {\n" +
        "   state State_0() {\n" +
        "      <state>\n" +
        "      if Else() > 0.5 {\n" +
        "         <body>\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    // Covers what the shipped definitions don't have: a deleted command with a description, both quotes, a size of none, of
    // too few words and of more words than types, a name missing or empty, an unknown type, unread words, packed or not, old
    // fields, a description over two lines, a command past the sizes and conditions out of order
    private const string MadeUp = """
        {
          // Made up
          "CommandSizes": ["0x00", "0x0C", "0x00", "0x1C", "0x10", "0x14", "0x0E", "0x08", "0x00"],
          "DeletedCommands": [],
          "CommandMap": {
            "0": { "Name": "Gone", "Deleted": true, "OldNames": ["Old0"], "Arguments": ["single"], "Description": "Never written" },
            "1": { "Name": "NoArguments", "OldNames": ["Was1", "Was1b"], "Description": "Says \"hi\" and it's done" },
            "2": { "Name": "NoSize", "Arguments": ["single"], "ArgumentNames": ["speed"], "Description": "Deleted by its size" },
            "3": { "Name": "Mixed", "Arguments": ["SINGLE", "hex", "tangle", "byte"], "ArgumentNames": ["speed", "", null],
                   "ArgumentFields": { "1": [ { "Name": "count", "Bit": 0, "Width": 4, "Type": "int" },
                                               { "Name": "on", "Bit": 4, "Width": 1, "Type": "bool" },
                                               { "Name": "rest", "Bit": 5, "Width": 27, "Type": "sint", "Unread": true } ] },
                   "OldFields": { "1": [ { "Name": "all", "Bit": 0, "Width": 32, "Type": "int" } ],
                                  "2": [ { "Name": "x", "Bit": 0, "Width": 1, "Type": "bool", "Unread": true } ] },
                   "Unread": [3], "Description": "The node's speed\nover two lines" },
            "4": { "Name": "FewerTypes", "Arguments": [], "ArgumentNames": ["a"] },
            "5": { "Name": "UnreadPacked", "Arguments": ["hex", "tfloat"], "ArgumentNames": ["flags"], "Unread": [0],
                   "ArgumentFields": { "0": [ { "Name": "f", "Bit": 0, "Width": 32, "Type": "int" } ] }, "OldNames": [], "Description": "" },
            "6": { "Name": "OddSize", "Arguments": ["int32"], "ArgumentNames": ["n"] },
            "7": { "Name": "TooSmall", "Arguments": ["int32"], "ArgumentNames": ["n"] },
            "9": { "Name": "PastTheSizes" }
          },
          "Conditions": {
            "10": { "Name": "EmptyParameter", "Parameter": "", "OldNames": [], "Description": "" },
            "9": { "Name": "WithParameter", "Parameter": "area", "Description": "area's \"size\"" },
            "2": { "Name": "GoneCondition", "Deleted": true, "OldNames": ["Old2"], "Parameter": "p", "Description": "Never written" },
            "0": { "Name": "Next", "OldNames": ["First", "Start"] }
          }
        }
        """;

    // The definitions as TwinTech reads them, a copy a test can change
    private static AgentLabDefs Read(string json) => JsonSerializer.Deserialize<AgentLabDefs>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip })!;

    private static AgentLabDefs CopyOf(AgentLabDefs definitions) => Read(JsonSerializer.Serialize(definitions));

    // What TwinTech embeds of a generated file with the CRLF line ends LabActionGenerator.py writes: git keeps the files with LF
    // (* text=auto), a checkout has LF or CRLF
    private static string Generated(string file)
    {
        using var stream = typeof(LabDefinitionsWriter).Assembly.GetManifestResourceStream(file)!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return new UTF8Encoding(false, true).GetString(bytes.ToArray()).Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    // The PS2 definitions with the commands and conditions an engine change could add (the decomp design's example)
    private static AgentLabDefs WithAdditions()
    {
        var definitions = CopyOf(PS2BehaviourGraph.GetAgentLabDefs());
        Assert.Equal(0, Convert.ToInt32(definitions.CommandSizes[700], 16));
        Assert.False(definitions.CommandMap.ContainsKey("700") || definitions.Conditions.ContainsKey("700") || definitions.Conditions.ContainsKey("701"));
        definitions.CommandSizes[700] = "0x18";
        definitions.CommandMap["700"] = new AgentLabCommandDef
        {
            Name = "SetMoonGravity",
            Arguments = ["single", "hex", "int32"],
            ArgumentNames = ["gravity", "flags", "unused2"],
            ArgumentFields = new()
            {
                ["1"] = [Field("instant", 0, 1, AgentLabArgumentField.BoolType), Field("kind", 1, 3, AgentLabArgumentField.IntType), Field("unused4", 4, 28, AgentLabArgumentField.IntType, true)]
            },
            Unread = [2],
            Description = "The gravity the node's physics uses"
        };
        definitions.Conditions["700"] = new AgentLabConditionDef { Name = "IsOnTheMoon", Parameter = "area", Description = "area: the moon's area" };
        definitions.Conditions["701"] = new AgentLabConditionDef { Name = "IsInSpace" };
        return definitions;
    }

    private static AgentLabArgumentField Field(string name, int bit, int width, string type, bool unread = false) => new() { Name = name, Bit = bit, Width = width, Type = type, Unread = unread };

    private static string Register(AgentLabDefs definitions) =>
        AgentLabDefinitionFiles.Register(LabDefinitionsWriter.Actions(definitions, Source), LabDefinitionsWriter.Conditions(definitions, Source));

    private static AgentLabCompiler.CompilerOptions Options(string definitions)
    {
        var graphs = new CompilerGraphResolver();
        graphs.AddNewGraphRef("TEST_BEHAVIOUR", 12);
        return new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = definitions, Resolver = new DefaultCompilerResolver(graphs, new DefaultGlobalObjectIdResolver())
        };
    }

    // The script with the code at the marker, the offset where the code has a '|'
    private static (string Script, int Offset) At(string marker, string code)
    {
        var script = Script.Replace(marker, code).Replace("<state>", "").Replace("<body>", "");
        var offset = script.IndexOf('|');
        return (script.Remove(offset, 1), offset);
    }

    private static List<(string, AgentLabCompletionKind, string)> Suggestions(string script, int offset, string definitions) =>
        AgentLabCompletion.GetCompletions(script, offset, definitions).Items.Select(item => (item.Text, item.Kind, item.Description)).ToList();

    private static List<uint> Words(string commands, string definitions)
    {
        var result = AgentLabCompiler.CompileCommands(commands, Options(definitions));
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        return result.Get<ITwinBehaviourCommandPack>().Commands.SelectMany(command => command.Arguments.Prepend((uint)command.CommandIndex)).ToList();
    }

    // The script and the writer can't drift apart: for both JSON files the writer gives the generated files byte for byte
    [Theory]
    [InlineData("ActionDefinitionsPs2.lab")]
    [InlineData("ActionDefinitionsXbox.lab")]
    [InlineData("ConditionDefinitions.lab")]
    public void TheWriterWritesTheGeneratedFiles(string file)
    {
        var text = file switch
        {
            "ActionDefinitionsPs2.lab" => LabDefinitionsWriter.Actions(PS2BehaviourGraph.GetAgentLabDefs(), "AgentLabDefsPS2.json"),
            "ActionDefinitionsXbox.lab" => LabDefinitionsWriter.Actions(XboxBehaviourGraph.GetAgentLabDefs(), "AgentLabDefsXbox.json"),
            _ => LabDefinitionsWriter.Conditions(PS2BehaviourGraph.GetAgentLabDefs(), "AgentLabDefsPS2.json")
        };

        Assert.Equal(Generated(file), text);
    }

    // LabActionGenerator.py's output for the made-up JSON
    [Fact]
    public void TheWriterWritesWhatTheScriptWritesOfEverything()
    {
        var definitions = Read(MadeUp);

        Assert.Equal(
            "// Generated by LabActionGenerator.py from Made-up.json, edit that instead\r\n\r\n" +
            "~action Gone() [Old0] : 0;\r\n" +
            "action NoArguments() [Was1, Was1b] 'Says \"hi\" and it\"s done' : 1;\r\n" +
            "~action NoSize() : 2;\r\n" +
            "action Mixed(float speed, param2 { int count : 4, bool on, ~sint rest : 27 } [{ int all : 32 }], tangle param3 [{ bool x }], ~int param4) \"The node's speed\r\nover two lines\" : 3;\r\n" +
            "action FewerTypes(int a) : 4;\r\n" +
            "action UnreadPacked(~int flags, tfloat param2) : 5;\r\n" +
            "action OddSize() : 6;\r\n" +
            "action TooSmall() : 7;\r\n",
            LabDefinitionsWriter.Actions(definitions, "Made-up.json"));
        Assert.Equal(
            "// Generated by LabActionGenerator.py from Made-up.json, edit that instead\r\n\r\n" +
            "condition Next() [First, Start] : 0;\r\n" +
            "~condition GoneCondition() [Old2] : 2;\r\n" +
            "condition WithParameter(int area) 'area\"s \"size\"' : 9;\r\n" +
            "condition EmptyParameter() : 10;\r\n",
            LabDefinitionsWriter.Conditions(definitions, "Made-up.json"));
    }

    [Fact]
    public void ASizeWithoutACommandIsRefused()
    {
        var definitions = Read(MadeUp);
        definitions.CommandSizes[8] = "0x10";

        var error = Assert.Throws<InvalidDataException>(() => LabDefinitionsWriter.Actions(definitions, "Made-up.json"));

        Assert.Equal("Made-up.json has no command 8, which the game has", error.Message);
        Assert.Throws<InvalidDataException>(() => LabDefinitionsWriter.Conditions(XboxBehaviourGraph.GetAgentLabDefs(), "AgentLabDefsXbox.json"));
    }

    // A command added at a free index compiles to its index under the registered name: its packed fields, the filler's bits in
    // what the game never reads of them and the filler in its unread word
    [Fact]
    public void AnAddedCommandCompilesUnderTheRegisteredName()
    {
        var name = Register(WithAdditions());
        const string script = "SetMoonGravity(0.5, {instant = true, kind = 3});";

        var result = AgentLabCompiler.CompileCommands(script, Options(name));

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var command = Assert.Single(result.Get<ITwinBehaviourCommandPack>().Commands);
        Assert.Equal(700, (int)command.CommandIndex);
        Assert.Equal([0x3F000000u, 1u | 3u << 1 | AgentLabDefs.Filler & 0xFFFFFFF0u, AgentLabDefs.Filler], command.Arguments);
        Assert.True(AgentLabCompiler.CheckCommands(script, Ps2Actions).IsError);
        Assert.Contains("The game never reads field unused4", AgentLabCompiler.CheckCommands("SetMoonGravity(0.5, {unused4 = 1});", name).Message);
    }

    [Fact]
    public void AddedConditionsCompileUnderTheRegisteredName()
    {
        var name = Register(WithAdditions());
        var script = Script.Replace("<state>", "if IsOnTheMoon(3) > 0.5 {\n         SetMoonGravity(1.5, {});\n      }\n      if IsInSpace() > 0.5 {\n      }").Replace("<body>", "");

        var result = AgentLabCompiler.Compile(script, Options(name));

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var bodies = result.Get<ITwinBehaviourGraph>().ScriptStates[0].Bodies;
        Assert.Equal([(700, 3), (701, 0), (2, 0)], bodies.Select(body => ((int)body.Condition.ConditionIndex, (int)body.Condition.Parameter)));
        Assert.Contains("IsInSpace takes no parameter", AgentLabCompiler.Check(script.Replace("IsInSpace()", "IsInSpace(1)"), name).Message);
    }

    [Fact]
    public void CompletionAndHoverShowWhatWasAdded()
    {
        var name = Register(WithAdditions());
        const string signature = "action SetMoonGravity(float gravity, flags {instant, kind})";

        var (body, inBody) = At("<body>", "SetMoon|");
        Assert.Contains(("SetMoonGravity", AgentLabCompletionKind.Action, signature), Suggestions(body, inBody, name));
        Assert.DoesNotContain(Suggestions(body, inBody, Ps2Actions), item => item.Item1 == "SetMoonGravity");
        var (state, inState) = At("<state>", "if IsOn|");
        Assert.Contains(("IsOnTheMoon", AgentLabCompletionKind.Condition, "condition IsOnTheMoon(int area)"), Suggestions(state, inState, name));
        Assert.Contains(("IsInSpace", AgentLabCompletionKind.Condition, "condition IsInSpace()"), Suggestions(state, inState, name));

        var (call, inCall) = At("<body>", "SetMoon|Gravity(0.5, {});");
        var hover = AgentLabCompletion.GetHover(call, inCall, name)!;
        Assert.Equal(signature, hover.Title);
        Assert.Contains("The gravity the node's physics uses", hover.Description);
        Assert.Null(AgentLabCompletion.GetHover(call, inCall, Ps2Actions));
        var (condition, inCondition) = At("<state>", "if IsOnThe|Moon(3) > 0.5 {\n      }");
        var conditionHover = AgentLabCompletion.GetHover(condition, inCondition, name)!;
        Assert.Equal("condition IsOnTheMoon(int area)", conditionHover.Title);
        Assert.Contains("area: the moon's area", conditionHover.Description);
        Assert.Null(AgentLabCompletion.GetHover(condition, inCondition, Ps2Actions));
        var (arguments, inArguments) = At("<body>", "SetMoonGravity(0.5, |");
        var parameters = AgentLabCompletion.GetSignature(arguments, inArguments, name)!;
        Assert.Equal(["float gravity", "flags {instant, kind}"], parameters.Parameters);
        Assert.Equal(1, parameters.CurrentParameter);
    }

    // The shipped JSON written and registered is what the embedded files are: the same suggestions, the same words compiled
    [Fact]
    public void TheShippedDefinitionsRegisteredAreTheEmbeddedOnes()
    {
        var name = Register(PS2BehaviourGraph.GetAgentLabDefs());
        const string commands = "DoAnimation({slotCount = 2, joint = 3, speedGiven = true}, 1, 1, 1, 1, {slots0 = 8, slots3 = 255});\n" +
                                "DoSound({slotCount = 1}, {soundSlots0 = 0xFFFF, soundSlots1 = 5}, {}, {}, {}, 1, 0.5, 0, 0, 7, 0, 0, 0);";

        Assert.NotEqual(Ps2Actions, name);
        foreach (var (marker, code) in new[] { ("<body>", "|"), ("<state>", "if |") })
        {
            var (script, offset) = At(marker, code);
            Assert.Equal(Suggestions(script, offset, Ps2Actions), Suggestions(script, offset, name));
        }

        Assert.Equal(Words(commands, Ps2Actions), Words(commands, name));
    }

    [Fact]
    public void TheSameTextsRegisterAsTheSameName()
    {
        var definitions = WithAdditions();
        var actions = LabDefinitionsWriter.Actions(definitions, Source);
        var conditions = LabDefinitionsWriter.Conditions(definitions, Source);

        var name = AgentLabDefinitionFiles.Register(actions, conditions);

        Assert.Matches("^ActionDefinitionsPs2\\.lab#[0-9a-f]{12}$", name);
        Assert.Equal(name, AgentLabDefinitionFiles.Register(actions, conditions));
        Assert.Equal(actions, AgentLabDefinitionFiles.ReadText(name));
        Assert.Matches("^ConditionDefinitions\\.lab#[0-9a-f]{12}$", AgentLabDefinitionFiles.ConditionsFor(name));
        Assert.Equal(conditions, AgentLabDefinitionFiles.ReadText(AgentLabDefinitionFiles.ConditionsFor(name)));
        // other conditions are another name with other conditions, other commands of the same conditions share them
        definitions.Conditions["702"] = new AgentLabConditionDef { Name = "IsOnMars" };
        var otherConditions = AgentLabDefinitionFiles.Register(actions, LabDefinitionsWriter.Conditions(definitions, Source));
        Assert.NotEqual(name, otherConditions);
        Assert.NotEqual(AgentLabDefinitionFiles.ConditionsFor(name), AgentLabDefinitionFiles.ConditionsFor(otherConditions));
        Assert.False(AgentLabCompiler.Check(Script.Replace("<state>", "if IsOnMars() > 0.5 {\n      }").Replace("<body>", ""), otherConditions).IsError);
        Assert.True(AgentLabCompiler.Check(Script.Replace("<state>", "if IsOnMars() > 0.5 {\n      }").Replace("<body>", ""), name).IsError);
        definitions.CommandMap["700"].Description = "Another description";
        var otherActions = AgentLabDefinitionFiles.Register(LabDefinitionsWriter.Actions(definitions, Source), conditions);
        Assert.NotEqual(name, otherActions);
        Assert.Equal(AgentLabDefinitionFiles.ConditionsFor(name), AgentLabDefinitionFiles.ConditionsFor(otherActions));
    }

    // The embedded names, and no commands at all, build the embedded conditions: a script of nothing but an added condition is
    // refused under them. No commands come right after the registered name, which they'd go on with if builders shared its name
    [Fact]
    public void EmbeddedNamesAreUnaffected()
    {
        var name = Register(WithAdditions());
        var addedCondition = Script.Replace("<state>", "if IsOnTheMoon(3) > 0.5 {\n      }").Replace("<body>", "");
        var (state, inState) = At("<state>", "if |");

        foreach (var embedded in new[] { Ps2Actions, "ActionDefinitionsXbox.lab", "", "NoSuchDefinitions.lab" })
        {
            Assert.Equal("ConditionDefinitions.lab", AgentLabDefinitionFiles.ConditionsFor(embedded));
        }

        var registered = AgentLabCompiler.Check(addedCondition, name);
        Assert.False(registered.IsError, registered.Message);
        Assert.Contains(Suggestions(state, inState, name), item => item.Item1 == "IsOnTheMoon");
        foreach (var embedded in new[] { "", Ps2Actions, "ActionDefinitionsXbox.lab" })
        {
            Assert.Contains("Undefined condition call IsOnTheMoon", AgentLabCompiler.Check(addedCondition, embedded).Message);
            Assert.DoesNotContain(Suggestions(state, inState, embedded), item => item.Item1 is "IsOnTheMoon" or "IsInSpace");
        }

        Assert.Equal(Generated(Ps2Actions).Replace("\r\n", "\n"), AgentLabDefinitionFiles.ReadText(Ps2Actions).Replace("\r\n", "\n"));
        Assert.Throws<FileNotFoundException>(() => AgentLabDefinitionFiles.ReadText("NoSuchDefinitions.lab"));
        Assert.Throws<FileNotFoundException>(() => AgentLabDefinitionFiles.ReadText(name[..^1] + (name[^1] == '0' ? '1' : '0')));
        Assert.False(AgentLabCompiler.CheckCommands("SetMoonGravity(0.5, {});", name).IsError);
        Assert.Contains("Undefined action call SetMoonGravity", AgentLabCompiler.CheckCommands("SetMoonGravity(0.5, {});", Ps2Actions).Message);
    }

    // What every script compiled with the definitions would fail on is refused when they're registered
    [Fact]
    public void DefinitionsTheCompilerCantReadAreRefused()
    {
        var definitions = WithAdditions();
        var actions = LabDefinitionsWriter.Actions(definitions, Source);
        var conditions = LabDefinitionsWriter.Conditions(definitions, Source);

        // a definition cut off where the text ends, on the line after the last one
        Assert.StartsWith($"The commands' definitions don't read at line {actions.Split("\r\n").Length}, column 15: ",
            Assert.Throws<InvalidDataException>(() => AgentLabDefinitionFiles.Register(actions + "action Broken(", conditions)).Message);
        Assert.Equal("The conditions' definitions don't define conditions", Assert.Throws<InvalidDataException>(() => AgentLabDefinitionFiles.Register(actions, actions)).Message);
        definitions.CommandMap["700"].ArgumentFields["1"][1].Type = "uint";
        Assert.Contains("A field is an int, a sint or a bool", Assert.Throws<InvalidDataException>(() => Register(definitions)).Message);
        definitions = WithAdditions();
        definitions.CommandMap["700"].Name = "IsOnTheMoon";
        Assert.Contains("Condition IsOnTheMoon redefinition", Assert.Throws<InvalidDataException>(() => Register(definitions)).Message);
    }

    // The conditions go with the commands built before them
    [Fact]
    public void RegisteredCommandsAreBuiltBeforeTheirConditions()
    {
        var name = Register(WithAdditions());

        Assert.Throws<InvalidOperationException>(() => new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildConditions().BuildActions(name));
        new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildConditions().BuildActions(Ps2Actions);
    }

    [Fact]
    public void RegisteringAndCheckingCanRunInParallel()
    {
        var definitions = WithAdditions();
        definitions.Conditions["703"] = new AgentLabConditionDef { Name = "IsInParallel" };
        var actions = LabDefinitionsWriter.Actions(definitions, Source);
        var conditions = LabDefinitionsWriter.Conditions(definitions, Source);

        var names = Enumerable.Range(0, 16).AsParallel().Select(_ => AgentLabDefinitionFiles.Register(actions, conditions)).Distinct().ToList();
        var name = Assert.Single(names);
        var statuses = Enumerable.Range(0, 32).AsParallel().AsOrdered().Select(i => AgentLabCompiler.CheckCommands(i % 2 == 0 ? "SetMoonGravity(0.5, {});" : "NoSuchAction();", name)).ToList();

        for (var i = 0; i < statuses.Count; i++)
        {
            Assert.Equal(i % 2 != 0, statuses[i].IsError);
        }
    }
}
