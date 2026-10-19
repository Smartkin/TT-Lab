using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using CompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Compiler.DefaultGraphResolver;
using DecompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Decompiler.DefaultGraphResolver;
using Kind = Twinsanity.AgentLab.AgentLabReferenceKind;

namespace TT_Lab.Tests.TwinTech;

// How the decompiler writes the references of commands, conditions and states (the references design's section 3, R3): a field holding
// what's left out of it left out, none and any, a number where no name compiles back to the value, else the name the resolver gives by the
// one writing rule, the number when it gives none (the resolver keeps the warning). What it writes compiles back to the same bytes
public class AgentLabReferenceDecompileTests
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    // What has a name: names, names that aren't identifiers or are reserved words, and URIs
    private static readonly (Kind Kind, long Value, string Name, string? Uri)[] Named =
    [
        (Kind.Object, 12, "CRATE_1", null),
        (Kind.Object, 13, "a crate", null),
        (Kind.Object, 14, "say \"hi\"", null),
        (Kind.Object, 15, "state", null),
        (Kind.Object, 16, "none", null),
        (Kind.Object, 17, "any", null),
        (Kind.Object, 18, "CRATE_18", "res://PS2/GameObject/CRATE_18"),
        (Kind.Object, 0, "CRASH", null),
        // an object of an ID past 15 bits, which the game takes for another's: never asked for
        (Kind.Object, 0x8005, "PAST", null),
        (Kind.CollisionSurface, 4, "SURF_DEFAULT_4", null),
        (Kind.ParticleSystem, 9, "CRATE_BREAK", null),
        (Kind.Behaviour, 7, "COM_CHILD", null),
        (Kind.Behaviour, 9, "COM_OTHER", "res://Global PS2/BehaviourGraph/COM_OTHER"),
        (Kind.Behaviour, 3, "none", null)
    ];

    // The names written, a URI for what has one
    private static TableReferenceNames Names()
    {
        var names = new TableReferenceNames();
        foreach (var (kind, value, name, uri) in Named)
        {
            names.Add(kind, value, uri ?? name);
        }

        return names;
    }

    // What the names and URIs compile to
    private static TableReferenceResolver Table()
    {
        var table = new TableReferenceResolver();
        foreach (var (kind, value, name, uri) in Named)
        {
            table.Add(kind, name, value, uri);
        }

        return table;
    }

    private static AgentLabCompiler.CompilerOptions Options(IReferenceResolver? references = null)
    {
        var graphs = new CompilerGraphResolver();
        graphs.AddNewGraphRef("TEST", 12);
        return new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), CommandsSequence = new PS2CommandsSequenceDesc(), State = new PS2StateDesc(),
            StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(), ActionDefinitionsFile = Definitions, Resolver = new DefaultCompilerResolver(graphs, references)
        };
    }

    private static ITwinBehaviourCommandPack Pack(string commands, IReferenceResolver? references = null)
    {
        var result = AgentLabCompiler.CompileCommands(commands, Options(references));
        Assert.False(result.CompilerStatus.IsError, $"{result.CompilerStatus.Message}\n{commands}");
        return result.Get<ITwinBehaviourCommandPack>();
    }

    private static byte[] Bytes(ITwinBehaviourCommandPack pack)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        pack.Write(writer);
        return stream.ToArray();
    }

    private static byte[] Bytes(ITwinItem item)
    {
        item.Compile();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        return stream.ToArray();
    }

    // The commands, written as numbers, decompiled with the names; their text compiles back through the names' table to the same words
    private static string RoundTrip(string commands, TableReferenceNames names)
    {
        var pack = Pack(commands);
        var text = AgentLabDecompiler.Decompile(pack, names).ReplaceLineEndings("\n");
        Assert.Equal(Bytes(pack), Bytes(Pack(text, Table())));
        return text;
    }

    // The behaviour, written as numbers, read from its bytes like the game's (which numbers its states) and decompiled with the names; its
    // text compiles back through the names' table to the same graph
    private static string GraphRoundTrip(string script, TableReferenceNames names)
    {
        var result = AgentLabCompiler.Compile(script, Options());
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var bytes = Bytes(result.Get<ITwinBehaviourGraph>());
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);

        var text = AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(null, null), names)).ReplaceLineEndings("\n");

        var again = AgentLabCompiler.Compile(text, Options(Table()));
        Assert.False(again.CompilerStatus.IsError, $"{again.CompilerStatus.Message}\n{text}");
        Assert.Equal(bytes, Bytes(again.Get<ITwinBehaviourGraph>()));
        return text;
    }

    private static string Message(string flags) => $"SendUserMessage({{message = 3}}, {{{flags}}}, 0, 0);";

    // AddTrail's 26 parameters, the surface a whole word and the system a field
    private static string Trail(string surface, string systemAndSounds = "{}") =>
        $"AddTrail({{}}, {{}}, {surface}, {systemAndSounds}, {{}}, {{}}, {{}}, {{}}, {{}}, " + string.Join(", ", Enumerable.Repeat("0.0", 17)) + ");";

    // RequestFocus: its listed objects are counted by the target's objectCount
    private static string Focus(string listed1, string target, string listed2 = "") =>
        $"RequestFocus(0.0, 0.0, 0.0, 0.0, {{{listed1}}}, {{{listed2}}}, {{}}, {{{target}}}, {{}}, 0, 0.0);";

    // SetSkateControllerIds: its particle systems are counted by the counts' ids
    private static string Skate(string ids1, string ids2, int count) =>
        $"SetSkateControllerIds({{{ids1}}}, {{{ids2}}}, {{}}, {{}}, {{}}, {{}}, " + string.Join(", ", Enumerable.Repeat("{}", 16)) + $", {{ids = {count}}});";

    [Theory]
    [InlineData(12, "CRATE_1")]
    [InlineData(13, "\"a crate\"")]
    [InlineData(14, "'say \"hi\"'")]
    [InlineData(15, "\"state\"")]
    [InlineData(16, "\"none\"")]
    [InlineData(17, "\"any\"")]
    [InlineData(18, "\"res://PS2/GameObject/CRATE_18\"")]
    [InlineData(0, "CRASH")]
    public void NamesAreWrittenByTheWritingRule(int id, string written)
    {
        var names = Names();

        Assert.Equal(Message($"object = {written}") + "\n", RoundTrip(Message($"object = {id}"), names));
        Assert.Empty(names.Unresolved);
    }

    // Every place a reference is written: a packed field, a whole word, a condition's parameter, a state's child
    [Fact]
    public void EveryPlaceWritesItsName()
    {
        var names = Names();

        Assert.Equal("SetSurface({surface = SURF_DEFAULT_4});\n", RoundTrip("SetSurface({surface = 4});", names));
        Assert.StartsWith("DoParticle({system = CRATE_BREAK}, {}, ", RoundTrip("DoParticle({system = 9}, {}, 0.0, 0.0, 0.0, 0.0);", names));
        Assert.Contains("{}, {}, SURF_DEFAULT_4, {system = CRATE_BREAK}, {}, ", RoundTrip(Trail("4", "{system = 9}"), names));
        var graph = GraphRoundTrip("behaviour TEST {\n   state S(7) {\n      if FocusActorEquals(12) > 0.5 {\n      }\n      if AgentRef2ActorEquals(13) < 0.5 {\n      }\n   }\n}\n", names);
        Assert.Contains("   state State_0(COM_CHILD) {\n      if FocusActorEquals(CRATE_1) > 0.5 {\n      }\n      if AgentRef2ActorEquals(\"a crate\") < 0.5 {\n", graph);
        Assert.Empty(names.Unresolved);
    }

    // A value nothing has is its number, and the names keep it (TT Lab's warn of it)
    [Fact]
    public void AValueNothingNamesIsItsNumberTheNamesKeep()
    {
        var names = Names();

        Assert.Equal(Message("object = 19") + "\n", RoundTrip(Message("object = 19"), names));
        Assert.Equal("SetSurface({surface = 7});\n", RoundTrip("SetSurface({surface = 7});", names));
        var graph = GraphRoundTrip("behaviour TEST {\n   state S(21) {\n      if FocusActorEquals(20) > 0.5 {\n      }\n   }\n}\n", names);
        Assert.Contains("   state State_0(21) {\n      if FocusActorEquals(20) > 0.5 {\n", graph);
        Assert.Equal([(Kind.Object, 19L), (Kind.CollisionSurface, 7L), (Kind.Behaviour, 21L), (Kind.Object, 20L)], names.Unresolved);
        // without names every reference is its number
        Assert.Equal(Message("object = 12") + "\n", AgentLabDecompiler.Decompile(Pack(Message("object = 12"))).ReplaceLineEndings("\n"));
    }

    // An object's ID with bit 15 in a masked field, or past 15 bits in a whole one: no name compiles to it (the game masks the ID, the compiler
    // refuses an object past 0x7FFF), so it's the number and nothing is asked: not of a value nothing names, which the names would keep
    // (retail's 0xFFFF of SpawnResidentAgent), and a name it has isn't written
    [Fact]
    public void AValueNoNameCompilesBackToIsItsNumber()
    {
        var names = Names();

        Assert.Contains(", {id = 65535}, {}, {});", RoundTrip("SpawnResidentAgent(0.0, 0.0, 0.0, 0.0, 0, {id = 65535}, {}, {});", names));
        Assert.Contains(", {id = 32773}, {}, {});", RoundTrip("SpawnResidentAgent(0.0, 0.0, 0.0, 0.0, 0, {id = 32773}, {}, {});", names));
        Assert.Contains("{listedObjects0 = 32774, listedObjects1 = CRATE_1}", RoundTrip(Focus("listedObjects0 = 32774, listedObjects1 = 12", "objectCount = 2"), names));
        Assert.Contains("{listedObjects0 = 32773, listedObjects1 = CRATE_1}", RoundTrip(Focus("listedObjects0 = 32773, listedObjects1 = 12", "objectCount = 2"), names));
        Assert.Empty(names.Unresolved);
    }

    // A state's halfword below -1 is no behaviour's: its number, asked of nobody
    [Fact]
    public void ANegativeChildIsItsNumber()
    {
        var graph = new PS2BehaviourGraph { Name = "TEST" };
        graph.SetID(12);
        graph.ScriptStates = [new PS2BehaviourState { BehaviourIndexOrSlot = -2 }];
        var bytes = Bytes(graph);
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        var names = Names();

        Assert.Contains("state State_0(-2) {", AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(null, null), names)));
        Assert.Empty(names.Unresolved);
    }

    // A field holding what a script leaving it out compiles to is left out: its none, else its any, else 0; asked of nobody
    [Fact]
    public void FieldsHoldingWhatsLeftOutAreLeftOut()
    {
        var names = Names();

        Assert.Equal(Message("") + "\n", RoundTrip(Message("object = 255"), names));
        Assert.EndsWith(", {});\n", RoundTrip("BroadcastUserMessage({message = 1}, 2.0, 0.0, 0.0, 0.0, 0.0, {id = 65535});", names));
        Assert.Equal("ModifyCounter({counter = 2}, 1, {});\n", RoundTrip("ModifyCounter({counter = 2}, 1, {id = 65535});", names));
        Assert.Contains("0.0, {space = 1}, {}, ", RoundTrip("AttachSpring(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, {space = 1, object = 65535}, {}, 1.0, 1.0, 1.0);", names));
        Assert.Equal("CreateCrateContents({}, {least = 1});\n", RoundTrip("CreateCrateContents({first = 65535, second = 65535}, {least = 1});", names));
        Assert.Equal("BecomeSticky(1, 2.0, {}, 3);\n", RoundTrip("BecomeSticky(1, 2.0, {object = 0}, 3);", names));
        Assert.Equal("AddToLinkedCounter({index = 2}, {}, 1);\n", RoundTrip("AddToLinkedCounter({object = 65535, index = 2}, {}, 1);", names));
        Assert.Equal("RunSlotBehaviourOnLinked({designator = 4}, {slot = 9});\n", RoundTrip("RunSlotBehaviourOnLinked({designator = 4, objectId = 255}, {slot = 9});", names));
        Assert.Contains("{}, {}, SURF_DEFAULT_4, {}, {}, ", RoundTrip(Trail("4", "{system = 65535}"), names));
        Assert.Empty(names.Unresolved);
        // a reference field at 0 whose left-out value isn't 0 is written
        Assert.Equal(Message("object = CRASH") + "\n", RoundTrip(Message("object = 0"), names));
        Assert.Equal("CreateCrateContents({second = CRASH}, {});\n", RoundTrip("CreateCrateContents({first = 65535, second = 0}, {});", names));
    }

    // none and any where the game reads nothing or every one, asked of nobody; a whole word is always written, so its special value is
    [Fact]
    public void SpecialValuesAreNoneAndAny()
    {
        var names = Names();

        Assert.Contains("{}, {}, any, {system = CRATE_BREAK}, ", RoundTrip(Trail("-1", "{system = 9}"), names));
        Assert.Contains("{}, {}, any, {}, ", RoundTrip(Trail("any"), names));
        // a negative word is no surface's, its number; a word the lexer reads no decimal of is written in hex
        Assert.Contains("{}, {}, -5, {}, ", RoundTrip(Trail("-5"), names));
        Assert.Contains("{}, {}, 0x80000000, {}, ", RoundTrip(Trail("0x80000000"), names));
        Assert.Empty(names.Unresolved);
        // a name of the special value isn't written either
        Assert.Contains("{}, {}, any, {}, ", RoundTrip(Trail("-1"), Names().Add(Kind.CollisionSurface, -1, "EVERY_SURFACE")));
    }

    // The values the decompiler asks the names of, and writes by them, are the ones a name compiles back to, the compiler's rule
    // (AgentLabReferenceSlot), at the edges: an object's 15 bits in a masked and a whole field, the special values, a particle system's and a
    // surface's 16 bits, a whole word, a condition's parameter and a state's child. A field holding its left-out value is left out, and
    // negative words are numbers whatever compiles: nothing has a negative value; both asked of nobody
    [Theory]
    [InlineData("SendUserMessage({{message = 3}}, {{object = {0}}}, 0, 0);", Kind.Object, 0xFFL, new long[] { 0, 1, 0xFE, 0xFF, 0x100, 0x7FFF, 0x8000, 0x80FF, 0xFFFF })]
    [InlineData("AddToLinkedCounter({{object = {0}, index = 2}}, {{}}, 1);", Kind.Object, 0xFFFFL, new long[] { 0, 0x7FFF, 0x8000, 0xFFFE, 0xFFFF })]
    [InlineData("SpawnResidentAgent(0.0, 0.0, 0.0, 0.0, 0, {{id = {0}}}, {{}}, {{}});", Kind.Object, 0L, new long[] { 0, 1, 0x7FFF, 0x8000, 0xFFFF })]
    [InlineData("BecomeSticky(1, 2.0, {{object = {0}}}, 3);", Kind.Object, 0L, new long[] { 0, 1, 0x7FFF, 0x8000 })]
    [InlineData("DoParticle({{system = {0}}}, {{}}, 0.0, 0.0, 0.0, 0.0);", Kind.ParticleSystem, 0L, new long[] { 0, 1, 0x7FFF, 0x8000, 0xFFFE, 0xFFFF })]
    [InlineData("SetSurface({{surface = {0}}});", Kind.CollisionSurface, 0L, new long[] { 0, 1, 0x7FFF, 0x8000, 0xFFFF })]
    [InlineData("AddTrail({{}}, {{}}, {0}, {{}}, {{}}, {{}}, {{}}, {{}}, {{}}, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0);",
        Kind.CollisionSurface, null, new long[] { 0, 0x7FFF, 0x8000, 0x7FFFFFFF, -1, -5, int.MinValue })]
    [InlineData("behaviour TEST {{\n   state S() {{\n      if FocusActorEquals({0}) > 0.5 {{\n      }}\n   }}\n}}\n", Kind.Object, null, new long[] { 0, 1, 0x7FFE, 0x7FFF })]
    [InlineData("behaviour TEST {{\n   state S({0}) {{\n   }}\n}}\n", Kind.Behaviour, null, new long[] { 0, 1, 0x7FFE, 0x7FFF })]
    public void TheValuesWrittenByNameAreTheOnesANameCompilesTo(string place, Kind kind, long? leftOut, long[] values)
    {
        var graph = place.StartsWith("behaviour", StringComparison.Ordinal);
        foreach (var value in values)
        {
            var numberScript = string.Format(place, AgentLabFormat.ReferenceNumber(value));
            var number = Compiled(numberScript, graph, null);
            Assert.True(number != null, $"{numberScript} doesn't compile");
            var asked = new TableReferenceNames();
            Decompiled(numberScript, number!, graph, asked);
            var text = Decompiled(numberScript, number!, graph, new TableReferenceNames().Add(kind, value, "REF"));
            var written = text.Contains("REF", StringComparison.Ordinal);
            var byName = Compiled(string.Format(place, "REF"), graph, new TableReferenceResolver().Add(kind, "REF", value));
            var nameCompiles = byName != null && byName.SequenceEqual(number!);

            var why = $"{value} (0x{value:X}): asked {asked.Unresolved.Count > 0}, written by name {written}, a name compiles to it {nameCompiles}\n{text}";
            Assert.True(asked.Unresolved.Count > 0 == written, why);
            Assert.True(value < 0 || value == leftOut ? !written : written == nameCompiles, why);
        }
    }

    // The script's commands or graph decompiled from what it compiles to with the names
    private static string Decompiled(string script, byte[] bytes, bool graph, TableReferenceNames names)
    {
        return graph ? GraphText(bytes, names) : AgentLabDecompiler.Decompile(Pack(script), names);
    }

    // The bytes of the commands or the graph, null when they don't compile
    private static byte[]? Compiled(string script, bool graph, IReferenceResolver? references)
    {
        if (!graph)
        {
            var commands = AgentLabCompiler.CompileCommands(script, Options(references));
            return commands.CompilerStatus.IsError ? null : Bytes(commands.Get<ITwinBehaviourCommandPack>());
        }

        var result = AgentLabCompiler.Compile(script, Options(references));
        return result.CompilerStatus.IsError ? null : Bytes(result.Get<ITwinBehaviourGraph>());
    }

    // A graph's bytes read like the game's (which numbers its states) and decompiled with the names
    private static string GraphText(byte[] bytes, TableReferenceNames names)
    {
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        return AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(null, null), names));
    }

    // A slot of a list past its count is a leftover the game never reads: a plain number nobody is asked about, left out like any field
    // when it holds what's left out
    [Fact]
    public void SlotsPastTheirListsCountArePlainNumbers()
    {
        var names = Names();

        Assert.Contains("{listedObjects0 = CRATE_1, listedObjects1 = 12}, {listedObjects2 = 9}, ",
            RoundTrip(Focus("listedObjects0 = 12, listedObjects1 = 12", "objectCount = 1", "listedObjects2 = 9"), names));
        Assert.Contains("SetSkateControllerIds({ids0 = CRATE_BREAK, ids1 = 8}, {ids2 = 9}, {}, ", RoundTrip(Skate("ids0 = 9, ids1 = 8", "ids2 = 9, ids3 = 65535", 2), names));
        Assert.Equal([(Kind.ParticleSystem, 8L)], names.Unresolved);
    }

    // A state's child: its name or URI, its number when nothing names it, nothing for none and for a state running an object's slot
    [Fact]
    public void ChildrenAreTheirNamesOrTheirNumbers()
    {
        var names = Names();

        var text = GraphRoundTrip("behaviour TEST {\n   state A(7) {\n   }\n   state B(9) {\n   }\n   state C(12) {\n   }\n   state D(3) {\n   }\n" +
                                  "   state E() {\n   }\n   [UseObjectSlot(OnTouch)]\n   state F() {\n   }\n}\n", names);

        Assert.Equal(["state State_0(COM_CHILD) {", "state State_1(\"res://Global PS2/BehaviourGraph/COM_OTHER\") {", "state State_2(12) {", "state State_3(\"none\") {",
            "state State_4() {", "state State_5() {"], text.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("state ")));
        Assert.Equal([(Kind.Behaviour, 12L)], names.Unresolved);
    }

    // Packs and libraries take the names themselves or a graph resolver's
    [Fact]
    public void PacksAndLibrariesTakeTheNamesOrAGraphResolversNames()
    {
        var pack = Pack(Message("object = 12"));
        var direct = AgentLabDecompiler.Decompile(pack, Names());

        Assert.Equal(Message("object = CRATE_1"), direct.Trim());
        Assert.Equal(direct, AgentLabDecompiler.Decompile(pack, new DecompilerGraphResolver(new DefaultStarterResolver(null, null), Names())));

        var library = AgentLabCompiler.Compile($"[GlobalIndex(3)]\n[InstanceType(Pickup)]\nlibrary LIB {{\n   behaviour PUP_STATE_IDLE {{\n      {Message("object = 12")}\n   }}\n   {Message("object = 13")}\n}}\n", Options());
        Assert.False(library.CompilerStatus.IsError, library.CompilerStatus.Message);
        var sequence = (PS2BehaviourCommandsSequence)library.Get<ITwinBehaviourCommandsSequence>();
        var text = AgentLabDecompiler.Decompile(sequence, Names());
        Assert.Contains(Message("object = CRATE_1"), text);
        Assert.Contains(Message("object = \"a crate\""), text);
        Assert.Equal(text, AgentLabDecompiler.Decompile(sequence, new DecompilerGraphResolver(null!, Names())));
        var again = AgentLabCompiler.Compile(text, Options(Table()));
        Assert.False(again.CompilerStatus.IsError, again.CompilerStatus.Message);
        var copy = (PS2BehaviourCommandsSequence)again.Get<ITwinBehaviourCommandsSequence>();
        copy.SetID(sequence.GetID());
        Assert.Equal(Bytes(sequence), Bytes(copy));
    }

    // The rule for one value, AgentLabFormat's, which the decompiler and the formatter both write by
    [Fact]
    public void TheRuleWritesSpecialValuesNamesAndNumbers()
    {
        var spec = new AgentLabReferenceSpec(Kind.Object, none: 0xFF, any: 0xFFFF);

        Assert.Equal(["none", "any", "CRATE_1", "12", "\"a crate\"", "32773", "12"],
            new (long Value, string? Name)[] { (0xFF, "TOKEN"), (0xFFFF, "ALL"), (12, "CRATE_1"), (12, null), (13, "a crate"), (0x8005, "PAST"), (12, "a\"b'c") }
                .Select(value => AgentLabFormat.ReferenceValue(spec, value.Value, value.Name)));
        // the special values compare as the word's 32 bits, a negative value is its number
        var word = new AgentLabReferenceSpec(Kind.CollisionSurface, any: -1);
        Assert.Equal(["any", "any", "-5", "SURF"], new (long Value, string? Name)[] { (-1, null), (0xFFFFFFFF, "X"), (-5, "NEGATIVE"), (5, "SURF") }
            .Select(value => AgentLabFormat.ReferenceValue(word, value.Value, value.Name)));
        Assert.Equal([true, false, false, false, false], new long[] { 0x7FFF, 0x8000, -1, 0xFF, 0xFFFF }.Select(value => AgentLabFormat.IsNamed(spec, value)));
        Assert.True(AgentLabFormat.IsNamed(new AgentLabReferenceSpec(Kind.ParticleSystem), 0xFFFF));
        Assert.False(AgentLabFormat.IsNamed(new AgentLabReferenceSpec(Kind.Behaviour), 0x8000));
        Assert.Equal(["0", "-1", "2147483647", "-2147483647", "0x80000000", "0x80000000", "0xCDCDCDCD"],
            new[] { 0L, -1, int.MaxValue, -int.MaxValue, int.MinValue, 0x80000000, 0xCDCDCDCD }.Select(AgentLabFormat.ReferenceNumber));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentLabFormat.ReferenceNumber(1L << 32));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentLabFormat.ReferenceNumber(int.MinValue - 1L));
        Assert.Throws<ArgumentNullException>(() => AgentLabFormat.ReferenceValue(null!, 1, "X"));
    }
}
