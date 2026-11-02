using System.Globalization;
using System.Text;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.Blueprints;

// Made-up scripts of blueprints of nodes, read with the PS2 version's definitions
internal static class BlueprintScripts
{
    public const string Definitions = "ActionDefinitionsPs2.lab";

    // A starter of two assigners, two consts, a completion, if and else body, a packet a state uses, a condition with a parameter, packed
    // arguments, a hex word and a state ending the behaviour
    public static readonly string Graph = """
        [StartFrom(Idle)]
        [Priority(1)]
        behaviour TEST {

           starter {
              assigner = {
                 AssignType = ME;
              }
              assigner = {
                 AssignType = GLOBAL_AGENT;
                 RefListIndex = 3;
              }
           }

           const SPEED = 2.5;
           const COUNT = 3;

           [Interrupting]
           state Idle() {
              completion {
                 execute Walk;
              }
              if IsCollidable() > 0.5 {
                 DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});
                 NextKey();
                 execute Walk;
              }
              else {
                 window = 0.2;
                 execute Idle;
              }
           }

           packet ControlPacket_1 {
              data {
                 MoveSpeed = 2.5;
              }
           }

           [ControlPacket(ControlPacket_1)]
           state Walk() {
              if CounterValue(COUNT) < 0.25 {
                 SetKey({index = 1});
                 TurnSenseOff(0x00000004);
                 NextKey();
                 execute Idle;
              }
           }


           state Done() {
           }

        }

        """.ReplaceLineEndings("\n");

    public static AgentLabScript Parse(string text) => AgentLabScript.Parse(text, Definitions);

    // Of the sizes of the game's graphs (a median of 5 states, at most 59; bodies with a few commands each), packets now and then, consts
    // and a starter in some
    public static string Random(Random random, int? states = null)
    {
        var count = states ?? (random.NextDouble() < 0.6 ? random.Next(1, 7) : random.Next(5, 30));
        var text = new StringBuilder("behaviour RANDOM {\n");
        if (random.NextDouble() < 0.4)
        {
            text.Append("   starter {\n");
            for (var i = random.Next(1, 4); i > 0; i--)
            {
                text.Append(i % 2 == 0 ? "      assigner = {\n         AssignType = GLOBAL_AGENT;\n         RefListIndex = 2;\n      }\n" : "      assigner = {\n         AssignType = ME;\n      }\n");
            }

            text.Append("   }\n");
        }

        var consts = random.Next(0, 3);
        for (var i = 0; i < consts; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"   const SPEED_{i} = {i}.5;\n");
        }

        for (var state = 0; state < count; state++)
        {
            if (random.NextDouble() < 0.3)
            {
                text.Append(CultureInfo.InvariantCulture, $"   packet ControlPacket_{state} {{\n      data {{\n         MoveSpeed = 1.5;\n      }}\n   }}\n");
                text.Append(CultureInfo.InvariantCulture, $"   [ControlPacket(ControlPacket_{state})]\n");
            }

            text.Append(CultureInfo.InvariantCulture, $"   state State_{state}() {{\n");
            for (var body = random.Next(0, 4); body > 0; body--)
            {
                text.Append(random.NextDouble() < 0.7 ? "      if IsCollidable() > 0.5 {\n" : "      else {\n");
                for (var command = random.Next(0, 6); command > 0; command--)
                {
                    text.Append(random.Next(3) switch
                    {
                        0 => "         NextKey();\n",
                        1 => consts > 0 ? "         NowMoveForwards(SPEED_0);\n" : "         NowMoveForwards(1.0);\n",
                        _ => "         DoAnimation({slotCount = 1}, 0.2, 0.0, 0.0, 0.0, {});\n"
                    });
                }

                var target = random.NextDouble() < 0.5 ? Math.Min(count - 1, state + 1) : random.Next(count);
                text.Append(CultureInfo.InvariantCulture, $"         execute State_{target};\n      }}\n");
            }

            text.Append("   }\n");
        }

        return text.Append("}\n").ToString();
    }
}
