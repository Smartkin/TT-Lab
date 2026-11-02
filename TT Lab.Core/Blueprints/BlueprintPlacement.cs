using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Blueprints;

// Where the states a layout has no place for go: the layout's own places stay, the others are worked out each time and never written, so
// a script's new states (typed in the code, a graph without a .blab) get a place until the user moves something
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

    // Every state of the shape placed. Each missing one, in the script's order, goes right of the first placed state that jumps to it, else
    // left of the first placed one it jumps to, else below everything, then down past any card it would be closer to than the cards of a
    // column are. When more than half of the states are missing, the missing ones are laid out together and go below what's placed
    public static BlueprintLayout PlaceMissing(BlueprintGraphShape shape, BlueprintLayout layout)
    {
        var missing = shape.States.Where(state => !layout.States.ContainsKey(state.Name)).ToList();
        if (missing.Count == 0)
        {
            return layout;
        }

        var placed = new List<Card>();
        foreach (var state in shape.States)
        {
            if (layout.PositionOf(state.Name) is { } position)
            {
                placed.Add(new Card(state.Name, position.X, position.Y, state.Width, state.Height));
            }
        }

        return missing.Count * 2 > shape.States.Count ? layout.WithStates(Together(shape, missing, placed)) : layout.WithStates(OneByOne(shape, missing, placed));
    }

    private static IEnumerable<KeyValuePair<string, BlueprintPoint>> Together(BlueprintGraphShape shape, List<BlueprintStateShape> missing, List<Card> placed)
    {
        var names = missing.Select(state => state.Name).ToHashSet();
        var links = shape.Links.Where(link => names.Contains(link.From) && names.Contains(link.To)).ToList();
        var start = shape.StartState != null && names.Contains(shape.StartState) ? shape.StartState : missing[0].Name;
        var positions = BlueprintAutoLayout.Positions(missing, links, start);
        if (placed.Count == 0)
        {
            return positions;
        }

        // The laid out states' corner to the left of what's placed, under its bottom
        var left = positions.Values.Min(position => position.X);
        var top = positions.Values.Min(position => position.Y);
        var dx = placed.Min(card => card.X) - left;
        var dy = placed.Max(card => card.Bottom) + BlueprintMetrics.LayerSeparation - top;
        return positions.Select(position => KeyValuePair.Create(position.Key, new BlueprintPoint(position.Value.X + dx, position.Value.Y + dy)));
    }

    private static IEnumerable<KeyValuePair<string, BlueprintPoint>> OneByOne(BlueprintGraphShape shape, List<BlueprintStateShape> missing, List<Card> placed)
    {
        var positions = new List<KeyValuePair<string, BlueprintPoint>>();
        foreach (var state in missing)
        {
            int x;
            int y;
            if (FirstPlaced(shape.Links.Where(link => link.To == state.Name && link.From != state.Name).Select(link => link.From), placed) is { } before)
            {
                x = before.Right + BlueprintMetrics.LayerSeparation;
                y = before.Y;
            }
            else if (FirstPlaced(shape.Links.Where(link => link.From == state.Name && link.To != state.Name).Select(link => link.To), placed) is { } after)
            {
                x = after.X - state.Width - BlueprintMetrics.LayerSeparation;
                y = after.Y;
            }
            else if (placed.Count > 0)
            {
                x = placed.Min(card => card.X);
                y = placed.Max(card => card.Bottom) + BlueprintMetrics.LayerSeparation;
            }
            else
            {
                x = 0;
                y = 0;
            }

            var card = Nudged(new Card(state.Name, x, y, state.Width, state.Height), placed);
            placed.Add(card);
            positions.Add(KeyValuePair.Create(card.Name, new BlueprintPoint(card.X, card.Y)));
        }

        return positions;
    }

    private static Card? FirstPlaced(IEnumerable<string> states, List<Card> placed)
    {
        foreach (var state in states)
        {
            if (placed.FirstOrDefault(card => card.Name == state) is { } card)
            {
                return card;
            }
        }

        return null;
    }

    // Down past every card it's closer to than the separation; every card it passes is above it from then on, so it ends
    private static Card Nudged(Card card, List<Card> placed)
    {
        var moved = true;
        while (moved)
        {
            moved = false;
            foreach (var other in placed)
            {
                if (card.IsNear(other))
                {
                    card = card with { Y = other.Bottom + BlueprintMetrics.NodeSeparation };
                    moved = true;
                }
            }
        }

        return card;
    }

    private sealed record Card(string Name, int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;

        public bool IsNear(Card other)
        {
            const int gap = BlueprintMetrics.NodeSeparation;
            return X < other.Right + gap && other.X < Right + gap && Y < other.Bottom + gap && other.Y < Bottom + gap;
        }
    }
}
