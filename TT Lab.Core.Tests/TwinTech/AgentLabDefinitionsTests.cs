using System.Reflection;
using System.Text.Json;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.Xbox;
using Twinsanity.AgentLab.Resolvers;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox.Items.RMX.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using CompilerGraphs = Twinsanity.AgentLab.Resolvers.Compiler.DefaultGraphResolver;
using CompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Interfaces.Compiler.IGraphResolver;
using DecompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler.IGraphResolver;
using DecompilerGraphs = Twinsanity.AgentLab.Resolvers.Decompiler.DefaultGraphResolver;

namespace TT_Lab.Tests.TwinTech;

// What the commands' and conditions' values refer to (objects, collision surfaces, particle systems): the JSON's references, the
// int<kind, ...> the .lab files declare them as, LabActionGenerator.py's and LabDefinitionsWriter's text of them, and the contracts
// the compiler and decompiler look them up through
public class AgentLabDefinitionsTests
{
    private const string Ps2Actions = "ActionDefinitionsPs2.lab";
    private const string XboxActions = "ActionDefinitionsXbox.lab";

    // Made up, LabActionGenerator.py's output below: a list counted by a field with a hanging slot, whole words (one spawning), an old
    // field, specs of nothing and a condition with and without a parameter
    private const string MadeUp = """
        {
          // Made up
          "CommandSizes": ["0x18", "0x14", "0x14", "0x10"],
          "DeletedCommands": [],
          "CommandMap": {
            "0": { "Name": "FocusOn", "Arguments": ["hex", "hex", "int32"], "ArgumentNames": ["counts", "objects", "surface"],
                   "ArgumentFields": { "0": [ { "Name": "objectCount", "Bit": 0, "Width": 4, "Type": "int" },
                                              { "Name": "hangingCount", "Bit": 4, "Width": 2, "Type": "int" },
                                              { "Name": "unused6", "Bit": 6, "Width": 26, "Type": "int", "Unread": true } ],
                                       "1": [ { "Name": "objects0", "Bit": 0, "Width": 16, "Type": "int", "Reference": { "Kind": "object", "Whole": true, "CountedBy": "counts.objectCount" } },
                                              { "Name": "objects1", "Bit": 16, "Width": 16, "Type": "int", "Reference": { "Kind": "object", "Whole": true, "CountedBy": "counts.objectCount", "Hanging": "counts.hangingCount" } } ] },
                   "ArgumentReferences": { "2": { "Kind": "surface", "Any": "-1" } },
                   "Description": "Focuses on one of the objects" },
            "1": { "Name": "Emit", "Arguments": ["hex", "hex"], "ArgumentNames": ["emission", "old"],
                   "ArgumentFields": { "0": [ { "Name": "system", "Bit": 0, "Width": 16, "Type": "int", "Reference": { "Kind": "particle", "None": "0xFFFF" } },
                                              { "Name": "object", "Bit": 16, "Width": 16, "Type": "int", "Reference": { "Kind": "object", "None": "0xFF", "Any": "0" } } ] },
                   "OldFields": { "1": [ { "Name": "objectId", "Bit": 0, "Width": 32, "Type": "int", "Reference": { "Kind": "object" } } ] } },
            "2": { "Name": "Nothing", "Arguments": ["hex", "hex"], "ArgumentNames": ["plain", "whole"],
                   "ArgumentFields": { "0": [ { "Name": "value", "Bit": 0, "Width": 32, "Type": "int", "Reference": {} } ] },
                   "ArgumentReferences": { "1": { "Whole": false } } },
            "3": { "Name": "Count", "Arguments": ["int32"], "ArgumentNames": ["object"],
                   "ArgumentReferences": { "0": { "Kind": "object", "None": "0x7FFF", "Any": "0xFFFFFFFF", "Spawns": true } } }
          },
          "Conditions": {
            "0": { "Name": "IsObject", "Parameter": "objectId", "ParameterReference": { "Kind": "object" }, "Description": "objectId: an object ID" },
            "1": { "Name": "IsOnSurface", "Parameter": "surface", "ParameterReference": { "Kind": "surface", "Any": "0x1F" } },
            "2": { "Name": "NoParameter", "ParameterReference": { "Kind": "object" } }
          }
        }
        """;

    // What the parser refuses, which the writers write all the same: references on a bool, a sint, an unread field and an unread
    // float, a kind of nothing, quotes in the counts
    private const string Odd = """
        {
          "CommandSizes": ["0x14"],
          "DeletedCommands": [],
          "CommandMap": {
            "0": { "Name": "Odd", "Arguments": ["hex", "single"], "ArgumentNames": ["flags", "speed"], "Unread": [1],
                   "ArgumentFields": { "0": [ { "Name": "on", "Bit": 0, "Width": 1, "Type": "bool", "Reference": { "Kind": "object" } },
                                              { "Name": "id", "Bit": 1, "Width": 15, "Type": "sint", "Reference": { "Kind": "", "None": "0x10" } },
                                              { "Name": "rest", "Bit": 16, "Width": 16, "Type": "int", "Unread": true, "Reference": { "Kind": "object", "CountedBy": "say \"x\"", "Hanging": "it's" } } ] },
                   "ArgumentReferences": { "1": { "Kind": "particle", "None": "7" } } }
          },
          "Conditions": {
            "0": { "Name": "Odd", "Parameter": "p", "ParameterReference": { "Kind": null, "Whole": true } }
          }
        }
        """;

    private const string Header = "// Generated by LabActionGenerator.py from Made-up.json, edit that instead\r\n\r\n";

