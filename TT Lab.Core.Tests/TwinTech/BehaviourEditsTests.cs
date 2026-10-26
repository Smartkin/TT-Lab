using TT_Lab.AssetData.Code.Behaviour;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using DecompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Decompiler.DefaultGraphResolver;
using DefaultStarterResolver = Twinsanity.AgentLab.Resolvers.Decompiler.DefaultStarterResolver;

namespace TT_Lab.Tests.TwinTech;

public class BehaviourEditsTests
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    // A script in the decompiler's layout: a starter, a completion, if and else body, a state with its own packet, one ending the behaviour
    private static readonly string Base = """
        [StartFrom(Idle)]
        [Priority(1)]
        behaviour TEST {

           starter {
              assigner = {
                 AssignType = ME;
              }
           }

           [Interrupting]
           state Idle("7") {
              completion {
                 execute Walk;
              }
              if IsCollidable() > 0.5 {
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
              if Random() < 0.25 {
                 SetKey({index = 1});
                 NextKey();
                 execute Idle;
              }
           }


           state Done() {
           }

        }

        """.ReplaceLineEndings("\n");

    private const string IfBody = "      if IsCollidable() > 0.5 {\n         NextKey();\n         execute Walk;\n      }\n";
    private const string ElseBody = "      else {\n         window = 0.2;\n         execute Idle;\n      }\n";
    private const string WalkPacket = "   packet ControlPacket_1 {\n      data {\n         MoveSpeed = 2.5;\n      }\n   }\n";

    [Fact]
    public void AStateGoesAfterTheLastWithTheBlankLinesBetweenStates()
    {
        var change = BehaviourEdits.AddState(AgentLabScript.Parse(Base), Definitions);
        var expected = Replaced(Base, "   state Done() {\n   }\n", "   state Done() {\n   }\n\n\n   state State_3() {\n   }\n");

        Assert.Equal(expected, Changed(change));
        Assert.Equal(("Added state State_3", 0), (change.Description, change.Renames.Count));
        Assert.Equal(Replaced(expected, "State_3", "Jump"), Edit(Base, script => BehaviourEdits.AddState(script, Definitions, "Jump")));
        // the decompiler's blank line before and after the only state, after a starter too
        Assert.Equal("behaviour A {\n\n   state State_0() {\n   }\n\n}\n", Edit("behaviour A {\n}\n", script => BehaviourEdits.AddState(script, Definitions)));
        Assert.Equal("behaviour A {\n\n   starter {\n   }\n\n   state State_0() {\n   }\n\n}\n",
            Edit("behaviour A {\n\n   starter {\n   }\n}\n", script => BehaviourEdits.AddState(script, Definitions)));
    }

    [Fact]
    public void NewNamesAreTheDecompilersOrTheNextFreeOne()
    {
        var script = AgentLabScript.Parse(Base);
        Assert.Equal("State_3", BehaviourEdits.NewStateName(script, Definitions));
        Assert.Equal("State_4", BehaviourEdits.NewStateName(AgentLabScript.Parse(Base.Replace("Done", "State_3")), Definitions));
        Assert.Equal("ControlPacket_2", BehaviourEdits.NewControlPacketName(script, "Done"));
        Assert.Equal("ControlPacket_3", BehaviourEdits.NewControlPacketName(AgentLabScript.Parse(Base.Replace("   starter {", "   const ControlPacket_2 = 1;\n   starter {")), "Done"));
    }

    [Fact]
    public void AStateGoesWithItsPacketTheExecutesGoingToItAndItsStartFrom()
    {
        var walkRemoved = """
            [StartFrom(Idle)]
            [Priority(1)]
            behaviour TEST {

               starter {
                  assigner = {
                     AssignType = ME;
                  }
               }

               [Interrupting]
               state Idle("7") {
                  completion {
                  }
                  if IsCollidable() > 0.5 {
                     NextKey();
                  }
                  else {
                     window = 0.2;
                     execute Idle;
                  }
               }


               state Done() {
               }

            }

            """.ReplaceLineEndings("\n");
        // the first state's blank line comes back before the packet that's first now, like the decompiler writes it
        var idleRemoved = """
            [Priority(1)]
            behaviour TEST {

               starter {
                  assigner = {
                     AssignType = ME;
                  }
               }
               packet ControlPacket_1 {
                  data {
                     MoveSpeed = 2.5;
                  }
               }

               [ControlPacket(ControlPacket_1)]
               state Walk() {
                  if Random() < 0.25 {
                     SetKey({index = 1});
                     NextKey();
                  }
               }


               state Done() {
               }

            }

            """.ReplaceLineEndings("\n");

        Assert.Equal(walkRemoved, Edit(Base, script => BehaviourEdits.RemoveState(script, "Walk")));
        Assert.Equal(idleRemoved, Edit(Base, script => BehaviourEdits.RemoveState(script, "Idle")));
        Assert.Equal(Replaced(Base, "\n\n   state Done() {\n   }\n", ""), Edit(Base, script => BehaviourEdits.RemoveState(script, "Done")));
        // a packet declared apart goes once nothing uses it; between two states the longer of the runs around the one taken out stays
        var apart = Replaced(Replaced(Base, WalkPacket + "\n", ""), "   state Done() {\n   }\n", "   state Done() {\n   }\n\n" + WalkPacket);
        var walkGone = Edit(apart, script => BehaviourEdits.RemoveState(script, "Walk"));
        Assert.EndsWith("         execute Idle;\n      }\n   }\n\n\n   state Done() {\n   }\n\n}\n", walkGone);
        Assert.DoesNotContain("packet", walkGone);
    }

    [Fact]
    public void ARenameRenamesTheStatesNameItsExecutesAndStartFromAndCompilesTheSame()
    {
        var script = AgentLabScript.Parse(Base);
        var change = BehaviourEdits.RenameState(script, "Idle", "Rest", Definitions);

        Assert.Equal(Base.Replace("Idle", "Rest"), Changed(change));
        Assert.Equal(new Dictionary<string, string> { ["Idle"] = "Rest" }, change.Renames);
        Assert.Equal("Renamed state Idle to Rest", change.Description);
        // the names alone: no whitespace or comment around them
        var names = script.Behaviour!.States.SelectMany(state => state.Bodies).Where(body => body.Execute?.Target == "Idle").Select(body => body.Execute!.TargetSpan)
            .Append(script.Behaviour.States[0].NameSpan).Append(script.Behaviour.StartFrom!.ValueSpan!.Value).ToList();
        Assert.Equal(4, change.Edits.Count);
        Assert.All(change.Edits, edit => Assert.Contains(names, name => name.Contains(edit.Span)));
        Assert.Equal(Compiled(Base), Compiled(change.NewText));
        Assert.True(BehaviourEdits.RenameState(script, "Idle", "Idle", Definitions).IsEmpty);
    }

    [Fact]
    public void TheStartStateIsReplacedOrPutInFirst()
    {
        var walk = Replaced(Base, "[StartFrom(Idle)]", "[StartFrom(Walk)]");

        Assert.Equal(walk, Edit(Base, script => BehaviourEdits.SetStartState(script, "Walk")));
        Assert.Equal(walk, Edit(Replaced(Base, "[StartFrom(Idle)]\n", ""), script => BehaviourEdits.SetStartState(script, "Walk")));
        Assert.Equal("[StartFrom(S)]\nbehaviour A {\n   state S() {\n   }\n}\n", Edit("behaviour A {\n   state S() {\n   }\n}\n", script => BehaviourEdits.SetStartState(script, "S")));
        Assert.True(BehaviourEdits.SetStartState(AgentLabScript.Parse(Base), "Idle").IsEmpty);
    }

    [Fact]
    public void BodiesGoAfterTheLastOrFirstForACompletion()
    {
        Assert.Equal(Replaced(Base, "         execute Idle;\n      }\n   }\n\n\n", "         execute Idle;\n      }\n      if IsCollidable() > 0.5 {\n      }\n   }\n\n\n"),
            Edit(Base, script => BehaviourEdits.AddBody(script, "Walk", BodyKind.If, "IsCollidable")));
        Assert.Equal(Replaced(Base, "   state Walk() {\n", "   state Walk() {\n      completion {\n      }\n"),
            Edit(Base, script => BehaviourEdits.AddBody(script, "Walk", BodyKind.Completion)));
        Assert.Equal(Replaced(Base, "   state Done() {\n   }\n", "   state Done() {\n      if HeadLookingAtFocus(2) < 0.75 {\n      }\n   }\n"),
            Edit(Base, script => BehaviourEdits.AddBody(script, "Done", BodyKind.If, "HeadLookingAtFocus", "2", true, "0.75")));
        Assert.Equal(Replaced(Base, "   state Done() {\n   }\n", "   state Done() {\n      else {\n      }\n   }\n"),
            Edit(Base, script => BehaviourEdits.AddBody(script, "Done", BodyKind.Else)));
    }

    [Fact]
    public void ABodyGoesWithItsLinesAndAFirstOneWithSkipFirstBody()
    {
        Assert.Equal(Replaced(Base, IfBody, ""), Edit(Base, script => BehaviourEdits.RemoveBody(script, "Idle", 1)));
        Assert.Equal(Replaced(Base, "      completion {\n         execute Walk;\n      }\n", ""), Edit(Base, script => BehaviourEdits.RemoveBody(script, "Idle", 0)));
        var skipping = Replaced(Base, "   [ControlPacket(ControlPacket_1)]\n", "   [ControlPacket(ControlPacket_1)]\n   [SkipFirstBody]\n");
        Assert.Equal(Replaced(Base, "      if Random() < 0.25 {\n         SetKey({index = 1});\n         NextKey();\n         execute Idle;\n      }\n", ""),
            Edit(skipping, script => BehaviourEdits.RemoveBody(script, "Walk", 0)));
    }

    [Fact]
    public void BodiesMoveWithTheirLinesAndCompileInTheirNewOrder()
    {
        var moved = Edit(Base, script => BehaviourEdits.MoveBody(script, "Idle", 2, 1));

        Assert.Equal(Replaced(Base, IfBody + ElseBody, ElseBody + IfBody), moved);
        Assert.Equal(Base, Edit(moved, script => BehaviourEdits.MoveBody(script, "Idle", 1, 2)));
        var before = CompiledGraph(Base).ScriptStates[0].Bodies;
        var after = CompiledGraph(moved).ScriptStates[0].Bodies;
        Assert.Equal(new[] { before[0], before[2], before[1] }.Select(Describe), after.Select(Describe));
        Assert.True(BehaviourEdits.MoveBody(AgentLabScript.Parse(Base), "Idle", 1, 1).IsEmpty);
    }

    [Fact]
    public void AConditionsPartsAreReplacedAndAnElsesKeywordBecomesTheHead()
    {
        Assert.Equal(Replaced(Base, "if Random() < 0.25", "if IsCollidable() > 0.25"),
            Edit(Base, script => BehaviourEdits.SetCondition(script, "Walk", 0, "IsCollidable", null, false, "0.25")));
        Assert.Equal(Replaced(Base, "if Random() < 0.25", "if HeadLookingAtFocus(2) < 0.75"),
            Edit(Base, script => BehaviourEdits.SetCondition(script, "Walk", 0, "HeadLookingAtFocus", "2", true, "0.75")));
        // only what changed: the parameter of a call kept
        var change = BehaviourEdits.SetCondition(AgentLabScript.Parse(Base), "Walk", 0, "Random", null, true, "0.5");
        Assert.Equal(Replaced(Base, "if Random() < 0.25", "if Random() < 0.5"), Changed(change));
        Assert.Single(change.Edits);
        // an else's threshold is in the head now
        var thresholdElse = Replaced(Base, "      else {\n         window = 0.2;\n", "      else {\n         threshold = 1.0;\n         window = 0.2;\n");
        Assert.Equal(Replaced(Base, "      else {\n", "      if Random() < 0.75 {\n"), Edit(thresholdElse, script => BehaviourEdits.SetCondition(script, "Idle", 2, "Random", null, true, "0.75")));
    }

    [Fact]
    public void ABodysKindIsItsKeywordAndAnIfsThresholdBecomesAStatement()
    {
        Assert.Equal(Replaced(Base, "      if Random() < 0.25 {\n", "      else {\n         threshold = 0.25;\n"), Edit(Base, script => BehaviourEdits.SetBodyKind(script, "Walk", 0, BodyKind.Else)));
        Assert.Equal(Replaced(Base, "      completion {\n", "      else {\n"), Edit(Base, script => BehaviourEdits.SetBodyKind(script, "Idle", 0, BodyKind.Else)));
        // 0.5 is what an else has without a statement
        Assert.Equal(Replaced(Base, "      if IsCollidable() > 0.5 {\n", "      else {\n"), Edit(Base, script => BehaviourEdits.SetBodyKind(script, "Idle", 1, BodyKind.Else)));
        // a completion block marks the first body itself, [SkipFirstBody] goes
        var skipping = Replaced(Base, "   [ControlPacket(ControlPacket_1)]\n", "   [ControlPacket(ControlPacket_1)]\n   [SkipFirstBody]\n");
        Assert.Equal(Replaced(Base, "      if Random() < 0.25 {\n", "      completion {\n         threshold = 0.25;\n"),
            Edit(skipping, script => BehaviourEdits.SetBodyKind(script, "Walk", 0, BodyKind.Completion)));
        Assert.True(BehaviourEdits.SetBodyKind(AgentLabScript.Parse(Base), "Idle", 0, BodyKind.Completion).IsEmpty);
    }

    [Fact]
    public void ValuesAreTheirStatementsInTheDecompilersOrderOrAnIfsHead()
    {
        Assert.Equal(Replaced(Base, "window = 0.2;", "window = 0.5;"), Edit(Base, script => BehaviourEdits.SetBodyValue(script, "Idle", 2, BodyValue.Window, "0.5")));
        Assert.Equal(Replaced(Base, "         window = 0.2;\n", ""), Edit(Base, script => BehaviourEdits.SetBodyValue(script, "Idle", 2, BodyValue.Window, null)));
        Assert.Equal(Replaced(Base, "         window = 0.2;\n", "         window = 0.2;\n         weight = 4.0;\n"),
            Edit(Base, script => BehaviourEdits.SetBodyValue(script, "Idle", 2, BodyValue.Weight, "4.0")));
        Assert.Equal(Replaced(Base, "         window = 0.2;\n", "         threshold = 1.0;\n         window = 0.2;\n"),
            Edit(Base, script => BehaviourEdits.SetBodyValue(script, "Idle", 2, BodyValue.Threshold, "1.0")));
        Assert.Equal(Replaced(Base, "if Random() < 0.25", "if Random() < Prop(3)"), Edit(Base, script => BehaviourEdits.SetBodyValue(script, "Walk", 0, BodyValue.Threshold, "Prop(3)")));
        Assert.Equal(Replaced(Base, "      if IsCollidable() > 0.5 {\n", "      if IsCollidable() > 0.5 {\n         window = 1.5;\n"),
            Edit(Base, script => BehaviourEdits.SetBodyValue(script, "Idle", 1, BodyValue.Window, "1.5")));
        Assert.True(BehaviourEdits.SetBodyValue(AgentLabScript.Parse(Base), "Idle", 1, BodyValue.Weight, null).IsEmpty);
        // restart goes after the values, before the commands
        Assert.Equal(Replaced(Base, "      if IsCollidable() > 0.5 {\n", "      if IsCollidable() > 0.5 {\n         restart = true;\n"),
            Edit(Base, script => BehaviourEdits.SetRestart(script, "Idle", 1, true)));
        var restarting = Edit(Base, script => BehaviourEdits.SetRestart(script, "Idle", 2, true));
        Assert.Equal(Replaced(Base, "         window = 0.2;\n", "         window = 0.2;\n         restart = true;\n"), restarting);
        Assert.Equal(Base, Edit(restarting, script => BehaviourEdits.SetRestart(script, "Idle", 2, false)));
        Assert.Equal(restarting, Edit(Replaced(restarting, "restart = true;", "restart = false;"), script => BehaviourEdits.SetRestart(script, "Idle", 2, true)));
    }

    [Fact]
    public void CommandsGoOnLinesOfTheirOwnWithTheirComments()
    {
        Assert.Equal(Replaced(Base, "         NextKey();\n         execute Idle;", "         NextKey();\n         SetKey({index = 2}); // two\n         execute Idle;"),
            Edit(Base, script => BehaviourEdits.InsertCommands(script, "Walk", 0, 2, "SetKey({index = 2}); // two")));
        // two written on one line become two, a comment on a line of its own stays one
        Assert.Equal(Replaced(Base, "         SetKey({index = 1});\n         NextKey();\n", "         SetKey({index = 1});\n         // more\n         NextKey();\n         SetKey({index = 2});\n         NextKey();\n"),
            Edit(Base, script => BehaviourEdits.InsertCommands(script, "Walk", 0, 1, "// more\nNextKey(); SetKey({index = 2});")));
        // into a body of none, before its execute
        Assert.Equal(Replaced(Base, "      completion {\n", "      completion {\n         NextKey();\n"), Edit(Base, script => BehaviourEdits.InsertCommands(script, "Idle", 0, 0, "NextKey();")));
        Assert.Equal(Replaced(Base, "SetKey({index = 1});", "SetKey({index = 3});"), Edit(Base, script => BehaviourEdits.ReplaceCommand(script, "Walk", 0, 0, "SetKey({index = 3});")));
        Assert.Equal(Replaced(Base, "         SetKey({index = 1});\n", "         NextKey();\n         NextKey();\n"),
            Edit(Base, script => BehaviourEdits.ReplaceCommand(script, "Walk", 0, 0, "NextKey(); NextKey();")));
        // a comment goes on a line of its own, it would take in what's after the command on its line
        Assert.Equal("behaviour A {\n   state S() {\n      else {\n         SetKey({index = 1}); // one\n         NextKey();\n      }\n   }\n}\n",
            Edit("behaviour A {\n   state S() {\n      else {\n         NextKey(); NextKey();\n      }\n   }\n}\n", script => BehaviourEdits.ReplaceCommand(script, "S", 0, 0, "SetKey({index = 1}); // one")));
        Assert.Equal(Replaced(Base, "         SetKey({index = 1});\n", ""), Edit(Base, script => BehaviourEdits.RemoveCommand(script, "Walk", 0, 0)));
        var moved = Edit(Base, script => BehaviourEdits.MoveCommand(script, "Walk", 0, 0, 1));
        Assert.Equal(Replaced(Base, "         SetKey({index = 1});\n         NextKey();\n", "         NextKey();\n         SetKey({index = 1});\n"), moved);
        Assert.Equal(Base, Edit(moved, script => BehaviourEdits.MoveCommand(script, "Walk", 0, 1, 0)));
    }

    // A command written over lines takes the script's end of line, its lines after the first as far past the body's indent as they were
    // past the line it started on in the text; a string's own line ends stay as they are
    [Fact]
    public void ACommandWrittenOverLinesTakesTheScriptsLineEndsAndIndent()
    {
        const string commandLines = "         NextKey();\n         execute Idle;";
        var crlf = Base.Replace("\n", "\r\n");
        var change = BehaviourEdits.InsertCommands(AgentLabScript.Parse(crlf), "Walk", 0, 2, "SetKey({index = 1,\nblendTimeGiven = true});");

        Assert.Equal(Replaced(Base, commandLines, "         NextKey();\n         SetKey({index = 1,\n         blendTimeGiven = true});\n         execute Idle;").Replace("\n", "\r\n"), Changed(change));
        Assert.Equal("Added 1 command to body 0 of Walk", change.Description);
        // past the line it started on, the text's own indent left out
        var hanging = Replaced(Base, commandLines, "         NextKey();\n         SetKey({index = 1,\n            blendTimeGiven = true}); // set\n         execute Idle;");
        Assert.Equal(hanging, Edit(Base, script => BehaviourEdits.InsertCommands(script, "Walk", 0, 2, "SetKey({index = 1,\n   blendTimeGiven = true}); // set")));
        Assert.Equal(hanging, Edit(Base, script => BehaviourEdits.InsertCommands(script, "Walk", 0, 2, "      SetKey({index = 1,\r\n         blendTimeGiven = true}); // set")));
        // a line of nothing has no indent, a comment between its tokens stays on its line
        Assert.Equal(Replaced(Base, commandLines, "         NextKey();\n         SetKey({index = 1, // first\n\n         blendTimeGiven = true});\n         execute Idle;").Replace("\n", "\r\n"),
            Edit(crlf, script => BehaviourEdits.InsertCommands(script, "Walk", 0, 2, "SetKey({index = 1, // first\n  \nblendTimeGiven = true});")));
        Assert.Contains("         NextKey();\r\n         Say(\"one\n  two\");\r\n         execute Idle;", Edit(crlf, script => BehaviourEdits.InsertCommands(script, "Walk", 0, 2, "Say(\"one\n  two\");")));
        // in a command's place, on lines of their own
        Assert.Equal(Replaced(crlf, "         SetKey({index = 1});\r\n", "         SetKey({index = 2,\r\n            blendTimeGiven = true});\r\n"),
            Edit(crlf, script => BehaviourEdits.ReplaceCommand(script, "Walk", 0, 0, "SetKey({index = 2,\n   blendTimeGiven = true});")));
        Assert.Equal("behaviour A {\n   state S() {\n      else {\n         SetKey({index = 1,\n         blendTimeGiven = true});\n      }\n   }\n}\n",
            Edit("behaviour A {\n   state S() {\n      else { NextKey(); }\n   }\n}\n", script => BehaviourEdits.ReplaceCommand(script, "S", 0, 0, "SetKey({index = 1,\nblendTimeGiven = true});")));
    }

    // A body's commands edited as one text: what's from its first command to its last goes, the commands written take its place on lines
    // of their own; the comments above the first and after the last on its line stay, nothing written takes them all out
    [Fact]
    public void ABodysCommandsAreReplacedAsOneText()
    {
        const string walkCommands = "         SetKey({index = 1});\n         NextKey();\n";
        var change = BehaviourEdits.ReplaceCommands(AgentLabScript.Parse(Base), "Walk", 0, "ClearTrail();");
        Assert.Equal(Replaced(Base, walkCommands, "         ClearTrail();\n"), Changed(change));
        Assert.Equal("Changed the commands of body 0 of Walk", change.Description);
        Assert.Equal(Replaced(Base, walkCommands, "         NextKey();\n         // then\n         ClearTrail(); // last\n"),
            Edit(Base, script => BehaviourEdits.ReplaceCommands(script, "Walk", 0, "NextKey();\n   // then\nClearTrail(); // last")));
        // The text taken back as it was is the script again
        Assert.Equal(Base, Edit(Base, script => BehaviourEdits.ReplaceCommands(script, "Walk", 0, "SetKey({index = 1});\n         NextKey();")));

        const string commented = "behaviour A {\n   state S() {\n      else {\n         // first\n         NextKey(); // one\n         ClearTrail(); // two\n         execute S;\n      }\n   }\n}\n";
        Assert.Equal(Replaced(commented, "         NextKey(); // one\n         ClearTrail(); // two\n", "         StopMoving(); // two\n"),
            Edit(commented, script => BehaviourEdits.ReplaceCommands(script, "S", 0, "StopMoving();")));
        Assert.Equal(Replaced(commented, "         // first\n         NextKey(); // one\n         ClearTrail(); // two\n", ""),
            Edit(commented, script => BehaviourEdits.ReplaceCommands(script, "S", 0, "  ")));

        // A body of none gets them the way they're put in, the script's end of line taken
        var crlf = Base.Replace("\n", "\r\n");
        Assert.Equal(Replaced(crlf, "      completion {\r\n", "      completion {\r\n         NextKey();\r\n         ClearTrail();\r\n"),
            Edit(crlf, script => BehaviourEdits.ReplaceCommands(script, "Idle", 0, "NextKey(); ClearTrail();")));
        Assert.True(BehaviourEdits.ReplaceCommands(AgentLabScript.Parse(Base), "Idle", 0, "").IsEmpty);
        // A single line block takes lines of its own for commands written over lines
        Assert.Equal("behaviour A {\n   state S() {\n      else {\n         NextKey();\n         ClearTrail();\n      }\n   }\n}\n",
            Edit("behaviour A {\n   state S() {\n      else { StopMoving(); StopMoving(); }\n   }\n}\n", script => BehaviourEdits.ReplaceCommands(script, "S", 0, "NextKey();\nClearTrail();")));

        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.ReplaceCommands(AgentLabScript.Parse(Base), "Walk", 0, "NextKey("));
        // Only comments are no commands
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.ReplaceCommands(AgentLabScript.Parse(Base), "Walk", 0, "// none"));
    }

    // A comment between a keyword and the name or brace after it is trivia like any other: the keyword is still the token before them
    [Fact]
    public void CommentsAfterAKeywordStayWithIt()
    {
        const string behaviour = "behaviour // the director\nTEST {\n   state S() {\n   }\n}\n";
        Assert.Equal("[Priority(1)]\n[GraphPriority(3)]\n" + behaviour, Edit("[Priority(1)]\n" + behaviour, script => BehaviourEdits.SetGraphPriority(script, 3)));
        Assert.Equal("[StartFrom(S)]\n[Priority(2)]\n" + behaviour, Edit("[StartFrom(S)]\n" + behaviour, script => BehaviourEdits.SetPriority(script, 2)));
        const string state = "\n   [ControlPacket(P)]\n   state S() {\n   }\n}\n";
        const string data = "behaviour A {\n   packet P {\n      data // what it moves by\n      {\n         MoveSpeed = 2.5;\n      }\n   }\n" + state;
        Assert.Equal(Replaced(data, "      data // what", "      settings {\n         Space = WORLD_SPACE;\n      }\n      data // what"),
            Edit(data, script => BehaviourEdits.SetPacketValue(script, "P", PacketBlock.Settings, "Space", "WORLD_SPACE")));
        // a packet's block spread onto lines of its own with its keyword
        const string settings = "behaviour A {\n   packet P { settings // how\n      { Space = WORLD_SPACE; } }\n" + state;
        Assert.Equal("behaviour A {\n   packet P {\n      settings // how\n      { Space = WORLD_SPACE; }\n      data {\n         Yaw = 1.0;\n      }\n   }\n" + state,
            Edit(settings, script => BehaviourEdits.SetPacketValue(script, "P", PacketBlock.Data, "Yaw", "1.0")));
        Assert.Equal("behaviour A {\n   packet P {\n      settings // how\n      {\n         Space = WORLD_SPACE;\n         Motion = CONSTANT_VEL;\n      }\n   }\n" + state,
            Edit(settings, script => BehaviourEdits.SetPacketValue(script, "P", PacketBlock.Settings, "Motion", "CONSTANT_VEL")));
        // a keyword is the lexer's in any case
        const string upper = "behaviour A {\n   packet P { DATA { MoveSpeed = 2.5; } }\n" + state;
        Assert.Equal("behaviour A {\n   packet P {\n      settings {\n         Space = WORLD_SPACE;\n      }\n      DATA { MoveSpeed = 2.5; }\n   }\n" + state,
            Edit(upper, script => BehaviourEdits.SetPacketValue(script, "P", PacketBlock.Settings, "Space", "WORLD_SPACE")));
    }

    [Fact]
    public void AnExecutesStateIsReplacedPutInLastOrTakenOut()
    {
        Assert.Equal(Replaced(Base, "         execute Idle;\n      }\n   }\n\n\n", "         execute Done;\n      }\n   }\n\n\n"), Edit(Base, script => BehaviourEdits.SetExecute(script, "Walk", 0, "Done")));
        var noExecute = Replaced(Base, "         NextKey();\n         execute Walk;\n", "         NextKey();\n");
        Assert.Equal(noExecute, Edit(Base, script => BehaviourEdits.SetExecute(script, "Idle", 1, null)));
        Assert.Equal(Base, Edit(noExecute, script => BehaviourEdits.SetExecute(script, "Idle", 1, "Walk")));
        // a body of nothing else gets it on its own
        Assert.Equal(Replaced(Base, "   state Done() {\n   }\n", "   state Done() {\n      else {\n         execute Idle;\n      }\n   }\n"),
            Edit(Replaced(Base, "   state Done() {\n   }\n", "   state Done() {\n      else {\n      }\n   }\n"), script => BehaviourEdits.SetExecute(script, "Done", 0, "Idle")));
    }

    [Fact]
    public void AStatesAttributesGoInTheDecompilersOrder()
    {
        Assert.Equal(Replaced(Base, "   [ControlPacket(ControlPacket_1)]\n", "   [ControlPacket(ControlPacket_1)]\n   [Interrupting]\n"), Edit(Base, script => BehaviourEdits.SetInterrupting(script, "Walk", true)));
        Assert.Equal(Replaced(Base, "   [Interrupting]\n", ""), Edit(Base, script => BehaviourEdits.SetInterrupting(script, "Idle", false)));
        Assert.True(BehaviourEdits.SetInterrupting(AgentLabScript.Parse(Base), "Idle", true).IsEmpty);
        Assert.Equal(Replaced(Base, "   [Interrupting]\n", "   [Interrupting]\n   [SkipFirstBody]\n"), Edit(Base, script => BehaviourEdits.SetSkipFirstBody(script, "Idle", true)));
        Assert.Equal(Replaced(Base, "   state Done() {\n", "   [SkipFirstBody]\n   state Done() {\n"), Edit(Base, script => BehaviourEdits.SetSkipFirstBody(script, "Done", true)));
        // an attribute on its state's line: before what comes after it in the order, on that line
        var inline = Replaced(Base, "   [Interrupting]\n   state Idle", "   [Interrupting] state Idle");
        Assert.Equal(Replaced(inline, "   [Interrupting] state Idle", "   [UseObjectSlot(OnTouch)]\n   [Interrupting] state Idle").Replace("Idle(\"7\")", "Idle()"),
            Edit(inline, script => BehaviourEdits.SetObjectSlot(script, "Idle", "OnTouch")));
        Assert.Equal(Replaced(inline, "   [Interrupting] state Idle", "   [Interrupting] [SkipFirstBody] state Idle"), Edit(inline, script => BehaviourEdits.SetSkipFirstBody(script, "Idle", true)));
        Assert.Equal(Replaced(inline, "   [Interrupting] state Idle", "   state Idle"), Edit(inline, script => BehaviourEdits.SetInterrupting(script, "Idle", false)));
    }

    [Fact]
    public void AStateRunsAChildOrAnObjectSlot()
    {
        Assert.Equal(Replaced(Base, "state Walk()", "state Walk(COM_RUN)"), Edit(Base, script => BehaviourEdits.SetChild(script, "Walk", "COM_RUN")));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle()"), Edit(Base, script => BehaviourEdits.SetChild(script, "Idle", null)));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle('say \"hi\"')"), Edit(Base, script => BehaviourEdits.SetChild(script, "Idle", "say \"hi\"")));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle(\"state\")"), Edit(Base, script => BehaviourEdits.SetChild(script, "Idle", "state")));
        var slotted = Edit(Base, script => BehaviourEdits.SetObjectSlot(script, "Idle", "OnTouch"));
        Assert.Equal(Replaced(Base, "   [Interrupting]\n   state Idle(\"7\")", "   [UseObjectSlot(OnTouch)]\n   [Interrupting]\n   state Idle()"), slotted);
        Assert.Equal(Replaced(slotted, "[UseObjectSlot(OnTouch)]", "[UseObjectSlot(OnSpawn)]"), Edit(slotted, script => BehaviourEdits.SetObjectSlot(script, "Idle", "OnSpawn")));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle(COM_X)"), Edit(slotted, script => BehaviourEdits.SetChild(script, "Idle", "COM_X")));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle()"), Edit(slotted, script => BehaviourEdits.SetObjectSlot(script, "Idle", null)));
        // a child by its index is its number, the decompiler's way of a child nothing names, which compiles to the index; "153" is a name
        var numbered = Edit(Base, script => BehaviourEdits.SetChild(script, "Idle", 153));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle(153)"), numbered);
        Assert.Equal(153, CompiledGraph(numbered).ScriptStates[0].BehaviourIndexOrSlot);
        Assert.Equal(Replaced(Base, "state Walk()", "state Walk(0)"), Edit(Base, script => BehaviourEdits.SetChild(script, "Walk", 0)));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle()"), Edit(Base, script => BehaviourEdits.SetChild(script, "Idle", AgentLabFormat.NoChild)));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle(32767)"), Edit(slotted, script => BehaviourEdits.SetChild(script, "Idle", 32767)));
        Assert.Equal(Replaced(Base, "state Idle(\"7\")", "state Idle(\"153\")"), Edit(Base, script => BehaviourEdits.SetChild(script, "Idle", "153")));
        Assert.Equal("Made Idle run behaviour 153", BehaviourEdits.SetChild(AgentLabScript.Parse(Base), "Idle", 153).Description);
    }

    // A decompiled child nothing names is its number: set to a behaviour and back as it's written, the text comes back and compiles to it
    [Fact]
    public void AChildWrittenAsItsNumberComesBackAsItsNumber()
    {
        var (graph, starter) = AgentLabFormatTests.MakeUpGraph();
        var text = AgentLabDecompiler.Decompile(graph, new DecompilerGraphResolver(new DefaultStarterResolver(starter, null))).ReplaceLineEndings("\n");
        var script = AgentLabScript.Parse(text);
        var child = script.Behaviour!.FindState("State_0")!.Child;
        Assert.Equal(("7", true, AgentLabReferenceForm.Number), (child.Reference, child.IsName, child.Form));

        var named = Edit(text, s => BehaviourEdits.SetChild(s, "State_0", "COM_X"));
        Assert.Contains("state State_0(COM_X) {", named);
        var back = Edit(named, s => SetChildAsWritten(s, "State_0", child));
        Assert.Equal(text, back);
        Assert.Equal(7, CompiledGraph(back).ScriptStates[0].BehaviourIndexOrSlot);
    }

    [Fact]
    public void PacketsAreDeclaredRightAboveTheirStateWithItsBlankLines()
    {
        var withPacket = Edit(Base, script => BehaviourEdits.AddControlPacket(script, "Done"));
        Assert.Equal(Replaced(Base, "   }\n\n\n   state Done() {\n", "   }\n\n" + NewPacket("ControlPacket_2") + "\n   [ControlPacket(ControlPacket_2)]\n   state Done() {\n"), withPacket);
        Assert.Equal(Base, Edit(withPacket, script => BehaviourEdits.RemoveControlPacket(script, "Done")));
        // the blank lines on either side of the declaration stay
        Assert.Equal(Replaced(Base, WalkPacket + "\n   [ControlPacket(ControlPacket_1)]\n", "\n"), Edit(Base, script => BehaviourEdits.RemoveControlPacket(script, "Walk")));
        // with a name
        Assert.Contains("   packet Moves {\n", Edit(Base, script => BehaviourEdits.AddControlPacket(script, "Done", "Moves")));
        // a comment of nothing above keeps its blank line
        var commented = Replaced(Base, "   }\n\n\n   state Done() {\n", "   }\n\n   // later\n\n   state Done() {\n");
        Assert.Equal(Replaced(commented, "   // later\n\n   state Done() {\n", "   // later\n\n" + NewPacket("ControlPacket_2") + "   [ControlPacket(ControlPacket_2)]\n   state Done() {\n"),
            Edit(commented, script => BehaviourEdits.AddControlPacket(script, "Done")));
        Assert.Equal(commented, Edit(Edit(commented, script => BehaviourEdits.AddControlPacket(script, "Done")), script => BehaviourEdits.RemoveControlPacket(script, "Done")));
    }

    [Fact]
    public void ASharedPacketIsCopiedForTheState()
    {
        var shared = Replaced(Base, "   state Done() {\n", "   [ControlPacket(ControlPacket_1)]\n   state Done() {\n");

        var copied = Edit(shared, script => BehaviourEdits.CopyControlPacket(script, "Done"));

        Assert.Equal(Replaced(shared, "   }\n\n\n   [ControlPacket(ControlPacket_1)]\n   state Done() {\n",
            "   }\n\n" + WalkPacket.Replace("ControlPacket_1", "ControlPacket_2") + "\n   [ControlPacket(ControlPacket_2)]\n   state Done() {\n"), copied);
        Assert.Equal(new[] { "Walk" }, AgentLabScript.Parse(copied).Behaviour!.FindPacket("ControlPacket_1")!.UsedBy);
        // a packet no other state uses goes with its state's [ControlPacket]
        Assert.Equal(Replaced(shared, "   [ControlPacket(ControlPacket_1)]\n   state Done() {\n", "   state Done() {\n"), Edit(shared, script => BehaviourEdits.RemoveControlPacket(script, "Done")));
    }

    [Fact]
    public void APacketsValuesAreReplacedPutInOrTakenOut()
    {
        Assert.Equal(Replaced(Base, "MoveSpeed = 2.5;", "MoveSpeed = 3.0;"), Edit(Base, script => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Data, "MoveSpeed", "3.0")));
        Assert.Equal(Replaced(Base, "         MoveSpeed = 2.5;\n", "         MoveSpeed = 2.5;\n         Yaw = InstanceFloat[2];\n"),
            Edit(Base, script => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Data, "Yaw", "InstanceFloat[2]")));
        Assert.Equal(Replaced(Base, "         MoveSpeed = 2.5;\n", ""), Edit(Base, script => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Data, "MoveSpeed", null)));
        // a block made where the decompiler writes it, settings in its order
        var withSettings = Edit(Base, script => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Settings, "Motion", "CONSTANT_VEL"));
        Assert.Equal(Replaced(Base, "   packet ControlPacket_1 {\n", "   packet ControlPacket_1 {\n      settings {\n         Motion = CONSTANT_VEL;\n      }\n"), withSettings);
        Assert.Equal(Replaced(withSettings, "         Motion = CONSTANT_VEL;\n", "         Space = CURRENT_SPACE;\n         Motion = CONSTANT_VEL;\n"),
            Edit(withSettings, script => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Settings, "Space", "CURRENT_SPACE")));
        Assert.Equal(Replaced(withSettings, "         Motion = CONSTANT_VEL;\n", "         Motion = CONSTANT_VEL;\n         Stalls = true;\n"),
            Edit(withSettings, script => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Settings, "Stalls", "true")));
        var settingsOnly = Replaced(withSettings, "      data {\n         MoveSpeed = 2.5;\n      }\n", "");
        Assert.Equal(Replaced(withSettings, "MoveSpeed = 2.5;", "Yaw = 1.0;"), Edit(settingsOnly, script => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Data, "Yaw", "1.0")));
    }

    [Fact]
    public void PrioritiesAreReplacedPutInInTheirOrderOrTakenOff()
    {
        Assert.Equal(Replaced(Base, "[Priority(1)]", "[Priority(5)]"), Edit(Base, script => BehaviourEdits.SetPriority(script, 5)));
        Assert.Equal(Replaced(Base, "[Priority(1)]\n", ""), Edit(Base, script => BehaviourEdits.SetPriority(script, null)));
        Assert.Equal(Replaced(Base, "[Priority(1)]\n", "[Priority(1)]\n[GraphPriority(3)]\n"), Edit(Base, script => BehaviourEdits.SetGraphPriority(script, 3)));
        Assert.True(BehaviourEdits.SetGraphPriority(AgentLabScript.Parse(Base), null).IsEmpty);
        Assert.Equal("[StartFrom(S)]\n[Priority(2)]\nbehaviour A {\n   state S() {\n   }\n}\n",
            Edit("[StartFrom(S)]\nbehaviour A {\n   state S() {\n   }\n}\n", script => BehaviourEdits.SetPriority(script, 2)));
        Assert.Equal("[Priority(2)]\nbehaviour A { state S() { } }", Edit("behaviour A { state S() { } }", script => BehaviourEdits.SetPriority(script, 2)));
    }

    [Fact]
    public void CommentsGoWithWhatTheyreAboveAndStayWhereTheyreOfNothing()
    {
        var commented = """
            [StartFrom(Idle)]
            behaviour TEST {
               // Idle waits
               state Idle() {
                  // when touched
                  if IsCollidable() > 0.5 { // head
                     NextKey(); // a key
                     // go on
                     execute Walk;
                  }

                  // floating in Idle
               }

               // floating between

               // Walk walks
               state Walk() { // Walk's line
               }
            }

            """.ReplaceLineEndings("\n");

        Assert.Equal("behaviour TEST {\n   // floating between\n\n   // Walk walks\n   state Walk() { // Walk's line\n   }\n}\n", Edit(commented, script => BehaviourEdits.RemoveState(script, "Idle")));
        Assert.Equal(Replaced(commented, "      // when touched\n      if IsCollidable() > 0.5 { // head\n         NextKey(); // a key\n         // go on\n         execute Walk;\n      }\n\n", ""),
            Edit(commented, script => BehaviourEdits.RemoveBody(script, "Idle", 0)));
        Assert.Equal(Replaced(commented, "         NextKey(); // a key\n", ""), Edit(commented, script => BehaviourEdits.RemoveCommand(script, "Idle", 0, 0)));
        Assert.Equal(Replaced(commented, "         // go on\n         execute Walk;\n", ""), Edit(commented, script => BehaviourEdits.SetExecute(script, "Idle", 0, null)));
        // the comments naming it stay as they are
        Assert.Equal(Replaced(Replaced(commented, "execute Walk;", "execute Run;"), "state Walk()", "state Run()"), Edit(commented, script => BehaviourEdits.RenameState(script, "Walk", "Run", Definitions)));
        Assert.Equal(Replaced(commented, "   state Walk() { // Walk's line\n   }\n", "   state Walk() { // Walk's line\n   }\n\n   state State_2() {\n   }\n"),
            Edit(commented, script => BehaviourEdits.AddState(script, Definitions)));
        Assert.Equal(Replaced(commented, "      if IsCollidable() > 0.5 { // head\n", "      if IsCollidable() > 0.75 { // head\n"),
            Edit(commented, script => BehaviourEdits.SetBodyValue(script, "Idle", 0, BodyValue.Threshold, "0.75")));
    }

    [Fact]
    public void CrLfScriptsGetCrLfLines()
    {
        var crlf = Base.Replace("\n", "\r\n");

        Assert.Equal(Edit(Base, script => BehaviourEdits.AddState(script, Definitions)).Replace("\n", "\r\n"), Edit(crlf, script => BehaviourEdits.AddState(script, Definitions)));
        Assert.Equal(Edit(Base, script => BehaviourEdits.AddControlPacket(script, "Done")).Replace("\n", "\r\n"), Edit(crlf, script => BehaviourEdits.AddControlPacket(script, "Done")));
        Assert.Equal(Edit(Base, script => BehaviourEdits.RemoveState(script, "Walk")).Replace("\n", "\r\n"), Edit(crlf, script => BehaviourEdits.RemoveState(script, "Walk")));
        Assert.Equal(Edit(Base, script => BehaviourEdits.MoveBody(script, "Idle", 2, 1)).Replace("\n", "\r\n"), Edit(crlf, script => BehaviourEdits.MoveBody(script, "Idle", 2, 1)));
        Assert.Equal(Edit(Base, script => BehaviourEdits.InsertCommands(script, "Walk", 0, 1, "NextKey(); NextKey();")).Replace("\n", "\r\n"),
            Edit(crlf, script => BehaviourEdits.InsertCommands(script, "Walk", 0, 1, "NextKey(); NextKey();")));
        Assert.Equal(Edit(Base, script => BehaviourEdits.SetInterrupting(script, "Done", true)).Replace("\n", "\r\n"), Edit(crlf, script => BehaviourEdits.SetInterrupting(script, "Done", true)));
    }

    // The new graph's template indents each of its levels 4 spaces
    [Fact]
    public void FourSpaceScriptsGetTheirIndent()
    {
        var template = BehaviourGraphData.Template.ReplaceLineEndings("\n");

        Assert.Equal(Replaced(template, "    state NextState() {\n    }\n", "    state NextState() {\n        else {\n        }\n    }\n"),
            Edit(template, script => BehaviourEdits.AddBody(script, "NextState", BodyKind.Else)));
        Assert.Equal(Replaced(template, "    state NextState() {\n    }\n", "    state NextState() {\n    }\n\n    state State_2() {\n    }\n"),
            Edit(template, script => BehaviourEdits.AddState(script, Definitions)));
        Assert.Equal(Replaced(template, "            execute NextState;\n        }\n    }\n", "            NextKey();\n            execute NextState;\n        }\n    }\n"),
            Edit(template, script => BehaviourEdits.InsertCommands(script, "StartingState", 1, 0, "NextKey();")));
        // a packet goes above the state's own comment, the blank line under the comments of nothing above staying
        var packet = AgentLabFormat.Text(AgentLabFormat.NewControlPacket("ControlPacket_1"), "    ", "    ", "\n");
        Assert.Contains(" its child behaviour and timer\n\n" + packet + "    // A state without bodies ends the behaviour\n    [ControlPacket(ControlPacket_1)]\n    state NextState() {\n",
            Edit(template, script => BehaviourEdits.AddControlPacket(script, "NextState")));
        Assert.Contains("\n            SetKey({index = 2});\n            // tfloat", Edit(template, script => BehaviourEdits.InsertCommands(script, "StartingState", 0, 1, "SetKey({index = 2});")));
    }

    [Fact]
    public void BlocksOnOneLineAreSpreadOntoLinesFirst()
    {
        const string single = "behaviour A { state S() { else { NextKey(); } } }";

        Assert.Equal("behaviour A {\n   state S() {\n      else { NextKey(); }\n      if Random() > 0.25 {\n      }\n   }\n}",
            Edit(single, script => BehaviourEdits.AddBody(script, "S", BodyKind.If, "Random", threshold: "0.25")));
        Assert.Equal("behaviour A {\n   state S() {\n      else {\n         NextKey();\n         SetKey({index = 1});\n      }\n   }\n}",
            Edit(single, script => BehaviourEdits.InsertCommands(script, "S", 0, 1, "SetKey({index = 1});")));
        Assert.Equal("behaviour A {\n   state S() { else { NextKey(); } }\n\n\n   state State_1() {\n   }\n}", Edit(single, script => BehaviourEdits.AddState(script, Definitions)));
        // what's taken out of a block on one line leaves the block on its line
        Assert.Equal("behaviour A { state S() { else { } } }", Edit(single, script => BehaviourEdits.RemoveCommand(script, "S", 0, 0)));
        Assert.Equal("behaviour A { state S() { } }", Edit(single, script => BehaviourEdits.RemoveBody(script, "S", 0)));
        // blocks of nothing, and members sharing a line
        Assert.Equal("behaviour A {\n   state S() {\n      else {\n      }\n   }\n}\n", Edit("behaviour A {\n   state S() {}\n}\n", script => BehaviourEdits.AddBody(script, "S", BodyKind.Else)));
        Assert.Equal("behaviour A {\n   state S() {\n      else {\n         NextKey();\n         NextKey();\n      }\n   }\n}\n",
            Edit("behaviour A {\n   state S() {\n      else { NextKey();NextKey(); }\n   }\n}\n", script => BehaviourEdits.MoveCommand(script, "S", 0, 0, 1)));
    }

    // What an edit does and its inverse undoes gives back the text it was made of
    [Fact]
    public void InverseEditsGiveTheTextBack()
    {
        var (graph, starter) = AgentLabFormatTests.MakeUpGraph();
        var decompiled = AgentLabFormatTests.Decompile(graph, starter);
        // the default resolver's children, numbers
        var numbered = AgentLabDecompiler.Decompile(graph, new DecompilerGraphResolver(new DefaultStarterResolver(starter, null))).ReplaceLineEndings("\n");
        foreach (var text in new[] { Base, decompiled, numbered, Base.Replace("state Idle(\"7\")", "state Idle(7)"), Base.Replace("\n", "\r\n") })
        {
            var script = AgentLabScript.Parse(text);
            var states = script.Behaviour!.States.Select(state => state.Name).ToList();
            AssertInverse(text, s => BehaviourEdits.AddState(s, Definitions, "Extra"), s => BehaviourEdits.RemoveState(s, "Extra"));
            foreach (var state in script.Behaviour.States)
            {
                AssertInverse(text, s => BehaviourEdits.RenameState(s, state.Name, "Renamed", Definitions), s => BehaviourEdits.RenameState(s, "Renamed", state.Name, Definitions));
                AssertInverse(text, s => BehaviourEdits.SetInterrupting(s, state.Name, state.Interrupting == null), s => BehaviourEdits.SetInterrupting(s, state.Name, state.Interrupting != null));
                AssertInverse(text, s => BehaviourEdits.AddBody(s, state.Name, BodyKind.Else), s => BehaviourEdits.RemoveBody(s, state.Name, state.Bodies.Count));
                if (state.ControlPacket == null)
                {
                    AssertInverse(text, s => BehaviourEdits.AddControlPacket(s, state.Name), s => BehaviourEdits.RemoveControlPacket(s, state.Name));
                }

                if (state.ObjectSlot == null)
                {
                    AssertInverse(text, s => BehaviourEdits.SetChild(s, state.Name, "COM_OTHER"), s => SetChildAsWritten(s, state.Name, state.Child));
                    AssertInverse(text, s => BehaviourEdits.SetChild(s, state.Name, 4321), s => SetChildAsWritten(s, state.Name, state.Child));
                }

                var completion = state.SkipFirstBody != null || state.Bodies.FirstOrDefault()?.Kind == BodyKind.Completion;
                for (var i = completion ? 1 : 0; i < state.Bodies.Count - 1; i++)
                {
                    var from = i;
                    AssertInverse(text, s => BehaviourEdits.MoveBody(s, state.Name, from, state.Bodies.Count - 1), s => BehaviourEdits.MoveBody(s, state.Name, state.Bodies.Count - 1, from));
                }

                foreach (var body in state.Bodies)
                {
                    if (body.Execute is { } execute)
                    {
                        AssertInverse(text, s => BehaviourEdits.SetExecute(s, state.Name, body.Index, states[(states.IndexOf(execute.Target) + 1) % states.Count]),
                            s => BehaviourEdits.SetExecute(s, state.Name, body.Index, execute.Target));
                    }

                    if (body.Kind == BodyKind.If)
                    {
                        AssertInverse(text, s => BehaviourEdits.SetBodyValue(s, state.Name, body.Index, BodyValue.Threshold, "0.125"),
                            s => BehaviourEdits.SetBodyValue(s, state.Name, body.Index, BodyValue.Threshold, body.Threshold!.Text));
                    }

                    for (var k = 0; k < body.Commands.Count; k++)
                    {
                        var index = k;
                        AssertInverse(text, s => BehaviourEdits.InsertCommands(s, state.Name, body.Index, index + 1, body.Commands[index].Text),
                            s => BehaviourEdits.RemoveCommand(s, state.Name, body.Index, index + 1));
                    }
                }
            }
        }
    }

    // The same change made to the bytecode decompiles to what the edit makes of the decompiled script
    [Fact]
    public void EditsWriteWhatTheDecompilerWritesOfTheSameChange()
    {
        var (graph, starter) = AgentLabFormatTests.MakeUpGraph();
        var script = AgentLabScript.Parse(AgentLabFormatTests.Decompile(graph, starter));

        Assert.Equal(After(g => g.ScriptStates.Add(new PS2BehaviourState())), Changed(BehaviourEdits.AddState(script, Definitions)));
        Assert.Equal(After(g => g.ScriptStates.RemoveAt(4)), Changed(BehaviourEdits.RemoveState(script, "State_4")));
        Assert.Equal(After(g => g.ScriptStates[1].Bodies.Reverse()), Changed(BehaviourEdits.MoveBody(script, "State_1", 0, 1)));
        Assert.Equal(After(g => g.ScriptStates[0].Bodies.RemoveAt(1)), Changed(BehaviourEdits.RemoveBody(script, "State_0", 1)));
        Assert.Equal(After(g => g.ScriptStates[1].Bodies[0].JumpToState = 3), Changed(BehaviourEdits.SetExecute(script, "State_1", 0, "State_3")));
        Assert.Equal(After(g => Jump(g.ScriptStates[1].Bodies[1], 2)), Changed(BehaviourEdits.SetExecute(script, "State_1", 1, "State_2")));
        Assert.Equal(After(g => g.ScriptStates[1].Interrupting = true), Changed(BehaviourEdits.SetInterrupting(script, "State_1", true)));
        Assert.Equal(After(g => g.ScriptStates[0].Interrupting = false), Changed(BehaviourEdits.SetInterrupting(script, "State_0", false)));
        Assert.Equal(After(g => g.ScriptStates[1].Bodies[1].RestartsState = true), Changed(BehaviourEdits.SetRestart(script, "State_1", 1, true)));
        // a child by its index is what the decompiler writes of one nothing names, no child empty parentheses
        Assert.Equal(After(g => g.ScriptStates[4].BehaviourIndexOrSlot = 153), Changed(BehaviourEdits.SetChild(script, "State_4", 153)));
        Assert.Equal(After(g => g.ScriptStates[0].BehaviourIndexOrSlot = -1), Changed(BehaviourEdits.SetChild(script, "State_0", AgentLabFormat.NoChild)));
        // the default weight follows the threshold
        Assert.Equal(After(g => Threshold(g.ScriptStates[1].Bodies[1], 0.25f)), Changed(BehaviourEdits.SetBodyValue(script, "State_1", 1, BodyValue.Threshold, "0.25")));
        Assert.Equal(After(g => Threshold(g.ScriptStates[0].Bodies[2], 0.25f)), Changed(BehaviourEdits.SetBodyValue(script, "State_0", 2, BodyValue.Threshold, "0.25")));
        foreach (var state in new[] { 1, 3, 4 })
        {
            Assert.Equal(After(g => g.ScriptStates[state].ControlPacket = new TwinBehaviourControlPacket()), Changed(BehaviourEdits.AddControlPacket(script, $"State_{state}")));
        }

        string After(Action<PS2BehaviourGraph> change)
        {
            var (changed, changedStarter) = AgentLabFormatTests.MakeUpGraph();
            change(changed);
            return AgentLabFormatTests.Decompile(AgentLabFormatTests.Read(AgentLabFormatTests.Bytes(changed)), changedStarter);
        }

        static void Jump(ITwinBehaviourStateBody body, int state)
        {
            body.HasStateJump = true;
            body.JumpToState = state;
        }

        static void Threshold(ITwinBehaviourStateBody body, float threshold)
        {
            body.Condition.Threshold = threshold;
            body.Condition.Weight = TwinBehaviourCondition.DefaultWeight(threshold);
        }
    }

    [Theory]
    [InlineData("Free", "")]
    [InlineData("Idle", "")]
    [InlineData("Walk", "A state is named Walk")]
    [InlineData("ControlPacket_1", "A control packet is named ControlPacket_1")]
    [InlineData("TEST", "The behaviour is named TEST")]
    [InlineData("NextKey", "NextKey is a command")]
    [InlineData("NowMoveBackwards", "NowMoveBackwards is the old name of the command NoOpNowMoveBackwards")]
    [InlineData("Random", "Random is a condition")]
    [InlineData("IsInExternalScript", "IsInExternalScript is the old name of the condition LinkedChunksLoaded")]
    [InlineData("OnTouch", "OnTouch is a value of ObjectBehaviourSlot")]
    [InlineData("WORLD_SPACE", "WORLD_SPACE is a value of Space")]
    [InlineData("Yaw", "Yaw is a built-in constant")]
    [InlineData("InstanceFloat", "InstanceFloat is built into AgentLab")]
    [InlineData("FieldGroup", "FieldGroup is built into AgentLab")]
    [InlineData("state", "state is a word AgentLab keeps for itself")]
    [InlineData("eof", "eof is a word AgentLab keeps for itself")]
    [InlineData("1st", "1st isn't a name")]
    [InlineData("", "A state needs a name")]
    public void AStatesNameIsOneNothingElseHas(string name, string reason)
    {
        var reasons = BehaviourEdits.WhyNotStateName(AgentLabScript.Parse(Base), name, Definitions, "Idle");

        if (reason == "")
        {
            Assert.Empty(reasons);
            return;
        }

        Assert.Contains(reasons, given => given.StartsWith(reason));
    }

    [Fact]
    public void EditsThatCantBeMadeSayWhy()
    {
        var script = AgentLabScript.Parse(Base);
        var duplicated = AgentLabScript.Parse("behaviour A {\n   state S() {\n   }\n   state S() {\n   }\n}\n");
        var shared = AgentLabScript.Parse(Replaced(Base, "   state Done() {\n", "   [ControlPacket(ControlPacket_1)]\n   state Done() {\n"));
        var refusals = new (Func<ScriptChange> Edit, string Reason)[]
        {
            (() => BehaviourEdits.AddState(AgentLabScript.Parse("behaviour A {"), Definitions), "The script doesn't read"),
            (() => BehaviourEdits.AddState(AgentLabScript.Parse("NextKey();"), Definitions), "The script isn't a behaviour graph's"),
            (() => BehaviourEdits.RemoveState(script, "Nope"), "The behaviour has no state Nope"),
            (() => BehaviourEdits.RenameState(duplicated, "S", "T", Definitions), "Two states are named S, rename one in the code"),
            (() => BehaviourEdits.AddState(script, Definitions, "Walk"), "A state can't be named Walk: A state is named Walk"),
            (() => BehaviourEdits.AddState(script, Definitions, "state"), "A state can't be named state: state is a word AgentLab keeps for itself"),
            (() => BehaviourEdits.RenameState(script, "Idle", "NextKey", Definitions), "Idle can't be renamed to NextKey: NextKey is a command"),
            (() => BehaviourEdits.RenameState(script, "Idle", "1st", Definitions), "Idle can't be renamed to 1st: 1st isn't a name"),
            (() => BehaviourEdits.AddBody(script, "Idle", BodyKind.Completion), "The first body of Idle runs on completion already"),
            (() => BehaviourEdits.AddBody(script, "Walk", BodyKind.If), "An if body needs a condition"),
            (() => BehaviourEdits.AddBody(script, "Walk", BodyKind.If, "Random", "x y"), "Random(x y) isn't a condition's call"),
            (() => BehaviourEdits.AddBody(script, "Walk", BodyKind.If, "Random", threshold: "0.5 0.5"), "The threshold 0.5 0.5 doesn't read"),
            (() => BehaviourEdits.RemoveBody(script, "Done", 0), "Done has no body 0, it has 0"),
            (() => BehaviourEdits.MoveBody(script, "Idle", 1, 0), "The first body of Idle runs on completion, it stays the first"),
            (() => BehaviourEdits.MoveBody(script, "Idle", 0, 2), "The first body of Idle runs on completion, it stays the first"),
            (() => BehaviourEdits.MoveBody(script, "Idle", 1, 3), "Idle has no body 3, it has 3"),
            (() => BehaviourEdits.SetBodyKind(script, "Idle", 1, BodyKind.Completion), "Only the first body of Idle can run on completion"),
            (() => BehaviourEdits.SetBodyValue(script, "Walk", 0, BodyValue.Threshold, null), "An if body's threshold is in its head, it stays"),
            (() => BehaviourEdits.SetBodyValue(script, "Idle", 2, BodyValue.Window, "x y"), "The window x y doesn't read"),
            (() => BehaviourEdits.SetBodyValue(script, "Walk", 0, BodyValue.Threshold, "0.5 // half"), "The threshold 0.5 // half has a comment"),
            (() => BehaviourEdits.SetCondition(script, "Walk", 0, "Random", "// x\n", false, "0.5"), "Random(// x\n) has a comment"),
            (() => BehaviourEdits.InsertCommands(script, "Walk", 0, 4, "NextKey();"), "Body 0 of Walk has 2 commands, none go in at 4"),
            (() => BehaviourEdits.InsertCommands(script, "Walk", 0, 0, "execute Idle;"), "The commands don't read"),
            (() => BehaviourEdits.InsertCommands(script, "Walk", 0, 0, ""), "The commands don't read"),
            (() => BehaviourEdits.RemoveCommand(script, "Walk", 0, 5), "Body 0 of Walk has no command 5, it has 2"),
            (() => BehaviourEdits.SetExecute(script, "Walk", 0, "1st"), "1st isn't a name a state can have"),
            (() => BehaviourEdits.SetExecute(script, "Walk", 0, "state"), "state isn't a name a state can have"),
            (() => BehaviourEdits.SetChild(script, "Walk", "a\"b'c"), "a\"b'c has both quote characters"),
            (() => BehaviourEdits.SetChild(script, "Walk", 32768), "A state's child behaviour is 0 to 32767 (-1 for none), not 32768"),
            (() => BehaviourEdits.SetChild(script, "Walk", -2), "A state's child behaviour is 0 to 32767 (-1 for none), not -2"),
            (() => BehaviourEdits.SetChild(script, "Nope", 7), "The behaviour has no state Nope"),
            (() => BehaviourEdits.SetObjectSlot(script, "Walk", "1x"), "1x isn't an object slot's name"),
            (() => BehaviourEdits.AddControlPacket(script, "Walk"), "Walk has a control packet, ControlPacket_1"),
            (() => BehaviourEdits.AddControlPacket(script, "Done", "Walk"), "A control packet can't be named Walk: A state is named Walk"),
            (() => BehaviourEdits.AddControlPacket(script, "Done", "data"), "A control packet can't be named data"),
            (() => BehaviourEdits.RemoveControlPacket(script, "Done"), "Done has no control packet"),
            (() => BehaviourEdits.CopyControlPacket(script, "Walk"), "Only Walk uses ControlPacket_1, it's its own already"),
            (() => BehaviourEdits.CopyControlPacket(script, "Done"), "Done has no control packet"),
            (() => BehaviourEdits.CopyControlPacket(shared, "Done", "Walk"), "A control packet can't be named Walk"),
            (() => BehaviourEdits.SetPacketValue(script, "Nope", PacketBlock.Data, "Yaw", "1"), "The behaviour declares no control packet Nope"),
            (() => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Data, "Yaw", "1 2"), "Yaw's value 1 2 doesn't read"),
            (() => BehaviourEdits.SetPacketValue(script, "ControlPacket_1", PacketBlock.Data, "data", "1"), "data isn't a name of a packet's data"),
            (() => BehaviourEdits.SetPriority(script, -1), "A priority is 0 or more"),
        };

        foreach (var (edit, reason) in refusals)
        {
            var exception = Assert.Throws<AgentLabEditException>(edit);
            Assert.True(exception.Message.StartsWith(reason), $"{exception.Message} isn't {reason}");
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => BehaviourEdits.SetBodyKind(script, "Idle", 1, BodyKind.If));
        Assert.Throws<ArgumentNullException>(() => BehaviourEdits.AddState(null!, Definitions));
    }

    [Fact]
    public void EditsAreMadeInTheirOrderAndNeverOverlap()
    {
        Assert.Equal("aXbYc", TextEdit.Apply("abc", [new TextEdit(1, 0, "X"), new TextEdit(2, 0, "Y")]));
        Assert.Equal("aXYc", TextEdit.Apply("abc", [new TextEdit(1, 0, "X"), new TextEdit(1, 1, "Y")]));
        Assert.Equal("abc", TextEdit.Apply("abc", []));
        Assert.Throws<ArgumentException>(() => TextEdit.Apply("abc", [new TextEdit(0, 2, "X"), new TextEdit(1, 0, "Y")]));
        Assert.Throws<ArgumentException>(() => TextEdit.Apply("abc", [new TextEdit(2, 0, "X"), new TextEdit(1, 0, "Y")]));
        Assert.Throws<ArgumentException>(() => TextEdit.Apply("abc", [new TextEdit(2, 2, "X")]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TextEdit(-1, 0, ""));
        Assert.Equal((new TextSpan(3, 2), 5, ""), (new TextEdit(3, 2, null!).Span, new TextEdit(3, 2, null!).End, new TextEdit(3, 2, null!).NewText));
        Assert.Equal(new TextEdit(1, 2, "x"), new TextEdit(1, 2, "x"));
    }

    // The text the edit makes, checked: its edits make it of the text it was made of, in order and apart, and it reads
    private static string Changed(ScriptChange change)
    {
        Assert.Null(change.NewScript.Error);
        Assert.NotNull(change.NewScript.Behaviour);
        for (var i = 1; i < change.Edits.Count; i++)
        {
            Assert.True(change.Edits[i].Start >= change.Edits[i - 1].End, $"{change.Edits[i - 1]} and {change.Edits[i]} overlap");
        }

        Assert.Equal(change.NewText, TextEdit.Apply(change.OldText, change.Edits));
        Assert.Equal(change.OldText == change.NewText, change.IsEmpty);
        return change.NewText;
    }

    private static string Edit(string text, Func<AgentLabScript, ScriptChange> edit)
    {
        var change = edit(AgentLabScript.Parse(text));
        Assert.Equal(text, change.OldText);
        return Changed(change);
    }

    private static void AssertInverse(string text, Func<AgentLabScript, ScriptChange> edit, Func<AgentLabScript, ScriptChange> inverse)
    {
        var changed = Edit(text, edit);
        Assert.NotEqual(text, changed);
        Assert.Equal(text, Edit(changed, inverse));
    }

    // The child as it's written, by its form: a number by its index, a name or URI by the writing rule ("153" in quotes is the behaviour named
    // 153), none for empty parentheses
    private static ScriptChange SetChildAsWritten(AgentLabScript script, string state, ChildBehaviourSyntax child)
    {
        return child.Form == AgentLabReferenceForm.Number && AgentLabReferenceDef.TryParseValue(child.Reference, out var index)
            ? BehaviourEdits.SetChild(script, state, (int)index)
            : BehaviourEdits.SetChild(script, state, child.Reference);
    }

    private static string Replaced(string text, string old, string replacement)
    {
        var at = text.IndexOf(old, StringComparison.Ordinal);
        Assert.True(at >= 0 && text.IndexOf(old, at + 1, StringComparison.Ordinal) < 0, $"The text has {old} once");
        return text[..at] + replacement + text[(at + old.Length)..];
    }

    private static string NewPacket(string name) => AgentLabFormat.Text(AgentLabFormat.NewControlPacket(name), "   ", "   ", "\n");

    private static string Describe(ITwinBehaviourStateBody body)
    {
        var condition = body.Condition;
        return $"{condition.ConditionIndex} {condition.Threshold} {condition.Weight} {condition.TimeWindow} {condition.NotGate} {body.HasStateJump} {body.JumpToState} {body.Commands.Count}";
    }

    // The graph and starter a script compiles to, the children's indexes as they're written
    private static string Compiled(string script)
    {
        var result = AgentLabCompiler.Compile(script, Options());
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var graph = result.Get<ITwinBehaviourGraph>();
        graph.SetID(12);
        var starter = result.Get<TwinBehaviourStarter>();
        starter.SetID(11);
        return Convert.ToHexString(AgentLabFormatTests.Bytes(graph)) + " " + Convert.ToHexString(AgentLabFormatTests.Bytes(starter));
    }

    private static ITwinBehaviourGraph CompiledGraph(string script)
    {
        var result = AgentLabCompiler.Compile(script, Options());
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        return result.Get<ITwinBehaviourGraph>();
    }

    private static AgentLabCompiler.CompilerOptions Options()
    {
        var graphResolver = new DefaultGraphResolver();
        graphResolver.AddNewGraphRef("TEST", 12);
        // Base's Idle runs the behaviour named "7", a name that isn't an identifier
        var behaviours = new TableReferenceResolver().Add(AgentLabReferenceKind.Behaviour, "7", 7);
        return new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = Definitions, Resolver = new DefaultCompilerResolver(graphResolver, behaviours)
        };
    }
}
