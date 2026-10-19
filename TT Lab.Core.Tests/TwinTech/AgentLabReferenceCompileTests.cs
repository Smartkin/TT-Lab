using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using Kind = Twinsanity.AgentLab.AgentLabReferenceKind;

namespace TT_Lab.Tests.TwinTech;

// What the references of commands, conditions and states compile to, and what the check, the commands' check and the diagnosis tell of
// them (the references design's section 3, R2)
public class AgentLabReferenceCompileTests
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    private static readonly TableReferenceResolver Table = new TableReferenceResolver()
        .Add(Kind.Object, "CRATE", 5, "res://PS2/GameObject/CRATE")
        .Add(Kind.Object, "a crate", 6)
        .Add(Kind.Object, "CRASH", 0)
        .Add(Kind.Object, "TOKEN", 0xFF)
        .Add(Kind.Object, "HIGH", 0x7FFF)
        .Add(Kind.Object, "PAST", 0x8001)
        .Add(Kind.Object, "TWICE", 7, "res://PS2/GameObject/TWICE")
        .Add(Kind.Object, "TWICE", 8, "res://Global PS2/GameObject/TWICE")
        .Add(Kind.Object, "none", 9)
        .Add(Kind.CollisionSurface, "SURF_ICE", 3, "res://Global PS2/CollisionSurface/SURF_ICE")
        .Add(Kind.ParticleSystem, "SPARKS", 12)
        .Add(Kind.ParticleSystem, "TOO_FAR", 70000)
        .Add(Kind.Behaviour, "COM_CHILD", 7, "res://PS2/BehaviourGraph/COM_CHILD");

    // The other version's objects by URI, and out of scope ones that are found with a warning
    private sealed class VersionedResolver : IReferenceResolver
    {
        public AgentLabReferenceLookup Lookup(Kind kind, string text, bool isName)
        {
            if (!isName && text.StartsWith("res://XBOX/"))
            {
                return AgentLabReferenceLookup.NotFound($"{text} is an object of the Xbox version, this script is the PS2's");
            }

            if (!isName && text.StartsWith("res://Elsewhere/"))
            {
                return AgentLabReferenceLookup.Found(11, $"{text} is outside of the script's package and the packages it depends on");
            }

            return Table.Lookup(kind, text, isName);
        }

        public string? CheckNumber(Kind kind, long value) => Table.CheckNumber(kind, value);
    }

    private static AgentLabCompiler.CompilerOptions Options(IReferenceResolver? references = null)
    {
        var graphs = new DefaultGraphResolver();
        graphs.AddNewGraphRef("TEST", 12);
        return new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), CommandsSequence = new PS2CommandsSequenceDesc(), State = new PS2StateDesc(),
            StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(), ActionDefinitionsFile = Definitions, Resolver = new DefaultCompilerResolver(graphs, references ?? Table)
        };
    }

    private static List<uint> Words(string command, IReferenceResolver? references = null)
    {
        var result = AgentLabCompiler.CompileCommands(command, Options(references));
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        return result.Get<ITwinBehaviourCommandPack>().Commands[0].Arguments;
    }

    // The error a script's compile, its check and its diagnosis give alike, at the text of the script it names: a behaviour's or a
    // library's, or commands' like an object's pack
    private static string Refused(string script, string at, IReferenceResolver? references = null)
    {
        references ??= Table;
        var isBehaviour = script.StartsWith("behaviour") || script.StartsWith("[");
        var compiled = (isBehaviour ? AgentLabCompiler.Compile(script, Options(references)) : AgentLabCompiler.CompileCommands(script, Options(references))).CompilerStatus;
        var check = isBehaviour ? AgentLabCompiler.Check(script, Definitions, references) : AgentLabCompiler.CheckCommands(script, Definitions, references);
        var diagnosis = isBehaviour ? AgentLabCompiler.Diagnose(script, Definitions, references) : AgentLabCompiler.DiagnoseCommands(script, Definitions, references);

        Assert.True(compiled.IsError, script);
        Assert.Equal((check.Line, check.Column, check.Message), (compiled.Line, compiled.Column, compiled.Message));
        var error = Assert.Single(diagnosis.Errors);
        Assert.Equal(AgentLabDiagnosticSeverity.Error, error.Severity);
        Assert.Equal(check.Message, error.ToString());
        Assert.Equal(at, script.Substring(error.Offset, error.Length));
        return error.Message;
    }

    private static long Field(string command, int argument, string field, IReadOnlyList<uint> words)
    {
        var definition = PS2BehaviourGraph.GetAgentLabDefs().CommandMap.Values.Single(candidate => candidate.Name == command);
        return definition.GetFields(argument).Single(candidate => candidate.Name == field).Get(words[argument]);
    }

    private static string Message(string flags) => $"SendUserMessage({{message = 3}}, {{{flags}}}, 0, 0);";

    // AddTrail's 26 parameters, the surface a whole word and the system a field
    private static string Trail(string surface, string systemAndSounds = "{}") =>
        $"AddTrail({{}}, {{}}, {surface}, {systemAndSounds}, {{}}, {{}}, {{}}, {{}}, {{}}, " + string.Join(", ", Enumerable.Repeat("0", 17)) + ");";

    private static string Behaviour(string child, string condition = "Random()") =>
        $"behaviour TEST {{\n   state S({child}) {{\n      if {condition} > 0.5 {{\n      }}\n   }}\n}}\n";

    private static ITwinBehaviourGraph Graph(string script, IReferenceResolver? references = null)
    {
        var result = AgentLabCompiler.Compile(script, Options(references));
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        return result.Get<ITwinBehaviourGraph>();
    }

    [Theory]
    [InlineData("CRATE", 5)]
    [InlineData("\"a crate\"", 6)]
    [InlineData("'a crate'", 6)]
    [InlineData("\"res://PS2/GameObject/CRATE\"", 5)]
    [InlineData("12", 12)]
    [InlineData("0x1F", 0x1F)]
    [InlineData("none", 0xFF)]
    [InlineData("\"none\"", 9)]
    [InlineData("HIGH", 0x7FFF)]
    public void FieldsTakeEveryForm(string reference, long value)
    {
        var words = Words(Message($"object = {reference}, byIndex = true"));

        Assert.Equal(value, Field("SendUserMessage", 1, "object", words));
        Assert.Equal(1, Field("SendUserMessage", 1, "byIndex", words));
        // the bits the game never reads are the filler's as ever
        Assert.Equal(AgentLabDefs.Filler & 0x00E00000u, words[1] & 0x00E00000u);
    }

    [Theory]
    [InlineData("SURF_ICE", 3u)]
    [InlineData("\"res://Global PS2/CollisionSurface/SURF_ICE\"", 3u)]
    [InlineData("any", 0xFFFFFFFFu)]
    [InlineData("-1", 0xFFFFFFFFu)]
    [InlineData("0xFFFFFFFF", 0xFFFFFFFFu)]
    [InlineData("0x80000000", 0x80000000u)]
    [InlineData("-2147483647", 0x80000001u)]
    [InlineData("27", 27u)]
    public void WholeArgumentsTakeEveryForm(string surface, uint word)
    {
        Assert.Equal(word, Words(Trail(surface))[3]);
    }

    [Fact]
    public void ConditionsAndStatesTakeEveryForm()
    {
        string[] conditions = ["CRATE", "'a crate'", "\"res://PS2/GameObject/CRATE\"", "12", "0x7FFF"];
        foreach (var (condition, value) in conditions.Zip(new[] { 5, 6, 5, 12, 0x7FFF }))
        {
            Assert.Equal(value, Graph(Behaviour("", $"FocusActorEquals({condition})")).ScriptStates[0].Bodies[0].Condition.Parameter);
        }

        string[] children = ["COM_CHILD", "\"res://PS2/BehaviourGraph/COM_CHILD\"", "12", "0x10"];
        Assert.Equal([7, 7, 12, 16], children.Select(child => (int)Graph(Behaviour(child)).ScriptStates[0].BehaviourIndexOrSlot));
        Assert.Equal(-1, Graph(Behaviour("")).ScriptStates[0].BehaviourIndexOrSlot);
    }

    // Objects' IDs are masked where the game masks them and whole where it compares them whole, a number keeps its bits either way and
    // a name of an object past 15 bits is refused: the game tells objects apart by their IDs' low 15 bits
    [Fact]
    public void ObjectsAreMaskedOrWhole()
    {
        Assert.Equal(5, Field("SpawnResidentAgent", 6, "id", Words("SpawnResidentAgent(0, 0, 0, 0, 0, {id = CRATE}, {}, {});")));
        Assert.Equal(0xFFFF, Field("SpawnResidentAgent", 6, "id", Words("SpawnResidentAgent(0, 0, 0, 0, 0, {id = 0xFFFF}, {}, {});")));
        Assert.Equal(0x7FFF, Field("AddToLinkedCounter", 0, "object", Words("AddToLinkedCounter({object = HIGH}, {}, 0);")));
        Assert.Equal(0x8001, Field("AddToLinkedCounter", 0, "object", Words("AddToLinkedCounter({object = 0x8001}, {}, 0);")));
        Assert.Equal("Object PAST has the ID 0x8001, past 0x7FFF: the game tells objects apart by their IDs' low 15 bits",
            Refused("SpawnResidentAgent(0, 0, 0, 0, 0, {id = PAST}, {}, {});", "PAST"));
        Assert.Contains("has the ID 0x8001", Refused("AddToLinkedCounter({object = PAST}, {}, 0);", "PAST"));
        Assert.Contains("has the ID 0x8001", Refused(Behaviour("", "FocusActorEquals(PAST)"), "PAST"));
    }

    // A reference field left out is its none, else its any, else 0; the other fields left out are 0 as ever
    [Fact]
    public void FieldsLeftOutAreTheirNoneOrAny()
    {
        var message = Words(Message("byIndex = true"));
        Assert.Equal(0xFF, Field("SendUserMessage", 1, "object", message));
        var contents = Words("CreateCrateContents({}, {least = 1});");
        Assert.Equal((0xFFFF, 0xFFFF), (Field("CreateCrateContents", 0, "first", contents), Field("CreateCrateContents", 0, "second", contents)));
        Assert.Equal(0xFFFF, Field("AddToLinkedCounter", 0, "object", Words("AddToLinkedCounter({index = 2}, {}, 0);")));
        Assert.Equal(0, Field("BecomeSticky", 2, "object", Words("BecomeSticky(0, 1.0, {}, 0);")));
        Assert.Equal(0, Field("SetSurface", 0, "surface", Words("SetSurface({allHulls = true});")));
        Assert.Equal(0xFFFF, Field("AddTrail", 4, "system", Words(Trail("any"))));
        // given, they're what's given: 0 is a value of its own
        Assert.Equal(0, Field("SendUserMessage", 1, "object", Words(Message("object = 0"))));
    }

    [Fact]
    public void NoneAndAnyAreOnlyWhereTheGameHasThem()
    {
        Assert.Equal("Field id of object of SpawnResidentAgent takes no none, it takes an object's name, a string or a number",
            Refused("SpawnResidentAgent(0, 0, 0, 0, 0, {id = none}, {}, {});", "none"));
        Assert.Equal("Field object of flags of SendUserMessage takes no any, it takes an object's name, a string, a number or none", Refused(Message("object = any"), "any"));
        Assert.Equal("Parameter surface of AddTrail takes no none, it takes a collision surface's name, a string, a number or any", Refused(Trail("none"), "none"));
        Assert.Equal("Parameter objectId of FocusActorEquals takes no none, it takes an object's name, a string or a number", Refused(Behaviour("", "FocusActorEquals(none)"), "none"));
        Assert.Equal("The child behaviour of state S takes no any, a state without one has empty parentheses", Refused(Behaviour("any"), "any"));
        Assert.Equal(0xFFFF, Field("AddToLinkedCounter", 0, "object", Words("AddToLinkedCounter({object = any}, {}, 0);")));
        Assert.Equal(0, Field("BecomeSticky", 2, "object", Words("BecomeSticky(0, 1.0, {object = any}, 0);")));
    }

    [Fact]
    public void ReferencesStayWithinTheirPlacesRange()
    {
        Assert.Equal("Field object of flags of SendUserMessage takes 0 to 65535, not 70000", Refused(Message("object = 70000"), "70000"));
        Assert.Equal("Field object of flags of SendUserMessage takes 0 to 65535, not -1", Refused(Message("object = -1"), "-1"));
        Assert.Equal("Parameter objectId of FocusActorEquals takes 0 to 32767, not 32768", Refused(Behaviour("", "FocusActorEquals(32768)"), "32768"));
        Assert.Equal("The child behaviour of state S takes 0 to 32767, not 40000", Refused(Behaviour("40000"), "40000"));
        Assert.Equal("Particle system TOO_FAR is 70000, past what field system of systemAndSounds of AddTrail holds (0 to 65535)",
            Refused(Trail("-1", "{system = TOO_FAR}"), "TOO_FAR"));
        Assert.Equal(12, Field("AddTrail", 4, "system", Words(Trail("-1", "{system = SPARKS}"))));
    }

    // A name whose value the place reads as none or any can't be written as a name, its number can
    [Fact]
    public void NamesOfSpecialValuesAreRefused()
    {
        Assert.Equal("Object TOKEN has the ID 255, which SendUserMessage reads as none", Refused(Message("object = TOKEN"), "TOKEN"));
        Assert.Equal("Object TOKEN has the ID 255, which RunSlotBehaviourOnLinked reads as none", Refused("RunSlotBehaviourOnLinked({objectId = TOKEN}, {});", "TOKEN"));
        Assert.Equal("Object CRASH has the ID 0, which BecomeSticky reads as any", Refused("BecomeSticky(0, 1.0, {object = CRASH}, 0);", "CRASH"));
        Assert.Equal(0xFF, Field("SendUserMessage", 1, "object", Words(Message("object = 255"))));
        Assert.Equal(0, Field("SendUserMessage", 1, "object", Words(Message("object = CRASH"))));
    }

    // A reference is a name, a string, a number, none or any: the script's consts, expressions, floats, booleans and tagged literals
    // refer to nothing
    [Theory]
    [InlineData("object = LIMIT", "LIMIT", "Field object of flags of SendUserMessage takes an object's name, a string, a number or none, not the const LIMIT")]
    [InlineData("object = 1 + 2", "1 + 2", "Field object of flags of SendUserMessage takes an object's name, a string, a number or none")]
    [InlineData("object = 1.5", "1.5", "Field object of flags of SendUserMessage takes an object's name, a string, a number or none")]
    [InlineData("object = true", "true", "Field object of flags of SendUserMessage takes an object's name, a string, a number or none")]
    [InlineData("object = Prop(1)", "Prop(1)", "Field object of flags of SendUserMessage takes an object's name, a string, a number or none")]
    [InlineData("object = -CRATE", "-CRATE", "Field object of flags of SendUserMessage takes an object's name, a string, a number or none")]
    public void OnlyReferencesGoWhereSomethingIsReferredTo(string flags, string at, string message)
    {
        var script = $"behaviour TEST {{\n   const LIMIT = 5;\n   state S() {{\n      if Random() > 0.5 {{\n         {Message(flags)}\n      }}\n   }}\n}}\n";

        Assert.Equal(message, Refused(script, at));
        // a number in parentheses is a number
        Assert.Equal(5, Field("SendUserMessage", 1, "object", Words(Message("object = (5)"))));
    }

    [Fact]
    public void NamesTheResolverDoesntFindAreErrors()
    {
        Assert.Equal("CRATES isn't an object", Refused(Message("object = CRATES"), "CRATES"));
        Assert.Equal("TWICE names 2 objects (res://PS2/GameObject/TWICE, res://Global PS2/GameObject/TWICE): write one's URI", Refused(Message("object = TWICE"), "TWICE"));
        Assert.Equal(8, Field("SendUserMessage", 1, "object", Words(Message("object = 'res://Global PS2/GameObject/TWICE'"))));
        Assert.Equal("res://XBOX/GameObject/CRATE is an object of the Xbox version, this script is the PS2's",
            Refused(Message("object = \"res://XBOX/GameObject/CRATE\""), "\"res://XBOX/GameObject/CRATE\"", new VersionedResolver()));
        Assert.Equal("CRATE isn't a collision surface", Refused("SetSurface({surface = CRATE});", "CRATE"));
        Assert.Equal("COM_NOTHING isn't a behaviour", Refused(Behaviour("COM_NOTHING"), "COM_NOTHING"));
        // without a resolver of its own a compile takes numbers only, a child's index too; a string of digits is a name like any other
        var numbersOnly = new DefaultCompilerResolver(new DefaultGraphResolver()).GetReferenceResolver();
        Assert.Equal("CRATE can't be resolved without a project", Refused(Message("object = CRATE"), "CRATE", numbersOnly));
        Assert.Equal(12, Graph(Behaviour("12"), numbersOnly).ScriptStates[0].BehaviourIndexOrSlot);
        Assert.Equal("12 can't be resolved without a project", Refused(Behaviour("\"12\""), "\"12\"", numbersOnly));
    }

    // The check and the diagnosis look references up with the resolver they're given, without one they leave names alone; what the
    // resolver warns of is a warning, which the check and the compile pass
    [Fact]
    public void ChecksLookReferencesUpWithTheirResolver()
    {
        var script = Behaviour("COM_NOTHING", "FocusActorEquals(CRATES)");
        Assert.False(AgentLabCompiler.Check(script, Definitions).IsError);
        Assert.False(AgentLabCompiler.Diagnose(script, Definitions).HasErrors);
        Assert.False(AgentLabCompiler.CheckCommands(Message("object = CRATES"), Definitions).IsError);
        // a form or a range is wrong without looking anything up
        Assert.True(AgentLabCompiler.Check(Behaviour("", "FocusActorEquals(none)"), Definitions).IsError);

        var diagnosis = AgentLabCompiler.Diagnose(script, Definitions, Table);
        Assert.Equal(["COM_NOTHING isn't a behaviour", "CRATES isn't an object"], diagnosis.Errors.Select(error => error.Message));
        Assert.All(diagnosis.Errors, error => Assert.Equal(AgentLabDiagnosticSeverity.Error, error.Severity));
        Assert.Equal(diagnosis.FirstError!.ToString(), AgentLabCompiler.Check(script, Definitions, Table).Message);
        Assert.Equal(diagnosis.FirstError.ToString(), AgentLabCompiler.Compile(script, Options()).CompilerStatus.Message);

        var warned = $"behaviour TEST {{\n   state S() {{\n      if FocusActorEquals(77) > 0.5 {{\n         {Message("object = 'res://Elsewhere/GameObject/CRATE'")}\n      }}\n   }}\n}}\n";
        var warnings = AgentLabCompiler.Diagnose(warned, Definitions, new VersionedResolver());
        Assert.Empty(warnings.Errors);
        Assert.Equal(["No object has the value 77", "res://Elsewhere/GameObject/CRATE is outside of the script's package and the packages it depends on"],
            warnings.Warnings.Select(warning => warning.Message));
        Assert.All(warnings.Warnings, warning => Assert.Equal(AgentLabDiagnosticSeverity.Warning, warning.Severity));
        Assert.Equal(["77", "'res://Elsewhere/GameObject/CRATE'"], warnings.Warnings.Select(warning => warned.Substring(warning.Offset, warning.Length)));
        Assert.False(AgentLabCompiler.Check(warned, Definitions, new VersionedResolver()).IsError);
        Assert.Equal(11, Field("SendUserMessage", 1, "object", Words(Message("object = 'res://Elsewhere/GameObject/CRATE'"), new VersionedResolver())));
        var commands = AgentLabCompiler.DiagnoseCommands(Message("object = 'res://Elsewhere/GameObject/CRATE'"), Definitions, new VersionedResolver());
        Assert.Equal(AgentLabDiagnosticSeverity.Warning, Assert.Single(commands.Warnings).Severity);
        Assert.Empty(commands.Errors);
    }

    // The binder only makes references where the definitions say a known command's argument refers to something, what it can't tell is the
    // symbol pass's to tell
    [Fact]
    public void WhatTheBinderCantTellIsTheChecks()
    {
        Assert.Contains("Expected 4 parameters for SendUserMessage but got 3", AgentLabCompiler.CheckCommands("SendUserMessage({}, {object = CRATE}, 0);", Definitions, Table).Message);
        Assert.Contains("Undefined action call SendMessage", AgentLabCompiler.CheckCommands("SendMessage({}, {object = CRATE}, 0, 0);", Definitions, Table).Message);
        // a packed parameter refers to nothing as a whole
        Assert.Contains("Parameter flags of SendUserMessage takes its fields, {name = value, ...}, 5 is {object = 5}", AgentLabCompiler.CheckCommands("SendUserMessage({}, 5, 0, 0);", Definitions, Table).Message);
        // nothing refers in a field that doesn't refer
        Assert.Contains("Undefined const CRATE", AgentLabCompiler.CheckCommands(Message("field = CRATE"), Definitions, Table).Message);
        // a field of the parameter that refers to nothing takes its own values next to a reference
        Assert.Equal((5, 3), (Field("SendUserMessage", 1, "object", Words(Message("object = CRATE, field = 3"))), Field("SendUserMessage", 1, "field", Words(Message("object = CRATE, field = 3")))));
    }

    // none and any are the lexer's: a name spelled like them is written quoted, and only refers bare where a place has them
    [Fact]
    public void NoneAndAnyAreReservedWords()
    {
        Assert.Equal(["\"none\"", "\"any\"", "NONE", "anything"], new[] { "none", "any", "NONE", "anything" }.Select(AgentLabFormat.Reference));
        Assert.Contains("Undefined const none", AgentLabCompiler.CheckCommands("AddLives(none);", Definitions).Message);
        Assert.Equal(9, Field("SendUserMessage", 1, "object", Words(Message("object = 'none'"))));
    }

    // A state running an object's slot leaves its child out: its form still has to be one, nothing looks it up
    [Fact]
    public void ASlotsStateLooksNoChildUp()
    {
        var script = "behaviour TEST {\n   [UseObjectSlot(OnTouch)]\n   state S(COM_NOTHING) {\n   }\n}\n";

        Assert.False(AgentLabCompiler.Compile(script, Options()).CompilerStatus.IsError);
        Assert.Contains("takes no none", AgentLabCompiler.Check(script.Replace("COM_NOTHING", "none"), Definitions, Table).Message);
    }

    // What the diagnosis warns of in a list of commands, with a resolver that has nothing: what it's told of every number
    private static string[] Warnings(string commands)
    {
        var diagnosis = AgentLabCompiler.DiagnoseCommands(commands, Definitions, new TableReferenceResolver());
        Assert.Empty(diagnosis.Errors);
        Assert.All(diagnosis.Warnings, warning => Assert.Equal(AgentLabDiagnosticSeverity.Warning, warning.Severity));
        return diagnosis.Warnings.Select(warning => warning.Message).ToArray();
    }

    // A place's none or any written as a number is no object's, surface's or particle system's ID or index: the resolver, which isn't
    // told the place's values, is asked nothing about it (the decompiler writes every retail none and any so until R3)
    [Fact]
    public void ANumberThatIsThePlacesNoneOrAnyNamesNothing()
    {
        Assert.Empty(Warnings(Message("object = 255")));
        Assert.Empty(Warnings(Message("object = 0xFF")));
        Assert.Empty(Warnings(Trail("-1")));
        Assert.Empty(Warnings(Trail("0xFFFFFFFF")));
        Assert.Empty(Warnings(Trail("-1", "{system = 65535}")));
        Assert.Empty(Warnings("AddToLinkedCounter({object = 65535}, {}, 0);"));
        Assert.Empty(Warnings("BecomeSticky(0, 1.0, {object = 0}, 0);"));
        // any other number is still the resolver's to tell of
        Assert.Equal(["No object has the value 254"], Warnings(Message("object = 254")));
        Assert.Equal(["No collision surface has the value -2", "No particle system has the value 65534"], Warnings(Trail("-2", "{system = 65534}")));
    }

    // The slots of a list past its count are leftovers the game never reads: a number there is asked nothing about, the slots below the
    // count are, and RequestFocus's hanging slots also below the hanging list's count while the list's count isn't 0
    [Fact]
    public void ASlotPastItsListsCountIsALeftover()
    {
        static string Perception(string count) =>
            $"AddPerception({{kind = 1}}, 1.0, 0, {{objects0 = 5}}, {{objects3 = 1234}}, {{}}, {{}}, {{{count}}}, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0);";
        Assert.Equal(["No object has the value 5"], Warnings(Perception("objectCount = 1")));
        Assert.Equal(["No object has the value 5", "No object has the value 1234"], Warnings(Perception("objectCount = 4")));
        // a count left out is 0, a count of the script's consts and operations is what it compiles to
        Assert.Empty(Warnings(Perception("")));
        Assert.Equal(["No object has the value 5", "No object has the value 1234"], Warnings(Perception("objectCount = 2 * 2")));

        static string Focus(string target, string choice) =>
            $"RequestFocus(0.0, 0.0, 0.0, 0.0, {{listedObjects0 = 5}}, {{}}, {{listedObjects4 = 6, listedObjects5 = 7}}, {{{target}}}, {{{choice}}}, 0, 1.0);";
        Assert.Equal(["No object has the value 5", "No object has the value 6"], Warnings(Focus("objectCount = 1", "hangingCount = 1")));
        Assert.Equal(["No object has the value 5", "No object has the value 6", "No object has the value 7"], Warnings(Focus("objectCount = 1", "hangingCount = 2")));
        Assert.Equal(["No object has the value 5", "No object has the value 6", "No object has the value 7"], Warnings(Focus("objectCount = 6", "")));
        Assert.Empty(Warnings(Focus("", "hangingCount = 2")));

        // a leftover still has to fit its place, and a name in one is looked up: the script compiles it
        Assert.Equal("Field objects3 of objects2 of AddPerception takes 0 to 65535, not 70000", Refused(Perception("objectCount = 1").Replace("1234", "70000"), "70000"));
        Assert.Equal("CRATES isn't an object", Refused(Perception("objectCount = 1").Replace("1234", "CRATES"), "CRATES"));
    }

    // none and any are reserved words: no const has either name, where something is referred to they're the place's values
    [Fact]
    public void NoConstIsNamedNoneOrAny()
    {
        var none = $"behaviour TEST {{\n   const none = 3;\n   state S() {{\n      if Random() > 0.5 {{\n         {Message("object = none")}\n         AddLives(none);\n      }}\n   }}\n}}\n";
        Assert.Equal("A const can't be named none: where something is referred to, none is the value the game reads as nothing", Refused(none, "none"));

        var any = $"behaviour TEST {{\n   const any = 1;\n   state S() {{\n      if Random() > 0.5 {{\n         BecomeSticky(0, 1.0, {{object = any}}, 0);\n         AddLives(any);\n      }}\n   }}\n}}\n";
        Assert.Equal("A const can't be named any: where something is referred to, any is the value the game reads as every one", Refused(any, "any"));
    }

    // A library's linear behaviours and its creation command refer like any commands, and are checked like them
    [Fact]
    public void ALibrarysCommandsRefer()
    {
        var library = $"[GlobalIndex(3)]\n[InstanceType(Pickup)]\nlibrary LIB {{\n   behaviour PUP_STATE_IDLE {{\n      {Message("object = CRATE")}\n   }}\n   {Message("byIndex = true")}\n}}\n";

        var result = AgentLabCompiler.Compile(library, Options());
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var sequence = result.Get<ITwinBehaviourCommandsSequence>();
        Assert.Equal(5, Field("SendUserMessage", 1, "object", sequence.BehaviourPacks.Single().Value.Commands.Single().Arguments));
        // the creation command's object left out is its none
        Assert.Equal(0xFF, Field("SendUserMessage", 1, "object", sequence.Commands.Single().Arguments));

        Assert.Equal("CRATES isn't an object", Refused(library.Replace("object = CRATE", "object = CRATES"), "CRATES"));
        Assert.Equal("Object TOKEN has the ID 255, which SendUserMessage reads as none", Refused(library.Replace("byIndex = true", "object = TOKEN"), "TOKEN"));
    }
}
