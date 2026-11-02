using System;
using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

// A behaviour graph's blueprint as nodes (the nodes design): made from the script, the definitions it was read with and the layout, and made
// again for every model of them, the nodes keeping their keys while what they stand for stays. The behaviour, its assigners, consts, packets
// and states with their bodies as sections, each body's condition and commands, and the layout's loose nodes; the wires the script makes
// (the start state, the bodies' executes, the states' packets, the bodies' conditions and commands, the starter's assigners, the values
// naming consts), the layout's frames and notes. Every node has its place (the layout's, else worked out: BlueprintPlacement) and size
internal sealed partial class BlueprintGraph
{
    private static readonly IReadOnlySet<BlueprintPinKey> NoneKept = new HashSet<BlueprintPinKey>();
    private readonly Dictionary<BlueprintNodeKey, BlueprintNode> _nodes = new();
    private readonly Dictionary<BlueprintPinKey, BlueprintPin> _pins = new();
    private readonly Dictionary<BlueprintPinKey, List<BlueprintWire>> _wiresOf = new();

    private BlueprintGraph(AgentLabScript script, AgentLabDefinitions definitions, BlueprintLayout layout, IReadOnlyList<BlueprintGap> gaps,
        IReadOnlySet<BlueprintPinKey> kept, List<BlueprintNode> nodes, List<BlueprintWire> wires)
    {
        Script = script;
        Definitions = definitions;
        Layout = layout;
        Gaps = gaps;
        Kept = kept;
        Nodes = nodes;
        Wires = wires;
        foreach (var node in nodes)
        {
            _nodes.TryAdd(node.Key, node);
            foreach (var pin in node.AllPins)
            {
                _pins.TryAdd(pin.Key, pin);
            }
        }

        foreach (var wire in wires)
        {
            Of(wire.From).Add(wire);
            Of(wire.To).Add(wire);
        }

        List<BlueprintWire> Of(BlueprintPinKey pin)
        {
            if (!_wiresOf.TryGetValue(pin, out var list))
            {
                _wiresOf[pin] = list = [];
            }

            return list;
        }
    }

    public AgentLabScript Script { get; }
    public AgentLabDefinitions Definitions { get; }
    // The layout as it's given, without the places worked out (PlacedLayout has them)
    public BlueprintLayout Layout { get; }
    public IReadOnlyList<BlueprintGap> Gaps { get; }
    // The pins shown at a new node's value all the same: the canvas keeps a pin shown once it's shown, until its node is folded again
    public IReadOnlySet<BlueprintPinKey> Kept { get; }
    public IReadOnlyList<BlueprintNode> Nodes { get; }
    public IReadOnlyList<BlueprintWire> Wires { get; }
    public IReadOnlyList<BlueprintGroup> Frames => Layout.Groups;
    public IReadOnlyList<BlueprintComment> Notes => Layout.Comments;

    // The blueprint of a script (none's for one that doesn't parse), its layout (none: every place worked out), the empty pins put into its
    // lists and the pins kept shown at a new node's value; not placed, its nodes are only sized (what BlueprintAutoLayout lays out from
    // nothing)
    public static BlueprintGraph Of(AgentLabScript script, BlueprintLayout? layout = null, IReadOnlyList<BlueprintGap>? gaps = null, bool place = true,
        IReadOnlySet<BlueprintPinKey>? kept = null)
    {
        layout ??= BlueprintLayout.Empty;
        gaps ??= [];
        kept ??= NoneKept;
        var definitions = AgentLabDefinitions.Of(script);
        var (nodes, wires) = new Builder(script, definitions, layout, gaps, kept).Build();
        var graph = new BlueprintGraph(script, definitions, layout, gaps, kept, nodes, wires);
        if (place)
        {
            BlueprintPlacement.Place(graph);
        }
        else
        {
            BlueprintPlacement.Size(graph);
        }

        return graph;
    }

    public BlueprintNode? Node(BlueprintNodeKey key) => _nodes.GetValueOrDefault(key);

    public BlueprintPin? Pin(BlueprintPinKey key) => _pins.GetValueOrDefault(key);

    public IReadOnlyList<BlueprintWire> WiresOf(BlueprintPinKey pin) => _wiresOf.TryGetValue(pin, out var wires) ? wires : [];

    // The state nodes in the script's order
    public IEnumerable<BlueprintNode> States => Nodes.Where(node => node.Kind == BlueprintNodeKind.State);

    // The enums of the values nodes show that take consts (a packet's enum settings, an assigner's type) in the order they're shown, each a
    // const's type of its own
    public static IReadOnlyList<string> ConstEnums(AgentLabDefinitions definitions)
    {
        return EnumPlaces(definitions).Where(slot => slot.TakesConstants).Select(slot => slot.EnumName!).Distinct(StringComparer.Ordinal).ToList();
    }