    private static AgentLabDefs Read(string json) => JsonSerializer.Deserialize<AgentLabDefs>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip })!;

    // Every place a command or condition reads an object's ID, a collision surface's or a particle system's index: the references
    // design's section 1 with R0's answers (DoParticle's system has no none, the mask's unused and boost trails and the skate's
    // eight trails have their trails' none, the lists are counted). The Xbox's own layouts of 8, 112, 54 and 65 have the object
    // in the word and bits the PS2's have it in (R0's D4), so they're the Xbox's sites too. The places the game makes an instance of
    // the object in spawn: the decomp's callers of CreateInstance, SpawnResidentAgent (8, 112), AttachSpring's end (80),
    // CreateCrateContents (512) and Shoot (548); every other place compares an object's ID
    private static List<(int Command, int Argument, string? Field, string Reference)> Ps2Sites()
    {
        var sites = new List<(int, int, string?, string)>();
        foreach (var command in new[] { 1, 541 })
        {
            sites.Add((command, 3, null, "<surface, any = -1>"));
            sites.Add((command, 4, "system", "<particle, none = 0xFFFF>"));
        }

        sites.AddRange([(8, 6, "id", "<object, spawns>"), (112, 6, "id", "<object, spawns>"), (10, 0, "system", "<particle>"), (544, 0, "system", "<particle>")]);
        sites.AddRange([(54, 1, "object", "<object, none = 0xFF>"), (65, 1, "object", "<object, none = 0xFF>"), (55, 9, "id", "<object, any = 0xFFFF>")]);
        sites.AddRange([(69, 2, "id", "<object, any = 0xFFFF>"), (80, 9, "object", "<object, none = 0xFFFF, spawns>"), (164, 0, "object", "<object, any = 0xFFFF, whole>")]);
        sites.AddRange([(167, 0, "surface", "<surface>"), (171, 0, "objectId", "<object, none = 0xFF>"), (512, 0, "first", "<object, none = 0xFFFF, spawns>")]);
        sites.AddRange([(512, 0, "second", "<object, none = 0xFFFF, spawns>"), (548, 5, "id", "<object, spawns>"), (577, 2, "object", "<object, any = 0>")]);
        // QueueObjectVideo's word is the cutscene TT Lab numbers and the music it packs with the number (TwinCutsceneWord)
        sites.Add((180, 0, null, "<cutscene>"));
        foreach (var command in new[] { 557, 564, 565 })
        {
            for (var slot = 0; slot < 6; slot++)
            {
                var hanging = slot >= 4 ? ", hanging = \"choice.hangingCount\"" : "";
                sites.Add((command, 5 + slot / 2, $"listedObjects{slot}", $"<object, whole, countedBy = \"target.objectCount\"{hanging}>"));
            }
        }

        for (var slot = 0; slot < 8; slot++)
        {
            sites.Add((582, 3 + slot / 2, $"objects{slot}", "<object, countedBy = \"objectCount.objectCount\">"));
        }

        for (var slot = 0; slot < 12; slot++)
        {
            sites.Add((655, slot / 2, $"ids{slot}", slot is 1 or 2 ? "<particle, none = 0xFFFF, countedBy = \"ids7.ids\">" : "<particle, countedBy = \"ids7.ids\">"));
            sites.Add((661, slot / 2, $"ids{slot}", slot < 8 ? "<particle, none = 0xFFFF, countedBy = \"counts.ids\">" : "<particle, countedBy = \"counts.ids\">"));
        }

        return sites;
    }

    // The references the definitions have, by command, word and field
    private static List<(int Command, int Argument, string? Field, string Reference)> SitesOf(AgentLabDefs definitions)
    {
        var sites = new List<(int, int, string?, string)>();
        foreach (var (key, command) in definitions.CommandMap)
        {
            foreach (var (argument, fields) in command.ArgumentFields ?? new())
            {
                sites.AddRange(fields.Where(field => field.Reference != null).Select(field => (int.Parse(key), int.Parse(argument), (string?)field.Name, field.Reference.ToString())));
            }

            foreach (var (argument, reference) in command.ArgumentReferences ?? new())
            {
                sites.Add((int.Parse(key), int.Parse(argument), null, reference.ToString()));
            }
        }

        return sites.OrderBy(site => site).ToList();
    }

    private static AgentLabSymbolTable TableOf(string actions)
    {
        var builder = new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildActions(actions).BuildConditions();
        return (AgentLabSymbolTable)typeof(AgentLabSymbolTableBuilder).GetMethod("GetSymbolTable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(builder, null)!;
    }

    // The symbols are TwinTech's own, their members are read by name
    private static T? Member<T>(object symbol, string name) => (T?)symbol.GetType().GetProperty(name)!.GetValue(symbol);

    // A reference as the definitions declare it, nothing for none or one of nothing
    private static string Declared(AgentLabReferenceDef? reference) => reference?.ToString() ?? "";

    // The commands and conditions of the JSON as the .lab the writer writes of them declares them: the same references on the same
    // fields, whole words and parameters
    private static void AssertDeclaredAlike(AgentLabDefs definitions, string actions, bool withConditions)
    {
        var table = TableOf(actions);
        foreach (var (key, command) in definitions.CommandMap)
        {
            var size = Convert.ToInt32(definitions.CommandSizes[int.Parse(key)], 16);
            if (command.Deleted || size == 0)
            {
                continue;
            }

            var action = table.Lookup(command.Name)!;
            var parameters = Member<AgentLabSymbolTable>(action, "Parameters")!;
            for (var argument = 0; argument < (size - 0xC) / 4; argument++)
            {
                var parameter = parameters.Lookup(command.ArgumentNames[argument])!;
                var fields = Member<IReadOnlyList<AgentLabArgumentField>>(parameter, "Fields");
                var place = $"{command.Name} {command.ArgumentNames[argument]}";
                if (command.IsUnread(argument) || command.GetFields(argument) is not { Count: > 0 } jsonFields)
                {
                    Assert.True(Declared(command.GetReference(argument)) == Declared(Member<AgentLabReferenceDef>(parameter, "Reference")), place);
                    continue;
                }

                Assert.Equal(jsonFields.Select(field => (field.Name, Declared(field.Reference))), fields!.Select(field => (field.Name, Declared(field.Reference))));
                Assert.True(Member<AgentLabReferenceDef>(parameter, "Reference") == null, place);
            }
        }

        if (!withConditions)
        {
            return;
        }

        foreach (var condition in definitions.Conditions.Values.Where(condition => !condition.Deleted))
        {
            var parameter = Member<object>(table.Lookup(condition.Name)!, "Parameter");
            var expected = string.IsNullOrEmpty(condition.Parameter) ? "" : Declared(condition.ParameterReference);
            Assert.True(expected == (parameter == null ? "" : Declared(Member<AgentLabReferenceDef>(parameter, "Reference"))), condition.Name);
        }
    }

    private static AgentLabSyntaxException DefinitionError(string definitions)
    {
        return Assert.Throws<AgentLabSyntaxException>(() =>
        {
            using var parser = new AgentLabParser(new AgentLabLexer(definitions));
            new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildFromAst(parser.Parse());
        });
    }

    // A parameter of a command of the definitions
    private static AgentLabSymbol ParsedParameter(string definitions, string action, string parameter)
    {
        using var parser = new AgentLabParser(new AgentLabLexer(definitions));
        var builder = new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildFromAst(parser.Parse());
        var table = (AgentLabSymbolTable)typeof(AgentLabSymbolTableBuilder).GetMethod("GetSymbolTable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(builder, null)!;
        return Member<AgentLabSymbolTable>(table.Lookup(action)!, "Parameters")!.Lookup(parameter)!;
    }

    private static AgentLabArgumentField ParsedField(string definitions, string action, string parameter, string field)
    {
        return Member<IReadOnlyList<AgentLabArgumentField>>(ParsedParameter(definitions, action, parameter), "Fields")!.Single(candidate => candidate.Name == field);
    }

    [Fact]
    public void TheDefinitionsReferWhereTheGameReadsReferences()
    {
        var ps2 = PS2BehaviourGraph.GetAgentLabDefs();
        var xbox = XboxBehaviourGraph.GetAgentLabDefs();
        var expected = Ps2Sites().OrderBy(site => site).ToList();

        Assert.Equal(expected, SitesOf(ps2));
        Assert.Equal(expected, SitesOf(xbox));
        // The Xbox's own layouts keep every word and its name: the object's word is the object's halfword and the filler above it
        // (kept like every bit of those layouts, written in hex like their other unused fields), the words around it as they were
        var objects = new[]
        {
            (8, 6, "int<object, spawns> id : 16"), (112, 6, "int<object, spawns> id : 16"),
            (54, 1, "int<object, none = 0xFF> object : 16"), (65, 1, "int<object, none = 0xFF> object : 16")
        };
        foreach (var (command, argument, declared) in objects)
        {
            var own = xbox.CommandMap[command.ToString()];
            var names = command is 8 or 112
                ? new[] { "unused1", "offsetX", "offsetY", "offsetZ", "offsetW", "subtype", "param7", "param8", "param9", "param10", "param11", "param12", "param13" }
                : new[] { "target", "param2", "param3", "fieldBits", "fieldWidth" };
            Assert.Equal(names, own.ArgumentNames);
            Assert.Equal([declared, "int unused16 : 16"], own.GetFields(argument).Select(candidate => candidate.ToString()));
            Assert.DoesNotContain(own.GetFields(argument), candidate => candidate.Unread);
            Assert.Equal(command is 8 or 112 ? new[] { "6" } : new[] { "0", "1" }, own.ArgumentFields.Keys.Order());
            Assert.Null(own.ArgumentReferences);
            Assert.Null(own.Unread);
        }

        Assert.Equal(["46 <object>", "79 <object>", "80 <object>"],
            ps2.Conditions.Where(entry => entry.Value.ParameterReference != null).Select(entry => $"{entry.Key} {entry.Value.ParameterReference}").Order());
        Assert.All(ps2.Conditions.Where(entry => entry.Value.ParameterReference != null), entry => Assert.Equal("objectId", entry.Value.Parameter));
        Assert.Null(xbox.Conditions);
    }

    // The Xbox's own layouts of 8, 112, 54 and 65 write the object's word as the object and the filler above it, which compile back
    // to the word; the whole number written before the object was known is refused, the error saying what it is (Q22)
    [Fact]
    public void TheXboxsOwnLayoutsWriteTheObjectsWordAsItsFields()
    {
        uint[] spawn = [0xCDCDCDCD, 0, 0x40000000, 0, 0x3F800000, 0, 0xCDCD015C, 0xFFFF00FF, 0x000142FF, 0xCDCDCDC0, 0xCDCDCDCD, 0xCDCDCDCD, 0xCDCDCDCD];
        uint[] message = [0xCDFB0039, 0xCDCD0264, 0xCDCD00E0, 0, 0];
        var pack = new XboxBehaviourCommandPack();
        foreach (var (index, words) in new[] { (8, spawn), (112, spawn), (54, message), (65, message) })
        {
            pack.Commands.Add(new XboxBehaviourCommand { CommandIndex = (ushort)index, Arguments = [.. words] });
        }

        var script = AgentLabDecompiler.Decompile(pack);
        var options = new AgentLabCompiler.CompilerOptions { Command = new XboxCommandDesc(), CommandPack = new XboxCommandPackDesc(), ActionDefinitionsFile = XboxActions };
        var result = AgentLabCompiler.CompileCommands(script, options);

        Assert.Contains("SpawnResidentAgent(0xCDCDCDCD, 0.0, 2.0, 0.0, 1.0, 0, {id = 348, unused16 = 0xCDCD}, 0xFFFF00FF, 0x000142FF, 0xCDCDCDC0, 0xCDCDCDCD, 0xCDCDCDCD, 0xCDCDCDCD);", script);
        Assert.Contains("SpawnResidentAgent2(0xCDCDCDCD, 0.0, 2.0, 0.0, 1.0, 0, {id = 348, unused16 = 0xCDCD}, ", script);
        Assert.Contains("SendUserMessage({message = 57, recipient = 251, unused24 = 0xCD}, {object = 612, unused16 = 0xCDCD}, 0xCDCD00E0, 0, 0);", script);
        Assert.Contains("SendUserMessage2({message = 57, recipient = 251, unused24 = 0xCD}, {object = 612, unused16 = 0xCDCD}, ", script);
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        Assert.Equal(pack.Commands.Select(command => command.Arguments), result.Get<ITwinBehaviourCommandPack>().Commands.Select(command => command.Arguments));

        var spawnWhole = AgentLabCompiler.CheckCommands("SpawnResidentAgent(0xCDCDCDCD, 0.0, 2.0, 0.0, 1.0, 0, 0xCDCD015C, 0xFFFF00FF, 0x000142FF, 0xCDCDCDC0, 0xCDCDCDCD, 0xCDCDCDCD, 0xCDCDCDCD);", XboxActions);
        Assert.True(spawnWhole.IsError);
        Assert.Contains("Parameter param7 of SpawnResidentAgent takes its fields, {name = value, ...}, 0xCDCD015C is {id = 348, unused16 = 0xCDCD}", spawnWhole.Message);
        var messageWhole = AgentLabCompiler.CheckCommands("SendUserMessage2({message = 57}, 0xCDCD0264, 0xCDCD00E0, 0, 0);", XboxActions);
        Assert.True(messageWhole.IsError);
        Assert.Contains("Parameter param2 of SendUserMessage2 takes its fields, {name = value, ...}, 0xCDCD0264 is {object = 612, unused16 = 0xCDCD}", messageWhole.Message);
    }

    [Fact]
    public void TheEmbeddedDefinitionsDeclareWhatTheJsonSays()
    {
        AssertDeclaredAlike(PS2BehaviourGraph.GetAgentLabDefs(), Ps2Actions, true);
        AssertDeclaredAlike(XboxBehaviourGraph.GetAgentLabDefs(), XboxActions, false);
        var conditions = AgentLabDefinitionFiles.ReadText("ConditionDefinitions.lab").Replace("\r\n", "\n").Split('\n');
        Assert.Equal(["condition FocusActorEquals(int<object> objectId) \"objectId: an object ID\" : 46;",
                      "condition AgentRef1ActorEquals(int<object> objectId) \"objectId: an object ID\" : 79;",
                      "condition AgentRef2ActorEquals(int<object> objectId) \"objectId: an object ID\" : 80;"],
            conditions.Where(line => line.Contains('<')));
    }

    // LabActionGenerator.py's output for the made-up JSON
    [Fact]
    public void TheWriterWritesWhatTheScriptWritesOfReferences()
    {
        var madeUp = Read(MadeUp);
        var odd = Read(Odd);

        Assert.Equal(Header +
            "action FocusOn(counts { int objectCount : 4, int hangingCount : 2, ~int unused6 : 26 }, objects { int<object, whole, countedBy = \"counts.objectCount\"> objects0 : 16, " +
            "int<object, whole, countedBy = \"counts.objectCount\", hanging = \"counts.hangingCount\"> objects1 : 16 }, int<surface, any = -1> surface) \"Focuses on one of the objects\" : 0;\r\n" +
            "action Emit(emission { int<particle, none = 0xFFFF> system : 16, int<object, none = 0xFF, any = 0> object : 16 }, int old [{ int<object> objectId : 32 }]) : 1;\r\n" +
            "action Nothing(plain { int value : 32 }, int whole) : 2;\r\n" +
            "action Count(int<object, none = 0x7FFF, any = 0xFFFFFFFF, spawns> object) : 3;\r\n",
            LabDefinitionsWriter.Actions(madeUp, "Made-up.json"));
        Assert.Equal(Header +
            "condition IsObject(int<object> objectId) \"objectId: an object ID\" : 0;\r\n" +
            "condition IsOnSurface(int<surface, any = 0x1F> surface) : 1;\r\n" +
            "condition NoParameter() : 2;\r\n",
            LabDefinitionsWriter.Conditions(madeUp, "Made-up.json"));
        Assert.Equal(Header +
            "action Odd(flags { bool<object> on, sint<, none = 0x10> id : 15, ~int<object, countedBy = 'say \"x\"', hanging = \"it's\"> rest : 16 }, ~float<particle, none = 7> speed) : 0;\r\n",
            LabDefinitionsWriter.Actions(odd, "Made-up.json"));
        Assert.Equal(Header + "condition Odd(int<, whole> p) : 0;\r\n", LabDefinitionsWriter.Conditions(odd, "Made-up.json"));
    }

    // Registered, the writer's text gives the compiler the references the JSON has; what the parser refuses isn't registered
    [Fact]
    public void WrittenReferencesReadBackAsTheJsons()
    {
        var madeUp = Read(MadeUp);
        var name = AgentLabDefinitionFiles.Register(LabDefinitionsWriter.Actions(madeUp, "Made-up.json"), LabDefinitionsWriter.Conditions(madeUp, "Made-up.json"));

        AssertDeclaredAlike(madeUp, name, true);
        Assert.Equal("int<object, whole, countedBy = \"counts.objectCount\", hanging = \"counts.hangingCount\"> objects1 : 16",
            Member<IReadOnlyList<AgentLabArgumentField>>(Member<AgentLabSymbolTable>(TableOf(name).Lookup("FocusOn")!, "Parameters")!.Lookup("objects")!, "Fields")![1].ToString());
        var odd = Read(Odd);
        Assert.Throws<InvalidDataException>(() => AgentLabDefinitionFiles.Register(LabDefinitionsWriter.Actions(odd, "Made-up.json"), LabDefinitionsWriter.Conditions(madeUp, "Made-up.json")));
        Assert.Throws<InvalidDataException>(() => AgentLabDefinitionFiles.Register(LabDefinitionsWriter.Actions(madeUp, "Made-up.json"), LabDefinitionsWriter.Conditions(odd, "Made-up.json")));
    }

    // The options go in any order, the numbers in hex of either case or decimal, a - before them or not
    [Fact]
    public void ReferencesAreReadAsWritten()
    {
        const string definitions = "action A(f { int<object, any = 0xffff, whole, none = 5> id : 16, int<particle, countedBy = \"g\"> system : 16 }, int g, " +
                                   "int<surface, any = -1> surface, int<object, none = -0x10, any = 0xFFFFFFFF> all, int<object, spawns, none = 0xFFFF> made) : 0;";

        var field = ParsedField(definitions, "A", "f", "id");
        var id = field.Reference;
        Assert.Equal(("object", "5", "0xFFFF", true, (string?)null), (id.Kind, id.None, id.Any, id.Whole, id.CountedBy));
        Assert.Equal("int<object, none = 5, any = 0xFFFF, whole> id : 16", field.ToString());
        Assert.Equal("g", ParsedField(definitions, "A", "f", "system").Reference.CountedBy);
        Assert.Equal("<surface, any = -1>", Member<AgentLabReferenceDef>(ParsedParameter(definitions, "A", "surface"), "Reference")!.ToString());
        var all = Member<AgentLabReferenceDef>(ParsedParameter(definitions, "A", "all"), "Reference")!.ToSpec();
        Assert.Equal(((long?)-0x10, (long?)0xFFFFFFFF), (all.None, all.Any));
        Assert.Equal("<object, none = -0x10, any = 0xFFFFFFFF>", all.ToString());
        Assert.Null(Member<AgentLabReferenceDef>(ParsedParameter(definitions, "A", "g"), "Reference"));
        Assert.Null(Member<AgentLabReferenceDef>(ParsedParameter(definitions, "A", "f"), "Reference"));
        var spec = id.ToSpec();
        Assert.Equal((AgentLabReferenceKind.Object, (long?)5, (long?)0xFFFF, true, 0xFFFFFFFFu, 5L), (spec.Kind, spec.None, spec.Any, spec.Whole, spec.Mask, spec.LeftOut));
        Assert.False(spec.Spawns);
        var made = Member<AgentLabReferenceDef>(ParsedParameter(definitions, "A", "made"), "Reference")!;
        Assert.True(made.Spawns);
        Assert.Equal("<object, none = 0xFFFF, spawns>", made.ToString());
        Assert.Equal((true, false, 0x7FFFu, 0xFFFFL), (made.ToSpec().Spawns, made.ToSpec().Whole, made.ToSpec().Mask, made.ToSpec().LeftOut));
    }

    [Theory]
    [InlineData("action A(int<objects> id) : 0;", "An int refers to an object, a surface, a particle system or a cutscene, not objects", 1, 14)]
    [InlineData("action A(int<object, nothing = 1> id) : 0;", "A reference takes none, any, whole, spawns, countedBy or hanging, not nothing", 1, 22)]
    [InlineData("action A(int<particle, spawns> id) : 0;", "Only an object is spawned, not a particle", 1, 24)]
    [InlineData("action A(int<object, spawns, spawns> id) : 0;", "The reference's spawns is given twice", 1, 30)]
    [InlineData("action A(int<object, none = 1, none = 2> id) : 0;", "The reference's none is given twice", 1, 32)]
    [InlineData("action A(int<surface, whole> id) : 0;", "Only an object's ID is compared whole, not a surface's", 1, 23)]
    [InlineData("action A(int<object, none = 0xFF, any = 255> id) : 0;", "A reference's none and any can't be the same value, 0xFF", 1, 44)]
    [InlineData("action A(int<object, any = -0x80000001> id) : 0;", "The any of id, -0x80000001, doesn't fit it", 1, 13)]
    [InlineData("action A(f { int<object, none = 0x10000> id : 16, int rest : 16 }) : 0;", "The none of id, 0x10000, doesn't fit it", 1, 17)]
    [InlineData("action A(f { int<object, any = -1> id : 16, int rest : 16 }) : 0;", "The any of id, -1, doesn't fit it", 1, 17)]
    [InlineData("action A(float<object> speed) : 0;", "Only an int refers to an object, a surface, a particle system or a cutscene, not FloatType", 1, 15)]
    [InlineData("action A(f { bool<object> on, int rest : 31 }) : 0;", "Only an int refers to an object, a surface, a particle system or a cutscene, not BooleanType", 1, 18)]
    [InlineData("action A(f { sint<object> id : 16, int rest : 16 }) : 0;", "Only an int refers to an object, a surface, a particle system or a cutscene, not SignedIntegerType", 1, 18)]
    [InlineData("action A(~int<object> id) : 0;", "The game never reads id, it can't refer to anything", 1, 23)]
    [InlineData("action A(f { ~int<object> id : 16, int rest : 16 }) : 0;", "The game never reads id, it can't refer to anything", 1, 27)]
    [InlineData("action A(int<object id) : 0;", "A reference ends with >, not Identifier", 1, 21)]
    [InlineData("action A(f { int<object, countedBy = \"f.count.x\"> id : 16, int count : 16 }) : 0;", "A count is a parameter or a parameter's field (\"parameter.field\"), not \"f.count.x\"", 1, 38)]
    [InlineData("action A(f { int<object, countedBy = \"g.count\"> id : 16, int count : 16 }) : 0;", "id of f of A is counted by g.count, which the command doesn't have", 1, 49)]
    [InlineData("action A(f { int<object, countedBy = \"f\"> id : 16, int count : 16 }) : 0;", "id of f of A is counted by f, which is packed: name its field", 1, 43)]
    [InlineData("action A(float n, f { int<object, countedBy = \"n\"> id : 16, int count : 16 }) : 0;", "id of f of A is counted by n, which isn't an int the game reads", 1, 52)]
    [InlineData("action A(f { int<object, countedBy = \"f.on\"> id : 16, bool on, int rest : 15 }) : 0;", "id of f of A is counted by f.on, which isn't an int the game reads", 1, 46)]
    [InlineData("action A(f { int<object, countedBy = \"f.id\"> id : 16, int rest : 16 }) : 0;", "id of f of A is counted by f.id, which isn't an int the game reads", 1, 46)]
    [InlineData("action A(f { int<object, hanging = \"f.count\"> id : 16, int count : 16 }) : 0;", "A hanging list's slots are only read while the list's count isn't 0, they need the list's countedBy", 1, 45)]
    [InlineData("action A(f { int<object, countedBy = \"f.count\", hanging = \"f.nope\"> id : 16, int count : 16 }) : 0;", "id of f of A is counted by f.nope, which the command doesn't have", 1, 69)]
    [InlineData("condition C(int<object, countedBy = \"c\"> c) : 0;", "c is a condition's only parameter, no slot of a list", 1, 42)]
    public void ReferencesTheGameCantHaveAreRefused(string definitions, string message, int line, int column)
    {
        var error = DefinitionError(definitions);

        Assert.Equal(message, error.Message);
        Assert.Equal((line, column), (error.Line, error.Column));
    }

    // Hover over a field in a command's braces shows what it refers to the way the definitions declare it
    [Fact]
    public void AFieldsHoverSaysWhatItRefersTo()
    {
        const string script = "[StartFrom(State_0)]\n[Priority(1)]\nbehaviour TEST_BEHAVIOUR {\n   state State_0() {\n      if Else() > 0.5 {\n" +
                              "         SendUserMessage({}, {object = 1});\n         SetMaskControllerIds({ids1 = 2}, {}, {}, {}, {}, {}, {ids = 3});\n      }\n   }\n}\n";

        Assert.Equal("int<object, none = 0xFF> object : 16", AgentLabCompletion.GetHover(script, script.IndexOf("object = 1") + 2, Ps2Actions)!.Title);
        Assert.Equal("int<particle, none = 0xFFFF, countedBy = \"ids7.ids\"> ids1 : 16", AgentLabCompletion.GetHover(script, script.IndexOf("ids1 = 2") + 2, Ps2Actions)!.Title);
        Assert.Equal("int ids : 4", AgentLabCompletion.GetHover(script, script.IndexOf("ids = 3") + 1, Ps2Actions)!.Title);
    }

    // What the compiler and decompiler make of the definitions' references: the kind, the special values, what a left out field
    // is and the bits the game compares
    [Fact]
    public void SpecsAreWhatTheDefinitionsSay()
    {
        var commands = PS2BehaviourGraph.GetAgentLabDefs().CommandMap;
        AgentLabReferenceSpec Spec(int command, int argument, string? field = null) =>
            (field == null ? commands[command.ToString()].GetReference(argument) : commands[command.ToString()].GetFields(argument).Single(candidate => candidate.Name == field).Reference).ToSpec();

        var message = Spec(54, 1, "object");
        Assert.Equal((AgentLabReferenceKind.Object, (long?)0xFF, (long?)null, false, 0xFFL, 0x7FFFu), (message.Kind, message.None, message.Any, message.Whole, message.LeftOut, message.Mask));
        var counter = Spec(164, 0, "object");
        Assert.Equal(((long?)null, (long?)0xFFFF, true, 0xFFFFL, 0xFFFFFFFFu), (counter.None, counter.Any, counter.Whole, counter.LeftOut, counter.Mask));
        var surface = Spec(1, 3);
        Assert.Equal((AgentLabReferenceKind.CollisionSurface, (long?)-1, -1L, 0xFFFFFFFFu), (surface.Kind, surface.Any, surface.LeftOut, surface.Mask));
        var particle = Spec(10, 0, "system");
        Assert.Equal((AgentLabReferenceKind.ParticleSystem, (long?)null, 0L, false), (particle.Kind, particle.None, particle.LeftOut, particle.IsCounted));
        Assert.Null(Spec(655, 0, "ids0").None);
        Assert.Equal((0xFFFFL, "ids7.ids", true), (Spec(655, 0, "ids1").LeftOut, Spec(655, 0, "ids1").CountedBy, Spec(655, 0, "ids1").IsCounted));
        Assert.Equal((0xFFFFL, 0L), (Spec(661, 3, "ids7").LeftOut, Spec(661, 4, "ids8").LeftOut));
        var hanging = Spec(557, 7, "listedObjects4");
        Assert.Equal(("target.objectCount", "choice.hangingCount", 0L), (hanging.CountedBy, hanging.Hanging, hanging.LeftOut));
        Assert.Null(Spec(557, 5, "listedObjects0").Hanging);
        Assert.Equal((long?)0, Spec(577, 2, "object").Any);
        var condition = PS2BehaviourGraph.GetAgentLabDefs().GetCondition(46).ParameterReference.ToSpec();
        Assert.Equal((AgentLabReferenceKind.Object, 0x7FFFu, "<object>"), (condition.Kind, condition.Mask, condition.ToString()));
        Assert.Equal("<object, none = 0xFF, any = 0, whole, countedBy = \"a.b\", hanging = \"c\">",
            new AgentLabReferenceSpec(AgentLabReferenceKind.Object, 0xFF, 0, true, "a.b", "c").ToString());
        Assert.Equal("<object, none = 0xFFFF, spawns>", new AgentLabReferenceSpec(AgentLabReferenceKind.Object, 0xFFFF, spawns: true).ToString());

        // Only the places the game makes an instance of the object in spawn
        Assert.Equal([true, true, true, true, true, true], new[] { Spec(8, 6, "id"), Spec(112, 6, "id"), Spec(80, 9, "object"), Spec(512, 0, "first"),
            Spec(512, 0, "second"), Spec(548, 5, "id") }.Select(spec => spec.Spawns));
        Assert.Equal([false, false, false, false], new[] { message, counter, hanging, condition }.Select(spec => spec.Spawns));

        // A spec read from the definitions is written as they declare it: its numbers as they're written, its counts quoted like
        // the descriptions
        var written = new AgentLabReferenceDef { Kind = "object", Any = "255", CountedBy = "say \"x\"", Hanging = "it's" };
        Assert.Equal("<object, any = 255, countedBy = 'say \"x\"', hanging = \"it's\">", written.ToSpec().ToString());
        Assert.Equal(written.ToString(), written.ToSpec().ToString());
    }

    [Fact]
    public void ReferencesTheDefinitionsCantHaveHaveNoSpec()
    {
        Assert.Contains("not object, surface, particle or cutscene", Assert.Throws<InvalidDataException>(() => new AgentLabReferenceDef { Kind = "objects" }.ToSpec()).Message);
        Assert.Contains("not object, surface, particle or cutscene", Assert.Throws<InvalidDataException>(() => new AgentLabReferenceDef { Kind = "behaviour" }.ToSpec()).Message);
        Assert.Contains("compared whole", Assert.Throws<InvalidDataException>(() => new AgentLabReferenceDef { Kind = "particle", Whole = true }.ToSpec()).Message);
        Assert.Equal("Only an object is spawned, not a surface", Assert.Throws<InvalidDataException>(() => new AgentLabReferenceDef { Kind = "surface", Spawns = true }.ToSpec()).Message);
        Assert.Throws<ArgumentException>(() => new AgentLabReferenceSpec(AgentLabReferenceKind.ParticleSystem, spawns: true));
        Assert.False(new AgentLabReferenceDef { Spawns = true }.IsEmpty);
        Assert.Contains("not a number", Assert.Throws<InvalidDataException>(() => new AgentLabReferenceDef { Kind = "object", None = "0xZZ" }.ToSpec()).Message);
        Assert.Contains("the same value", Assert.Throws<InvalidDataException>(() => new AgentLabReferenceDef { Kind = "object", None = "1", Any = "0x1" }.ToSpec()).Message);
        Assert.Contains("need the list's count", Assert.Throws<InvalidDataException>(() => new AgentLabReferenceDef { Kind = "object", Hanging = "a" }.ToSpec()).Message);
        Assert.Throws<ArgumentException>(() => new AgentLabReferenceSpec(AgentLabReferenceKind.Object, 1, 1));
        Assert.True(new AgentLabReferenceDef().IsEmpty);
        Assert.Equal("", new AgentLabReferenceDef { Whole = false }.ToString());
        Assert.True(AgentLabReferenceDef.TryParseValue("-0xFFFFFFFF", out var value) && value == -0xFFFFFFFFL);
        Assert.False(AgentLabReferenceDef.TryParseValue("+1", out _));
        Assert.False(AgentLabReferenceDef.TryParseValue("0x100000000", out _));
    }

    // RequestFocus reads its objects below its count and, while that isn't 0, its hanging ones from the fifth below the hanging
    // count; AddPerception and the controllers below their counts; every other reference always
    [Fact]
    public void ListSlotsAreReadBelowTheirCount()
    {
        var commands = PS2BehaviourGraph.GetAgentLabDefs().CommandMap;
        var focus = commands["557"];
        List<int> FocusSlots(int objectCount, int hangingCount)
        {
            var words = new uint[13];
            words[8] = (uint)objectCount << 16 | 0xFF00u;
            words[9] = (uint)hangingCount << 3;
            return Enumerable.Range(0, 6).Where(slot => focus.ReadsReference(5 + slot / 2, focus.GetFields(5 + slot / 2)[slot % 2], words)).ToList();
        }

        Assert.Empty(FocusSlots(0, 1));
        Assert.Equal([0, 1], FocusSlots(2, 0));
        Assert.Equal([0, 4, 5], FocusSlots(1, 2));
        Assert.Equal([0, 1, 2, 3, 4], FocusSlots(4, 1));
        Assert.Equal([0, 1, 2, 3, 4, 5], FocusSlots(7, 3));
        var perception = commands["582"];
        var perceptionWords = new uint[16];
        perceptionWords[7] = 3 | 0xCDCDCD00u;
        Assert.Equal([0, 1, 2], Enumerable.Range(0, 8).Where(slot => perception.ReadsReference(3 + slot / 2, perception.GetFields(3 + slot / 2)[slot % 2], perceptionWords)));
        var skate = commands["661"];
        var skateWords = new uint[23];
        skateWords[22] = 7;
        Assert.Equal(Enumerable.Range(0, 7), Enumerable.Range(0, 12).Where(slot => skate.ReadsReference(slot / 2, skate.GetFields(slot / 2)[slot % 2], skateWords)));
        var message = commands["54"];
        Assert.True(message.ReadsReference(1, message.GetFields(1)[0], [0, 0, 0, 0]));
        Assert.True(commands["1"].ReadsReference(3, null, new uint[29]));

        // A list counted by a whole parameter, its slots a packed word's fields and then a whole word
        static AgentLabArgumentField Slot(string name, int bit) =>
            new() { Name = name, Bit = bit, Width = 16, Type = "int", Reference = new AgentLabReferenceDef { Kind = "object", CountedBy = "count" } };
        var counted = new AgentLabCommandDef
        {
            Name = "Counted", Arguments = ["int32", "hex", "int32"], ArgumentNames = ["count", "pair", "last"],
            ArgumentFields = new() { ["1"] = [Slot("a", 0), Slot("b", 16)] },
            ArgumentReferences = new() { ["2"] = new AgentLabReferenceDef { Kind = "object", CountedBy = "count" } }
        };
        bool[] CountedSlots(uint count) =>
        [
            counted.ReadsReference(1, counted.GetFields(1)[0], [count, 0, 0]),
            counted.ReadsReference(1, counted.GetFields(1)[1], [count, 0, 0]),
            counted.ReadsReference(2, null, [count, 0, 0])
        ];
        Assert.Equal([false, false, false], CountedSlots(0));
        Assert.Equal([true, true, false], CountedSlots(2));
        Assert.Equal([true, true, true], CountedSlots(0x10000));

        var broken = new AgentLabCommandDef
        {
            Name = "Broken", Arguments = ["hex"], ArgumentNames = ["list"],
            ArgumentFields = new() { ["0"] = [new AgentLabArgumentField { Name = "a", Bit = 0, Width = 32, Type = "int", Reference = new AgentLabReferenceDef { Kind = "object", CountedBy = "count" } }] }
        };
        Assert.Contains("counted by count, which Broken doesn't have", Assert.Throws<InvalidDataException>(() => broken.ReadsReference(0, broken.GetFields(0)[0], [1])).Message);
    }

    [Fact]
    public void ResolversWithoutReferencesTakeNumbersOnly()
    {
        var numbers = NumbersOnlyReferences.Instance;

        var lookup = numbers.Lookup(AgentLabReferenceKind.Object, "CRATE_1", true);
        Assert.False(lookup.IsFound);
        Assert.Equal("CRATE_1 can't be resolved without a project", lookup.Error);
        Assert.Null(numbers.CheckNumber(AgentLabReferenceKind.ParticleSystem, 9999));
        Assert.Null(numbers.NameOf(AgentLabReferenceKind.Object, 1));
        var graphs = new CompilerGraphs();
        // without references of its own the default resolver takes numbers only, a string of digits is a name like any other (the
        // decompiler writes a child it has no name of as its number)
        var defaults = ((ICompilerResolver)new DefaultCompilerResolver(graphs)).GetReferenceResolver();
        Assert.Same(numbers, defaults);
        Assert.Equal("CRATE_1 can't be resolved without a project", defaults.Lookup(AgentLabReferenceKind.Object, "CRATE_1", true).Error);
        Assert.False(defaults.Lookup(AgentLabReferenceKind.Behaviour, "12", true).IsFound);
        Assert.False(defaults.Lookup(AgentLabReferenceKind.Object, "12", true).IsFound);
        Assert.False(defaults.Lookup(AgentLabReferenceKind.Behaviour, "res://12", false).IsFound);
        Assert.Null(defaults.CheckNumber(AgentLabReferenceKind.ParticleSystem, 9999));
        Assert.Equal("CRATE_1 can't be resolved without a project", defaults.Lookup(new AgentLabReferenceSpec(AgentLabReferenceKind.Object, spawns: true), "CRATE_1", true).Error);
        var table = new TableReferenceResolver();
        var resolver = new DefaultCompilerResolver(graphs, table);
        Assert.Same(table, resolver.GetReferenceResolver());
        Assert.Same(graphs, resolver.GetGraphResolver());
        Assert.Same(numbers, ((DecompilerGraphResolver)new DecompilerGraphs(null!, null!)).GetReferenceNames());
    }

    [Fact]
    public void TablesLookNamesAndUrisUp()
    {
        var table = new TableReferenceResolver()
            .Add(AgentLabReferenceKind.Object, "CRATE_1", 1, "res://PS2/CRATE_1")
            .Add(AgentLabReferenceKind.Object, "TWICE", 2, "res://PS2/TWICE")
            .Add(AgentLabReferenceKind.Object, "TWICE", 3, "res://XBOX/TWICE")
            .Add(AgentLabReferenceKind.ParticleSystem, "XXX", 213)
            .Add(AgentLabReferenceKind.CollisionSurface, "SURF_DEFAULT_0", 0);

        Assert.Equal(1, table.Lookup(AgentLabReferenceKind.Object, "CRATE_1", true).Value);
        Assert.Equal(1, ((IReferenceResolver)table).Lookup(new AgentLabReferenceSpec(AgentLabReferenceKind.Object, spawns: true), "CRATE_1", true).Value);
        Assert.Equal(1, table.Lookup(AgentLabReferenceKind.Object, "res://PS2/CRATE_1", false).Value);
        Assert.Equal(3, table.Lookup(AgentLabReferenceKind.Object, "res://XBOX/TWICE", false).Value);
        Assert.Equal("TWICE names 2 objects (res://PS2/TWICE, res://XBOX/TWICE): write one's URI", table.Lookup(AgentLabReferenceKind.Object, "TWICE", true).Error);
        Assert.Equal("CRATE_1 isn't a collision surface", table.Lookup(AgentLabReferenceKind.CollisionSurface, "CRATE_1", true).Error);
        Assert.Equal("CRATE_1 isn't the URI of an object", table.Lookup(AgentLabReferenceKind.Object, "CRATE_1", false).Error);
        Assert.Equal(213, table.Lookup(AgentLabReferenceKind.ParticleSystem, "XXX", true).Value);
        Assert.True(table.Lookup(AgentLabReferenceKind.CollisionSurface, "SURF_DEFAULT_0", true).IsFound);
        Assert.Null(table.CheckNumber(AgentLabReferenceKind.Object, 2));
        Assert.Equal("No particle system has the value 1", table.CheckNumber(AgentLabReferenceKind.ParticleSystem, 1));
        var names = new TableReferenceNames().Add(AgentLabReferenceKind.Object, 1, "CRATE_1").Add(AgentLabReferenceKind.Object, 2, "res://PS2/TWICE");
        Assert.Equal("CRATE_1", names.NameOf(AgentLabReferenceKind.Object, 1));
        Assert.Equal("res://PS2/TWICE", names.NameOf(AgentLabReferenceKind.Object, 2));
        Assert.Null(names.NameOf(AgentLabReferenceKind.ParticleSystem, 1));
        Assert.Null(names.NameOf(AgentLabReferenceKind.Object, 3));
    }

    [Fact]
    public void SitesAndLookupsSayWhatTheyAre()
    {
        var spec = new AgentLabReferenceSpec(AgentLabReferenceKind.Object, none: 0xFF);
        var name = new AgentLabReferenceSite(spec, AgentLabReferenceForm.Name, "CRATE_1", new TextSpan(30, 7), "SendUserMessage", "flags", "object");
        var uri = new AgentLabReferenceSite(spec, AgentLabReferenceForm.String, "res://PS2/CRATE_1", new TextSpan(30, 19), "SendUserMessage", "flags", "object");
        var quoted = new AgentLabReferenceSite(spec, AgentLabReferenceForm.String, "a crate", new TextSpan(30, 9), "SendUserMessage", "flags", "object");
        var none = new AgentLabReferenceSite(spec, AgentLabReferenceForm.None, "none", new TextSpan(30, 4), "SendUserMessage", "flags", "object");
        var number = new AgentLabReferenceSite(new AgentLabReferenceSpec(AgentLabReferenceKind.Behaviour), AgentLabReferenceForm.Number, "12", new TextSpan(8, 2), "State_0");

        Assert.Equal((AgentLabReferenceKind.Object, true, false), (name.Kind, name.IsName, name.IsUri));
        Assert.Equal((false, true), (uri.IsName, uri.IsUri));
        Assert.Equal((true, false), (quoted.IsName, quoted.IsUri));
        Assert.Equal((false, false), (none.IsName, none.IsUri));
        Assert.Equal((AgentLabReferenceKind.Behaviour, false, false, (string?)null, (string?)null, 0xFFFFFFFFu), (number.Kind, number.IsName, number.IsUri, number.Parameter, number.Field, number.Spec.Mask));
        Assert.Equal(new TextSpan(30, 19), uri.Span);
        var found = AgentLabReferenceLookup.Found(5, "out of scope");
        Assert.Equal((true, 5L, (string?)null, "out of scope"), (found.IsFound, found.Value, found.Error, found.Warning));
        var missing = AgentLabReferenceLookup.NotFound("names nothing");
        Assert.Equal((false, 0L, "names nothing", (string?)null), (missing.IsFound, missing.Value, missing.Error, missing.Warning));
    }
}
