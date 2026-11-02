using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Tests.TwinTech;

// What a blueprint of nodes reads of a script and the definitions (the starter, every value's place and what it takes) and the edits it makes:
// values set, consts, the starter, packets on their own, commands going between bodies
public class BehaviourNodeEditsTests
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    private static readonly string Base = """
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

    [Fact]
    public void TheStarterReadsIntoItsAssignersAndTheirFields()
    {
        var script = Parse(Base);
        var starter = script.Behaviour!.Starter!;

        Assert.StartsWith("starter {", Text(starter.Span));
        Assert.Equal("{", Text(starter.OpenBrace));
        Assert.Equal("}", Text(starter.CloseBrace));
        Assert.Equal([0, 1], starter.Assigners.Select(assigner => assigner.Index));
        var global = starter.Assigners[1];
        Assert.Equal(["AssignType", "RefListIndex"], global.Fields.Select(field => field.Name));
        Assert.Equal(("GLOBAL_AGENT", "3"), (global.FindField("AssignType")!.ValueText, global.FindField("RefListIndex")!.ValueText));
        Assert.Equal("RefListIndex = 3;", Text(global.Fields[1].Span));
        Assert.Equal("3", Text(global.Fields[1].ValueSpan));
        Assert.Equal("RefListIndex", Text(global.Fields[1].NameSpan));
        Assert.Equal("assigner = {\n   AssignType = GLOBAL_AGENT;\n   RefListIndex = 3;\n}", BehaviourEdits.ElementText(script, global.Span));
        Assert.Null(global.FindField("AssignLocality"));
        // The compiler takes the last of a name
        var twice = Parse("behaviour B {\n   starter {\n      assigner = { AssignType = ME; AssignType = HUMAN_PLAYER; }\n   }\n}\n");
        Assert.Equal("HUMAN_PLAYER", twice.Behaviour!.Starter!.Assigners[0].FindField("AssignType")!.ValueText);
        Assert.Empty(Parse("behaviour B {\n   starter {\n   }\n}\n").Behaviour!.Starter!.Assigners);
        Assert.Null(Parse("behaviour B {\n}\n").Behaviour!.Starter);

        string Text(TextSpan span) => script.Text.Substring(span.Start, span.Length);
    }

    [Fact]
    public void TheDefinitionsSayWhatEveryParameterTakes()
    {
        var definitions = AgentLabDefinitions.Of(Definitions);

        var animation = definitions.FindCommand("DoAnimation")!;
        Assert.Equal("DoAnimation({}, 0.0, 0.0, 0.0, 0.0, {});", animation.NewText);
        Assert.Equal(["flags", "blendTime", "speed", "speedRandom", "startPosition", "slots"], animation.Arguments.Select(argument => argument.Name));
        var flags = animation.Arguments[0];
        Assert.True(flags.IsPacked);
        Assert.Equal(AgentLabValueKind.Fields, flags.Slot.Kind);
        Assert.False(flags.Slot.TakesConstants);
        Assert.Contains(flags.Fields, field => field.IsUnread && field.Name == "unused26");
        Assert.DoesNotContain(flags.ReadFields, field => field.IsUnread);
        var slotCount = flags.FindField("slotCount")!;
        Assert.Equal((AgentLabValueKind.Int, 0L, 15L, null, "0", true), (slotCount.Slot.Kind, slotCount.Slot.Minimum, slotCount.Slot.Maximum, slotCount.Slot.NewValue,
            slotCount.Slot.DefaultValue, slotCount.Slot.TakesConstants));
        Assert.Equal((AgentLabValueKind.Bool, "false"), (flags.FindField("loops")!.Slot.Kind, flags.FindField("loops")!.Slot.DefaultValue));
        Assert.Null(flags.FindField("unused26"));
        Assert.Equal((AgentLabValueKind.Float, AgentLabPropertyForm.Prop, "0.0"), (animation.Arguments[1].Slot.Kind, animation.Arguments[1].Slot.PropertyForm,
            animation.Arguments[1].Slot.NewValue));
        Assert.Equal((AgentLabValueKind.Float, AgentLabPropertyForm.None), (animation.Arguments[4].Slot.Kind, animation.Arguments[4].Slot.PropertyForm));

        var camera = definitions.FindCommand("SetCamera")!;
        Assert.Equal(AgentLabValueKind.Angle, camera.Arguments[1].Slot.Kind);
        Assert.Equal((AgentLabValueKind.Hex, "0x00000000"), (definitions.FindCommand("TurnSenseOff")!.Arguments[0].Slot.Kind,
            definitions.FindCommand("TurnSenseOff")!.Arguments[0].Slot.NewValue));
        Assert.Equal((AgentLabValueKind.Int, -(1L << 28)), (definitions.FindCommand("SetCounter")!.Arguments[1].Slot.Kind, definitions.FindCommand("SetCounter")!.Arguments[1].Slot.Minimum));
        // A word the game never reads isn't an argument, but it's a parameter
        var damage = definitions.FindCommand("CreateDamage")!;
        Assert.Equal(damage.Parameters.Count(parameter => !parameter.IsUnread), damage.Arguments.Count);
        Assert.Equal(-1, damage.Parameters[0].Argument);
        Assert.Equal(0, damage.Parameters[1].Argument);

        // References: a whole word's none (or any, else 0) is a new command's, a field's left out
        var trail = definitions.FindCommand("AddTrail")!;
        var surface = trail.Arguments.Single(argument => argument.Name == "surface").Slot;
        Assert.Equal((AgentLabValueKind.Reference, "any", AgentLabReferenceKind.CollisionSurface, false), (surface.Kind, surface.NewValue, surface.Reference!.Kind,
            surface.TakesConstants));
        var system = trail.Arguments.Single(argument => argument.Name == "systemAndSounds").FindField("system")!.Slot;
        Assert.Equal((AgentLabValueKind.Reference, null, "none"), (system.Kind, system.NewValue, system.DefaultValue));
        Assert.Contains("AddTrail(", trail.NewText);

        var counter = definitions.FindCondition("CounterValue")!;
        Assert.Equal(("counter", AgentLabValueKind.Int, 0L, 0x7FFFL), (counter.Parameter!.Name, counter.Parameter.Slot.Kind, counter.Parameter.Slot.Minimum, counter.Parameter.Slot.Maximum));
        Assert.Equal("CounterValue(0)", counter.NewCall);
        Assert.Equal("IsCollidable()", definitions.FindCondition("IsCollidable")!.NewCall);
        Assert.Null(definitions.FindCondition("IsCollidable")!.Parameter);
        var actor = definitions.FindCondition("FocusActorEquals")!.Parameter!.Slot;
        Assert.Equal((AgentLabValueKind.Reference, AgentLabReferenceKind.Object, "0"), (actor.Kind, actor.Reference!.Kind, actor.NewValue));
        Assert.NotNull(definitions.FindCondition("FocusActorEquals")!.Description);

        // Old names, and what the game has no class for, aren't offered
        Assert.Null(definitions.FindCommand("MakeInert"));
        Assert.DoesNotContain(definitions.Commands, command => command.Name == "NowMoveBackwards");
        Assert.Equal(definitions.Commands.OrderBy(command => command.Name, StringComparer.OrdinalIgnoreCase).Select(command => command.Name),
            definitions.Commands.Select(command => command.Name));
        Assert.True(definitions.Conditions.Count > 250);

        Assert.Equal(19, definitions.PacketSettings.Count);
        Assert.Equal(("Space", AgentLabValueKind.Enum, "WORLD_SPACE", true), (definitions.PacketSettings[0].Name, definitions.PacketSettings[0].Kind,
            definitions.PacketSettings[0].NewValue, definitions.PacketSettings[0].TakesConstants));
        Assert.Contains("CURRENT_SPACE", definitions.PacketSettings[0].Choices);
        Assert.Equal((AgentLabValueKind.Bool, "false", true), (definitions.FindPacketSetting("Translates")!.Kind, definitions.FindPacketSetting("Translates")!.NewValue,
            definitions.FindPacketSetting("Translates")!.TakesConstants));
        Assert.Equal(TwinBehaviourControlPacket.PacketDataLength, definitions.PacketData.Count);
        Assert.Equal((AgentLabValueKind.Int, AgentLabPropertyForm.InstanceFloat, true, null), (definitions.FindPacketData("Selector")!.Kind,
            definitions.FindPacketData("Selector")!.PropertyForm, definitions.FindPacketData("Selector")!.IsOptional, definitions.FindPacketData("Selector")!.NewValue));
        Assert.Equal(AgentLabValueKind.Float, definitions.FindPacketData("MoveSpeed")!.Kind);
        Assert.Equal(["ME", "LINKED_OBJECT", "GLOBAL_AGENT", "HUMAN_PLAYER", "ORIGINATOR"], definitions.FindAssignerField("AssignType")!.Choices);
        Assert.True(definitions.FindAssignerField("AssignType")!.TakesConstants);
        Assert.True(definitions.FindAssignerField("RefListIndex")!.TakesConstants);
        Assert.Equal(["0", "1", "3"], definitions.GraphPriority.Choices);
        Assert.False(definitions.Priority.TakesConstants);
        Assert.Contains("OnTouch", definitions.ObjectSlots);
        Assert.Equal("Space", definitions.EnumOf("WORLD_SPACE"));
        // A const of an enum's value is typed by its enum: no two built-in enums share a value's name (a const of one would be refused,
        // EnumOf finding none)
        foreach (var enumeration in new[] { "Space", "Motion", "ContinuousRotate", "AccelerationFunction", "Axes", "AssignType", "AssignLocality", "AssignStatus",
                     "AssignPreference", "ObjectBehaviourSlot", "InstanceType" })
        {
            Assert.All(definitions.EnumValues(enumeration)!, value => Assert.Equal(enumeration, definitions.EnumOf(value)));
        }

        Assert.Same(definitions, AgentLabDefinitions.Of(Parse(Base)));
    }

    [Fact]
    public void EveryPlaceSaysWhatsWrittenThere()
    {
        var script = Parse(Base);
        var animation = ValueSite.OfArgument("Idle", 1, 0, 0);

        Assert.Equal("{slotCount = 1, blendTimeGiven = true}", ValueSites.TextOf(script, animation));
        Assert.Equal("1", ValueSites.TextOf(script, ValueSite.OfField("Idle", 1, 0, 0, "slotCount")));
        Assert.Null(ValueSites.TextOf(script, ValueSite.OfField("Idle", 1, 0, 0, "loops")));
        Assert.True(ValueSites.Has(script, ValueSite.OfField("Idle", 1, 0, 0, "loops")));
        Assert.Equal("SPEED", ValueSites.TextOf(script, ValueSite.OfArgument("Idle", 1, 0, 2)));
        Assert.Equal("COUNT", ValueSites.TextOf(script, ValueSite.OfConditionParameter("Walk", 0)));
        Assert.Equal("<", ValueSites.TextOf(script, ValueSite.OfBody(ValueSiteKind.Comparison, "Walk", 0)));
        Assert.Equal("0.25", ValueSites.TextOf(script, ValueSite.OfBody(ValueSiteKind.Threshold, "Walk", 0)));
        Assert.Equal("0.2", ValueSites.TextOf(script, ValueSite.OfBody(ValueSiteKind.Window, "Idle", 2)));
        Assert.Null(ValueSites.TextOf(script, ValueSite.OfBody(ValueSiteKind.Weight, "Idle", 2)));
        Assert.Null(ValueSites.TextOf(script, ValueSite.OfBody(ValueSiteKind.Comparison, "Idle", 2)));
        Assert.False(ValueSites.Has(script, ValueSite.OfBody(ValueSiteKind.Comparison, "Idle", 2)));
        Assert.Equal("2.5", ValueSites.TextOf(script, ValueSite.OfPacketData("ControlPacket_1", "MoveSpeed")));
        Assert.Null(ValueSites.TextOf(script, ValueSite.OfPacketSetting("ControlPacket_1", "Space")));
        Assert.Equal("3", ValueSites.TextOf(script, ValueSite.OfAssignerField(1, "RefListIndex")));
        Assert.Equal("2.5", ValueSites.TextOf(script, ValueSite.OfConst("SPEED")));
        Assert.Equal("1", ValueSites.TextOf(script, ValueSite.Priority));
        Assert.Null(ValueSites.TextOf(script, ValueSite.GraphPriority));
        Assert.False(ValueSites.Has(script, ValueSite.OfArgument("Idle", 1, 5, 0)));
        Assert.False(ValueSites.Has(script, ValueSite.OfArgument("Nowhere", 0, 0, 0)));

        // What a body's values take depends on the body
        Assert.Equal("0.5", ValueSites.SlotOf(script, ValueSite.OfBody(ValueSiteKind.Threshold, "Idle", 1))!.NewValue);
        Assert.Equal((null, "0.5"), (ValueSites.SlotOf(script, ValueSite.OfBody(ValueSiteKind.Threshold, "Idle", 2))!.NewValue,
            ValueSites.SlotOf(script, ValueSite.OfBody(ValueSiteKind.Threshold, "Idle", 2))!.DefaultValue));
        Assert.Equal("4.0", ValueSites.SlotOf(script, ValueSite.OfBody(ValueSiteKind.Weight, "Walk", 0))!.DefaultValue);
        Assert.True(ValueSites.SlotOf(script, ValueSite.OfBody(ValueSiteKind.Window, "Idle", 2))!.IsNewValue(null));
        Assert.True(ValueSites.SlotOf(script, ValueSite.OfBody(ValueSiteKind.Window, "Idle", 2))!.IsNewValue("0.0"));
        Assert.False(ValueSites.SlotOf(script, ValueSite.OfBody(ValueSiteKind.Window, "Idle", 2))!.IsNewValue("0.2"));
        Assert.Equal(AgentLabValueKind.Hex, ValueSites.SlotOf(script, ValueSite.OfArgument("Walk", 0, 1, 0))!.Kind);
        var field = ValueSites.SlotOf(script, ValueSite.OfField("Idle", 1, 0, 0, "slotCount"))!;
        Assert.True(field.IsNewValue(null) && field.IsNewValue("0") && !field.IsNewValue("1"));
        var speed = ValueSites.SlotOf(script, ValueSite.OfArgument("Idle", 1, 0, 1))!;
        Assert.True(speed.IsNewValue("0.0") && speed.IsNewValue("0") && speed.IsNewValue("0x00000000") && !speed.IsNewValue("-0.0") && !speed.IsNewValue("SPEED"));

        Assert.Equal(["priority", "assigner 0.AssignType", "assigner 1.AssignType", "assigner 1.RefListIndex", "const SPEED", "const COUNT", "threshold Idle/1",
                "field Idle/1/0/0.slotCount", "field Idle/1/0/0.blendTimeGiven", "argument Idle/1/0/1", "argument Idle/1/0/2", "argument Idle/1/0/3",
                "argument Idle/1/0/4", "field Idle/1/0/5.slots1", "window Idle/2", "data ControlPacket_1.MoveSpeed", "parameter Walk/0", "threshold Walk/0",
                "field Walk/0/0/0.index", "argument Walk/0/1/0"],
            ValueSites.Written(script).Select(written => written.Site.ToString()));
        Assert.All(ValueSites.Written(script), written => Assert.Equal(ValueSites.TextOf(script, written.Site), script.Text.Substring(written.Span.Start, written.Span.Length)));
    }

    [Fact]
    public void ValuesAreWrittenTheDecompilersWay()
    {
        AssertSet(ValueSite.OfArgument("Idle", 1, 0, 1), "2", "0.2, SPEED", "2.0, SPEED");
        AssertSet(ValueSite.OfArgument("Idle", 1, 0, 1), "Prop(3)", "0.2, SPEED", "Prop(3), SPEED");
        AssertSet(ValueSite.OfArgument("Idle", 1, 0, 1), "Raw(0xff)", "0.2, SPEED", "Raw(0x000000FF), SPEED");
        AssertSet(ValueSite.OfArgument("Idle", 1, 0, 4), "-0", "0.0, {slots1", "-0.0, {slots1");
        AssertSet(ValueSite.OfArgument("Walk", 0, 1, 0), "16", "0x00000004", "0x00000010");
        // A packed argument's field: given where its declaration has it, its value replaced, left out of its braces at what leaving it out is
        AssertSet(ValueSite.OfField("Idle", 1, 0, 0, "loops"), "true", "{slotCount = 1, blendTimeGiven = true}", "{slotCount = 1, loops = true, blendTimeGiven = true}");
        AssertSet(ValueSite.OfField("Idle", 1, 0, 0, "slotCount"), "2", "{slotCount = 1,", "{slotCount = 2,");
        AssertSet(ValueSite.OfField("Idle", 1, 0, 0, "slotCount"), "0", "{slotCount = 1, blendTimeGiven = true}", "{blendTimeGiven = true}");
        AssertSet(ValueSite.OfField("Idle", 1, 0, 0, "blendTimeGiven"), "false", "{slotCount = 1, blendTimeGiven = true}", "{slotCount = 1}");
        AssertSet(ValueSite.OfField("Idle", 1, 0, 5, "slots1"), "0", "{slots1 = 255}", "{}");
        AssertSet(ValueSite.OfField("Idle", 1, 0, 5, "slots0"), "7", "{slots1 = 255}", "{slots0 = 7, slots1 = 255}");
        AssertSet(ValueSite.OfField("Idle", 1, 0, 5, "slots3"), "7", "{slots1 = 255}", "{slots1 = 255, slots3 = 7}");
        AssertSet(ValueSite.OfField("Walk", 0, 0, 0, "index"), null, "SetKey({index = 1});", "SetKey({});");
        AssertSet(ValueSite.OfField("Walk", 0, 0, 0, "rangeEnd"), "2", "SetKey({index = 1});", "SetKey({index = 1, rangeEnd = 2});");
        // A body's values: in an if's head, else as statements the decompiler leaves out at what leaving them out is
        AssertSet(ValueSite.OfBody(ValueSiteKind.Threshold, "Walk", 0), "1", "< 0.25 {", "< 1.0 {");
        AssertSet(ValueSite.OfBody(ValueSiteKind.Comparison, "Walk", 0), ">", "CounterValue(COUNT) < 0.25", "CounterValue(COUNT) > 0.25");
        AssertSet(ValueSite.OfBody(ValueSiteKind.Window, "Idle", 2), "0", "         window = 0.2;\n", "");
        AssertSet(ValueSite.OfBody(ValueSiteKind.Weight, "Walk", 0), "4", "if CounterValue(COUNT) < 0.25 {\n", "if CounterValue(COUNT) < 0.25 {\n");
        AssertSet(ValueSite.OfBody(ValueSiteKind.Weight, "Walk", 0), "3", "if CounterValue(COUNT) < 0.25 {\n", "if CounterValue(COUNT) < 0.25 {\n         weight = 3.0;\n");
        AssertSet(ValueSite.OfBody(ValueSiteKind.Threshold, "Idle", 2), "0.75", "         window = 0.2;\n", "         threshold = 0.75;\n         window = 0.2;\n");
        AssertSet(ValueSite.OfBody(ValueSiteKind.Restart, "Idle", 2), "true", "         window = 0.2;\n", "         window = 0.2;\n         restart = true;\n");
        AssertSet(ValueSite.OfConditionParameter("Walk", 0), "12", "CounterValue(COUNT)", "CounterValue(12)");
        // A packet's values, an assigner's, a const's and the priorities
        AssertSet(ValueSite.OfPacketData("ControlPacket_1", "MoveSpeed"), "3", "MoveSpeed = 2.5;", "MoveSpeed = 3.0;");
        AssertSet(ValueSite.OfPacketData("ControlPacket_1", "MoveSpeed"), null, "         MoveSpeed = 2.5;\n", "");
        AssertSet(ValueSite.OfPacketData("ControlPacket_1", "Delay"), "InstanceFloat[4]", "         MoveSpeed = 2.5;\n", "         MoveSpeed = 2.5;\n         Delay = InstanceFloat[4];\n");
        AssertSet(ValueSite.OfPacketData("ControlPacket_1", "Selector"), "0", "         MoveSpeed = 2.5;\n", "         MoveSpeed = 2.5;\n         Selector = 0;\n");
        AssertSet(ValueSite.OfPacketSetting("ControlPacket_1", "Space"), "CURRENT_SPACE", "   packet ControlPacket_1 {\n",
            "   packet ControlPacket_1 {\n      settings {\n         Space = CURRENT_SPACE;\n      }\n");
        AssertSet(ValueSite.OfAssignerField(1, "RefListIndex"), "4", "RefListIndex = 3;", "RefListIndex = 4;");
        AssertSet(ValueSite.OfAssignerField(1, "RefListIndex"), "65535", "         RefListIndex = 3;\n", "");
        AssertSet(ValueSite.OfAssignerField(0, "RefListIndex"), "7", "         AssignType = ME;\n", "         AssignType = ME;\n         RefListIndex = 7;\n");
        AssertSet(ValueSite.OfAssignerField(1, "AssignType"), "HUMAN_PLAYER", "AssignType = GLOBAL_AGENT;", "AssignType = HUMAN_PLAYER;");
        AssertSet(ValueSite.OfConst("COUNT"), "COUNT_BASE * 2", "const COUNT = 3;", "const COUNT = COUNT_BASE * 2;");
        AssertSet(ValueSite.Priority, "0", "[Priority(1)]", "[Priority(0)]");
        AssertSet(ValueSite.GraphPriority, "3", "[Priority(1)]\n", "[Priority(1)]\n[GraphPriority(3)]\n");

        var change = BehaviourEdits.SetValue(Parse(Base), ValueSite.OfField("Idle", 1, 0, 0, "loops"), "true");
        Assert.Equal("Set loops to true", change.Description);
        Assert.True(BehaviourEdits.SetValue(Parse(Base), ValueSite.OfField("Idle", 1, 0, 0, "slotCount"), "1").IsEmpty);
    }

    [Fact]
    public void WhatDoesntReadForAPlaceIsRefused()
    {
        var script = Parse(Base);
        Refused(ValueSite.OfArgument("Idle", 1, 0, 1), "fast", "takes a number");
        Refused(ValueSite.OfArgument("Idle", 1, 0, 4), "Prop(1)", "takes a number");
        Refused(ValueSite.OfField("Idle", 1, 0, 0, "slotCount"), "16", "0 to 15");
        Refused(ValueSite.OfField("Idle", 1, 0, 0, "loops"), "1", "true or false");
        Refused(ValueSite.OfField("Idle", 1, 0, 0, "unused26"), "1", "no field unused26");
        Refused(ValueSite.OfConditionParameter("Walk", 0), "40000", "0 to 32767");
        Refused(ValueSite.OfConditionParameter("Walk", 0), null, "needs a value");
        Refused(ValueSite.OfBody(ValueSiteKind.Threshold, "Walk", 0), null, "needs a value");
        Refused(ValueSite.OfBody(ValueSiteKind.Comparison, "Walk", 0), ">=", "> or <");
        Refused(ValueSite.OfPacketSetting("ControlPacket_1", "Space"), "SIDEWAYS", "takes WORLD_SPACE");
        Refused(ValueSite.OfPacketData("ControlPacket_1", "Delay"), "InstanceFloat[200]", "0 to 125");
        Refused(ValueSite.GraphPriority, "2", "0, 1 or 3");
        Refused(ValueSite.OfConst("COUNT"), "3 +", "doesn't read");
        Refused(ValueSite.OfArgument("Idle", 1, 9, 0), "1", "has no");

        // Consts go where the compiler takes them and their kind is the place's
        Refused(ValueSite.OfPacketSetting("ControlPacket_1", "Space"), "COUNT", "COUNT is an integer, Space takes a value of Space");
        Refused(ValueSite.OfAssignerField(1, "AssignType"), "COUNT", "COUNT is an integer, AssignType takes a value of AssignType");
        Refused(ValueSite.Priority, "COUNT", "no const there");
        Refused(ValueSite.OfBody(ValueSiteKind.Restart, "Idle", 2), "COUNT", "no const there");
        Refused(ValueSite.OfArgument("Idle", 1, 0, 1), "COUNT", "COUNT is an integer, blendTime takes a float");
        Refused(ValueSite.OfField("Idle", 1, 0, 0, "loops"), "COUNT", "COUNT is an integer, loops takes true or false");
        Assert.Contains("0.2, SPEED, SPEED, 0.0", Changed(BehaviourEdits.SetValue(script, ValueSite.OfArgument("Idle", 1, 0, 3), "SPEED")));
        Assert.Contains("{slotCount = COUNT,", Changed(BehaviourEdits.SetValue(script, ValueSite.OfField("Idle", 1, 0, 0, "slotCount"), "COUNT")));

        void Refused(ValueSite site, string? value, string reason)
        {
            var error = Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, site, value));
            Assert.Contains(reason, error.Message);
        }
    }

    [Fact]
    public void ConstsKnowTheirKindAndTheirUses()
    {
        var script = Parse(Base.Replace("   const COUNT = 3;\n", """
               const COUNT = 3;
               const HALF = SPEED / 2;
               const MASK = 0x10;
               const ON = true;
               const TURN = Angle(90.0);
               const PLACE = CURRENT_SPACE;
               const TWICE = COUNT * 2;
               const SAME = COUNT;

            """.ReplaceLineEndings("\n")));

        Assert.Equal(AgentLabValueKind.Float, BehaviourEdits.ConstKind(script, "SPEED", out _));
        Assert.Equal(AgentLabValueKind.Int, BehaviourEdits.ConstKind(script, "COUNT", out _));
        Assert.Equal(AgentLabValueKind.Float, BehaviourEdits.ConstKind(script, "HALF", out _));
        Assert.Equal(AgentLabValueKind.Hex, BehaviourEdits.ConstKind(script, "MASK", out _));
        Assert.Equal(AgentLabValueKind.Bool, BehaviourEdits.ConstKind(script, "ON", out _));
        Assert.Equal(AgentLabValueKind.Angle, BehaviourEdits.ConstKind(script, "TURN", out _));
        Assert.Equal(AgentLabValueKind.Enum, BehaviourEdits.ConstKind(script, "PLACE", out var enumName));
        Assert.Equal("Space", enumName);
        Assert.Equal(AgentLabValueKind.Int, BehaviourEdits.ConstKind(script, "TWICE", out _));
        Assert.Equal(AgentLabValueKind.Int, BehaviourEdits.ConstKind(script, "SAME", out _));
        Assert.Null(BehaviourEdits.ConstKind(script, "NOTHING", out _));

        // Uses are names in values, never a reference's place (a name there is what it refers to) nor a field's name
        var trail = $"AddTrail({{kind = N}}, {{}}, 0, {{system = system, sounds0 = system}}, {{}}, {{}}, {{}}, {{}}, {{}}, N, (N * 2.0), {string.Join(", ", Enumerable.Repeat("0.0", 15))});";
        var uses = Parse($"behaviour B {{\n   const system = 2;\n   const N = 1;\n   state A() {{\n      if FocusActorEquals(N) > 0.5 {{\n         {trail}\n      }}\n   }}\n}}\n");
        Assert.Null(uses.Error);
        Assert.Equal(ArgumentKind.Reference, uses.Behaviour!.States[0].Bodies[0].Commands[0].Arguments[3].Fields[0].Value.Kind);
        Assert.Equal(["field A/0/0/0.kind", "argument A/0/0/9", "argument A/0/0/10"], BehaviourEdits.ConstUses(uses, "N").Select(use => use.Site.ToString()));
        Assert.Equal(["field A/0/0/3.sounds0"], BehaviourEdits.ConstUses(uses, "system").Select(use => use.Site.ToString()));
    }

    // An enum's place (a packet's enum setting, an assigner's type) takes a const of a value of its enum, which compiles to the value's
    // bytes; written out (unwired, the const taken out) it's the value again. A const of another enum or kind is refused naming both, and
    // a const of an enum's value goes where no number goes
    [Fact]
    public void EnumPlacesTakeConstsOfTheirEnum()
    {
        var script = Parse(Base.Replace("   const COUNT = 3;\n", "   const COUNT = 3;\n   const PLACE = CURRENT_SPACE;\n   const WHO = HUMAN_PLAYER;\n"));
        Assert.Equal(AgentLabValueKind.Enum, BehaviourEdits.ConstKind(script, "WHO", out var enumName));
        Assert.Equal("AssignType", enumName);
        var space = ValueSite.OfPacketSetting("ControlPacket_1", "Space");
        var type = ValueSite.OfAssignerField(1, "AssignType");

        var set = BehaviourEdits.SetValue(script, space, "PLACE");
        Assert.Contains("      settings {\n         Space = PLACE;\n      }\n", set.NewText);
        var both = BehaviourEdits.SetValue(set.NewScript, type, "WHO");
        Assert.Contains("AssignType = WHO;", both.NewText);
        var literal = BehaviourEdits.SetValue(BehaviourEdits.SetValue(script, space, "CURRENT_SPACE").NewScript, type, "HUMAN_PLAYER");
        Assert.Equal(Compiled(literal.NewText), Compiled(both.NewText));

        Assert.Contains("Space = CURRENT_SPACE;", BehaviourEdits.WriteConstValue(both.NewScript, space).NewText);
        var removed = BehaviourEdits.RemoveConst(both.NewScript, "WHO").NewText;
        Assert.Contains("AssignType = HUMAN_PLAYER;", removed);
        Assert.DoesNotContain("const WHO", removed);

        Refused(space, "WHO", "WHO is a value of AssignType, Space takes a value of Space");
        Refused(ValueSite.OfPacketSetting("ControlPacket_1", "Motion"), "PLACE", "PLACE is a value of Space, Motion takes a value of Motion");
        Refused(ValueSite.OfPacketSetting("ControlPacket_1", "Translates"), "PLACE", "PLACE is a value of Space, Translates takes true or false");
        Refused(ValueSite.OfArgument("Idle", 1, 0, 1), "PLACE", "PLACE is a value of Space, blendTime takes a float");
        Refused(ValueSite.OfConditionParameter("Walk", 0), "PLACE", "PLACE is a value of Space, counter takes an integer");
        Refused(ValueSite.OfPacketData("ControlPacket_1", "MoveSpeed"), "PLACE", "PLACE is a value of Space, MoveSpeed takes a float");
        // The comparison is syntax, attributes take literals
        Refused(ValueSite.OfBody(ValueSiteKind.Comparison, "Walk", 0), "PLACE", "The comparison is > or <");
        Refused(ValueSite.GraphPriority, "PLACE", "no const there");
        // A const's value the uses don't take
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetConstValue(set.NewScript, "PLACE", "NO_MOTION"));

        void Refused(ValueSite site, string value, string reason)
        {
            var error = Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, site, value));
            Assert.Contains(reason, error.Message);
        }
    }

    // A const naming another holds that one's value: written out (unwired, taken out) it's that value, not the other const's name, which left
    // the place naming a const
    [Fact]
    public void AConstOfAConstIsWrittenOutAsTheValueItHolds()
    {
        var script = Parse(Base.Replace("   const COUNT = 3;\n", "   const COUNT = 3;\n   const AGAIN = COUNT;\n   const PLACE = CURRENT_SPACE;\n   const SAME = PLACE;\n")
            .Replace("CounterValue(COUNT)", "CounterValue(AGAIN)"));
        Assert.Equal("3", BehaviourEdits.ConstValue(script, "AGAIN"));
        Assert.Equal("CURRENT_SPACE", BehaviourEdits.ConstValue(script, "SAME"));
        Assert.Equal("2.5", BehaviourEdits.ConstValue(script, "SPEED"));
        Assert.Null(BehaviourEdits.ConstValue(script, "NOTHING"));
        Assert.Null(BehaviourEdits.ConstValue(Parse(Base.Replace("   const COUNT = 3;\n", "   const LOOP = ROUND;\n   const ROUND = LOOP;\n")), "LOOP"));

        var space = ValueSite.OfPacketSetting("ControlPacket_1", "Space");
        var wired = BehaviourEdits.SetValue(script, space, "SAME").NewScript;
        Assert.Equal("SAME", ValueSites.TextOf(wired, space));
        Assert.Equal("CURRENT_SPACE", ValueSites.TextOf(BehaviourEdits.WriteConstValue(wired, space).NewScript, space));
        Assert.Contains("CounterValue(3)", BehaviourEdits.WriteConstValue(script, ValueSite.OfConditionParameter("Walk", 0)).NewText);
        Assert.Equal("CURRENT_SPACE", ValueSites.TextOf(BehaviourEdits.RemoveConst(wired, "SAME").NewScript, space));
        Assert.Contains("CounterValue(3)", BehaviourEdits.RemoveConst(script, "AGAIN").NewText);
    }

    [Fact]
    public void ConstsAreAddedRenamedValuedAndRemovedWithTheirUses()
    {
        var script = Parse(Base);

        var added = Changed(BehaviourEdits.AddConst(script, "BLEND", "0.2", Definitions));
        Assert.Equal(Replaced(Base, "   const COUNT = 3;\n", "   const COUNT = 3;\n   const BLEND = 0.2;\n"), added);
        var first = Changed(BehaviourEdits.AddConst(Parse("behaviour B {\n\n   starter {\n   }\n\n   state A() {\n   }\n}\n"), "X", "1", Definitions));
        Assert.Equal("behaviour B {\n\n   starter {\n   }\n\n   const X = 1;\n\n   state A() {\n   }\n}\n", first);
        Assert.Equal("behaviour B {\n\n   const X = 1;\n\n}\n", Changed(BehaviourEdits.AddConst(Parse("behaviour B {\n}\n"), "X", "1", Definitions)));
        foreach (var taken in new[] { "SPEED", "Idle", "ControlPacket_1", "TEST", "NextKey", "IsCollidable", "WORLD_SPACE", "none", "1X" })
        {
            Assert.Throws<AgentLabEditException>(() => BehaviourEdits.AddConst(script, taken, "1", Definitions));
        }

        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.AddConst(script, "Y", "1 + // no", Definitions));
        Assert.Equal("BLEND_TIME", BehaviourEdits.NewConstName(script, "blendTime", Definitions));
        Assert.Equal("SPEED_2", BehaviourEdits.NewConstName(script, "speed", Definitions));
        Assert.Equal("REF_LIST_INDEX", BehaviourEdits.NewConstName(script, "RefListIndex", Definitions));
        Assert.Equal("GRAPH_PRIORITY", BehaviourEdits.NewConstName(script, "Graph priority", Definitions));
        Assert.Equal("SLOTS0", BehaviourEdits.NewConstName(script, "slots0", Definitions));
        Assert.Equal("_0X", BehaviourEdits.NewConstName(script, "0x", Definitions));

        var renamed = Changed(BehaviourEdits.RenameConst(script, "SPEED", "RATE", Definitions));
        Assert.Equal(Base.Replace("const SPEED", "const RATE").Replace("0.2, SPEED,", "0.2, RATE,"), renamed);
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.RenameConst(script, "SPEED", "COUNT", Definitions));
        Assert.True(BehaviourEdits.RenameConst(script, "SPEED", "SPEED", Definitions).IsEmpty);

        Assert.Equal(Replaced(Base, "const SPEED = 2.5;", "const SPEED = 3.5;"), Changed(BehaviourEdits.SetConstValue(script, "SPEED", "3.5")));

        // Taken out, its value is written where it's used, the way each place has it
        var removed = Changed(BehaviourEdits.RemoveConst(script, "COUNT"));
        Assert.Equal(Replaced(Replaced(Base, "   const COUNT = 3;\n", ""), "CounterValue(COUNT)", "CounterValue(3)"), removed);
        var tagged = Parse(Base.Replace("const SPEED = 2.5;", "const SPEED = Float(2.5);"));
        Assert.Contains("0.2, 2.5, 0.0", Changed(BehaviourEdits.RemoveConst(tagged, "SPEED")));
        var inside = Parse(Base.Replace("CounterValue(COUNT)", "CounterValue((COUNT * 2))").Replace("const COUNT = 3;", "const COUNT = 1 + 2;"));
        Assert.Contains("CounterValue(((1 + 2) * 2))", Changed(BehaviourEdits.RemoveConst(inside, "COUNT")));
        Assert.Contains("CounterValue(3)", Changed(BehaviourEdits.WriteConstValue(script, ValueSite.OfConditionParameter("Walk", 0))));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.WriteConstValue(script, ValueSite.OfBody(ValueSiteKind.Threshold, "Walk", 0)));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.RemoveConst(script, "NOTHING"));
    }

    [Fact]
    public void TheStarterAndItsAssignersAreAddedRemovedAndMoved()
    {
        var script = Parse(Base);
        var withoutStarter = Replaced(Base, "   starter {\n      assigner = {\n         AssignType = ME;\n      }\n      assigner = {\n         AssignType = GLOBAL_AGENT;\n         RefListIndex = 3;\n      }\n   }\n\n", "");

        Assert.Equal(withoutStarter, Changed(BehaviourEdits.RemoveStarter(script)));
        var restarted = Changed(BehaviourEdits.AddStarter(Parse(withoutStarter)));
        Assert.Equal(Replaced(Base, "      assigner = {\n         AssignType = GLOBAL_AGENT;\n         RefListIndex = 3;\n      }\n", ""), restarted);
        Assert.Equal("behaviour B {\n\n   starter {\n      assigner = {\n         AssignType = ME;\n      }\n   }\n\n}\n", Changed(BehaviourEdits.AddStarter(Parse("behaviour B {\n}\n"))));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.AddStarter(script));

        var first = "      assigner = {\n         AssignType = ME;\n      }\n";
        var second = "      assigner = {\n         AssignType = GLOBAL_AGENT;\n         RefListIndex = 3;\n      }\n";
        Assert.Equal(Replaced(Base, first + second, second + first), Changed(BehaviourEdits.MoveAssigner(script, 0, 1)));
        Assert.Equal(Replaced(Base, first, ""), Changed(BehaviourEdits.RemoveAssigner(script, 0)));
        Assert.Equal(Replaced(Base, second, second + first), Changed(BehaviourEdits.InsertAssigner(script, 2)));
        var kept = BehaviourEdits.ElementText(script, script.Behaviour!.Starter!.Assigners[1].Span);
        Assert.Equal(Replaced(Base, first, second + first), Changed(BehaviourEdits.InsertAssigner(script, 0, kept)));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.InsertAssigner(script, 0, "DestroyMe();"));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.InsertAssigner(script, 3));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.InsertAssigner(Parse(withoutStarter), 0));
    }

    [Fact]
    public void PacketsAreAddedRenamedRemovedAndGivenToStates()
    {
        var script = Parse(Base);
        var walkPacket = "   packet ControlPacket_1 {\n      data {\n         MoveSpeed = 2.5;\n      }\n   }\n\n";

        Assert.Equal("ControlPacket_2", BehaviourEdits.NewControlPacketName(script));
        var added = Changed(BehaviourEdits.AddPacket(script));
        Assert.Equal(Replaced(Base, "   [Interrupting]\n   state Idle() {", NewPacket("ControlPacket_2") + "\n   [Interrupting]\n   state Idle() {"), added);
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.AddPacket(script, "Walk"));

        Assert.Equal(Base.Replace("ControlPacket_1", "Walking"), Changed(BehaviourEdits.RenamePacket(script, "ControlPacket_1", "Walking")));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.RenamePacket(script, "ControlPacket_1", "Idle"));
        Assert.Equal(Replaced(Replaced(Base, walkPacket, ""), "   [ControlPacket(ControlPacket_1)]\n", ""), Changed(BehaviourEdits.RemovePacket(script, "ControlPacket_1")));

        Assert.Equal(Replaced(Base, "   [Interrupting]\n   state Idle", "   [ControlPacket(ControlPacket_1)]\n   [Interrupting]\n   state Idle"),
            Changed(BehaviourEdits.SetStatePacket(script, "Idle", "ControlPacket_1")));
        Assert.Equal(Replaced(Base, "   [ControlPacket(ControlPacket_1)]\n", ""), Changed(BehaviourEdits.SetStatePacket(script, "Walk", null)));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetStatePacket(script, "Walk", "Nothing"));

        var copied = Changed(BehaviourEdits.CopyPacket(script, "ControlPacket_1"));
        Assert.Equal(Replaced(Base, "   [Interrupting]\n   state Idle() {",
            "   packet ControlPacket_2 {\n      data {\n         MoveSpeed = 2.5;\n      }\n   }\n\n   [Interrupting]\n   state Idle() {"), copied);

        // A state taken out keeps its packet when it's to stay, the blank line before it too
        Assert.Equal(Replaced(Base, "   [ControlPacket(ControlPacket_1)]\n   state Walk() {\n      if CounterValue(COUNT) < 0.25 {\n         SetKey({index = 1});\n" +
                                    "         TurnSenseOff(0x00000004);\n         NextKey();\n         execute Idle;\n      }\n   }\n\n\n", "\n").Replace("         execute Walk;\n", ""),
            Changed(BehaviourEdits.RemoveState(script, "Walk", keepPacket: true)));
        Assert.DoesNotContain("packet ControlPacket_1", Changed(BehaviourEdits.RemoveState(script, "Walk")));
    }

    [Fact]
    public void CommandsGoFromABodyToAnother()
    {
        var script = Parse(Base);

        var moved = Changed(BehaviourEdits.MoveCommand(script, "Walk", 0, 1, "Idle", 1, 1));
        Assert.Equal(Replaced(Replaced(Base, "         TurnSenseOff(0x00000004);\n", ""), "         NextKey();\n         execute Walk;",
            "         TurnSenseOff(0x00000004);\n         NextKey();\n         execute Walk;"), moved);
        // Into a body without commands, and within one by the place before which it goes
        Assert.Contains("      completion {\n         NextKey();\n         execute Walk;", Changed(BehaviourEdits.MoveCommand(script, "Idle", 1, 1, "Idle", 0, 0)));
        Assert.Equal(Changed(BehaviourEdits.MoveCommand(script, "Walk", 0, 0, 2)), Changed(BehaviourEdits.MoveCommand(script, "Walk", 0, 0, "Walk", 0, 3)));
        Assert.True(BehaviourEdits.MoveCommand(script, "Walk", 0, 0, "Walk", 0, 1).IsEmpty);
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.MoveCommand(script, "Walk", 0, 0, "Idle", 1, 5));
        Assert.Equal("Moved command 1 of body 0 of Walk to body 1 of Idle", BehaviourEdits.MoveCommand(script, "Walk", 0, 1, "Idle", 1, 1).Description);

        // A new command by its definition
        var definitions = AgentLabDefinitions.Of(Definitions);
        Assert.Contains("         NowMoveForwards(0.0);\n         execute Idle;", Changed(BehaviourEdits.InsertCommands(script, "Walk", 0, 3, definitions.FindCommand("NowMoveForwards")!.NewText)));
    }

    [Fact]
    public void StatesAreCopiedAndTheStartAttributeTakenOff()
    {
        var script = Parse(Base);

        // After the last state with its lines (attributes, bodies), under a new name, its packet shared
        var copied = Changed(BehaviourEdits.CopyState(script, "Walk", Definitions));
        Assert.Equal(Replaced(Base, "   state Done() {\n   }\n", "   state Done() {\n   }\n\n\n   [ControlPacket(ControlPacket_1)]\n   state State_3() {\n" +
                                                               "      if CounterValue(COUNT) < 0.25 {\n         SetKey({index = 1});\n         TurnSenseOff(0x00000004);\n" +
                                                               "         NextKey();\n         execute Idle;\n      }\n   }\n"), copied);
        Assert.EndsWith("   state Done() {\n   }\n\n\n   state Copy() {\n   }\n\n}\n", Changed(BehaviourEdits.CopyState(script, "Done", Definitions, "Copy")));
        // Going to itself, the copy goes to itself
        var copy = BehaviourEdits.CopyState(script, "Idle", Definitions, "Again").NewScript.Behaviour!;
        Assert.Equal(["Walk", "Walk", "Again"], copy.FindState("Again")!.Bodies.Select(body => body.Execute?.Target));
        Assert.Equal(["Walk", "Walk", "Idle"], copy.FindState("Idle")!.Bodies.Select(body => body.Execute?.Target));
        Assert.NotNull(copy.FindState("Again")!.Interrupting);
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.CopyState(script, "Done", Definitions, "Walk"));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.CopyState(script, "Nothing", Definitions));

        // Taken off, the first state starts
        Assert.Equal(Base.Replace("[StartFrom(Idle)]\n", ""), Changed(BehaviourEdits.SetStartState(script, null)));
        Assert.True(BehaviourEdits.SetStartState(Parse(Base.Replace("[StartFrom(Idle)]\n", "")), null).IsEmpty);
    }

    [Fact]
    public void ChangesJoinIntoOne()
    {
        var script = Parse(Base);
        var rename = BehaviourEdits.RenameState(script, "Walk", "Run", Definitions);
        var again = BehaviourEdits.RenameState(rename.NewScript, "Run", "Sprint", Definitions);
        var window = BehaviourEdits.SetValue(again.NewScript, ValueSite.OfBody(ValueSiteKind.Window, "Idle", 2), null);

        var both = rename.Then(again).Then(window, "All of it");

        Assert.Equal(Base, both.OldText);
        Assert.Equal(window.NewText, both.NewText);
        Assert.Equal(both.NewText, TextEdit.Apply(both.OldText, both.Edits));
        Assert.Equal("All of it", both.Description);
        Assert.Equal(new Dictionary<string, string> { ["Walk"] = "Sprint" }, both.Renames);
        Assert.Equal($"{rename.Description}, {again.Description}", rename.Then(again).Description);
        Assert.Throws<ArgumentException>(() => rename.Then(window));
    }

    // A const's value written out where it's used is what setting the value there writes: a field of 0 left out of its braces
    [Fact]
    public void AConstsValueWrittenOutLeavesOutWhatLeavingOutDoes()
    {
        var script = Parse(Replaced(Replaced(Base, "   const COUNT = 3;\n", "   const COUNT = 3;\n   const NONE = 0;\n"),
            "{slotCount = 1, blendTimeGiven = true}", "{slotCount = NONE, blendTimeGiven = true}"));
        var unwired = Changed(BehaviourEdits.WriteConstValue(script, ValueSite.OfField("Idle", 1, 0, 0, "slotCount")));
        Assert.Contains("DoAnimation({blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});", unwired);
        Assert.Equal(Compiled(script.Text), Compiled(unwired));
        var removed = Changed(BehaviourEdits.RemoveConst(script, "NONE"));
        Assert.Contains("DoAnimation({blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});", removed);
        Assert.DoesNotContain("NONE", removed);
        // Each use written out, the ones within an operation in it
        var twice = Parse(Replaced(Replaced(Base, "SetKey({index = 1});", "SetKey({index = COUNT - 2});"), "AssignType = GLOBAL_AGENT;\n         RefListIndex = 3;",
            "AssignType = GLOBAL_AGENT;\n         RefListIndex = COUNT;"));
        var written = Changed(BehaviourEdits.RemoveConst(twice, "COUNT"));
        Assert.Contains("SetKey({index = 3 - 2});", written);
        Assert.Contains("RefListIndex = 3;", written);
        Assert.Contains("CounterValue(3)", written);
        Assert.Equal(Compiled(twice.Text), Compiled(written));
    }

    // A const of an operation written out where it's used is the operation in parentheses, which compiles to what the const did
    [Fact]
    public void AConstOfAnOperationIsWrittenOutInParentheses()
    {
        var text = Replaced(Replaced(Replaced(Replaced(Replaced(Base, "   const COUNT = 3;\n", "   const COUNT = 1 + 2;\n   const HALF = 0.25 + 0.25;\n"),
                    "SetKey({index = 1});", "SetKey({index = COUNT});"), "RefListIndex = 3;", "RefListIndex = COUNT;"), "MoveSpeed = 2.5;", "MoveSpeed = HALF;"),
            "         window = 0.2;\n", "         window = HALF;\n");
        var script = Parse(text);
        Assert.False(AgentLabCompiler.Diagnose(script.Text, Definitions).HasErrors);
        var withConsts = Compiled(script.Text);

        var removed = Changed(BehaviourEdits.RemoveConst(Parse(Changed(BehaviourEdits.RemoveConst(script, "COUNT"))), "HALF"));
        Assert.Contains("CounterValue((1 + 2))", removed);
        Assert.Contains("SetKey({index = (1 + 2)});", removed);
        Assert.Contains("RefListIndex = (1 + 2);", removed);
        Assert.Contains("MoveSpeed = (0.25 + 0.25);", removed);
        Assert.Contains("window = (0.25 + 0.25);", removed);
        Assert.Equal(withConsts, Compiled(removed));
        Assert.Contains("CounterValue((1 + 2))", Changed(BehaviourEdits.WriteConstValue(script, ValueSite.OfConditionParameter("Walk", 0))));
    }

    // A const's value goes everywhere the const is used: another kind of value is refused naming the first use the compiler refuses it at
    [Fact]
    public void AConstsValueStaysOneItsUsesTake()
    {
        var script = Parse(Replaced(Base, "SetKey({index = 1});", "SetKey({index = COUNT});"));
        Assert.False(AgentLabCompiler.Diagnose(script.Text, Definitions).HasErrors);

        var refused = Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetConstValue(script, "COUNT", "2.5"));
        Assert.StartsWith("COUNT can't be 2.5, where it's used: ", refused.Message);
        Assert.EndsWith("(line 42)", refused.Message);
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, ValueSite.OfConst("COUNT"), "2.5"));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetConstValue(script, "COUNT", "300"));
        Assert.False(AgentLabCompiler.Diagnose(Changed(BehaviourEdits.SetConstValue(script, "COUNT", "4")), Definitions).HasErrors);
        Assert.Contains("const SPEED = 3.5;", Changed(BehaviourEdits.SetValue(script, ValueSite.OfConst("SPEED"), "3.5")));
        // Of no use, any value
        var unused = Parse(Changed(BehaviourEdits.AddConst(script, "FREE", "1", Definitions)));
        Assert.Contains("const FREE = true;", Changed(BehaviourEdits.SetConstValue(unused, "FREE", "true")));
    }

    // A float is written the way its place reads it: the compiler takes hex for the integer's value in the body's values and a packet's
    // data, for a raw word of any type in a tagged argument, and for the bits only in a plain float word of a command
    [Fact]
    public void FloatsAreWrittenTheWayTheirPlacesReadThem()
    {
        var script = Parse(Base);
        string Written(ValueSite site, string value) => ValueSites.TextOf(BehaviourEdits.SetValue(script, site, value).NewScript, site)!;
        ITwinBehaviourGraph Graph(ValueSite site, string value) => CompiledGraph(BehaviourEdits.SetValue(script, site, value).NewText);

        var window = ValueSite.OfBody(ValueSiteKind.Window, "Idle", 2);
        Assert.Equal("1E-35", Written(window, "1e-35"));
        Assert.Equal(1e-35f, Graph(window, "1e-35").ScriptStates[0].Bodies[2].Condition.TimeWindow);
        Assert.Equal("1.0", Written(window, "0x3F800000"));
        Assert.Equal(1.0f, Graph(window, "0x3F800000").ScriptStates[0].Bodies[2].Condition.TimeWindow);
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, window, "0x7FC00000"));
        Assert.Equal("2.5", Written(ValueSite.OfPacketData("ControlPacket_1", "MoveSpeed"), "0x40200000"));
        Assert.Equal("1E-35", Written(ValueSite.OfBody(ValueSiteKind.Threshold, "Walk", 0), "1e-35"));

        var tagged = ValueSite.OfArgument("Idle", 1, 0, 1);
        Assert.Equal("1E-35", Written(tagged, "1e-35"));
        Assert.Equal(TaggedValue.FromFloat(1e-35f), Graph(tagged, "1e-35").ScriptStates[0].Bodies[1].Commands[0].Arguments[1]);
        Assert.Equal("Raw(0x3F800000)", Written(tagged, "0x3F800000"));
        Assert.Equal(0x3F800000u, Graph(tagged, "0x3F800000").ScriptStates[0].Bodies[1].Commands[0].Arguments[1]);
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, tagged, "1e-40"));

        var plain = ValueSite.OfArgument("Idle", 1, 0, 4);
        Assert.Equal("0x0554AD2E", Written(plain, "1e-35"));
        Assert.Equal(BitConverter.SingleToUInt32Bits(1e-35f), Graph(plain, "1e-35").ScriptStates[0].Bodies[1].Commands[0].Arguments[4]);
        Assert.Equal("0x3F800000", Written(plain, "0x3F800000"));
        Assert.Equal("2.0", Written(plain, "2"));
    }

    // What a new command or condition writes compiles, in both versions
    [Theory]
    [InlineData("ActionDefinitionsPs2.lab")]
    [InlineData("ActionDefinitionsXbox.lab")]
    public void NewCommandsAndConditionsCompile(string definitions)
    {
        var all = AgentLabDefinitions.Of(definitions);
        var failures = all.Commands.Select(command => (command.NewText, Text: $"behaviour TEST {{\n   state A() {{\n      else {{\n         {command.NewText}\n      }}\n   }}\n}}\n"))
            .Concat(all.Conditions.Select(condition => (NewText: condition.NewCall, Text: $"behaviour TEST {{\n   state A() {{\n      if {condition.NewCall} > 0.5 {{\n      }}\n   }}\n}}\n")))
            .Select(made => (made.NewText, Diagnosed: AgentLabCompiler.Diagnose(made.Text, definitions)))
            .Where(made => made.Diagnosed.HasErrors).Select(made => $"{made.NewText}: {made.Diagnosed.FirstError!.Message}").ToList();
        Assert.Empty(failures);
    }

    // An element kept outside of the script with its lines: the comment lines above it and its trailing comment, put back where it goes
    [Fact]
    public void AnElementsLinesKeepItsComments()
    {
        var script = Parse(Replaced(Replaced(Base, "         SetKey({index = 1});\n", "         // the key\n         SetKey({index = 1}); // after\n"),
            "      assigner = {\n         AssignType = ME;\n      }\n", "      // the object\n      assigner = {\n         AssignType = ME;\n      }\n"));
        var walk = script.Behaviour!.FindState("Walk")!.Bodies[0];
        Assert.Equal("// the key\nSetKey({index = 1}); // after", BehaviourEdits.ElementLines(script, walk.Commands[0].Span));
        Assert.Equal("TurnSenseOff(0x00000004);", BehaviourEdits.ElementLines(script, walk.Commands[1].Span));
        var assigner = BehaviourEdits.ElementLines(script, script.Behaviour.Starter!.Assigners[0].Span);
        Assert.Equal("// the object\nassigner = {\n   AssignType = ME;\n}", assigner);
        // Sharing its line, its own text
        var shared = Parse(Replaced(Base, "         NextKey();\n         execute Walk;", "         NextKey(); NextKey();\n         execute Walk;"));
        Assert.Equal("NextKey();", BehaviourEdits.ElementLines(shared, shared.Behaviour!.FindState("Idle")!.Bodies[1].Commands[1].Span));

        // Put back, they're where they were
        var removed = BehaviourEdits.RemoveCommand(script, "Walk", 0, 0).NewScript;
        Assert.Equal(script.Text, Changed(BehaviourEdits.InsertCommands(removed, "Walk", 0, 0, "// the key\nSetKey({index = 1}); // after")));
        var withoutAssigner = BehaviourEdits.RemoveAssigner(script, 0).NewScript;
        Assert.Equal(script.Text, Changed(BehaviourEdits.InsertAssigner(withoutAssigner, 0, assigner)));
    }

    // A new assigner is indented the script's way
    [Fact]
    public void ANewAssignerIsIndentedTheScriptsWay()
    {
        var tabs = Parse("behaviour B {\n\tstarter {\n\t\tassigner = {\n\t\t\tAssignType = ME;\n\t\t}\n\t}\n\tstate A() {\n\t}\n}\n");
        Assert.Equal("behaviour B {\n\tstarter {\n\t\tassigner = {\n\t\t\tAssignType = ME;\n\t\t}\n\t\tassigner = {\n\t\t\tAssignType = ME;\n\t\t}\n\t}\n\tstate A() {\n\t}\n}\n",
            Changed(BehaviourEdits.InsertAssigner(tabs, 1)));
        Assert.Contains("      assigner = {\n         AssignType = ME;\n      }\n   }", Changed(BehaviourEdits.InsertAssigner(Parse(Base), 2)));
    }

    // A control packet's name is the behaviour's like a state's: no command's, condition's, enum value's or built-in's, which the compiler
    // gives a redefinition's error
    [Fact]
    public void PacketsAreNamedLikeStates()
    {
        var script = Parse(Base);
        foreach (var name in new[] { "NextKey", "WORLD_SPACE", "MoveSpeed", "IsCollidable", "Idle", "SPEED", "if", "2nd" })
        {
            Assert.NotEmpty(BehaviourEdits.WhyNotPacketName(script, name, Definitions));
            Assert.Throws<AgentLabEditException>(() => BehaviourEdits.RenamePacket(script, "ControlPacket_1", name));
            Assert.Throws<AgentLabEditException>(() => BehaviourEdits.AddPacket(script, name));
            Assert.Throws<AgentLabEditException>(() => BehaviourEdits.AddControlPacket(script, "Idle", name));
        }

        Assert.Equal(["NextKey is a command"], BehaviourEdits.WhyNotPacketName(script, "NextKey", Definitions));
        Assert.Empty(BehaviourEdits.WhyNotPacketName(script, "ControlPacket_1", Definitions, "ControlPacket_1"));
        Assert.Empty(BehaviourEdits.WhyNotPacketName(script, "Moving", Definitions));
        Assert.False(AgentLabCompiler.Diagnose(Changed(BehaviourEdits.RenamePacket(script, "ControlPacket_1", "Moving")), Definitions).HasErrors);
    }

    // The game reads every starter's first assigner without counting them: the only one stays, and a starter of none doesn't compile
    [Fact]
    public void AStarterKeepsAnAssigner()
    {
        var one = Parse("behaviour TEST {\n   starter {\n      assigner = {\n         AssignType = ME;\n      }\n   }\n   state A() {\n   }\n}\n");
        Assert.Equal("The starter's only assigner stays: the game reads every starter's first, take the starter out instead",
            Assert.Throws<AgentLabEditException>(() => BehaviourEdits.RemoveAssigner(one, 0)).Message);
        Assert.Single(Parse(Changed(BehaviourEdits.RemoveAssigner(Parse(Base), 0))).Behaviour!.Starter!.Assigners);

        const string Empty = "behaviour TEST {\n   starter {\n   }\n   state A() {\n   }\n}\n";
        var diagnosed = AgentLabCompiler.Diagnose(Empty, Definitions);
        Assert.Equal(("A starter needs an assigner, the game reads its first: take the starter out instead", 2), (diagnosed.FirstError!.Message, diagnosed.FirstError.Line));
        var graphs = new DefaultGraphResolver();
        graphs.AddNewGraphRef("TEST", 12);
        var result = AgentLabCompiler.Compile(Empty, new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = Definitions, Resolver = new DefaultCompilerResolver(graphs)
        });
        Assert.True(result.CompilerStatus.IsError);
    }

    // A const of a tagged literal goes only where a tagged argument does, the compiler takes it nowhere else; and a const's name goes
    // only where the compiler takes it, a value past what the place holds refused with the compiler's reason
    [Fact]
    public void TaggedConstsGoOnlyWhereTaggedValuesDo()
    {
        var script = Parse(Replaced(Base, "   const COUNT = 3;\n", "   const COUNT = 3;\n   const TAGGED = Float(1.5);\n   const AGAIN = TAGGED;\n   const BIG = 300;\n"));
        Assert.True(BehaviourEdits.IsTaggedConst(script, "TAGGED"));
        Assert.True(BehaviourEdits.IsTaggedConst(script, "AGAIN"));
        Assert.False(BehaviourEdits.IsTaggedConst(script, "SPEED"));
        Assert.False(BehaviourEdits.IsTaggedConst(script, "Nothing"));

        Assert.Equal("TAGGED is a tagged float, startPosition takes a plain number",
            Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, ValueSite.OfArgument("Idle", 1, 0, 4), "TAGGED")).Message);
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, ValueSite.OfBody(ValueSiteKind.Threshold, "Walk", 0), "AGAIN"));
        Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, ValueSite.OfPacketData("ControlPacket_1", "MoveSpeed"), "TAGGED"));
        var tagged = Changed(BehaviourEdits.SetValue(script, ValueSite.OfArgument("Idle", 1, 0, 1), "AGAIN"));
        Assert.False(AgentLabCompiler.Diagnose(tagged, Definitions).HasErrors);
        Assert.False(AgentLabCompiler.Diagnose(Changed(BehaviourEdits.SetValue(script, ValueSite.OfArgument("Idle", 1, 0, 1), "SPEED")), Definitions).HasErrors);

        var big = Assert.Throws<AgentLabEditException>(() => BehaviourEdits.SetValue(script, ValueSite.OfField("Idle", 1, 0, 0, "slotCount"), "BIG"));
        Assert.StartsWith("BIG can't go at slotCount: ", big.Message);
    }

    // A const of a tagged literal is the literal where a tagged argument takes it (the compiler had no value of one)
    [Fact]
    public void ConstsOfTaggedLiteralsCompileToTheLiteral()
    {
        const string Literal = "behaviour TEST {\n   state A() {\n      else {\n         SetCamera({pitch = true}, 90.0, 2.0);\n         NowMoveForwards(Float(1.5));\n      }\n   }\n}\n";
        const string WithConsts = "behaviour TEST {\n   const TURN = Angle(90.0);\n   const SPEED = Float(1.5);\n   const AGAIN = SPEED;\n   state A() {\n      else {\n" +
                                  "         SetCamera({pitch = true}, TURN, 2.0);\n         NowMoveForwards(AGAIN);\n      }\n   }\n}\n";

        Assert.Equal(Compiled(Literal), Compiled(WithConsts));
    }

    private static string Compiled(string script)
    {
        var graphs = new DefaultGraphResolver();
        graphs.AddNewGraphRef("TEST", 12);
        var result = AgentLabCompiler.Compile(script, new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = Definitions, Resolver = new DefaultCompilerResolver(graphs)
        });
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var graph = result.Get<ITwinBehaviourGraph>();
        graph.SetID(12);
        return Convert.ToHexString(AgentLabFormatTests.Bytes(graph));
    }

    private static ITwinBehaviourGraph CompiledGraph(string script)
    {
        var graphs = new DefaultGraphResolver();
        graphs.AddNewGraphRef("TEST", 12);
        var result = AgentLabCompiler.Compile(script, new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = Definitions, Resolver = new DefaultCompilerResolver(graphs)
        });
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        return result.Get<ITwinBehaviourGraph>();
    }

    private static void AssertSet(ValueSite site, string? value, string before, string after)
    {
        var changed = Changed(BehaviourEdits.SetValue(Parse(Base), site, value));
        Assert.Equal(Replaced(Base, before, after), changed);
    }

    private static AgentLabScript Parse(string text) => AgentLabScript.Parse(text, Definitions);

    private static string Changed(ScriptChange change)
    {
        Assert.Null(change.NewScript.Error);
        Assert.Equal(change.NewText, TextEdit.Apply(change.OldText, change.Edits));
        return change.NewText;
    }

    private static string Replaced(string text, string old, string replacement)
    {
        var at = text.IndexOf(old, StringComparison.Ordinal);
        Assert.True(at >= 0 && text.IndexOf(old, at + 1, StringComparison.Ordinal) < 0, $"The text has {old} once");
        return text[..at] + replacement + text[(at + old.Length)..];
    }

    private static string NewPacket(string name) => AgentLabFormat.Text(AgentLabFormat.NewControlPacket(name), "   ", "   ", "\n");
}