    // What a new const of an enum holds: what a new packet or assigner has at a place of the enum, else the enum's first value
    public static string? NewEnumValue(AgentLabDefinitions definitions, string enumName)
    {
        return EnumPlaces(definitions).FirstOrDefault(slot => slot.EnumName == enumName)?.NewValue ?? definitions.EnumValues(enumName)?.FirstOrDefault();
    }

    private static IEnumerable<ValueSlot> EnumPlaces(AgentLabDefinitions definitions)
    {
        return definitions.PacketSettings.Concat(new[] { definitions.FindAssignerField(AssignType) }.OfType<ValueSlot>())
            .Where(slot => slot is { Kind: AgentLabValueKind.Enum, EnumName: not null });
    }

    // The layout with a place for every node, the worked out ones as they're shown: what an edit of the layout makes the graph's own
    public BlueprintLayout PlacedLayout()
    {
        return Layout.WithPositions(Nodes.Where(node => !node.HasOwnPlace).Select(node => KeyValuePair.Create(node.Key, node.Place)));
    }

    // Why a wire can't go from one pin to the other, null when it can (either can be the output). A pin takes only its own type, a value's
    // input a const's output of its kind where the compiler takes a const; an input takes one wire (a new one replaces it), so does a
    // command's, condition's, assigner's and flow's output (a new one moves it)
    public string? CanWire(BlueprintPinKey from, BlueprintPinKey to)
    {
        if (Pin(from) is not { } first || Pin(to) is not { } second)
        {
            return "The blueprint has no such pin";
        }

        if (first.Direction == second.Direction)
        {
            return first.Direction == BlueprintPinDirection.In ? "Two inputs don't wire together" : "Two outputs don't wire together";
        }

        var (output, input) = first.Direction == BlueprintPinDirection.Out ? (first, second) : (second, first);
        if (output.Key.Node == input.Key.Node && output.Type != BlueprintPinType.Flow)
        {
            return "A node doesn't wire to itself";
        }

        if (output.Type.IsStructural || input.Type.IsStructural)
        {
            if (output.Type != input.Type)
            {
                return $"{Describe(input.Type)} doesn't take {Describe(output.Type)}";
            }

            if (input.Type == BlueprintPinType.Assigner && Script.Behaviour?.Starter == null)
            {
                return "The behaviour has no starter";
            }

            return Node(output.Key.Node) is { IsLoose: true, Problem: { } problem } ? $"The node doesn't read: {problem}" : null;
        }

        if (Node(output.Key.Node) is not { Kind: BlueprintNodeKind.Const } constant)
        {
            return "Only a const's output wires into a value";
        }

        if (!input.TakesConstants)
        {
            return input.WhyNoConstants ?? $"{input.Label} takes no const";
        }

        return WhyNotConstInto(constant.Title, output, input);
    }

    // Why a const's value doesn't go into an input, null when it does: one of its type, a tagged literal's only where a tagged argument goes
    internal static string? WhyNotConstInto(string constant, BlueprintPin output, BlueprintPin input)
    {
        if (output.Type != input.Type)
        {
            return $"{constant} is {Describe(output.Type)}, {input.Label} takes {Describe(input.Type)}";
        }

        var tagged = output.Type.Kind switch
        {
            BlueprintPinKind.Int => "integer",
            BlueprintPinKind.Angle => "angle",
            _ => "float"
        };
        return output.IsTagged && !input.IsTagged ? $"{constant} is a tagged {tagged}, {input.Label} takes a plain number" : null;
    }

    // A pin type in the words the compiler's errors and the edits say a value of it in (AgentLabSymbolTableNodeVisitor.Described, see there)
    public static string Describe(BlueprintPinType type)
    {
        return type.Kind switch
        {
            BlueprintPinKind.Flow => "the flow",
            BlueprintPinKind.Command => "a command",
            BlueprintPinKind.Condition => "a condition",
            BlueprintPinKind.Packet => "a control packet",
            BlueprintPinKind.Assigner => "an assigner",
            BlueprintPinKind.Float => "a float",
            BlueprintPinKind.Int => "an integer",
            BlueprintPinKind.Bool => "true or false",
            BlueprintPinKind.Angle => "an angle",
            BlueprintPinKind.Hex => "a hex word",
            BlueprintPinKind.Enum => $"a value of {type.Name}",
            BlueprintPinKind.Reference => $"a reference to a {type.Name?.ToLowerInvariant()}",
            _ => "a value"
        };
    }
}
