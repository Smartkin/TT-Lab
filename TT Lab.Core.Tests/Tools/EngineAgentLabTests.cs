using System.Collections.Concurrent;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using CompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Compiler.DefaultGraphResolver;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Tools;

// engine/agentlab.json (the decomp design's 6): read with where everything is, checked against the game's PS2 definitions (free indexes, a
// deleted slot taken and its name dropped, names, argument types, packed fields, R1's three places of references), merged and registered;
// the project's definitions of it for the PS2 version's scripts alone, following the file, told once per text of what's wrong with it
[Collection(ProjectCollection.Name)]
public sealed class EngineAgentLabTests
{
    private static readonly string Additions = FakeEngine.AgentLabAdditions;

    private const string Script =
        "[StartFrom(State_0)]\n" +
        "[Priority(1)]\n" +
        "behaviour TEST_BEHAVIOUR {\n" +
        "   state State_0() {\n" +
        "      if IsOnTheMoon(3) > 0.5 {\n" +
        "         SetMoonGravity(0.5, {instant = true, kind = 3});\n" +
        "         SpawnMoonRock({object = 5, count = 2}, 7);\n" +
        "         MakeInert();\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    private static AgentLabDefs Game => PS2BehaviourGraph.GetAgentLabDefs();

    private static EngineAgentLabMerge Merged(string json) => EngineAgentLab.Merge(Game, EngineAgentLab.Parse(json));

    // The problems of a file of the commands and conditions given in their JSON
    private static List<EngineAgentLabProblem> ProblemsOf(string commands, string conditions = "")
    {
        return Merged($"{{ \"CommandMap\": {{ {commands} }}, \"Conditions\": {{ {conditions} }} }}").Problems.ToList();
    }

    private static string Messages(IEnumerable<EngineAgentLabProblem> problems) => string.Join("\n", problems.Select(problem => problem.Message));

