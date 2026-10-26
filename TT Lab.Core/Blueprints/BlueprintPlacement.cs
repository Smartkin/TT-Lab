using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Blueprints;

// Where the states a layout has no place for go: the layout's own places stay, the others are worked out each time and never written, so
// a script's new states (typed in the code, a graph without a .blab) get a place until the user moves something
internal static class BlueprintPlacement
{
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
