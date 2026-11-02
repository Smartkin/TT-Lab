using TT_Lab.Blueprints;

namespace TT_Lab.Tests.Blueprints;

// What MSAGL lays out of a graph: its boxes' sizes, the jumps between them and where it starts (the first box when nothing says)
internal sealed record LayoutShape(IReadOnlyList<BlueprintStateShape> States, IReadOnlyList<BlueprintLink> Links, string? StartState)
{
    // The boxes' places, a layout's states
    public BlueprintLayout Layout() => new() { States = BlueprintAutoLayout.Positions(States, Links, StartState) };
}

// Made-up graphs to lay out
internal static class BlueprintShapes
{
    // Every box's width, a state's card's of before, which the golden layouts were made with
    public const int Width = 300;

    public static LayoutShape Shape(string? start, (string Name, int Height)[] states, params (string From, string To)[] links)
    {
        return new LayoutShape(states.Select(state => new BlueprintStateShape(state.Name, Width, state.Height)).ToList(),
            links.Select(link => new BlueprintLink(link.From, link.To)).ToList(), start ?? (states.Length > 0 ? states[0].Name : null));
    }

    // The graphs the golden layouts are of, made in the process that wrote them
    public static IReadOnlyDictionary<string, LayoutShape> Golden { get; } = new Dictionary<string, LayoutShape>
    {
        // Retail graphs mostly go on from state to state and back to the first
        ["chain"] = Shape("State_0", [("State_0", 120), ("State_1", 96), ("State_2", 180), ("State_3", 64)],
            ("State_0", "State_1"), ("State_1", "State_1"), ("State_1", "State_2"), ("State_2", "State_0"), ("State_2", "State_3"), ("State_1", "State_0")),
        ["branches"] = Shape("Start", [("A", 100), ("B", 140), ("Start", 80), ("C", 60), ("D", 200), ("E", 90)],
            ("Start", "A"), ("Start", "B"), ("Start", "C"), ("A", "D"), ("B", "D"), ("C", "E"), ("D", "Start"), ("E", "E")),
        // A state nothing reaches from the start whose own jumps go further than the start's
        ["unreached"] = Shape("State_0", [("State_0", 70), ("State_1", 70), ("State_2", 70), ("State_3", 70), ("State_4", 70)],
            ("State_0", "State_4"), ("State_1", "State_2"), ("State_2", "State_3"), ("State_3", "State_4")),
        ["unlinked"] = Shape(null, [("A", 64), ("B", 128), ("C", 64), ("D", 96)])
    };

    // Of the sizes of retail graphs (a median of 5 states, at most 59), mostly one body a state going on to the next state
    public static LayoutShape Random(Random random, int? count = null)
    {
        count ??= random.NextDouble() switch
        {
            < 0.5 => random.Next(1, 6),
            < 0.9 => random.Next(5, 15),
            _ => random.Next(15, 60)
        };
        var states = Enumerable.Range(0, count.Value).Select(i => ($"State_{i}", 60 + 2 * random.Next(0, 100))).ToArray();
        var links = new List<(string, string)>();
        for (var i = 0; i < count; i++)
        {
            var bodies = random.Next(0, 4);
            for (var body = 0; body < bodies; body++)
            {
                var target = random.NextDouble() < 0.5 ? Math.Min(count.Value - 1, i + 1) : random.Next(count.Value);
                links.Add(($"State_{i}", $"State_{target}"));
            }
        }

        return Shape($"State_{random.Next(count.Value)}", states, links.ToArray());
    }
}
