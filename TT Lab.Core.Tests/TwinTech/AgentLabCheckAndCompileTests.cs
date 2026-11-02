using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using CompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Compiler.DefaultGraphResolver;
using DecompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Decompiler.DefaultGraphResolver;

namespace TT_Lab.Tests.TwinTech;

// What the check passes compiles to what it says, and what a compile refuses the check refuses with the same error: operations, a
// condition's parameter, a control packet's data and settings, nesting (BP5's review found where they parted, R2)
public class AgentLabCheckAndCompileTests
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    private static AgentLabCompiler.CompilerOptions Options()
    {
        var graphs = new CompilerGraphResolver();
        graphs.AddNewGraphRef("TEST", 12);
        return new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = Definitions, Resolver = new DefaultCompilerResolver(graphs)
        };
    }

    private static string Behaviour(string commands, string consts = "", string condition = "Random()", string packet = "") =>
        $"behaviour TEST {{\n{consts}{packet}{(packet == "" ? "" : "   [ControlPacket(P)]\n")}   state S() {{\n      if {condition} > 0.5 {{\n         {commands}\n      }}\n   }}\n}}\n";

    private static ITwinBehaviourGraph Graph(string script)
    {
        var result = AgentLabCompiler.Compile(script, Options());
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message + "\n" + script);
        return result.Get<ITwinBehaviourGraph>();
    }

    private static List<ITwinBehaviourCommand> Commands(string commands)
    {
        var result = AgentLabCompiler.CompileCommands(commands, Options());
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        return result.Get<ITwinBehaviourCommandPack>().Commands;
    }

    // The check, the diagnosis and the compile all stop at the same error, at the text named
    private static string Refused(string script, string at)
    {
        var diagnosis = AgentLabCompiler.Diagnose(script, Definitions);
        var check = AgentLabCompiler.Check(script, Definitions);
        var compiled = AgentLabCompiler.Compile(script, Options()).CompilerStatus;

        var error = diagnosis.FirstError;
        Assert.NotNull(error);
        Assert.Equal(AgentLabDiagnosticSeverity.Error, error.Severity);
        Assert.True(check.IsError);
        Assert.Equal((error.Line, error.Column, error.ToString()), (check.Line, check.Column, check.Message));
        Assert.Equal((check.Line, check.Column, check.Message), (compiled.Line, compiled.Column, compiled.Message));
        Assert.Equal(at, script.Substring(error.Offset, error.Length));
        return error.Message;
    }

    private static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);

    // An operation is worked out wherever a value goes: arguments, fields, consts, control packet data and a condition's parameter. It had
    // no value in the compiler: (1 + 2) as an argument passed the check and failed the build, a packet's data got its byte and no float,
    // and a const of one failed the build
    [Fact]
    public void OperationsCompileToTheirValues()
    {
        // an argument and a condition's parameter take an operation in parentheses, a field, a const and a packet's data as it is
        var commands = Commands("AddLives((2 * 3 - 1));\nAddLives(-(2 + 3));\nDoAnimation({slotCount = 1 + 1}, (0.5 + 0.25), 1, 1, ((1.5 + 2) * 2), {slots0 = 2 * 4});\nAddLives((7 / 2));");
        Assert.Equal(5u, commands[0].Arguments[0]);
        Assert.Equal(unchecked((uint)-5), commands[1].Arguments[0]);
        Assert.Equal(2u, commands[2].Arguments[0] & 0xF);
        Assert.Equal(TaggedValue.FromFloat(0.75f), commands[2].Arguments[1]);
        Assert.Equal(Bits(7.0f), commands[2].Arguments[4]);
        Assert.Equal(8u, commands[2].Arguments[5] & 0xFF);
        Assert.Equal(3u, commands[3].Arguments[0]);

        var packet = "   packet P {\n      data {\n         MoveSpeed = (1.0 + 2.0);\n         KeyIndex = 2 + 1;\n         TurnSpeed = HALF * 3;\n      }\n   }\n";
        var graph = Graph(Behaviour("AddLives(X);\n         DoAnimation({}, 1, 1, 1, Y, {});", "   const X = 1 + 2;\n   const Y = X * 2.5;\n   const HALF = 1 / 2.0;\n", "HeadLookingAtFocus((X - 1))", packet));
        var state = graph.ScriptStates[0];
        var data = state.ControlPacket;
        Assert.Equal([Bits(3.0f), 3u, Bits(1.5f)], data.Floats);
        Assert.Equal((0, 1, 2), (data.Bytes[(int)TwinBehaviourControlPacket.ControlPacketData.MoveSpeed], data.Bytes[(int)TwinBehaviourControlPacket.ControlPacketData.KeyIndex],
            data.Bytes[(int)TwinBehaviourControlPacket.ControlPacketData.TurnSpeed]));
        Assert.Equal(3u, state.Bodies[0].Commands[0].Arguments[0]);
        Assert.Equal(Bits(7.5f), state.Bodies[0].Commands[1].Arguments[4]);
        Assert.Equal(2, state.Bodies[0].Condition.Parameter);
    }

    // What has no value in the compiler is an error of the check as well
    [Theory]
    [InlineData("AddLives((1 / 0));", "", "Division by zero", "(1 / 0)")]
    [InlineData("AddLives(ZERO);", "   const ZERO = 3 / (1 - 1);\n", "Division by zero", "3 / (1 - 1)")]
    [InlineData("AddLives((2147483647 + 1));", "", "2147483647+1 is past what a 32 bit integer holds", "(2147483647 + 1)")]
    [InlineData("AddLives((-2147483647 - 2));", "", "-2147483647-2 is past what a 32 bit integer holds", "(-2147483647 - 2)")]
    [InlineData("AddLives((Prop(2) + 1));", "", "Binary operation + of TaggedLiteral and IntegerType isn't supported", "(Prop(2) + 1)")]
    [InlineData("DoAnimation({slotCount = 8 + 8}, 1, 1, 1, 1, {});", "", "Field slotCount takes 0 to 15, not 16", "slotCount")]
    [InlineData("DoAnimation({slotCount = MANY}, 1, 1, 1, 1, {});", "   const MANY = 16;\n", "Field slotCount takes 0 to 15, not 16", "slotCount")]
    [InlineData("DoAnimation({slotCount = -MANY}, 1, 1, 1, 1, {});", "   const MANY = 1;\n", "Field slotCount takes 0 to 15, not -1", "slotCount")]
    public void OperationsTheCompilerCantWorkOutAreErrors(string commands, string consts, string message, string at)
    {
        Assert.Equal(message, Refused(Behaviour(commands, consts), at));
    }

    // A condition's parameter is an integer of 15 bits, the high bits of the condition's word; a float threw an invalid cast in the build
    [Theory]
    [InlineData("HeadLookingAtFocus(1.5)", "", "Expected IntegerType but got FloatType for parameter headExitPoint of HeadLookingAtFocus", "1.5")]
    [InlineData("HeadLookingAtFocus(true)", "", "Expected IntegerType but got BooleanType for parameter headExitPoint of HeadLookingAtFocus", "true")]
    [InlineData("HeadLookingAtFocus(Prop(1))", "", "Expected IntegerType but got TaggedLiteral for parameter headExitPoint of HeadLookingAtFocus", "Prop(1)")]
    [InlineData("HeadLookingAtFocus(AWAY)", "   const AWAY = 0.5;\n", "Expected IntegerType but got FloatType for parameter headExitPoint of HeadLookingAtFocus", "AWAY")]
    [InlineData("HeadLookingAtFocus(40000)", "", "Parameter headExitPoint of HeadLookingAtFocus takes 0 to 32767, not 40000", "40000")]
    [InlineData("HeadLookingAtFocus(-1)", "", "Parameter headExitPoint of HeadLookingAtFocus takes 0 to 32767, not -1", "-1")]
    [InlineData("HeadLookingAtFocus((0x7FFF + 1))", "", "Parameter headExitPoint of HeadLookingAtFocus takes 0 to 32767, not 32768", "(0x7FFF + 1)")]
    public void ConditionParametersAreIntegersOfFifteenBits(string condition, string consts, string message, string at)
    {
        Assert.Equal(message, Refused(Behaviour("AddLives(1);", consts, condition), at));
    }

    // A control packet's data is named the way the compiler and the decompiler name it (TumbleData, SpinData, TwistData): the check had
    // Tumble, Spin and Twist, which failed the build, and refused the decompiler's names. Only data and settings are set in a packet
    [Fact]
    public void ControlPacketsHaveTheCompilersDataAndSettings()
    {
        var packet = "   packet P {\n      settings {\n         Rotates = true;\n      }\n      data {\n         TumbleData = 0.5;\n         SpinData = 1.5;\n         TwistData = 2.5;\n      }\n   }\n";
        var data = Graph(Behaviour("AddLives(1);", packet: packet)).ScriptStates[0].ControlPacket;
        Assert.Equal([Bits(0.5f), Bits(1.5f), Bits(2.5f)], data.Floats);
        Assert.Equal((0, 1, 2), (data.Bytes[(int)TwinBehaviourControlPacket.ControlPacketData.TumbleData], data.Bytes[(int)TwinBehaviourControlPacket.ControlPacketData.SpinData],
            data.Bytes[(int)TwinBehaviourControlPacket.ControlPacketData.TwistData]));
        Assert.True(data.Rotates);

        // the decompiler's text of the packet reads and compiles back to it (the graph read from its bytes, which number its states)
        var graph = new PS2BehaviourGraph { Name = "TEST", StartState = 0 };
        graph.SetID(12);
        graph.ScriptStates = [new PS2BehaviourState { ControlPacket = data, Bodies = [] }];
        graph.Compile();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        graph.Write(writer);
        var read = new PS2BehaviourGraph();
        read.Read(new BinaryReader(new MemoryStream(stream.ToArray())), (int)stream.Length);
        var script = AgentLabDecompiler.Decompile(read, new DecompilerGraphResolver(new DefaultStarterResolver(null, null)));
        Assert.Contains("SpinData = 1.5;", script);
        Assert.False(AgentLabCompiler.Check(script, Definitions).IsError, AgentLabCompiler.Check(script, Definitions).Message);
        Assert.Equal(data.Floats, Graph(script).ScriptStates[0].ControlPacket.Floats);
    }

    [Theory]
    [InlineData("data {\n         Spin = 1.0;\n      }", "Undefined control packet data Spin, the data is SpinData", "Spin")]
    [InlineData("data {\n         Tumble = 1.0;\n      }", "Undefined control packet data Tumble, the data is TumbleData", "Tumble")]
    [InlineData("data {\n         RefListIndex = 1;\n      }", "Undefined control packet data RefListIndex", "RefListIndex")]
    [InlineData("data {\n         Translates = true;\n      }", "Undefined control packet data Translates, Translates is a control packet's setting", "Translates")]
    [InlineData("data {\n         AddLives = 1;\n      }", "Undefined control packet data AddLives", "AddLives")]
    [InlineData("settings {\n         MoveSpeed = 1.0;\n      }", "Undefined control packet setting MoveSpeed, MoveSpeed is a control packet's data", "MoveSpeed")]
    [InlineData("settings {\n         RefListIndex = 1;\n      }", "Undefined control packet setting RefListIndex", "RefListIndex")]
    public void ControlPacketsTakeNothingElse(string block, string message, string at)
    {
        Assert.Equal(message, Refused(Behaviour("AddLives(1);", packet: $"   packet P {{\n      {block}\n   }}\n"), at));
    }

    // A const may hold an enum's value, typed by that enum (through the consts it names too): a packet's enum settings and an assigner's enum
    // fields take a const of their enum, and compile to exactly what the value written there does (CHASE_SPACE is PARENT_SPACE's number)
    [Fact]
    public void ConstsOfAnEnumsValueCompileToTheValuesBytes()
    {
        static string Script(string consts, string space, string motion, string rotate, string acceleration, string axes, string type) =>
            "behaviour TEST {\n" +
            "   starter {\n" +
            "      assigner = {\n" +
            $"         AssignType = {type};\n" +
            "         RefListIndex = 3;\n" +
            "      }\n" +
            "   }\n" +
            "\n" +
            consts +
            "   packet P {\n" +
            "      settings {\n" +
            $"         Space = {space};\n" +
            $"         Motion = {motion};\n" +
            $"         ContinuousRotate = {rotate};\n" +
            $"         AccelerationFunction = {acceleration};\n" +
            $"         Axes = {axes};\n" +
            "      }\n" +
            "   }\n" +
            "\n" +
            "   [ControlPacket(P)]\n" +
            "   state S() {\n" +
            "      if Random() > 0.5 {\n" +
            "         AddLives(1);\n" +
            "      }\n" +
            "   }\n" +
            "}\n";

        var literal = AgentLabCompiler.Compile(Script("", "CHASE_SPACE", "SMOOTH_PATH", "NATURAL_ROLL", "SMOOTH_CURVE", "Z_NATURAL", "GLOBAL_AGENT"), Options());
        var consts = "   const PLACE = CHASE_SPACE;\n   const MOVING = SMOOTH_PATH;\n   const SAME = MOVING;\n   const ROLL = NATURAL_ROLL;\n" +
                     "   const CURVE = SMOOTH_CURVE;\n   const AXIS = Z_NATURAL;\n   const WHO = GLOBAL_AGENT;\n\n";
        var script = Script(consts, "PLACE", "SAME", "ROLL", "CURVE", "AXIS", "WHO");
        Assert.False(AgentLabCompiler.Diagnose(script, Definitions).HasErrors);
        var named = AgentLabCompiler.Compile(script, Options());
        Assert.False(named.CompilerStatus.IsError, named.CompilerStatus.Message);

        var packet = named.Get<ITwinBehaviourGraph>().ScriptStates[0].ControlPacket;
        Assert.Equal((TwinBehaviourControlPacket.SpaceType.PARENT_SPACE, TwinBehaviourControlPacket.MotionType.SMOOTH_PATH, TwinBehaviourControlPacket.ContinuousRotateType.NATURAL_ROLL,
            TwinBehaviourControlPacket.AccelFunction.SMOOTH_CURVE, TwinBehaviourControlPacket.NaturalAxes.Z_NATURAL), (packet.Space, packet.Motion, packet.ContinuousRotate,
            packet.AccelerationFunction, packet.Axes));
        Assert.Equal(TwinBehaviourAssigner.AssignTypeID.GLOBAL_AGENT, named.Get<TwinBehaviourStarter>().Assigners[0].AssignType);
        Assert.Equal(AgentLabFormatTests.Bytes(literal.Get<ITwinBehaviourGraph>()), AgentLabFormatTests.Bytes(named.Get<ITwinBehaviourGraph>()));
        Assert.Equal(AgentLabFormatTests.Bytes(literal.Get<TwinBehaviourStarter>()), AgentLabFormatTests.Bytes(named.Get<TwinBehaviourStarter>()));
    }

    // A const of an enum's value goes only where a value of that enum does, an enum's place takes no const of another kind, each error naming
    // both; the same for an enum's value written there
    [Theory]
    [InlineData("Space = MOVING;", "MOVING is a value of Motion, Space takes a value of Space", "MOVING")]
    [InlineData("Space = NO_MOTION;", "NO_MOTION is a value of Motion, Space takes a value of Space", "NO_MOTION")]
    [InlineData("Space = COUNT;", "COUNT is an integer, Space takes a value of Space", "COUNT")]
    [InlineData("Space = SPEED;", "SPEED is a float, Space takes a value of Space", "SPEED")]
    [InlineData("Translates = PLACE;", "PLACE is a value of Space, Translates takes true or false", "PLACE")]
    [InlineData("AssignType = PLACE;", "PLACE is a value of Space, AssignType takes a value of AssignType", "PLACE")]
    [InlineData("MoveSpeed = PLACE;", "PLACE is a value of Space, MoveSpeed takes a float", "PLACE")]
    [InlineData("KeyIndex = PLACE;", "PLACE is a value of Space, KeyIndex takes an integer", "PLACE")]
    [InlineData("MoveSpeed = InstanceFloat[PLACE];", "PLACE is a value of Space, the index of InstanceFloat takes an integer", "PLACE")]
    [InlineData("MoveSpeed = InstanceFloat[CURRENT_SPACE];", "CURRENT_SPACE is a value of Space, the index of InstanceFloat takes an integer", "CURRENT_SPACE")]
    [InlineData("RefListIndex = PLACE;", "PLACE is a value of Space, RefListIndex takes an integer", "PLACE")]
    public void AnEnumsPlaceTakesItsOwnEnumsValues(string line, string message, string at)
    {
        var consts = "   const PLACE = CURRENT_SPACE;\n   const MOVING = SMOOTH_PATH;\n   const COUNT = 3;\n   const SPEED = 1.5;\n";
        var name = line[..line.IndexOf(' ')];
        var assigner = name is "AssignType" or "RefListIndex" ? $"   starter {{\n      assigner = {{\n         {line}\n      }}\n   }}\n" : "";
        var packet = assigner.Length > 0 ? ""
            : $"   packet P {{\n      {(name is "MoveSpeed" or "KeyIndex" ? "data" : "settings")} {{\n         {line}\n      }}\n   }}\n";
        var script = Behaviour("AddLives(1);", assigner + consts, packet: packet);
        Assert.Equal(message, Refused(script, at));
    }

    // Where a number goes a const of an enum's value is an error naming its enum (a field's at its name, like its other errors)
    [Theory]
    [InlineData("AddLives(PLACE);", "Random()", "PLACE is a value of Space, parameter lives of AddLives takes a number", "PLACE")]
    [InlineData("DoAnimation({slotCount = PLACE}, 1, 1, 1, 1, {});", "Random()", "PLACE is a value of Space, field slotCount takes an integer", "slotCount")]
    [InlineData("DoAnimation({loops = PLACE}, 1, 1, 1, 1, {});", "Random()", "PLACE is a value of Space, field loops takes true or false", "loops")]
    [InlineData("AddLives(1);", "HeadLookingAtFocus(PLACE)", "PLACE is a value of Space, parameter headExitPoint of HeadLookingAtFocus takes an integer", "PLACE")]
    public void AConstOfAnEnumsValueIsNoNumber(string commands, string condition, string message, string at)
    {
        Assert.Equal(message, Refused(Behaviour(commands, "   const PLACE = CURRENT_SPACE;\n", condition), at));
    }

    [Fact]
    public void AConstOfAnEnumsValueIsNoBodysValue()
    {
        var script = Behaviour("AddLives(1);", "   const PLACE = CURRENT_SPACE;\n").Replace("if Random() > 0.5 {", "if Random() > PLACE {");
        Assert.Equal("PLACE is a value of Space, threshold takes a number", Refused(script, "PLACE"));
    }

    // Values nest a few levels deep in a script, but a parse going one level deeper for every parenthesis, sign and tagged literal and the
    // checks walking an operation's levels ran the stack out and ended the program
    [Fact]
    public void NestingDeeperThanAnyScriptIsAnError()
    {
        const int most = 256;
        string Nested(int depth, string open, string close) => "AddLives(" + string.Concat(Enumerable.Repeat(open, depth)) + "7" + string.Concat(Enumerable.Repeat(close, depth)) + ");";

        Assert.Equal(7u, Commands(Nested(200, "(", ")"))[0].Arguments[0]);
        Assert.Equal(7u, Commands(Nested(80, "-(-", ")"))[0].Arguments[0]);
        foreach (var (script, at) in new[]
                 {
                     (Nested(most + 1, "(", ")"), "AddLives(".Length + most),
                     (Nested(100000, "(", ")"), "AddLives(".Length + most),
                     (Nested(100000, "-", ""), "AddLives(".Length + most),
                     ("AddLives((1" + string.Concat(Enumerable.Repeat(" + 1", 100000)) + "));", "AddLives((1".Length + (most - 1) * 4 + 1),
                     ("AddLives((1" + string.Concat(Enumerable.Repeat(" * 1", 300)) + "));", "AddLives((1".Length + (most - 1) * 4 + 1)
                 })
        {
            var error = AgentLabCompiler.DiagnoseCommands(script, Definitions).SyntaxError;
            Assert.NotNull(error);
            Assert.Equal(($"Values can't be nested more than {most} deep", at), (error.Message, error.Offset));
            Assert.Equal(error.ToString(), AgentLabCompiler.CheckCommands(script, Definitions).Message);
            Assert.True(AgentLabCompiler.CompileCommands(script, Options()).CompilerStatus.IsError);
        }

        Assert.Equal(1u + most - 1, Commands("AddLives((1" + string.Concat(Enumerable.Repeat(" + 1", most - 1)) + "));")[0].Arguments[0]);
    }
}
