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

// What MSAGL lays out: a box of a name (a state's or behaviour's cluster) and its size
internal sealed record BlueprintStateShape(string Name, int Width, int Height);

// A jump from a box to another (a body's execute, the behaviour's start)
internal readonly record struct BlueprintLink(string From, string To);

// A blueprint laid out from nothing: MSAGL's layered layout, its layers the columns going right from the start state's, the first (the
// start at 0, 0), and below them the states no jump connects to the start's, laid out the same way. The same shape is the same layout in
// every process and on every thread (unpacking a disc twice gives the same files): MSAGL is given everything in the shape's order with its
// one seed, its layout is taken as it is without turning it by an angle (trigonometry rounds otherwise on other systems), and its places
// are rounded to whole pixels
internal static class BlueprintAutoLayout
{
    // What MSAGL lays out of the behaviour's node with its assigners, the name no state has
    internal const string BehaviourCluster = "#behaviour";

    // The blueprint of nodes laid out from nothing: every node of the script placed, the loose ones in a row under them in their order,
    // frames and notes as they are. What unpacking writes and Auto-arrange makes
    public static BlueprintLayout Layout(BlueprintGraph graph)
    {
        var layout = graph.Layout with { States = new Dictionary<string, BlueprintPoint>(), Nodes = new Dictionary<string, BlueprintPoint>() };
        var arranged = Arrange(graph);
        layout = layout.WithPositions(arranged);
        var placed = graph.Nodes.Where(node => arranged.ContainsKey(node.Key)).ToList();
        var x = placed.Count > 0 ? placed.Min(node => arranged[node.Key].X) : 0;
        var y = placed.Count > 0 ? BlueprintMetrics.SnapUp(placed.Max(node => arranged[node.Key].Y + node.Height) + BlueprintMetrics.LayerSeparation) : 0;
        foreach (var loose in graph.Nodes.Where(node => node.IsLoose))
        {
            layout = layout.WithPosition(loose.Key, new BlueprintPoint(x, y));
            x = BlueprintMetrics.SnapUp(x + loose.Width + BlueprintMetrics.NodeGap);
        }

        return layout;
    }

    // Where every node of the script goes (not the loose ones): MSAGL lays the behaviour's cluster (its node, its assigners left of it under
    // the packets no state uses, the consts no other cluster has left of them) and every state's (its node, its bodies' conditions and
    // commands in a column on its left under the packets it's the first to use, the consts first used in it left of the column) out left to
    // right, the behaviour's first at (0, 0); every place on the grid
    public static Dictionary<BlueprintNodeKey, BlueprintPoint> Arrange(BlueprintGraph graph)
    {
        var places = new Dictionary<BlueprintNodeKey, BlueprintPoint>();
        if (graph.Node(BlueprintNodeKey.Behaviour) == null)
        {
            return places;
        }

        var clusters = Clusters(graph);
        var shapes = clusters.Select(cluster => new BlueprintStateShape(cluster.Name, cluster.Width, cluster.Height)).ToList();
        var links = new List<BlueprintLink>();
        if (graph.WiresOf(new BlueprintPinKey(BlueprintNodeKey.Behaviour, BlueprintGraph.Start)).FirstOrDefault() is { } start)
        {
            links.Add(new BlueprintLink(BehaviourCluster, start.To.Node.Name));
        }

        foreach (var state in graph.States)
        {
            foreach (var section in state.Sections)
            {
                foreach (var wire in graph.WiresOf(new BlueprintPinKey(state.Key, BlueprintGraph.SectionPin(section.Index, "next"))))
                {
                    links.Add(new BlueprintLink(state.Key.Name, wire.To.Node.Name));
                }
            }
        }

        var origins = Positions(shapes, links, BehaviourCluster);
        // The behaviour's node at (0, 0), what's laid out on its left left of it
        var behaviour = clusters[0].Offsets[BlueprintNodeKey.Behaviour];
        foreach (var cluster in clusters)
        {
            var origin = BlueprintMetrics.Snap(origins[cluster.Name]);
            foreach (var (key, offset) in cluster.Offsets)
            {
                places[key] = new BlueprintPoint(origin.X + offset.X - behaviour.X, origin.Y + offset.Y - behaviour.Y);
            }
        }

        return places;
    }

    // A node of the graph's script with what it's laid out by: its cluster's main node (the behaviour's or a state's)
    internal static Dictionary<BlueprintNodeKey, BlueprintNodeKey> Anchors(BlueprintGraph graph)
    {
        var anchors = new Dictionary<BlueprintNodeKey, BlueprintNodeKey>();
        foreach (var cluster in Clusters(graph))
        {
            foreach (var key in cluster.Offsets.Keys)
            {
                anchors[key] = cluster.Main;
            }
        }

        return anchors;
    }