    private static AgentLabCompiler.CompilerOptions Options(string definitions)
    {
        var graphs = new CompilerGraphResolver();
        graphs.AddNewGraphRef("TEST_BEHAVIOUR", 12);
        return new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = definitions, Resolver = new DefaultCompilerResolver(graphs)
        };
    }

    [Fact]
    public void FreeIndexesAndADeletedSlotAreMergedAndCompile()
    {
        var merged = Merged(Additions);

        Assert.Empty(merged.Problems);
        var definitions = merged.Definitions!;
        Assert.Equal("0x18", definitions.CommandSizes[700]);
        Assert.Equal("0x14", definitions.CommandSizes[701]);
        Assert.Equal("0x0C", definitions.CommandSizes[0]);
        Assert.False(definitions.CommandMap["0"].Deleted);
        Assert.Equal("SeesObject", definitions.Conditions["15"].Name);
        // The game's definitions stay as they are
        Assert.Equal("0x00", Game.CommandSizes[700]);
        Assert.True(Game.CommandMap["0"].Deleted);
        Assert.False(Game.CommandMap.ContainsKey("700"));

        var name = EngineAgentLab.Register(definitions);
        Assert.Matches("^ActionDefinitionsPs2\\.lab#[0-9a-f]{12}$", name);
        Assert.Equal(name, EngineAgentLab.Register(Merged(Additions).Definitions!));
        var result = AgentLabCompiler.Compile(Script, Options(name));
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var body = Assert.Single(result.Get<ITwinBehaviourGraph>().ScriptStates[0].Bodies);
        Assert.Equal((700, 3), ((int)body.Condition.ConditionIndex, (int)body.Condition.Parameter));
        var commands = body.Commands;
        Assert.Equal([700, 701, 0], commands.Select(command => (int)command.CommandIndex));
        Assert.Equal([0x3F000000u, 1u | 3u << 1 | AgentLabDefs.Filler & 0xFFFFFFF0u, AgentLabDefs.Filler], commands[0].Arguments);
        Assert.Equal([5u | 2u << 16, 7u], commands[1].Arguments);
        Assert.Empty(commands[2].Arguments);
        Assert.True(AgentLabCompiler.Check(Script, ProjectAgentLab.GamePs2).IsError);
    }

    // Several files merged one after the other (an engine and the changes made on it): each checked against the game's and the files before it,
    // its problems named after it
    [Fact]
    public void SeveralFilesAreMergedOneAfterTheOther()
    {
        var mars = EngineAgentLab.Parse("{ \"CommandMap\": { \"702\": { \"Name\": \"SetMarsGravity\", \"Arguments\": [\"single\"] } } }");
        var merged = EngineAgentLab.Merge(Game, [("moon", EngineAgentLab.Parse(Additions)), ("mars", mars)]);

        Assert.Empty(merged.Problems);
        Assert.Equal(["SetMoonGravity", "SpawnMoonRock", "SetMarsGravity"], new[] { "700", "701", "702" }.Select(index => merged.Definitions!.CommandMap[index].Name));
        Assert.Equal("0x10", merged.Definitions!.CommandSizes[702]);
        Assert.Same(Game, EngineAgentLab.Merge(Game, []).Definitions);

        var clash = EngineAgentLab.Merge(Game, [("moon", EngineAgentLab.Parse(Additions)),
            ("other", EngineAgentLab.Parse("{ \"CommandMap\": { \"700\": { \"Name\": \"SetOtherGravity\" } } }"))]);
        Assert.Null(clash.Definitions);
        var problem = Assert.Single(clash.Problems);
        Assert.Equal(("other", "Index 700 is SetMoonGravity's"), (problem.Source, problem.Message));
    }

    [Fact]
    public void ATakenIndexIsRefusedNamingItsCommand()
    {
        Assert.Contains(ProblemsOf("\"645\": { \"Name\": \"TakeOver\" }"), problem => problem.Message == "Index 645 is CreateNodeController's");
        Assert.Contains(ProblemsOf("", "\"0\": { \"Name\": \"TakeOverToo\" }"), problem => problem.Message == "Index 0 is Next's");
        Assert.Contains(ProblemsOf("\"1024\": { \"Name\": \"PastTheTable\" }"), problem => problem.Message.StartsWith("Command 1024 isn't one of the game's: its size table has commands 0 to 1023"));
        Assert.Contains(ProblemsOf("", "\"65536\": { \"Name\": \"TooFar\" }"), problem => problem.Message.StartsWith("Condition 65536 doesn't fit"));
        Assert.Contains(ProblemsOf("\"-1\": { \"Name\": \"Negative\" }"), problem => problem.Message.Contains("-1 isn't one"));
    }

    [Fact]
    public void NamesOfTheGameAndTheFileAreRefused()
    {
        var problems = ProblemsOf(
            "\"700\": { \"Name\": \"CreateNodeController\" }, \"701\": { \"Name\": \"NowMoveBackwards\" }, \"702\": { \"Name\": \"Else\" }, " +
            "\"703\": { \"Name\": \"Twice\" }, \"704\": { \"Name\": \"Twice\" }, \"705\": { \"Name\": \"state\" }, \"706\": { \"Name\": \"1st\" }, " +
            "\"707\": { \"Name\": \"MakeInert\" }, \"708\": { }",
            "\"700\": { \"Name\": \"Twice\" }, \"16\": { \"Name\": \"HitUnloadedZone\" }");

        var messages = Messages(problems);
        Assert.Contains("CreateNodeController is the name of command 645", messages);
        Assert.Contains("NowMoveBackwards is an old name of command 15 (NoOpNowMoveBackwards)", messages);
        Assert.Contains("Else is the name of condition 2", messages);
        Assert.Contains("Twice is command 703's name too", messages);
        Assert.Contains("The name of command 705 state is a word of the language", messages);
        Assert.Contains("The name of command 706 1st isn't an identifier", messages);
        Assert.Contains("The name of command 708 is missing", messages);
        // A deleted slot of the game's keeps its name while nothing takes it, the other deleted conditions' names stay taken
        Assert.Contains("MakeInert is the name of command 0", messages);
        Assert.Contains("HitUnloadedZone is the name of condition 15", messages);
        Assert.DoesNotContain(problems, problem => problem.Message.Contains("HitUnloadedZone") && problem.Message.Contains("16"));
        Assert.Equal(2, problems.Count(problem => problem.Message.Contains("Twice is command 703's name too")));
    }

    [Fact]
    public void WhatDoesntReadIsToldWhereItIs()
    {
        var broken = EngineAgentLab.Parse("{\n  \"CommandMap\": {\n    \"700\": { \"Name\": \"A\", }\n    \"701\": {}\n}");
        var problem = Assert.Single(broken.Problems);
        Assert.Equal(4, problem.Line);

        var additions = EngineAgentLab.Parse("""
            {
              "CommandMap": {
                "700": { "Name": "A", "OldNames": ["B"], "Argument": [] },
                "701": { "Name": 5, "Arguments": "single" }
              },
              "CommandSizes": [],
              "Conditions": { "700": { "Name": "C", "Deleted": true }, "x": {} }
            }
            """);
        var messages = additions.Problems.Select(read => (read.Line, read.Message)).ToList();
        Assert.Contains((3, "Command 700 has OldNames: an addition has no names from before"), messages);
        Assert.Contains(messages, read => read.Line == 3 && read.Message.StartsWith("Command 700 has Argument, which isn't one of"));
        Assert.Contains((4, "Name is text"), messages);
        Assert.Contains((4, "Arguments is a list of text"), messages);
        Assert.Contains(messages, read => read.Line == 6 && read.Message.StartsWith("The file has CommandSizes: a command's size is 0xC + 4"));
        Assert.Contains((7, "Condition 700 has Deleted: engine/agentlab.json only adds what the game has a class for"), messages);
        Assert.Contains((7, "A condition's key is its index, a number: x isn't one"), messages);
        Assert.NotEmpty(EngineAgentLab.Parse("[]").Problems);
        Assert.NotEmpty(EngineAgentLab.Parse("{} {}").Problems);
    }

    [Fact]
    public void ArgumentsAndFieldsAreChecked()
    {
        var messages = Messages(ProblemsOf(
            "\"700\": { \"Name\": \"A\", \"Arguments\": [\"single\", \"byte\"], \"ArgumentNames\": [\"x\", \"x\", \"y\"], \"Unread\": [5] }, " +
            "\"701\": { \"Name\": \"B\", \"Arguments\": [\"hex\", \"single\"], \"ArgumentFields\": { " +
            "\"0\": [ { \"Name\": \"a\", \"Bit\": 0, \"Width\": 8, \"Type\": \"int\" }, { \"Name\": \"b\", \"Bit\": 9, \"Width\": 2, \"Type\": \"bool\" } ], " +
            "\"1\": [ { \"Name\": \"c\", \"Bit\": 0, \"Width\": 32, \"Type\": \"int\" } ], \"4\": [] } }"));

        Assert.Contains("byte isn't an argument's type", messages);
        Assert.Contains("A has 3 argument names and 2 arguments", messages);
        Assert.Contains("A has two arguments named x", messages);
        Assert.Contains("Unread argument 5 isn't one of A's 2", messages);
        Assert.Contains("Field b starts at bit 9, after the fields before it it's bit 8", messages);
        Assert.Contains("Field b is a bool, of 1 bit", messages);
        Assert.Contains("Argument 0's fields cover 11 bits, they cover all 32", messages);
        Assert.Contains("Argument 1 is single: only an int32 or hex word is packed", messages);
        Assert.Contains("Fields of argument 4, which B doesn't have", messages);
    }

    // What a word, a field or a condition's parameter refers to (R1's three places)
    [Fact]
    public void ReferencesAreChecked()
    {
        var messages = Messages(ProblemsOf(
            "\"700\": { \"Name\": \"A\", \"Arguments\": [\"single\", \"hex\", \"int32\", \"int32\"], \"ArgumentNames\": [\"speed\", \"flags\", \"slot\", \"count\"], " +
            "\"Unread\": [3], " +
            "\"ArgumentFields\": { \"1\": [ { \"Name\": \"on\", \"Bit\": 0, \"Width\": 1, \"Type\": \"bool\", \"Reference\": { \"Kind\": \"object\" } }, " +
            "{ \"Name\": \"rest\", \"Bit\": 1, \"Width\": 31, \"Type\": \"int\", \"Reference\": { \"Kind\": \"planet\" } } ] }, " +
            "\"ArgumentReferences\": { \"0\": { \"Kind\": \"object\" }, \"1\": { \"Kind\": \"object\" }, \"2\": { \"Kind\": \"particle\", \"CountedBy\": \"nothing\" }, " +
            "\"3\": { \"Kind\": \"surface\", \"Whole\": true } } }, " +
            "\"701\": { \"Name\": \"B\", \"Arguments\": [\"int32\", \"int32\"], \"ArgumentNames\": [\"count\", \"slot\"], " +
            "\"ArgumentReferences\": { \"1\": { \"Kind\": \"object\", \"CountedBy\": \"count\" } } }",
            "\"700\": { \"Name\": \"C\", \"ParameterReference\": { \"Kind\": \"object\" } }, " +
            "\"701\": { \"Name\": \"D\", \"Parameter\": \"id\", \"ParameterReference\": { \"Kind\": \"object\", \"CountedBy\": \"id\" } }"));

        Assert.Contains("Field on is a bool: only an int field refers to something", messages);
        Assert.Contains("A reference names planet, not object, surface, particle or cutscene", messages);
        Assert.Contains("Argument 0 is single: only an int32 or hex word refers to something", messages);
        Assert.Contains("Argument 1 is packed: its fields refer to what they name (their Reference)", messages);
        Assert.Contains("CountedBy nothing names no parameter of A", messages);
        Assert.Contains("Argument 3 is unread: what the game never reads refers to nothing", messages);
        Assert.Contains("Only an object's ID is compared whole, not a surface's", messages);
        Assert.Contains("C reads no parameter (none is named), there's nothing to refer to anything", messages);
        Assert.Contains("A condition's parameter is one value, not a slot of a list (CountedBy)", messages);
        Assert.DoesNotContain("B", messages.Split('\n').Select(message => message.Split(' ')[0]));
    }

    // Where an addition makes an instance of the object (Spawns) is read and merged like the game's definitions have it, an object's alone
    [Fact]
    public void WhereAnAdditionMakesInstancesIsRead()
    {
        var merged = Merged("{ \"CommandMap\": { \"700\": { \"Name\": \"MakeRock\", \"Arguments\": [\"int32\"], \"ArgumentNames\": [\"rock\"], " +
                            "\"ArgumentReferences\": { \"0\": { \"Kind\": \"object\", \"Spawns\": true } } } } }");

        Assert.Empty(merged.Problems);
        Assert.True(merged.Definitions!.CommandMap["700"].GetReference(0).ToSpec().Spawns);
        Assert.Contains("Only an object is spawned, not a surface", Messages(ProblemsOf(
            "\"700\": { \"Name\": \"A\", \"Arguments\": [\"int32\"], \"ArgumentNames\": [\"floor\"], \"ArgumentReferences\": { \"0\": { \"Kind\": \"surface\", \"Spawns\": true } } }")));
    }

    [Fact]
    public void ACommandOfTheAdditionsCompilesInAPs2ScriptAndNotInAnXboxOne()
    {
        using var project = new ProjectWithAdditions();
        var ps2 = project.Graph(project.Project.Project.Ps2Package);
        var xbox = project.Graph(project.Project.Project.XboxPackage);

        var ps2Definitions = TT_Lab.Project.Project.GetActionDefinitionsFile(ps2);
        var xboxDefinitions = TT_Lab.Project.Project.GetActionDefinitionsFile(xbox);

        Assert.StartsWith("ActionDefinitionsPs2.lab#", ps2Definitions);
        Assert.Equal(ProjectAgentLab.GameXbox, xboxDefinitions);
        var checkedPs2 = AgentLabCompiler.Check(Script, ps2Definitions);
        Assert.False(checkedPs2.IsError, checkedPs2.Message);
        Assert.True(AgentLabCompiler.Check(Script, xboxDefinitions).IsError);
        // What builds compile with
        Assert.Equal(ps2Definitions, ((TT_Lab.Assets.Factory.PS2ItemFactory)project.Project.Project.CreateFactory(GamePlatform.PS2)).DefinitionsName);
        Assert.Equal(ProjectAgentLab.GameXbox, ((TT_Lab.Assets.Factory.PS2ItemFactory)project.Project.Project.CreateFactory(GamePlatform.Xbox)).DefinitionsName);
    }

    [Fact]
    public void WithoutEngineSourcesTheGamesDefinitionsAreUsed()
    {
        using var project = new TestProject();
        var ps2 = project.Add(new BehaviourGraph(), "COM_A", 0x1, project.Project.Ps2Package);
        var xbox = project.Add(new BehaviourGraph(), "COM_B", 0x3, project.Project.XboxPackage);

        Assert.Equal(ProjectAgentLab.GamePs2, TT_Lab.Project.Project.GetActionDefinitionsFile(ps2));
        Assert.Equal(ProjectAgentLab.GameXbox, TT_Lab.Project.Project.GetActionDefinitionsFile(xbox));
        Assert.Equal(ProjectAgentLab.GamePs2, TT_Lab.Project.Project.GetActionDefinitionsFile(null));
        Assert.Equal(string.Empty, project.Project.AgentLab.DefinitionsHash(GamePlatform.PS2));
    }

    [Fact]
    public async Task TheDefinitionsFollowTheFileAndItsProblemsAreToldOnce()
    {
        using var project = new ProjectWithAdditions();
        var agentLab = project.Project.Project.AgentLab;
        var first = agentLab.DefinitionsFor(GamePlatform.PS2);
        var changes = new ConcurrentQueue<string>();
        agentLab.DefinitionsChanged += () => changes.Enqueue(agentLab.DefinitionsFor(GamePlatform.PS2));
        Assert.Equal(EngineAgentLab.BuildKey(Merged(Additions).Definitions!), agentLab.DefinitionsHash(GamePlatform.PS2));
        Assert.Equal(EngineAgentLab.KeyOf(first), agentLab.DefinitionsHash(GamePlatform.PS2));
        Assert.Equal(12, agentLab.DefinitionsHash(GamePlatform.PS2).Length);
        Assert.Equal(string.Empty, agentLab.DefinitionsHash(GamePlatform.Xbox));

        // A new command: other definitions, told by the watcher
        File.WriteAllText(project.AdditionsPath, Additions.Replace("\"Conditions\": {", "\"Conditions\": {\n    \"702\": { \"Name\": \"IsOnMars\" },"));
        await WaitUntilAsync(() => !changes.IsEmpty);
        var second = agentLab.DefinitionsFor(GamePlatform.PS2);
        Assert.NotEqual(first, second);
        Assert.Equal(second, changes.Last());
        Assert.False(AgentLabCompiler.Check(Script.Replace("IsOnTheMoon(3)", "IsOnMars()"), second).IsError);

        // Problems: the game's definitions, the problems told once for the text, each located in the file
        var entries = new ConcurrentQueue<(string Line, Log.LogType Type, Log.SourceLocation? Location)>();
        void Listen(string line, Log.LogType type, Log.SourceLocation? location) => entries.Enqueue((line, type, location));
        Log.EntryWritten += Listen;
        try
        {
            File.WriteAllText(project.AdditionsPath, "{\n  \"CommandMap\": {\n    \"645\": { \"Name\": \"TakeOver\" }\n  }\n}\n");
            await WaitUntilAsync(() => changes.Count == 2);
            Assert.Equal(ProjectAgentLab.GamePs2, agentLab.DefinitionsFor(GamePlatform.PS2));
            var located = Assert.Single(entries, entry => entry.Location?.File == project.AdditionsPath);
            Assert.Equal(Log.LogType.Error, located.Type);
            Assert.Matches("engine/agentlab.json:3:[0-9]+: error: Index 645 is CreateNodeController's$", located.Line);
            Assert.Equal(3, located.Location!.Value.Line);
            Assert.Contains(entries, entry => entry.Line.Contains("engine/agentlab.json has a problem, the PS2 version's scripts are checked and built with the game's"));
            Assert.Contains("Undefined condition call IsOnTheMoon", AgentLabCompiler.Check(Script, agentLab.DefinitionsFor(GamePlatform.PS2)).Message);

            // The same text again isn't told again
            File.SetLastWriteTimeUtc(project.AdditionsPath, DateTime.UtcNow.AddMinutes(1));
            Assert.Equal(ProjectAgentLab.GamePs2, agentLab.DefinitionsFor(GamePlatform.PS2));
            Assert.Equal(1, entries.Count(entry => entry.Location?.File == project.AdditionsPath));
        }
        finally
        {
            Log.EntryWritten -= Listen;
        }

        File.WriteAllText(project.AdditionsPath, Additions);
        await WaitUntilAsync(() => changes.Count == 3);
        Assert.Equal(first, agentLab.DefinitionsFor(GamePlatform.PS2));
        File.Delete(project.AdditionsPath);
        await WaitUntilAsync(() => changes.Count == 4);
        Assert.Equal(ProjectAgentLab.GamePs2, changes.Last());
    }

    // The build cache's key goes by what scripts compile to: a command's or condition's description changed (the engine check built every PS2
    // chunk again for one) gives other definitions of the same key, a name, an argument's type, a field's or a reference's other
    [Fact]
    public void TheBuildKeyGoesByWhatScriptsCompileTo()
    {
        string KeyOf(string json) => EngineAgentLab.BuildKey(Merged(json).Definitions!);
        var gameDescription = Game.CommandMap["1"].Description;
        var key = KeyOf(Additions);

        Assert.Matches("^[0-9a-f]{12}$", key);
        var described = Additions.Replace("Spawns moon rocks", "Spawns rocks of the moon").Replace("area: the moon's area", "area: where on the moon");
        Assert.Equal(key, KeyOf(described));
        Assert.NotEqual(EngineAgentLab.Register(Merged(Additions).Definitions!), EngineAgentLab.Register(Merged(described).Definitions!));
        Assert.NotEqual(key, KeyOf(Additions.Replace("SetMoonGravity", "SetLunarGravity")));
        Assert.NotEqual(key, KeyOf(Additions.Replace("[\"single\", \"hex\", \"int32\"]", "[\"int32\", \"hex\", \"int32\"]")));
        Assert.NotEqual(key, KeyOf(Additions.Replace("\"Name\": \"kind\", \"Bit\": 1, \"Width\": 3, \"Type\": \"int\"", "\"Name\": \"kind\", \"Bit\": 1, \"Width\": 3, \"Type\": \"sint\"")));
        Assert.NotEqual(key, KeyOf(Additions.Replace("{ \"Kind\": \"particle\", \"None\": \"0xFFFF\" }", "{ \"Kind\": \"particle\" }")));
        Assert.NotEqual(key, KeyOf(Additions.Replace("\"Name\": \"IsOnTheMoon\", \"Parameter\": \"area\", ", "\"Name\": \"IsOnTheMoon\", ")));
        // Registered, the definitions' name has the key; the game's own have none, and the game's entries keep their descriptions
        Assert.Equal(key, EngineAgentLab.KeyOf(EngineAgentLab.Register(Merged(described).Definitions!)));
        Assert.Equal(string.Empty, EngineAgentLab.KeyOf(ProjectAgentLab.GamePs2));
        Assert.False(string.IsNullOrEmpty(gameDescription));
        Assert.Equal(gameDescription, Game.CommandMap["1"].Description);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "It never happened");
            await Task.Delay(20);
        }
    }

    // A project whose engine folder has the additions (only agentlab.json: the definitions don't need the engine's tree)
    private sealed class ProjectWithAdditions : IDisposable
    {
        public ProjectWithAdditions()
        {
            Project = new TestProject();
            Directory.CreateDirectory(Path.GetDirectoryName(AdditionsPath)!);
            File.WriteAllText(AdditionsPath, Additions);
        }

        public TestProject Project { get; }

        public string AdditionsPath => Path.Combine(Project.Project.ProjectPath, EngineFolder.FolderName, EngineFolder.AgentLabFile);

        public BehaviourGraph Graph(Package package) => Project.Add(new BehaviourGraph(), $"COM_{package.Name.Replace(' ', '_')}", 0x1, package);

        // The project's definitions stop watching the file once its manager closes it, which tests don't
        public void Dispose()
        {
            Project.Project.AgentLab.Dispose();
            Project.Dispose();
        }
    }
}
