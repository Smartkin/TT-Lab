using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Layout.Layered;
using MsaglEdge = Microsoft.Msagl.Core.Layout.Edge;
using MsaglGraph = Microsoft.Msagl.Core.Layout.GeometryGraph;
using MsaglNode = Microsoft.Msagl.Core.Layout.Node;
using MsaglPoint = Microsoft.Msagl.Core.Geometry.Point;

namespace TT_Lab.Blueprints;

// A blueprint laid out from nothing: MSAGL's layered layout, its layers the columns going right from the start state's, the first (the
// start at 0, 0), and below them the states no jump connects to the start's, laid out the same way. The same shape is the same layout in
// every process and on every thread (unpacking a disc twice gives the same files): MSAGL is given everything in the shape's order with its
// one seed, its layout is taken as it is without turning it by an angle (trigonometry rounds otherwise on other systems), and its places
// are rounded to whole pixels
internal static class BlueprintAutoLayout
{
    public static BlueprintLayout Layout(BlueprintGraphShape shape)
    {
        return new BlueprintLayout { States = Positions(shape.States, shape.Links, shape.StartState) };
    }

    // The places of the states, the start at (0, 0); links from or to other states are passed over
    internal static Dictionary<string, BlueprintPoint> Positions(IReadOnlyList<BlueprintStateShape> states, IReadOnlyList<BlueprintLink> links, string? start)
    {
        if (states.Count == 0)
        {
            return new Dictionary<string, BlueprintPoint>(StringComparer.Ordinal);
        }

        start ??= states[0].Name;
        try
        {
            return Layered(states, links, start);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // MSAGL's failure mustn't keep a disc from being unpacked
            Log.WriteLine($"The blueprint's layered layout failed ({e.Message}), its states are laid out in columns", Log.LogType.Warning);
            return Columns(states, links, start);
        }
    }

    internal static Dictionary<string, BlueprintPoint> Layered(IReadOnlyList<BlueprintStateShape> states, IReadOnlyList<BlueprintLink> links, string start)
    {
        var names = states.Select(state => state.Name).ToHashSet(StringComparer.Ordinal);
        // A jump to its own state is drawn as a loop, which doesn't move it
        var jumps = links.Where(link => link.From != link.To && names.Contains(link.From) && names.Contains(link.To)).Distinct().ToList();
        var connected = ConnectedTo(start, jumps);
        var main = states.Where(state => connected.Contains(state.Name)).ToList();
        var rest = states.Where(state => !connected.Contains(state.Name)).ToList();

        // MSAGL only keeps the start in the first column of what it's connected to: the rest goes below
        var positions = Msagl(main, jumps, start);
        var origin = positions[start];
        positions = Moved(positions, -origin.X, -origin.Y);
        if (rest.Count == 0)
        {
            return positions;
        }

        var bottom = main.Max(state => positions[state.Name].Y + state.Height);
        var below = Msagl(rest, jumps, null);
        foreach (var (name, position) in Moved(below, -below.Values.Min(place => place.X), bottom + BlueprintMetrics.LayerSeparation - below.Values.Min(place => place.Y)))
        {
            positions.Add(name, position);
        }

        return positions;
    }

    // Columns by how many jumps a state is from the start, the states it never reaches in one after them, each column in the script's order
    internal static Dictionary<string, BlueprintPoint> Columns(IReadOnlyList<BlueprintStateShape> states, IReadOnlyList<BlueprintLink> links, string start)
    {
        var names = states.Select(state => state.Name).ToHashSet(StringComparer.Ordinal);
        var next = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var link in links.Where(link => names.Contains(link.From) && names.Contains(link.To)))
        {
            if (!next.TryGetValue(link.From, out var targets))
            {
                next[link.From] = targets = [];
            }

            targets.Add(link.To);
        }

        var depths = new Dictionary<string, int>(StringComparer.Ordinal) { [start] = 0 };
        var pending = new Queue<string>([start]);
        while (pending.TryDequeue(out var state))
        {
            foreach (var target in next.GetValueOrDefault(state) ?? [])
            {
                if (depths.TryAdd(target, depths[state] + 1))
                {
                    pending.Enqueue(target);
                }
            }
        }

