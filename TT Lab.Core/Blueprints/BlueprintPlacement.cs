using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Blueprints;

// Where the nodes a layout has no place for go: the layout's own places stay, the others are worked out each time and never written, so a
// script's new nodes (typed in the code, a graph without a .blab) get a place until the user moves something
internal static class BlueprintPlacement
{
    // Between a node worked out and the nodes it would be closer to, which it's put under
    private const int NudgeGap = BlueprintMetrics.GridSize;

    // Every node of the graph sized and placed: the layout's own places stay (a loose node's always has one), the others are worked out
    // and never written (BlueprintGraph.PlacedLayout writes them). With no place of the script's at all every node is where Auto-arrange
    // puts it; else a missing state goes next to its neighbours (more than half of them missing go below what's placed, laid out
    // together), the rest where the arrangement has them from their state's or the behaviour's node; each down past the nodes it would
    // overlap, the states first
    public static void Place(BlueprintGraph graph)
    {
        Size(graph);
        foreach (var node in graph.Nodes)
        {
            if (graph.Layout.PositionOf(node.Key) is { } own)
            {
                node.Place = own;
                node.HasOwnPlace = true;
            }
        }

        var script = graph.Nodes.Where(node => !node.IsLoose).ToList();
        var missing = script.Where(node => !node.HasOwnPlace).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var placed = graph.Nodes.Where(node => node.HasOwnPlace).ToList();
        var arranged = BlueprintAutoLayout.Arrange(graph);
        if (missing.Count == script.Count)
        {
            foreach (var node in missing)
            {
                node.Place = arranged[node.Key];
            }

            Nudge(missing, placed);
            return;
        }

        var anchors = BlueprintAutoLayout.Anchors(graph);
        var states = graph.States.ToList();
        var missingStates = states.Where(state => !state.HasOwnPlace).ToList();
        if (missingStates.Count * 2 > states.Count)
        {
            // Laid out together below what's placed, their left on the left of what's placed
            var together = missingStates.SelectMany(state => script.Where(node => anchors.GetValueOrDefault(node.Key) == state.Key)).Select(node => arranged[node.Key]).ToList();
            var dx = placed.Min(node => node.Place.X) - together.Min(point => point.X);
            var dy = placed.Max(node => node.Place.Y + node.Height) + BlueprintMetrics.LayerSeparation - together.Min(point => point.Y);
            foreach (var state in missingStates)
            {
                state.Place = BlueprintMetrics.Snap(new BlueprintPoint(arranged[state.Key].X + dx, arranged[state.Key].Y + dy));
            }
        }
        else
        {
            foreach (var state in missingStates)
            {
                state.Place = NextToNeighbours(graph, state, arranged, anchors, script, placed);
            }
        }

        Nudge(missingStates, placed);
        placed.AddRange(missingStates);

        // The rest from what they're laid out by as the arrangement has them, the behaviour's from the start state
        var start = graph.WiresOf(new BlueprintPinKey(BlueprintNodeKey.Behaviour, BlueprintGraph.Start)).Select(wire => (BlueprintNodeKey?)wire.To.Node).FirstOrDefault();
        var rest = missing.Where(node => node.Kind != BlueprintNodeKind.State).ToList();
        foreach (var node in rest)
        {
            var anchor = node.Kind == BlueprintNodeKind.Behaviour ? start : anchors.GetValueOrDefault(node.Key);
            node.Place = anchor is { } key && key != node.Key && graph.Node(key) is { } by && arranged.TryGetValue(key, out var from)
                ? BlueprintMetrics.Snap(new BlueprintPoint(by.Place.X + arranged[node.Key].X - from.X, by.Place.Y + arranged[node.Key].Y - from.Y))
                : arranged[node.Key];
        }

        Nudge(rest, placed);
    }

    // Every node of the graph sized by the pins it shows
    public static void Size(BlueprintGraph graph)
    {
        foreach (var node in graph.Nodes)
        {
            node.Width = BlueprintMetrics.Width(node.Kind);
            node.Height = BlueprintMetrics.Height(node);
        }
    }

    // Right of the first placed state jumping to it (room left for what's laid out on its left), else left of the first placed one it jumps
    // to, else below everything placed
    private static BlueprintPoint NextToNeighbours(BlueprintGraph graph, BlueprintNode state, Dictionary<BlueprintNodeKey, BlueprintPoint> arranged,
        Dictionary<BlueprintNodeKey, BlueprintNodeKey> anchors, List<BlueprintNode> script, List<BlueprintNode> placed)
    {
        int LeftOf(BlueprintNode main) => arranged[main.Key].X - script.Where(node => anchors.GetValueOrDefault(node.Key) == main.Key).Min(node => arranged[node.Key].X);
        var from = graph.States.FirstOrDefault(other => other != state && other.HasOwnPlace && other.Sections.Any(section =>
            graph.WiresOf(new BlueprintPinKey(other.Key, BlueprintGraph.SectionPin(section.Index, "next"))).Any(wire => wire.To.Node == state.Key)));
        if (from != null)
        {
            return BlueprintMetrics.Snap(new BlueprintPoint(from.Place.X + from.Width + BlueprintMetrics.LayerSeparation + LeftOf(state), from.Place.Y));
        }

        var to = state.Sections.SelectMany(section => graph.WiresOf(new BlueprintPinKey(state.Key, BlueprintGraph.SectionPin(section.Index, "next"))))
            .Select(wire => graph.Node(wire.To.Node)).FirstOrDefault(other => other is { HasOwnPlace: true } && other != state);
        if (to != null)
        {
            return BlueprintMetrics.Snap(new BlueprintPoint(to.Place.X - LeftOf(to) - BlueprintMetrics.LayerSeparation - state.Width, to.Place.Y));
        }

        return BlueprintMetrics.Snap(new BlueprintPoint(placed.Min(node => node.Place.X) + LeftOf(state),
            placed.Max(node => node.Place.Y + node.Height) + BlueprintMetrics.LayerSeparation));
    }

    // Each node worked out, in its order, down past every node it would be closer to than the gap (the ones given and the ones worked out
    // before it), on the grid; every node it passes is above it from then on, so it ends
    private static void Nudge(List<BlueprintNode> worked, List<BlueprintNode> placed)
    {
        var others = new List<BlueprintNode>(placed);
        foreach (var node in worked)
        {
            var moved = true;
            while (moved)
            {
                moved = false;
                foreach (var other in others)
                {
                    if (IsNear(node, other))
                    {
                        node.Place = node.Place with { Y = BlueprintMetrics.SnapUp(other.Place.Y + other.Height + NudgeGap) };
                        moved = true;
                    }
                }
            }

            others.Add(node);
        }
    }

    private static bool IsNear(BlueprintNode node, BlueprintNode other)
    {
        return node.Place.X < other.Place.X + other.Width + NudgeGap && other.Place.X < node.Place.X + node.Width + NudgeGap &&
               node.Place.Y < other.Place.Y + other.Height + NudgeGap && other.Place.Y < node.Place.Y + node.Height + NudgeGap;
    }
}