    private sealed class Cluster(string name, BlueprintNodeKey main)
    {
        public string Name { get; } = name;
        public BlueprintNodeKey Main { get; } = main;
        public Dictionary<BlueprintNodeKey, BlueprintPoint> Offsets { get; } = new();
        public int Width { get; set; }
        public int Height { get; set; }
    }

    private static List<Cluster> Clusters(BlueprintGraph graph)
    {
        // The cluster each node of the script is in: a state's column its state's, a packet its first user's, a const its first use's
        var mainOf = new Dictionary<BlueprintNodeKey, BlueprintNodeKey>();
        foreach (var node in graph.Nodes.Where(node => !node.IsLoose))
        {
            switch (node.Kind)
            {
                case BlueprintNodeKind.State:
                    mainOf[node.Key] = node.Key;
                    if (graph.WiresOf(new BlueprintPinKey(node.Key, BlueprintGraph.PacketPin)).FirstOrDefault() is { } packet)
                    {
                        mainOf.TryAdd(packet.From.Node, node.Key);
                    }

                    break;
                case BlueprintNodeKind.Condition:
                case BlueprintNodeKind.Command:
                    mainOf[node.Key] = BlueprintNodeKey.State(node.Key.Name);
                    break;
                case BlueprintNodeKind.Behaviour:
                case BlueprintNodeKind.Assigner:
                    mainOf[node.Key] = BlueprintNodeKey.Behaviour;
                    break;
            }
        }

        foreach (var node in graph.Nodes.Where(node => !node.IsLoose && node.Kind != BlueprintNodeKind.Const))
        {
            foreach (var pin in node.AllPins)
            {
                foreach (var wire in graph.WiresOf(pin.Key).Where(wire => wire.To == pin.Key && wire.From.Node.Kind == BlueprintKeyKind.Const))
                {
                    if (mainOf.TryGetValue(node.Key, out var main))
                    {
                        mainOf.TryAdd(wire.From.Node, main);
                    }
                }
            }
        }

        var clusters = new List<Cluster>();
        foreach (var main in graph.Nodes.Where(node => node.Kind is BlueprintNodeKind.Behaviour or BlueprintNodeKind.State))
        {
            var members = graph.Nodes.Where(node => !node.IsLoose && node != main && mainOf.GetValueOrDefault(node.Key, BlueprintNodeKey.Behaviour) == main.Key).ToList();
            var cluster = new Cluster(main.Kind == BlueprintNodeKind.Behaviour ? BehaviourCluster : main.Key.Name, main.Key);
            Lay(cluster, main, members.Where(node => node.Kind == BlueprintNodeKind.Packet).ToList(), members.Where(node => node.Kind == BlueprintNodeKind.Const).ToList(),
                members.Where(node => node.Kind is BlueprintNodeKind.Condition or BlueprintNodeKind.Command or BlueprintNodeKind.Assigner).ToList());
            clusters.Add(cluster);
        }

        return clusters;
    }

    // From the left: the consts, the column (a state's conditions and commands, the behaviour's assigners) under the packets, then the main
    // node. A packet's output is on its right and a state's Control packet pin on its left: the packets' right edges are where the column's
    // gap to the main node starts, so their wires run right into the pin (over the state they looped back left across its title)
    private static void Lay(Cluster cluster, BlueprintNode main, List<BlueprintNode> packets, List<BlueprintNode> consts, List<BlueprintNode> column)
    {
        var columnX = consts.Count > 0 ? BlueprintMetrics.Width(BlueprintNodeKind.Const) + BlueprintMetrics.NodeGap : 0;
        var leftWidth = column.Concat(packets).Select(node => node.Width).DefaultIfEmpty(0).Max();
        var gap = main.Kind == BlueprintNodeKind.State ? BlueprintMetrics.ColumnGap : BlueprintMetrics.NodeGap;
        var mainX = columnX + (leftWidth > 0 ? leftWidth + gap : 0);
        var top = Stack(cluster, packets, node => mainX - gap - node.Width, 0);
        cluster.Offsets[main.Key] = new BlueprintPoint(mainX, 0);
        var below = Math.Max(Stack(cluster, column, _ => columnX, top), Stack(cluster, consts, _ => 0, top)) - BlueprintMetrics.NodeGap;
        cluster.Width = mainX + main.Width;
        cluster.Height = Math.Max(Math.Max(main.Height, below), 1);
    }

    // The nodes one under another from the top given, each at its x on the grid with a gap under it: where the next one would go
    private static int Stack(Cluster cluster, List<BlueprintNode> nodes, Func<BlueprintNode, int> x, int top)
    {
        var y = top;
        foreach (var node in nodes)
        {
            cluster.Offsets[node.Key] = new BlueprintPoint(x(node), y);
            y = BlueprintMetrics.SnapUp(y + node.Height + BlueprintMetrics.NodeGap);
        }

        return y;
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
            // MSAGL lays its layers out as rows from the top, so it gets the boxes turned a quarter: a box's height across its layer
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