        var unreached = depths.Values.Max() + 1;
        var width = states.Max(state => state.Width) + BlueprintMetrics.LayerSeparation;
        var tops = new Dictionary<int, int>();
        var positions = new Dictionary<string, BlueprintPoint>(StringComparer.Ordinal);
        foreach (var state in states)
        {
            var column = depths.GetValueOrDefault(state.Name, unreached);
            var top = tops.GetValueOrDefault(column);
            positions.Add(state.Name, new BlueprintPoint(column * width, top));
            tops[column] = top + state.Height + BlueprintMetrics.NodeSeparation;
        }

        return positions;
    }

    // MSAGL's layout of the states with the jumps between them, the pinned state in its first layer
    private static Dictionary<string, BlueprintPoint> Msagl(List<BlueprintStateShape> states, List<BlueprintLink> jumps, string? pinned)
    {
        if (states.Count == 1)
        {
            return new Dictionary<string, BlueprintPoint>(StringComparer.Ordinal) { [states[0].Name] = new BlueprintPoint(0, 0) };
        }

        var graph = new MsaglGraph();
        var nodes = new Dictionary<string, MsaglNode>(StringComparer.Ordinal);
        foreach (var state in states)
        {
            // MSAGL lays its layers out as rows from the top, so it gets the cards turned a quarter: a card's height across its layer
            var node = new MsaglNode(CurveFactory.CreateRectangle(state.Height, state.Width, new MsaglPoint()));
            nodes.Add(state.Name, node);
            graph.Nodes.Add(node);
        }

        foreach (var jump in jumps)
        {
            if (nodes.TryGetValue(jump.From, out var from) && nodes.TryGetValue(jump.To, out var to))
            {
                graph.Edges.Add(new MsaglEdge(from, to));
            }
        }

        var settings = new SugiyamaLayoutSettings
        {
            RandomSeedForOrdering = 1,
            NodeSeparation = BlueprintMetrics.NodeSeparation,
            LayerSeparation = BlueprintMetrics.LayerSeparation
        };
        // Only the places are kept, the edges aren't routed. MSAGL's first layer is its highest, of the part of the graph the node is
        // connected to
        settings.EdgeRoutingSettings.EdgeRoutingMode = EdgeRoutingMode.None;
        if (pinned != null)
        {
            settings.PinNodesToMaxLayer(nodes[pinned]);
        }

        new LayeredLayout(graph, settings).Run();

        // MSAGL's Y goes up from layer to layer, which become the columns going right; its X goes along a layer, which goes down a column.
        // That's MSAGL's own layout turned by a quarter (its Transformation), mirrored to the canvas's Y going down
        var positions = new Dictionary<string, BlueprintPoint>(StringComparer.Ordinal);
        foreach (var state in states)
        {
            var center = nodes[state.Name].Center;
            positions.Add(state.Name, new BlueprintPoint(Round(-center.Y - state.Width / 2.0), Round(-center.X - state.Height / 2.0)));
        }

        return positions;
    }

    // The states a chain of jumps either way connects to the start
    private static HashSet<string> ConnectedTo(string start, List<BlueprintLink> jumps)
    {
        var neighbours = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var jump in jumps)
        {
            Neighbour(jump.From, jump.To);
            Neighbour(jump.To, jump.From);
        }

        var connected = new HashSet<string>(StringComparer.Ordinal) { start };
        var pending = new Stack<string>([start]);
        while (pending.TryPop(out var state))
        {
            foreach (var neighbour in neighbours.GetValueOrDefault(state) ?? [])
            {
                if (connected.Add(neighbour))
                {
                    pending.Push(neighbour);
                }
            }
        }

        return connected;

        void Neighbour(string state, string other)
        {
            if (!neighbours.TryGetValue(state, out var list))
            {
                neighbours[state] = list = [];
            }

            list.Add(other);
        }
    }

    private static Dictionary<string, BlueprintPoint> Moved(Dictionary<string, BlueprintPoint> positions, int dx, int dy)
    {
        return positions.ToDictionary(position => position.Key, position => new BlueprintPoint(position.Value.X + dx, position.Value.Y + dy), StringComparer.Ordinal);
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
