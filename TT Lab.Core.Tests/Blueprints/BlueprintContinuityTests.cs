using TT_Lab.Blueprints;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.Blueprints;

// What typing in the code makes of a blueprint of nodes' places: every node keeps its place while what it stands for stays, however the
// script renumbered it
public sealed class BlueprintContinuityTests
{
    private static readonly AgentLabScript Before = BlueprintScripts.Parse(BlueprintScripts.Graph);
    private static readonly BlueprintLayout Layout = BlueprintGraph.Of(Before).PlacedLayout();

    [Fact]
    public void ACommandTypedInMovesTheOnesAfterItWithTheirPlaces()
    {
        var typed = Typed("         SetKey({index = 1});\n", "         NextKey();\n         SetKey({index = 1});\n");

        var carried = BlueprintContinuity.Carry(Before, typed, Layout);

        Assert.Null(carried.PositionOf(Command("Walk", 0, 0)));
        Assert.Equal(Layout.PositionOf(Command("Walk", 0, 0)), carried.PositionOf(Command("Walk", 0, 1)));
        Assert.Equal(Layout.PositionOf(Command("Walk", 0, 2)), carried.PositionOf(Command("Walk", 0, 3)));
        Assert.Equal(Layout.PositionOf(BlueprintNodeKey.Condition("Walk", 0)), carried.PositionOf(BlueprintNodeKey.Condition("Walk", 0)));

        // Taken out again, they go back
        Assert.Equal(Layout, BlueprintContinuity.Carry(typed, Before, carried));
        // An empty pin put into the list goes with its element
        Assert.Equal([new BlueprintGap("Walk", 0, 3)], BlueprintKeyMaps.Remap([new BlueprintGap("Walk", 0, 2)], BlueprintContinuity.MapOf(Before, typed)));
    }

    [Fact]
    public void ANodeEditedInPlaceKeepsItsPlace()
    {
        var typed = Typed("0.2, SPEED, 0.0, 0.0, {slots1 = 255}", "0.3, SPEED, 1.0, 0.0, {slots1 = 255}");

        Assert.Same(Layout, BlueprintContinuity.Carry(Before, typed, Layout));
        Assert.Equal(Command("Idle", 1, 0), BlueprintContinuity.MapOf(Before, typed)(Command("Idle", 1, 0)));
    }

    [Fact]
    public void BodiesMovedInTheCodeTakeTheirNodesAlong()
    {
        const string Else = "      else {\n         window = 0.2;\n         execute Idle;\n      }\n";
        var typed = Typed(Else, "").Text.Replace("      if IsCollidable() > 0.5 {\n", Else + "      if IsCollidable() > 0.5 {\n");
        var moved = BlueprintScripts.Parse(typed);
        Assert.Null(moved.Error);

        var carried = BlueprintContinuity.Carry(Before, moved, Layout);

        Assert.Equal(Layout.PositionOf(BlueprintNodeKey.Condition("Idle", 1)), carried.PositionOf(BlueprintNodeKey.Condition("Idle", 2)));
        Assert.Equal(Layout.PositionOf(Command("Idle", 1, 1)), carried.PositionOf(Command("Idle", 2, 1)));
        Assert.Null(carried.PositionOf(Command("Idle", 1, 0)));
    }

    [Fact]
    public void WhatsRenamedInTheCodeKeepsItsPlacesAndWhatsGoneIsPruned()
    {
        // A state, with its bodies' nodes
        var run = BlueprintContinuity.Carry(Before, BlueprintScripts.Parse(BlueprintScripts.Graph.Replace("Walk", "Run")), Layout);
        Assert.Equal(Layout.PositionOf("Walk"), run.PositionOf("Run"));
        Assert.Equal(Layout.PositionOf(Command("Walk", 0, 2)), run.PositionOf(Command("Run", 0, 2)));
        Assert.Equal(Layout.PositionOf(BlueprintNodeKey.Condition("Walk", 0)), run.PositionOf(BlueprintNodeKey.Condition("Run", 0)));
        Assert.DoesNotContain(run.Nodes.Keys, key => key.Contains("Walk"));

        // A const and a packet
        var velocity = BlueprintContinuity.Carry(Before, BlueprintScripts.Parse(BlueprintScripts.Graph.Replace("SPEED", "VELOCITY").Replace("ControlPacket_1", "Moving")), Layout);
        Assert.Equal(Layout.PositionOf(BlueprintNodeKey.Const("SPEED")), velocity.PositionOf(BlueprintNodeKey.Const("VELOCITY")));
        Assert.Equal(Layout.PositionOf(BlueprintNodeKey.Packet("ControlPacket_1")), velocity.PositionOf(BlueprintNodeKey.Packet("Moving")));

        // An assigner taken out: the one after it takes its place's key
        var assigner = Typed("      assigner = {\n         AssignType = ME;\n      }\n", "");
        var one = BlueprintContinuity.Carry(Before, assigner, Layout);
        Assert.Equal(Layout.PositionOf(BlueprintNodeKey.Assigner(1)), one.PositionOf(BlueprintNodeKey.Assigner(0)));
        Assert.Null(one.PositionOf(BlueprintNodeKey.Assigner(1)));

        // A state cut out keeps its places with its nodes' until it's pasted back or pruned
        var cut = Typed("   state Done() {\n   }\n", "");
        var kept = BlueprintContinuity.Carry(Before, cut, Layout);
        Assert.Equal(Layout, kept);
        Assert.Null(BlueprintContinuity.MapOf(Before, cut)(BlueprintNodeKey.State("Done")));
        var pruned = BlueprintContinuity.Prune(cut, Layout.WithPosition(Command("Walk", 0, 7), new BlueprintPoint(0, 0)).WithUnfolded(Command("Walk", 0, 7), true));
        Assert.Null(pruned.PositionOf("Done"));
        Assert.Null(pruned.PositionOf(Command("Walk", 0, 7)));
        Assert.Empty(pruned.Unfolded);
        Assert.Equal(Layout.Nodes.Count, pruned.Nodes.Count);
        Assert.Same(pruned, BlueprintContinuity.Prune(cut, pruned));
    }

    private static AgentLabScript Typed(string old, string replacement)
    {
        Assert.Contains(old, BlueprintScripts.Graph);
        var script = BlueprintScripts.Parse(BlueprintScripts.Graph.Replace(old, replacement));
        Assert.Null(script.Error);
        return script;
    }

    private static BlueprintNodeKey Command(string state, int body, int index) => BlueprintNodeKey.Command(state, body, index);
}
