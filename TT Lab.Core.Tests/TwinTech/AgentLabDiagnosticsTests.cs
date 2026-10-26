using System.Globalization;
using System.Text;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using TokenType = Twinsanity.AgentLab.AgentLabToken.TokenType;

namespace TT_Lab.Tests.TwinTech;

public class AgentLabDiagnosticsTests
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    // An error in most kinds of statement, and statements using what has an error of its own (LIMIT's value doesn't read), which get none
    private const string Broken =
        "[StartFrom(Nowhere)]\n" +
        "[Priority(1.5)]\n" +
        "behaviour BROKEN {\n" +
        "   const LIMIT = NOPE;\n" +
        "   const LIMIT = 2;\n" +
        "   const LOOP = LOOP;\n" +
        "   packet Packet_0 {\n" +
        "      settings {\n" +
        "         Space = 5;\n" +
        "      }\n" +
        "      data {\n" +
        "         MoveSpeed = \"fast\";\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "   [ControlPacket(Packet_1)]\n" +
        "   state State_0(COM_CHILD) {\n" +
        "      if NoSuchCondition() > LIMIT {\n" +
        "         window = \"soon\";\n" +
        "         NoSuchAction();\n" +
        "         SetShadow({}, LOOP, 10.0);\n" +
        "         SetShadow({}, MISSING, 10.0, 0);\n" +
        "         execute State_9;\n" +
        "      }\n" +
        "      else {\n" +
        "         threshold = LIMIT;\n" +
        "         SetShadow({}, LIMIT, LIMIT, LIMIT);\n" +
        "         execute State_0;\n" +
        "      }\n" +
        "      completion {\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "   state State_0() {\n" +
        "   }\n" +
        "}\n";

    // A library's errors, in each of its parts, and its attributes' warnings
    private const string BrokenLibrary =
        "[GlobalIndex(1.5)]\n" +
        "[InstanceType(Nothing)]\n" +
        "[GlobalIndex(4)]\n" +
        "[InstanceType(Pickup)]\n" +
        "[Interrupting]\n" +
        "library SetShadow {\n" +
        "   behaviour LIN_0 {\n" +
        "      NoSuchAction();\n" +
        "      AddLives(1);\n" +
        "   }\n" +
        "   behaviour LIN_0 {\n" +
        "      AddLives(Delay);\n" +
        "   }\n" +
        "   AddLives(1.5);\n" +
        "}\n";

    private const string ValidLibrary =
        "[GlobalIndex(3)]\n" +
        "[InstanceType(Pickup)]\n" +
        "library LIB {\n" +
        "   behaviour LIN_0 {\n" +
        "      AddLives(1);\n" +
        "   }\n" +
        "   behaviour LIN_1 {\n" +
        "   }\n" +
        "   AddLives(2);\n" +
        "}\n";

    private const string Valid =
        "[StartFrom(State_0)]\n" +
        "[Priority(1)]\n" +
        "behaviour VALID {\n" +
        "   const WAIT = 0.5;\n" +
        "   [Interrupting]\n" +
        "   state State_0() {\n" +
        "      if Else() > WAIT {\n" +
        "         window = 0;\n" +
        "         restart = false;\n" +
        "         DestroyMe({mode = 2});\n" +
        "         execute State_1;\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "   state State_1() {\n" +
        "   }\n" +
        "}\n";

    [Fact]
    public void EveryErrorIsToldWithItsPlace()
    {
        var diagnostics = Diagnose(Broken);

        Assert.Null(diagnostics.SyntaxError);
        Assert.Empty(diagnostics.Warnings);
        // In the order the checks find them: the consts' names then values, the packets, the states' heads, their bodies and
        // attributes, the behaviour's attributes
        Assert.Equal(
        [
            ("Const LIMIT redefinition", "LIMIT", 1),
            ("Undefined const NOPE", "NOPE", 0),
            ("Const LOOP's value depends on itself", "LOOP", 0),
            ("Expected FloatType but got StringType", "\"fast\"", 0),
            ("Expected Space but got IntegerType", "5", 1),
            ("State State_0 redefinition", "State_0", 2),
            ("window has to be a number", "\"soon\"", 0),
            ("Undefined condition call NoSuchCondition", "NoSuchCondition", 0),
            ("Undefined action call NoSuchAction", "NoSuchAction", 0),
            ("Expected 4 parameters for SetShadow but got 3", "SetShadow", 0),
            ("Undefined const MISSING", "MISSING", 0),
            ("Undefined state State_9", "State_9", 0),
            ("The completion block has to be the first body of its state", "completion", 0),
            ("Undefined ControlPacket Packet_1", "Packet_1", 0),
            ("[Priority] takes an integer, not 1.5", "1.5", 0),
            ("Undefined state Nowhere", "Nowhere", 0)
        ], diagnostics.Errors.Select(error => Place(Broken, error)));
        Assert.All(diagnostics.Errors, error => AssertWhere(Broken, error));
        Assert.All(diagnostics.Errors, error => Assert.Equal(AgentLabDiagnosticSeverity.Error, error.Severity));
        Assert.True(diagnostics.HasErrors);
        Assert.Same(diagnostics.Errors[0], diagnostics.FirstError);
    }

    // Check throws its first error, Diagnose goes on past it: they're the same checks, so Check tells Diagnose's first error, and so
    // does a compile and the status of the diagnosis (what a behaviour's editor shows of its session's check)
    [Theory]
    [MemberData(nameof(Scripts))]
    public void CheckTellsTheFirstDiagnostic(string script)
    {
        var diagnostics = Diagnose(script);
        var status = Check(script);
        var compiled = Compile(script).CompilerStatus;
        var ofDiagnosis = AgentLabCompiler.CompilerStatus.Of(diagnostics);

        var first = diagnostics.FirstError;
        Assert.Equal(first != null, status.IsError);
        Assert.Equal((status.IsError, status.Line, status.Column, status.Message), (ofDiagnosis.IsError, ofDiagnosis.Line, ofDiagnosis.Column, ofDiagnosis.Message));
        if (first != null)
        {
            Assert.Equal((first.Line, first.Column, first.ToString()), (status.Line, status.Column, status.Message));
            Assert.Equal((status.Line, status.Column, status.Message), (compiled.Line, compiled.Column, compiled.Message));
        }
    }

    public static TheoryData<string> Scripts => new()
    {
        Broken,
        Valid,
        Valid.Replace("execute State_1;", "execute Missing;"),
        Valid.Replace("DestroyMe({mode = 2});", "DestroyMe({mode = 2}, 5);"),
        Valid.Replace("DestroyMe({mode = 2});", "DestroyMe({mode = 2})"),
        Valid.Replace("DestroyMe({mode = 2});", "AttachLinkedObject({}, 0, 0, 0, 0, 0, 0, 0);\n         MakeInert();"),
        Valid.Replace("if Else()", "if Random(5)"),
        Valid.Replace("[StartFrom(State_0)]", "[StartFrom(WAIT)]"),
        Valid.Replace("[Interrupting]", "[UseObjectSlot(OnUnknownCollision)]"),
        Valid.Replace("restart = false;", "restart = false;\n         SetShadow({}, 4.06E-44, WAIT, 0);"),
        Valid.Replace("const WAIT = 0.5;", "const WAIT = WAIT;"),
        Valid.Replace("const WAIT = 0.5;", "const WAIT = 0.5;\n   const WAIT = 1;"),
        Valid.Replace("window = 0;", "window = (1 + \"text\");"),
        Valid.Replace("   state State_1() {\n   }\n", "   state State_1() {\n      else {\n      }\n      completion {\n      }\n   }\n"),
        Valid.Replace("DestroyMe({mode = 2});", "DestroyMe(@);"),
        Valid.Replace("behaviour VALID {", "behaviour SetShadow {"),
        Valid.Replace("window = 0;", "window = -Delay;"),
        Valid.Replace("DestroyMe({mode = 2});", "SetShadow({}, InstanceFloat[1], 10.0, 0);"),
        Valid.Replace("const WAIT = 0.5;", "const SpinData = 0.5;\n   const WAIT = SpinData;"),
        Valid.Replace("state State_1() {", "state SpinData() {"),
        Valid.Replace("[Priority(1)]", "[Priority(20.0)]"),
        BrokenLibrary,
        ValidLibrary,
    };

    // An object's command pack: every command on its own, the first error the one CheckCommands tells
    [Fact]
    public void EveryCommandIsCheckedOnItsOwn()
    {
        const string commands = "SetShadow({}, 30.0, 10.0, 0x41200004);\nNoSuchAction(1);\nSetShadow({}, NOPE, NOPE, NOPE);\nDoAnimation({slotCount = 16, loop = true}, 1, 1, 1, 1, {});\nAddLives(1.5);\n";

        var diagnostics = DiagnoseCommands(commands);
        var status = CheckCommands(commands);

        // a command with several errors has its first, the others are left to telling once it's fixed
        Assert.Equal(
        [
            ("Undefined action call NoSuchAction", "NoSuchAction", 0),
            ("Undefined const NOPE", "NOPE", 0),
            ("Field slotCount takes 0 to 15, not 16", "slotCount", 0),
            ("Expected IntegerType but got FloatType for parameter lives of AddLives", "1.5", 0)
        ], diagnostics.Errors.Select(error => Place(commands, error)));
        Assert.All(diagnostics.Errors, error => AssertWhere(commands, error));
        Assert.Equal((status.Line, status.Column, status.Message), (diagnostics.FirstError.Line, diagnostics.FirstError.Column, diagnostics.FirstError.ToString()));
        Assert.False(DiagnoseCommands("").HasErrors);
        Assert.False(DiagnoseCommands("// Nothing yet\n").HasErrors);
        Assert.False(DiagnoseCommands("SetSurface({surface = 8});").HasErrors);
        Assert.Equal("Only commands can be written here, found Behaviour", DiagnoseCommands(Valid.Replace("[StartFrom(State_0)]\n[Priority(1)]\n", "")).SyntaxError?.Message);
    }

    // What doesn't parse can't be checked any further: the parse's error is all that's told
    [Fact]
    public void AScriptThatDoesntParseHasItsSyntaxError()
    {
        var script = Broken.Replace("NoSuchAction();", "NoSuchAction()");

        var diagnostics = Diagnose(script);

        Assert.Empty(diagnostics.Errors);
        Assert.Empty(diagnostics.Warnings);
        Assert.True(diagnostics.HasErrors);
        Assert.Same(diagnostics.SyntaxError, diagnostics.FirstError);
        Assert.Equal(("Unexpected token Identifier (SetShadow), expected Semicolon", "SetShadow", 0), Place(script, diagnostics.SyntaxError));
        AssertWhere(script, diagnostics.SyntaxError);
    }

    [Fact]
    public void ValidScriptsHaveNothingToTell()
    {
        foreach (var diagnostics in new[] { Diagnose(Valid), Diagnose(Valid, "ActionDefinitionsXbox.lab") })
        {
            Assert.Null(diagnostics.SyntaxError);
            Assert.Empty(diagnostics.Errors);
            Assert.Empty(diagnostics.Warnings);
            Assert.False(diagnostics.HasErrors);
            Assert.Null(diagnostics.FirstError);
        }
    }

    // Definitions that don't read are no place of the script, nothing of it can be checked without them
    [Fact]
    public void DefinitionsThatDontReadAreAnErrorOfNoPlace()
    {
        var diagnostics = Diagnose(Broken, "ActionDefinitionsPs2.lab#000000000000");
        var status = Check(Broken, "ActionDefinitionsPs2.lab#000000000000");

        var error = Assert.Single(diagnostics.Errors);
        Assert.Equal((0, 0, -1, 0, (Twinsanity.AgentLab.Syntax.TextSpan?)null), (error.Line, error.Column, error.Offset, error.Length, error.Span));
        Assert.Contains("No AgentLab definitions are registered as ActionDefinitionsPs2.lab#000000000000", error.Message);
        Assert.Equal((status.Line, status.Message), (error.Line, error.ToString()));
    }

    // What the compiler leaves out of the script is no error: the script compiles, to something else than it says
    [Fact]
    public void WhatTheCompilerLeavesOutIsAWarning()
    {
        var script = Valid
            .Replace("[Priority(1)]\n", "[Priority(1)]\n[Priority(2)]\n[Interrupting]\n")
            .Replace("   [Interrupting]\n   state State_0() {", "   [Interrupting]\n   [Priority(3)]\n   [UseObjectSlot(OnTouch)]\n   [UseObjectSlot(OnLand)]\n   state State_0(COM_CHILD) {");

        var diagnostics = Diagnose(script);

        Assert.False(diagnostics.HasErrors);
        Assert.Equal(
        [
            ("A state takes no [Priority], it's left out", "[Priority(3)]", 0),
            ("[UseObjectSlot] is given again later, only the last one counts", "[UseObjectSlot(OnTouch)]", 0),
            ("The state runs the object's behaviour slot of its [UseObjectSlot], its child behaviour COM_CHILD is left out", "COM_CHILD", 0),
            ("[Priority] was given before, only the first one counts", "[Priority(2)]", 0),
            ("A behaviour takes no [Interrupting], it's left out", "[Interrupting]", 0)
        ], diagnostics.Warnings.Select(warning => Place(script, warning)));
        Assert.All(diagnostics.Warnings, warning => Assert.Equal(AgentLabDiagnosticSeverity.Warning, warning.Severity));
        Assert.All(diagnostics.Warnings, warning => AssertWhere(script, warning));
        Assert.False(Check(script).IsError);
        var compiled = Compile(script);
        Assert.False(compiled.CompilerStatus.IsError, compiled.CompilerStatus.Message);
        Assert.Equal((byte)1, compiled.Get<ITwinBehaviourGraph>().Priority);
        // the last slot given
        Assert.Equal(5, compiled.Get<ITwinBehaviourGraph>().ScriptStates[0].BehaviourIndexOrSlot);
    }

    // The const analyzer never ended (BP2's review): List.Sort never calls its comparer for one const, and the comparer only ever
    // marked the first of the two it got. Every behaviour with a const hung its check, the editor's on the task pool, and its build
    [Theory]
    [InlineData("const ONE = 1;", "ONE", 1)]
    [InlineData("const TWO = ONE;\n   const ONE = 2;", "TWO", 2)]
    [InlineData("const A = 1;\n   const B = 2;\n   const C = 3;", "C", 3)]
    [InlineData("const X = Y;\n   const Y = Z;\n   const Z = 4;\n   const W = Z;", "X", 4)]
    [InlineData("const P = 5;\n   const Q = P;\n   const P = 6;", "Q", 5)]
    public void ConstsAreWorkedOutWhateverTheirOrder(string consts, string used, int value)
    {
        var script = $"behaviour CONSTS {{\n   {consts}\n   state State_0() {{\n      if Else() > 0.5 {{\n         AddLives({used});\n      }}\n   }}\n}}\n";
        var duplicate = consts.Contains("const P = 6");

        var check = Check(script);
        var diagnostics = Diagnose(script);
        var compiled = Compile(script);

        string[] errors = duplicate ? ["Const P redefinition!"] : [];
        Assert.Equal(duplicate, check.IsError);
        Assert.Equal(errors, diagnostics.Errors.Select(error => error.Message));
        if (!duplicate)
        {
            Assert.False(compiled.CompilerStatus.IsError, compiled.CompilerStatus.Message);
            Assert.Equal([(uint)value], compiled.Get<ITwinBehaviourGraph>().ScriptStates[0].Bodies[0].Commands[0].Arguments);
        }
    }

    // Lots of consts in a chain, each naming the one after it, worked out without recursion
    [Fact]
    public void LongChainsOfConstsAreWorkedOut()
    {
        var consts = new StringBuilder();
        for (var i = 0; i < 5000; i++)
        {
            consts.Append($"   const C{i} = C{i + 1};\n");
        }

        consts.Append("   const C5000 = 7;\n");
        var script = $"behaviour CHAIN {{\n{consts}   state State_0() {{\n      if Else() > 0.5 {{\n         AddLives(C0);\n      }}\n   }}\n}}\n";

        var compiled = Compile(script);

        Assert.False(compiled.CompilerStatus.IsError, compiled.CompilerStatus.Message);
        Assert.Equal([7u], compiled.Get<ITwinBehaviourGraph>().ScriptStates[0].Bodies[0].Commands[0].Arguments);
    }

    // A const whose value goes back to itself has no value: its own error, none where it's used or for consts naming it
    [Fact]
    public void ConstsThatGoBackToThemselvesAreErrors()
    {
        const string script =
            "behaviour cycles {\n" +
            "   const ALPHA = BETA;\n" +
            "   const BETA = -GAMMA;\n" +
            "   const GAMMA = ALPHA;\n" +
            "   const SELF = SELF;\n" +
            "   const NAMING = ALPHA;\n" +
            "   const FINE = 1;\n" +
            "   state State_0() {\n" +
            "      if Else() > NAMING {\n" +
            "         SetShadow({}, ALPHA, SELF, FINE);\n" +
            "      }\n" +
            "   }\n" +
            "}\n";

        var diagnostics = Diagnose(script);

        Assert.Equal(
        [
            ("Const ALPHA's value depends on itself", "ALPHA", 0),
            ("Const BETA's value depends on itself", "BETA", 1),
            ("Const GAMMA's value depends on itself", "GAMMA", 1),
            ("Const SELF's value depends on itself", "SELF", 0)
        ], diagnostics.Errors.Select(error => Place(script, error)));
        Assert.All(diagnostics.Errors, error => AssertWhere(script, error));
        Assert.Contains("Const ALPHA's value depends on itself", Check(script).Message);
    }

    // The cycle search goes without recursion however far down a chain the cycle is: a chain of consts whose end names its middle, the
    // second half a cycle, the first half naming it
    [Fact]
    public void CyclesFarDownAChainAreFound()
    {
        const int count = 5000;
        var consts = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            consts.Append($"   const C{i} = C{(i + 1 < count ? i + 1 : count / 2)};\n");
        }

        var script = $"behaviour CHAIN {{\n{consts}   state State_0() {{\n      if Else() > 0.5 {{\n         AddLives(C0);\n      }}\n   }}\n}}\n";

        var diagnostics = Diagnose(script);

        Assert.Equal(Enumerable.Range(count / 2, count / 2).Select(i => $"Const C{i}'s value depends on itself"), diagnostics.Errors.Select(error => error.Message));
        Assert.Equal(diagnostics.FirstError.ToString(), Check(script).Message);
        Assert.Equal(diagnostics.FirstError.ToString(), Compile(script).CompilerStatus.Message);
    }

    // A const, state or packet named like something there is already (a built-in name, a command) has its redefinition's error and no
    // other: what names it means the script's own (BP5's review: a cycle through a const left out, "Spin isn't a state" at every execute)
    [Theory]
    [InlineData("   const Delay = WAIT * 2;\n   const WAIT = Delay;\n", "AddLives(1);", "", "State_0", "Const Delay redefinition", "Delay", 0)]
    [InlineData("   const AddLives = 1;\n   const W = AddLives;\n", "SetShadow({}, AddLives, W, 0);", "", "State_0", "Const AddLives redefinition", "AddLives", 0)]
    [InlineData("   const Delay = 5;\n", "AddLives(Delay);\n         SetShadow({}, Delay, -Delay, 0);", "", "State_0", "Const Delay redefinition", "Delay", 0)]
    [InlineData("", "execute SpinData;", "   state SpinData() {\n   }\n", "SpinData", "State SpinData redefinition", "SpinData", 2)]
    [InlineData("   packet MoveSpeed {\n   }\n", "AddLives(1);", "   [ControlPacket(MoveSpeed)]\n   state State_1() {\n   }\n", "State_0", "Control packet MoveSpeed redefinition", "MoveSpeed", 0)]
    public void NamesTakenBeforeAreOneErrorEach(string declarations, string commands, string states, string startFrom, string error, string name, int occurrence)
    {
        var script = $"[StartFrom({startFrom})]\nbehaviour TAKEN {{\n{declarations}   state State_0() {{\n      if Else() > 0.5 {{\n         {commands}\n      }}\n   }}\n{states}}}\n";

        var diagnostics = Diagnose(script);

        Assert.Equal([(error, name, occurrence)], diagnostics.Errors.Select(diagnostic => Place(script, diagnostic)));
        Assert.Empty(diagnostics.Warnings);
        Assert.Equal(diagnostics.FirstError.ToString(), Check(script).Message);
    }

    // The compiler has a value of literals and the script's consts alone: the built-in names are only set (a packet's data and
    // settings, an assigner's RefListIndex), and the game reads an instance's floats through a control packet's data alone. They were
    // passed by the check where the build failed on them, or told they weren't numbers
    [Theory]
    [InlineData("window = -Delay;\n         AddLives(1);", "Delay isn't a value", "Delay")]
    [InlineData("window = Delay;\n         AddLives(1);", "Delay isn't a value", "Delay")]
    [InlineData("SetShadow({}, Delay, 10.0, 0);", "Delay isn't a value", "Delay")]
    [InlineData("SetShadow({}, 10.0, 10.0, RefListIndex);", "RefListIndex isn't a value", "RefListIndex")]
    [InlineData("DestroyMe({mode = Translates});", "Translates isn't a value", "Translates")]
    [InlineData("SetShadow({}, InstanceFloat[1], 10.0, 0);", "InstanceFloat can only be the value of a control packet's data", "InstanceFloat[1]")]
    [InlineData("SetShadow({}, -InstanceFloat[1], 10.0, 0);", "InstanceFloat can only be the value of a control packet's data", "InstanceFloat[1]")]
    [InlineData("SetShadow({}, Prop(InstanceFloat[1]), 10.0, 0);", "InstanceFloat can only be the value of a control packet's data", "InstanceFloat[1]")]
    [InlineData("window = InstanceFloat[3];\n         AddLives(1);", "InstanceFloat can only be the value of a control packet's data", "InstanceFloat[3]")]
    [InlineData("window = -\"text\";\n         AddLives(1);", "- only goes with numbers, not StringType", "-\"text\"")]
    public void WhatTheCompilerHasNoValueOfIsAnError(string commands, string error, string text)
    {
        var script = $"behaviour VALUES {{\n   state State_0() {{\n      if HeadLookingAtFocus(1) > 0.5 {{\n         {commands}\n      }}\n   }}\n}}\n";

        var diagnostics = Diagnose(script);

        Assert.Equal([(error, text, 0)], diagnostics.Errors.Select(diagnostic => Place(script, diagnostic)));
        Assert.Equal(diagnostics.FirstError.ToString(), Check(script).Message);
        Assert.Equal(diagnostics.FirstError.ToString(), Compile(script).CompilerStatus.Message);
    }

    // An instance's float is a control packet's data value as it's written, the byte 0x80 and its index; through a const, or worked on,
    // the compiler wrote the data's byte without its float
    [Theory]
    [InlineData("const ONE = 1;", "MoveSpeed = InstanceFloat[3];\n         TurnSpeed = InstanceFloat[ONE];", null)]
    [InlineData("const X = InstanceFloat[3];\n   const Y = X;", "MoveSpeed = 1.0;\n         TurnSpeed = Y;", "InstanceFloat[3]")]
    [InlineData("const ONE = 1;", "MoveSpeed = 1.0;\n         TurnSpeed = -InstanceFloat[3];", "InstanceFloat[3]")]
    [InlineData("const ONE = 1;", "MoveSpeed = 1.0;\n         InstanceFloat[3] = 2.0;", "InstanceFloat[3]")]
    public void InstanceFloatsAreAControlPacketsData(string consts, string data, string? error)
    {
        var script = $"behaviour PACKETS {{\n   {consts}\n   packet Packet_0 {{\n      data {{\n         {data}\n      }}\n   }}\n   [ControlPacket(Packet_0)]\n   state State_0() {{\n   }}\n}}\n";

        var diagnostics = Diagnose(script);
        var compiled = Compile(script);

        if (error == null)
        {
            Assert.False(diagnostics.HasErrors);
            Assert.False(compiled.CompilerStatus.IsError, compiled.CompilerStatus.Message);
            var packet = compiled.Get<ITwinBehaviourGraph>().ScriptStates[0].ControlPacket;
            Assert.Equal(((byte)0x83, (byte)0x81), (packet.Bytes[2], packet.Bytes[3]));
            Assert.Empty(packet.Floats);
            return;
        }

        Assert.Equal([("InstanceFloat can only be the value of a control packet's data", error, 0)], diagnostics.Errors.Select(diagnostic => Place(script, diagnostic)));
        Assert.Equal(diagnostics.FirstError.ToString(), compiled.CompilerStatus.Message);
    }

    // A number in an error the way the script writes it, whatever the culture (it was 1,5 in German and 20 for 20.0)
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("sv-SE")]
    public void NumbersInErrorsAreWrittenLikeTheScripts(string culture)
    {
        var script = Valid.Replace("[Priority(1)]", "[Priority(20.0)]").Replace("[StartFrom(State_0)]", "[StartFrom(State_0)]\n[GraphPriority(1.5)]")
            .Replace("DestroyMe({mode = 2});", "DoAnimation({slotCount = -1}, 1, 1, 1, 1, {});");
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var diagnostics = Diagnose(script);

            Assert.Equal(["Field slotCount takes 0 to 15, not -1", "[Priority] takes an integer, not 20.0", "[GraphPriority] takes an integer, not 1.5"], diagnostics.Errors.Select(error => error.Message));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // A library's parts are checked on their own like a behaviour's statements, its attributes warned about like a behaviour's
    [Fact]
    public void LibrariesAreDiagnosedLikeBehaviours()
    {
        var diagnostics = Diagnose(BrokenLibrary);

        Assert.Equal(
        [
            ("Behaviour library SetShadow redefinition", "SetShadow", 0),
            ("[GlobalIndex] takes an integer, not 1.5", "1.5", 0),
            ("Undefined instance type Nothing", "Nothing", 0),
            ("Undefined action call NoSuchAction", "NoSuchAction", 0),
            ("Behaviour LIN_0 redefinition", "LIN_0", 1),
            ("Delay isn't a value", "Delay", 0),
            ("Expected IntegerType but got FloatType for parameter lives of AddLives", "1.5", 1)
        ], diagnostics.Errors.Select(error => Place(BrokenLibrary, error)));
        Assert.Equal(
        [
            ("[GlobalIndex] was given before, only the first one counts", "[GlobalIndex(4)]", 0),
            ("[InstanceType] was given before, only the first one counts", "[InstanceType(Pickup)]", 0),
            ("A library takes no [Interrupting], it's left out", "[Interrupting]", 0)
        ], diagnostics.Warnings.Select(warning => Place(BrokenLibrary, warning)));
        Assert.All(diagnostics.Errors.Concat(diagnostics.Warnings), diagnostic => AssertWhere(BrokenLibrary, diagnostic));
        Assert.Equal(diagnostics.FirstError.ToString(), Check(BrokenLibrary).Message);

        var valid = Diagnose(ValidLibrary);
        Assert.False(valid.HasErrors);
        Assert.Empty(valid.Warnings);
    }

    // The lexer took a character no token is made of into a word with what was around it (X(@) gave the command a const named @): it's a
    // token of its own the parse stops at, with an error naming it
    [Theory]
    [InlineData("SetShadow({}, @, 10.0, 0);", "@", "'@'")]
    [InlineData("SetShadow({}, a@b, 10.0, 0);", "@", "'@'")]
    [InlineData("SetShadow({}, 1.0, 10.0, 0); #", "#", "'#'")]
    [InlineData("SetShadow({}, 1.0, 10.0, 0); x.y", ".", "'.'")]
    [InlineData("SetShadow({}, 1.0,\u200B 10.0, 0);", "\u200B", "U+200B")]
    [InlineData("SetShadow({}, 1.0, 10.0, \U0001F600);", "\U0001F600", "'\U0001F600'")]
    public void UnknownCharactersAreErrorsAtTheCharacter(string commands, string character, string named)
    {
        var diagnostics = DiagnoseCommands(commands);
        var status = CheckCommands(commands);
        var list = AgentLabLexer.Tokenize(commands);

        var error = diagnostics.SyntaxError;
        Assert.NotNull(error);
        Assert.Equal(($"Unknown character {named}", commands.LastIndexOf(character, StringComparison.Ordinal), character.Length), (error.Message, error.Offset, error.Length));
        AssertWhere(commands, error);
        Assert.Equal((status.Line, status.Column, status.Message), (error.Line, error.Column, error.ToString()));
        Assert.True(AgentLabLexer.IsUnknownCharacterAt(commands, error.Offset));
        var token = Assert.Single(list.Tokens, token => token.Start == error.Offset);
        Assert.Equal((TokenType.Undefined, character), (token.Type, list.GetText(token)));
        Assert.Equal(commands, Rebuild(list));
    }

    // Words are letters, digits and underscores, numbers keep what's around them to report it whole
    [Fact]
    public void OnlyWordsAndNumbersTakeWhatsAroundThem()
    {
        var list = AgentLabLexer.Tokenize("a@b é_1 12@3 \"@\" // @\n");

        Assert.Equal([(TokenType.Identifier, "a"), (TokenType.Undefined, "@"), (TokenType.Identifier, "b"), (TokenType.Identifier, "é_1"), (TokenType.Undefined, "12@3"), (TokenType.String, "\"@\""), (TokenType.Eof, "")],
            list.Tokens.Select(token => (token.Type, list.GetText(token))));
        Assert.False(AgentLabLexer.IsUnknownCharacterAt("a@b", 0));
        Assert.False(AgentLabLexer.IsUnknownCharacterAt("a@b", 3));
        Assert.False(AgentLabLexer.IsUnknownCharacterAt("a@b", -1));
        Assert.Contains("Invalid number 12@3", CheckCommands("SetShadow({}, 12@3, 10.0, 0);").Message);
    }

    // The editor diagnoses on the task pool while other scripts compile
    [Fact]
    public void DiagnosesCanRunInParallel()
    {
        var expected = Diagnose(Broken).Errors.Select(error => error.ToString()).ToList();

        var diagnosed = Within(() => Enumerable.Range(0, 32).AsParallel().Select(i => AgentLabCompiler.Diagnose(i % 2 == 0 ? Broken : Valid, Definitions)).ToList());

        for (var i = 0; i < diagnosed.Count; i++)
        {
            Assert.Equal(i % 2 == 0 ? expected : new List<string>(), diagnosed[i].Errors.Select(error => error.ToString()));
        }
    }

    // Every check through a deadline: one that never ends fails its test instead of the run
    private static AgentLabDiagnostics Diagnose(string script, string definitions = Definitions) => Within(() => AgentLabCompiler.Diagnose(script, definitions));

    private static AgentLabDiagnostics DiagnoseCommands(string script) => Within(() => AgentLabCompiler.DiagnoseCommands(script, Definitions));

    private static AgentLabCompiler.CompilerStatus Check(string script, string definitions = Definitions) => Within(() => AgentLabCompiler.Check(script, definitions));

    private static AgentLabCompiler.CompilerStatus CheckCommands(string script) => Within(() => AgentLabCompiler.CheckCommands(script, Definitions));

    private static AgentLabCompiler.CompilerResult Compile(string script) => Within(() => AgentLabCompiler.Compile(script, Ps2Options()));

    private static T Within<T>(Func<T> check)
    {
        var task = Task.Run(check);
        Assert.True(task.Wait(Patience), "The check never ended");
        return task.Result;
    }

    // What a diagnostic says, the text it's about and which time that text comes in the script
    private static (string Message, string Text, int Occurrence) Place(string script, AgentLabDiagnostic diagnostic)
    {
        Assert.NotNull(diagnostic.Span);
        var text = script.Substring(diagnostic.Offset, diagnostic.Length);
        var occurrence = 0;
        for (var at = script.IndexOf(text, StringComparison.Ordinal); at >= 0 && at < diagnostic.Offset; at = script.IndexOf(text, at + 1, StringComparison.Ordinal))
        {
            occurrence++;
        }

        // the messages of the symbol pass end with ! here and there
        return (diagnostic.Message.TrimEnd('!'), text, occurrence);
    }

    // The line and column are the offset's
    private static void AssertWhere(string script, AgentLabDiagnostic diagnostic)
    {
        var lines = script[..diagnostic.Offset].Split('\n');
        Assert.Equal((lines.Length, lines[^1].Length + 1), (diagnostic.Line, diagnostic.Column));
        Assert.Equal($"({diagnostic.Line}:{diagnostic.Column}) {diagnostic.Message}", diagnostic.ToString());
    }

    private static string Rebuild(AgentLabTokenList list)
    {
        var text = new StringBuilder();
        for (var i = 0; i < list.Tokens.Count; i++)
        {
            foreach (var trivia in list.LeadingTrivia(i))
            {
                text.Append(list.GetText(trivia));
            }

            text.Append(list.GetText(list.Tokens[i]));
            foreach (var trivia in list.TrailingTrivia(i))
            {
                text.Append(list.GetText(trivia));
            }
        }

        return text.ToString();
    }

    private static AgentLabCompiler.CompilerOptions Ps2Options()
    {
        return new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = Definitions, Resolver = new DefaultCompilerResolver(new DefaultGraphResolver())
        };
    }
}
