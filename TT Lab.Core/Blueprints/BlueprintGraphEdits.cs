using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace TT_Lab.Blueprints;

// What a gesture on a blueprint of nodes makes: the change of the script (none for one of the layout alone), the layout and the gaps
// after it, one step of the document's history named by the description
internal sealed record BlueprintEdit(string Description, ScriptChange? Change, BlueprintLayout Layout, IReadOnlyList<BlueprintGap> Gaps)
{
    public bool ChangesScript => Change is { IsEmpty: false };

    // The script after the edit, the graph's when it changes none
    public AgentLabScript ScriptAfter(BlueprintGraph graph) => Change?.NewScript ?? graph.Script;

    // The graph after the edit, its pins kept shown the graph's
    public BlueprintGraph GraphAfter(BlueprintGraph graph) => BlueprintGraph.Of(ScriptAfter(graph), Layout, Gaps, kept: graph.Kept);
}

// The gestures of a blueprint of nodes as edits of its script (BehaviourEdits, the script the one truth) and of its layout, each of the
// graph as it's shown and refused with an AgentLabEditException saying why: wiring, unwiring and rewiring (a node unwired from the script
// is kept loose in the layout with its text and place, a loose node wired in goes into the script, decision 3), a value typed into a pin,
// a const made of a pin, nodes added, deleted, duplicated (loose copies), renamed and replaced, bodies, the completion switch, the lists'
// empty pins, folding and moving. A node renumbered by an edit keeps its place (BlueprintKeyMaps), and a gesture placing a node of the
// script makes every node's place as it's shown the layout's (PlacedLayout: a place of its own among places worked out would move them)
internal static class BlueprintGraphEdits
{
    // Wires the output to the input (either can be given first): the start state, a body's execute, a state's packet, a condition into a
    // body (its condition before kept loose), a command or assigner into a list's pin (at that place, the ones from there a place later),
    // a const into a value. An input taking one wire, or an output giving one, lets go of the one it had
    public static BlueprintEdit Wire(BlueprintGraph graph, BlueprintPinKey from, BlueprintPinKey to)
    {
        if (graph.CanWire(from, to) is { } why)
        {
            throw new AgentLabEditException(why);
        }

        var (output, input) = graph.Pin(from)!.Direction == BlueprintPinDirection.Out ? (graph.Pin(from)!, graph.Pin(to)!) : (graph.Pin(to)!, graph.Pin(from)!);
        var source = graph.Node(output.Key.Node)!;
        var target = input.Key.Node;
        switch (input.Type.Kind)
        {
            case BlueprintPinKind.Flow when output.Key.Name == BlueprintGraph.Start:
                return Script(graph, BehaviourEdits.SetStartState(graph.Script, target.Name));
            case BlueprintPinKind.Flow:
                return Script(graph, BehaviourEdits.SetExecute(graph.Script, output.Key.Node.Name, output.Section, target.Name));
            case BlueprintPinKind.Packet:
                return Script(graph, BehaviourEdits.SetStatePacket(graph.Script, target.Name, source.Title));
            case BlueprintPinKind.Command:
                return WireCommand(graph, source, input).Edit;
            case BlueprintPinKind.Condition:
                return WireCondition(graph, source, target.Name, input.Section);
            case BlueprintPinKind.Assigner:
                return WireAssigner(graph, source, input).Edit;
            default:
                return SetValue(graph, input.Key, source.Title, $"Wired {source.Title} into {input.Label}");
        }
    }

    // Takes every wire of the pin away (see the wire's)
    public static BlueprintEdit Unwire(BlueprintGraph graph, BlueprintPinKey pin)
    {
        var wires = graph.WiresOf(pin);
        if (wires.Count <= 1)
        {
            return wires.Count == 0 ? Nothing(graph, "Nothing is wired there") : Unwire(graph, wires[0]);
        }

        // Only the pins whose wires keep their keys while the others go have several (a state's in, a packet's or const's output)
        var edit = Nothing(graph, string.Empty);
        var current = graph;
        foreach (var wire in wires.ToList())
        {
            var next = Unwire(current, wire);
            edit = Join(edit, next);
            current = next.GraphAfter(current);
        }

        return edit with { Description = $"Unwired {graph.Pin(pin)!.Label} of {graph.Node(pin.Node)!.Title}" };
    }

    // Takes the wire away: the start state (the first state starts), a body's execute, a state's packet; a command, condition or assigner
    // unwired from the script is kept loose where it is (decision 3); a const's value is written where it was wired (decision 2)
    public static BlueprintEdit Unwire(BlueprintGraph graph, BlueprintWire wire)
    {
        // The graph's own, whatever it says of itself
        wire = graph.WiresOf(wire.To).FirstOrDefault(candidate => candidate.Joins(wire.From, wire.To));
        if (wire == default)
        {
            throw new AgentLabEditException("The blueprint has no such wire");
        }

        var from = graph.Node(wire.From.Node)!;
        var to = graph.Pin(wire.To)!;
        switch (to.Type.Kind)
        {
            case BlueprintPinKind.Flow when wire.From.Name == BlueprintGraph.Start:
                return Script(graph, BehaviourEdits.SetStartState(graph.Script, null));
            case BlueprintPinKind.Flow:
                return Script(graph, BehaviourEdits.SetExecute(graph.Script, wire.From.Node.Name, graph.Pin(wire.From)!.Section, null));
            case BlueprintPinKind.Packet:
                return Script(graph, BehaviourEdits.SetStatePacket(graph.Script, wire.To.Node.Name, null));
            case BlueprintPinKind.Command:
            case BlueprintPinKind.Condition:
            case BlueprintPinKind.Assigner:
                return MakeLoose(graph, from, $"Unwired {from.Title}").Edit;
            default:
                var owner = graph.Node(wire.To.Node)!;
                var description = $"Unwired {from.Title} from {to.Label}";
                return owner.IsLoose
                    ? LooseEdit(graph, owner, script => BehaviourEdits.WriteConstValue(script, to.Site!.Value), description)
                    : Script(graph, BehaviourEdits.WriteConstValue(graph.Script, to.Site!.Value), description);
        }
    }

    // The wire's end taken off its pin onto another pin of its direction. The input end: the command or assigner moved to that place, the
    // condition into that body (its condition before kept loose), the flow, packet or const into the other input. The output end: the
    // other output wired to the input in place of the one (a command or assigner taking its place, which goes loose)
    public static BlueprintEdit Rewire(BlueprintGraph graph, BlueprintWire wire, BlueprintPinKey moved)
    {
        // The graph's own, whatever it says of itself
        wire = graph.WiresOf(wire.To).FirstOrDefault(candidate => candidate.Joins(wire.From, wire.To));
        if (wire == default)
        {
            throw new AgentLabEditException("The blueprint has no such wire");
        }

        var pin = graph.Pin(moved) ?? throw new AgentLabEditException("The blueprint has no such pin");
        var kind = graph.Pin(wire.To)!.Type.Kind;
        var isInput = pin.Direction == BlueprintPinDirection.In;
        if (moved == (isInput ? wire.To : wire.From))
        {
            return Nothing(graph, "The wire is there already");
        }

        if ((isInput ? graph.CanWire(wire.From, moved) : graph.CanWire(moved, wire.To)) is { } why)
        {
            throw new AgentLabEditException(why);
        }

        BlueprintEdit edit;
        if (isInput)
        {
            // A node's or flow's output gives one wire: wiring it moves it
            if (kind is BlueprintPinKind.Command or BlueprintPinKind.Condition or BlueprintPinKind.Assigner or BlueprintPinKind.Flow)
            {
                edit = Wire(graph, wire.From, moved);
            }
            else
            {
                var unwired = Unwire(graph, wire);
                edit = Join(unwired, Wire(unwired.GraphAfter(graph), wire.From, moved));
            }
        }
        else
        {
            switch (kind)
            {
                case BlueprintPinKind.Command or BlueprintPinKind.Assigner:
                    // The other goes in at the place first (so the starter keeps an assigner all along), then the one wired there goes loose
                    var input = graph.Pin(wire.To)!;
                    var other = graph.Node(moved.Node)!;
                    var (wired, map) = kind == BlueprintPinKind.Command ? WireCommand(graph, other, input) : WireAssigner(graph, other, input);
                    var afterWiring = wired.GraphAfter(graph);
                    var old = afterWiring.Node(map(wire.From.Node) ?? wire.From.Node)!;
                    edit = Join(wired, MakeLoose(afterWiring, old, string.Empty).Edit);
                    break;
                case BlueprintPinKind.Flow:
                    var unwired = Unwire(graph, wire);
                    edit = Join(unwired, Wire(unwired.GraphAfter(graph), moved, wire.To));
                    break;
                default:
                    // An input of one wire lets go of the one it had
                    edit = Wire(graph, moved, wire.To);
                    break;
            }
        }

        return edit with { Description = $"Rewired {graph.Node(isInput ? wire.From.Node : moved.Node)!.Title}" };
    }

    // A value typed into a pin, the way the place writes it (null leaves out what can be): a switch (the starter, Interrupting, the completion
    // body), the child behaviour or object slot, or a value's place of the script or of a loose node's text
    public static BlueprintEdit SetValue(BlueprintGraph graph, BlueprintPinKey key, string? value, string? description = null)
    {
        var pin = graph.Pin(key) ?? throw new AgentLabEditException("The blueprint has no such pin");
        var node = graph.Node(key.Node)!;
        switch (key.Name)
        {
            case BlueprintGraph.StarterSwitch:
                return SetStarter(graph, value == "true");
            case BlueprintGraph.Interrupting:
                return Script(graph, BehaviourEdits.SetInterrupting(graph.Script, node.Title, value == "true"), description);
            case BlueprintGraph.Child:
                // A number is the behaviour of that index, written as the decompiler writes a child nothing names
                return Script(graph, value is { } child && int.TryParse(child, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index)
                    ? BehaviourEdits.SetChild(graph.Script, node.Title, index)
                    : BehaviourEdits.SetChild(graph.Script, node.Title, Unquoted(value)), description);
            case BlueprintGraph.Slot:
                return Script(graph, BehaviourEdits.SetObjectSlot(graph.Script, node.Title, string.IsNullOrEmpty(value) ? null : value), description);
        }

        if (key.Name == BlueprintGraph.SectionPin(0, "completion"))
        {
            return SetCompletion(graph, node.Title, value == "true");
        }

        if (pin.Site is not { } site)
        {
            throw new AgentLabEditException($"{pin.Label} takes no value");
        }

        // A tagged literal const's number, written in its tag
        if (pin.Tag is { } tag)
        {
            value = TaggedLiterals.Write(tag, value ?? string.Empty, pin.Label, out var why) ?? throw new AgentLabEditException(why!);
        }

        return node.IsLoose
            ? LooseEdit(graph, node, script => BehaviourEdits.SetValue(script, site, value), description)
            : Script(graph, BehaviourEdits.SetValue(graph.Script, site, value), description);
    }

    // A const made of a pin's value, named after the pin (BLEND_TIME, BLEND_TIME_2) and wired into it, left of its node
    public static BlueprintEdit MakeConstant(BlueprintGraph graph, BlueprintPinKey key)
    {
        var pin = graph.Pin(key) ?? throw new AgentLabEditException("The blueprint has no such pin");
        if (!pin.TakesConstants || pin.Site is not { } site)
        {
            throw new AgentLabEditException(pin.WhyNoConstants ?? $"{pin.Label} takes no const");
        }

        if (graph.WiresOf(key).Count > 0)
        {
            throw new AgentLabEditException($"{pin.Label} is wired to a const already");
        }

        if (pin.IsProperty)
        {
            throw new AgentLabEditException($"{pin.Label} is the instance's own value, no const's");
        }

        var value = pin.Value ?? pin.Slot?.NewValue ?? pin.Slot?.DefaultValue ?? throw new AgentLabEditException($"{pin.Label} has no value to make a const of");
        var name = BehaviourEdits.NewConstName(graph.Script, pin.Slot?.Name ?? pin.Label, graph.Definitions.ActionDefinitionsFile);
        // Left of the node a column's gap (right against it the wire was a tiny Z), its output (in its header) level with the pin
        var node = graph.Node(key.Node)!;
        var place = BlueprintMetrics.Snap(new BlueprintPoint(node.Place.X - BlueprintMetrics.ConstWidth(pin.Type) - BlueprintMetrics.ColumnGap,
            node.Place.Y + (BlueprintMetrics.PinOffset(node, key) ?? 0) - BlueprintMetrics.NodePadding - BlueprintMetrics.NodeHeaderHeight / 2));
        var added = BehaviourEdits.AddConst(graph.Script, name, ConstValueOf(pin.Type, value), graph.Definitions.ActionDefinitionsFile);
        var withConst = new BlueprintEdit(added.Description, added, graph.PlacedLayout().WithPosition(BlueprintNodeKey.Const(name), place), graph.Gaps);
        var wired = SetValue(withConst.GraphAfter(graph), key, name);
        return Join(withConst, wired) with { Description = $"Made {pin.Label} the const {name}" };
    }

    // Deletes the nodes: a state with its bodies' conditions and commands (its packet stays a node of its own), a command, a condition (its
    // body's an else one), an assigner, a packet with the states' attributes naming it, a const with its value written where it's used
    // (loose nodes too), a loose node; the behaviour's node stays
    public static BlueprintEdit Delete(BlueprintGraph graph, IEnumerable<BlueprintNodeKey> keys)
    {
        var nodes = keys.Distinct().Select(key => graph.Node(key) ?? throw new AgentLabEditException($"The blueprint has no node {key}")).ToList();
        if (nodes.Any(node => node.Kind == BlueprintNodeKind.Behaviour))
        {
            throw new AgentLabEditException("The behaviour's node stays");
        }

        var states = nodes.Where(node => node.Kind == BlueprintNodeKind.State).Select(node => node.Title).ToHashSet(StringComparer.Ordinal);
        // What's in a state deleted goes with it. The rest from the last place of a list on, so no node's key changes before it's deleted:
        // elements of lists, then consts and packets (renumbering nothing), then states
        var order = nodes.Where(node => node.IsLoose || node.Kind == BlueprintNodeKind.State || !node.Key.IsOfState(node.Key.Name) || !states.Contains(node.Key.Name))
            .OrderBy(node => node.Kind switch
            {
                BlueprintNodeKind.Command or BlueprintNodeKind.Condition or BlueprintNodeKind.Assigner => 0,
                BlueprintNodeKind.Const => 1,
                BlueprintNodeKind.Packet => 2,
                _ => 3
            }).ThenByDescending(node => node.Key.Index).ToList();
        var edit = Nothing(graph, string.Empty);
        var current = graph;
        foreach (var node in order)
        {
            var next = DeleteOne(current, current.Node(node.Key) ?? throw new AgentLabEditException($"The blueprint has no node {node.Key}"));
            edit = Join(edit, next);
            current = next.GraphAfter(current);
        }

        return edit with { Description = nodes.Count == 1 ? $"Deleted {nodes[0].Title}" : $"Deleted {nodes.Count} nodes" };
    }

    // A state added at the place, named State_N unless a name is given
    public static BlueprintEdit AddState(BlueprintGraph graph, BlueprintPoint place, string? name = null)
    {
        var change = BehaviourEdits.AddState(graph.Script, graph.Definitions.ActionDefinitionsFile, name);
        var added = change.NewScript.Behaviour!.States[^1].Name;
        return new BlueprintEdit(change.Description, change, graph.PlacedLayout().WithPosition(BlueprintNodeKey.State(added), BlueprintMetrics.Snap(place)), graph.Gaps);
    }

    // A command of the name with every argument at what a new node has: wired into a body's pin of commands when one is given (at its
    // place), else loose at the place
    public static BlueprintEdit AddCommand(BlueprintGraph graph, string name, BlueprintPoint place, BlueprintPinKey? into = null)
    {
        var command = graph.Definitions.FindCommand(name) ?? throw new AgentLabEditException($"There's no command {name}");
        return AddLoose(graph, BlueprintNodeKind.Command, command.NewText, place, into, $"Added {command.Name}");
    }

    // A condition of the name with its parameter at what a new node has: wired into a body's Condition pin when one is given (the body an
    // if one, its condition before kept loose), else loose at the place
    public static BlueprintEdit AddCondition(BlueprintGraph graph, string name, BlueprintPoint place, BlueprintPinKey? into = null)
    {
        var condition = graph.Definitions.FindCondition(name) ?? throw new AgentLabEditException($"There's no condition {name}");
        return AddLoose(graph, BlueprintNodeKind.Condition, condition.NewCall, place, into, $"Added {condition.Name}");
    }

    // An assigner, the object itself: wired into the behaviour's pin of assigners when one is given, else loose at the place
    public static BlueprintEdit AddAssigner(BlueprintGraph graph, BlueprintPoint place, BlueprintPinKey? into = null)
    {
        var text = AgentLabFormat.Text(AgentLabFormat.NewAssigner(), string.Empty, graph.Script.IndentUnit, "\n").TrimEnd('\n');
        return AddLoose(graph, BlueprintNodeKind.Assigner, text, place, into, "Added an assigner");
    }

    // A const at the place: of the pin's value and wired into it when a pin is given (named after it, its output at the place, where the wire
    // was let go of, but no nearer the pin's node than a column's gap), else of the type's new value named after the type (an enum's after
    // the enum, SPACE, its value what a new packet or assigner has at a place of it)
    public static BlueprintEdit AddConst(BlueprintGraph graph, BlueprintPinType type, BlueprintPoint place, BlueprintPinKey? into = null)
    {
        if (into is { } pin)
        {
            var made = MakeConstant(graph, pin);
            var name = made.ScriptAfter(graph).Behaviour!.Consts[^1].Name;
            var width = BlueprintMetrics.ConstWidth(graph.Pin(pin)!.Type);
            var x = Math.Min(place.X - width, graph.Node(pin.Node)!.Place.X - BlueprintMetrics.ColumnGap - width);
            var at = BlueprintMetrics.Snap(new BlueprintPoint(x, place.Y - BlueprintMetrics.NodePadding - BlueprintMetrics.NodeHeaderHeight / 2));
            return made with { Layout = made.Layout.WithPosition(BlueprintNodeKey.Const(name), at) };
        }

        var value = type.Kind switch
        {
            BlueprintPinKind.Float => "0.0",
            BlueprintPinKind.Int => "0",
            BlueprintPinKind.Hex => "0x0",
            BlueprintPinKind.Bool => "false",
            BlueprintPinKind.Angle => "Angle(0.0)",
            BlueprintPinKind.Enum when type.Name != null && BlueprintGraph.ConstEnums(graph.Definitions).Contains(type.Name) =>
                BlueprintGraph.NewEnumValue(graph.Definitions, type.Name),
            _ => null
        } ?? throw new AgentLabEditException($"No const is {BlueprintGraph.Describe(type)}");
        var constName = BehaviourEdits.NewConstName(graph.Script, type.Kind == BlueprintPinKind.Enum ? type.Name : type.Kind.ToString(),
            graph.Definitions.ActionDefinitionsFile);
        var change = BehaviourEdits.AddConst(graph.Script, constName, value, graph.Definitions.ActionDefinitionsFile);
        return new BlueprintEdit(change.Description, change, graph.PlacedLayout().WithPosition(BlueprintNodeKey.Const(constName), BlueprintMetrics.Snap(place)), graph.Gaps);
    }

    // A control packet at the place: no state's, or the state's whose Packet pin is given (declared right above a state that had none, the
    // decompiler's way)
    public static BlueprintEdit AddPacket(BlueprintGraph graph, BlueprintPoint place, BlueprintPinKey? into = null)
    {
        ScriptChange change;
        if (into is { } pin && graph.Pin(pin) is not { Type.Kind: BlueprintPinKind.Packet, Direction: BlueprintPinDirection.In })
        {
            throw new AgentLabEditException("A control packet goes into a state's Control packet pin");
        }

        if (into is { } state && graph.Script.Behaviour?.FindState(state.Node.Name) is { ControlPacket: null })
        {
            change = BehaviourEdits.AddControlPacket(graph.Script, state.Node.Name);
        }
        else
        {
            change = BehaviourEdits.AddPacket(graph.Script);
            if (into is { } user)
            {
                var added = NewPacketOf(graph.Script, change);
                change = change.Then(BehaviourEdits.SetStatePacket(change.NewScript, user.Node.Name, added), $"Gave {user.Node.Name} a new control packet {added}");
            }
        }

        var name = NewPacketOf(graph.Script, change);
        return new BlueprintEdit(change.Description, change, graph.PlacedLayout().WithPosition(BlueprintNodeKey.Packet(name), BlueprintMetrics.Snap(place)), graph.Gaps);
    }

    // Copies of the nodes the offset away: commands, conditions and assigners loose (decision 3), a state with its bodies, their conditions
    // and commands (named anew, its packet shared), a packet or const of its own under a new name
    public static BlueprintEdit Duplicate(BlueprintGraph graph, IEnumerable<BlueprintNodeKey> keys, int dx = BlueprintMetrics.GridSize * 2,
        int dy = BlueprintMetrics.GridSize * 2)
    {
        var nodes = keys.Distinct().Select(key => graph.Node(key) ?? throw new AgentLabEditException($"The blueprint has no node {key}")).ToList();
        if (nodes.Any(node => node.Kind == BlueprintNodeKind.Behaviour))
        {
            throw new AgentLabEditException("A behaviour has one node of its own");
        }

        var states = nodes.Where(node => node.Kind == BlueprintNodeKind.State).Select(node => node.Title).ToHashSet(StringComparer.Ordinal);
        var change = (ScriptChange?)null;
        var script = graph.Script;
        var layout = graph.PlacedLayout();
        BlueprintPoint Moved(BlueprintNode node) => new(node.Place.X + dx, node.Place.Y + dy);
        void Then(ScriptChange next)
        {
            change = change == null ? next : change.Then(next);
            script = next.NewScript;
        }

        foreach (var node in nodes)
        {
            switch (node.Kind)
            {
                case BlueprintNodeKind.Command or BlueprintNodeKind.Condition when !node.IsLoose && states.Contains(node.Key.Name):
                    // Copied with its state
                    break;
                case BlueprintNodeKind.Command or BlueprintNodeKind.Condition or BlueprintNodeKind.Assigner:
                    layout = layout.WithLoose(new BlueprintLooseNode(layout.NewId(), node.Kind, TextOf(graph, node), Moved(node).X, Moved(node).Y, node.IsUnfolded));
                    break;
                case BlueprintNodeKind.State:
                    Then(BehaviourEdits.CopyState(script, node.Title, graph.Definitions.ActionDefinitionsFile));
                    var copy = script.Behaviour!.States[^1].Name;
                    layout = layout.WithPosition(BlueprintNodeKey.State(copy), Moved(node));
                    foreach (var part in graph.Nodes.Where(part => part.Key.Kind is BlueprintKeyKind.Condition or BlueprintKeyKind.Command && part.Key.Name == node.Title))
                    {
                        layout = layout.WithPosition(part.Key with { Name = copy }, Moved(part)).WithUnfolded(part.Key with { Name = copy }, part.IsUnfolded);
                    }

                    break;
                case BlueprintNodeKind.Packet:
                    var before = script;
                    Then(BehaviourEdits.CopyPacket(script, node.Title));
                    layout = layout.WithPosition(BlueprintNodeKey.Packet(NewPacketOf(before, script)), Moved(node));
                    break;
                case BlueprintNodeKind.Const:
                    var name = BehaviourEdits.NewConstName(script, node.Title, graph.Definitions.ActionDefinitionsFile);
                    // As it's written, a tagged literal with its tag
                    var written = graph.Script.Behaviour!.FindConst(node.Title)!.ValueText;
                    Then(BehaviourEdits.AddConst(script, name, written, graph.Definitions.ActionDefinitionsFile));
                    layout = layout.WithPosition(BlueprintNodeKey.Const(name), Moved(node));
                    break;
            }
        }

        return new BlueprintEdit(nodes.Count == 1 ? $"Duplicated {nodes[0].Title}" : $"Duplicated {nodes.Count} nodes", change, layout, graph.Gaps);
    }

    // A state, const or packet renamed with everything naming it (a const in the loose nodes' texts too), its node and the nodes of what's
    // in it keeping their places
    public static BlueprintEdit Rename(BlueprintGraph graph, BlueprintNodeKey key, string name)
    {
        var node = graph.Node(key) ?? throw new AgentLabEditException($"The blueprint has no node {key}");
        var definitions = graph.Definitions.ActionDefinitionsFile;
        switch (node.Kind)
        {
            case BlueprintNodeKind.State:
                return Script(graph, BehaviourEdits.RenameState(graph.Script, node.Title, name, definitions), map: BlueprintKeyMaps.RenamedState(node.Title, name));
            case BlueprintNodeKind.Const:
                var renamed = Script(graph, BehaviourEdits.RenameConst(graph.Script, node.Title, name, definitions),
                    map: BlueprintKeyMaps.Renamed(BlueprintKeyKind.Const, node.Title, name));
                return InLooseNodes(graph, node, renamed, script => BehaviourEdits.RenameConst(script, node.Title, name, definitions));
            case BlueprintNodeKind.Packet:
                return Script(graph, BehaviourEdits.RenamePacket(graph.Script, node.Title, name), map: BlueprintKeyMaps.Renamed(BlueprintKeyKind.Packet, node.Title, name));
            default:
                throw new AgentLabEditException($"A {node.Kind.ToString().ToLowerInvariant()} has no name of its own to rename");
        }
    }

    // A command or condition replaced with another of the name, keeping the values of its pins of the same names and types
    public static BlueprintEdit Replace(BlueprintGraph graph, BlueprintNodeKey key, string name)
    {
        var node = graph.Node(key) ?? throw new AgentLabEditException($"The blueprint has no node {key}");
        string text;
        if (node.Kind == BlueprintNodeKind.Command)
        {
            var command = graph.Definitions.FindCommand(name) ?? throw new AgentLabEditException($"There's no command {name}");
            text = ReplacedCommand(node, command);
        }
        else if (node.Kind == BlueprintNodeKind.Condition)
        {
            var condition = graph.Definitions.FindCondition(name) ?? throw new AgentLabEditException($"There's no condition {name}");
            var parameter = node.Pins.FirstOrDefault(pin => pin.Key.Name == BlueprintGraph.Parameter);
            var kept = condition.Parameter != null && parameter?.Value != null && parameter.Label == condition.Parameter.Name &&
                       IsLike(parameter, condition.Parameter.Slot);
            text = kept ? $"{condition.Name}({parameter!.Value})" : condition.NewCall;
        }
        else
        {
            throw new AgentLabEditException("Only a command or condition is replaced with another");
        }

        var description = $"Replaced {node.Title} with {name}";
        if (node.IsLoose)
        {
            return new BlueprintEdit(description, null, graph.Layout.WithLoose(graph.Layout.FindLoose(key.Name)! with { Text = text }), graph.Gaps);
        }

        if (node.Kind == BlueprintNodeKind.Command)
        {
            return Script(graph, BehaviourEdits.ReplaceCommand(graph.Script, key.Name, key.Body, key.Index, text), description);
        }

        var body = graph.Script.Behaviour!.FindState(key.Name)!.Bodies[key.Body];
        var call = AgentLabFragment.Parse(FragmentKind.ConditionCall, text).Condition!;
        return Script(graph, BehaviourEdits.SetCondition(graph.Script, key.Name, key.Body, call.Name, call.ParameterText, body.IsNot, body.Threshold!.Text), description);
    }

    // The node shown with every pin, or its pins at what a new node has folded under "Show N more" (decision 5)
    public static BlueprintEdit SetUnfolded(BlueprintGraph graph, BlueprintNodeKey key, bool unfolded)
    {
        var node = graph.Node(key) ?? throw new AgentLabEditException($"The blueprint has no node {key}");
        return new BlueprintEdit(unfolded ? $"Showed every pin of {node.Title}" : $"Folded {node.Title}'s pins", null, graph.Layout.WithUnfolded(key, unfolded), graph.Gaps);
    }

    // Auto-arrange: the script's nodes laid out again, the loose ones in a row under them (BlueprintAutoLayout.Layout)
    public static BlueprintEdit AutoArrange(BlueprintGraph graph)
    {
        return new BlueprintEdit("Arranged the blueprint", null, BlueprintAutoLayout.Layout(graph), graph.Gaps);
    }

    // Nodes moved to their places (snapped by whoever moved them), every node placed from then on (decision 4)
    public static BlueprintEdit Move(BlueprintGraph graph, IReadOnlyDictionary<BlueprintNodeKey, BlueprintPoint> places)
    {
        var moved = places.Keys.Select(key => graph.Node(key)?.Title ?? key.ToString()).ToList();
        return new BlueprintEdit(moved.Count == 1 ? $"Moved {moved[0]}" : $"Moved {moved.Count} nodes", null, graph.PlacedLayout().WithPositions(places), graph.Gaps);
    }

    // An else body after the state's last
    public static BlueprintEdit AddBody(BlueprintGraph graph, string state)
    {
        return Script(graph, BehaviourEdits.AddBody(graph.Script, state, BodyKind.Else));
    }

    public static BlueprintEdit MoveBody(BlueprintGraph graph, string state, int body, int to)
    {
        return Script(graph, BehaviourEdits.MoveBody(graph.Script, state, body, to), map: BlueprintKeyMaps.MovedBody(state, body, to));
    }

    // The body taken out with its condition and commands
    public static BlueprintEdit RemoveBody(BlueprintGraph graph, string state, int body)
    {
        return Script(graph, BehaviourEdits.RemoveBody(graph.Script, state, body), map: BlueprintKeyMaps.RemovedBody(state, body));
    }

    // The state's first body run on completion (its condition kept loose: a completion body has none), or an else body
    public static BlueprintEdit SetCompletion(BlueprintGraph graph, string state, bool on)
    {
        var syntax = graph.Script.Behaviour?.FindState(state) ?? throw new AgentLabEditException($"The behaviour has no state {state}");
        if (syntax.Bodies.Count == 0)
        {
            throw new AgentLabEditException($"{state} has no body to run on completion");
        }

        var edit = Nothing(graph, string.Empty);
        var current = graph;
        if (on && graph.Node(BlueprintNodeKey.Condition(state, 0)) is { } condition)
        {
            edit = MakeLoose(graph, condition, string.Empty).Edit;
            current = edit.GraphAfter(graph);
        }

        var kind = BehaviourEdits.SetBodyKind(current.Script, state, 0, on ? BodyKind.Completion : BodyKind.Else);
        return Join(edit, new BlueprintEdit(kind.Description, kind, current.Layout, current.Gaps)) with { Description = kind.Description };
    }

    // An empty pin put into a list before the pin given (of a body's commands or the starter's assigners)
    public static BlueprintEdit InsertPin(BlueprintGraph graph, BlueprintPinKey before)
    {
        var pin = graph.Pin(before) ?? throw new AgentLabEditException("The blueprint has no such pin");
        if (pin.ListIndex < 0)
        {
            throw new AgentLabEditException($"{pin.Label} isn't a pin of a list");
        }

        var gap = pin.Type == BlueprintPinType.Assigner ? BlueprintGap.OfAssigners(pin.InsertAt) : new BlueprintGap(before.Node.Name, pin.Section, pin.InsertAt);
        // Before the gaps the pin is after
        var gaps = graph.Gaps.ToList();
        var at = pin.Gap is { } next ? gaps.IndexOf(next) : gaps.Count;
        gaps.Insert(at < 0 ? gaps.Count : at, gap);
        return new BlueprintEdit("Put an empty pin in", null, graph.Layout, gaps);
    }

    // A pin of a list taken out: an empty one goes, a taken one lets its node go loose; the list's last pin stays
    public static BlueprintEdit RemovePin(BlueprintGraph graph, BlueprintPinKey key)
    {
        var pin = graph.Pin(key) ?? throw new AgentLabEditException("The blueprint has no such pin");
        if (pin.ListIndex < 0)
        {
            throw new AgentLabEditException($"{pin.Label} isn't a pin of a list");
        }

        if (!pin.IsEmptySlot)
        {
            return Unwire(graph, key);
        }

        return pin.Gap == null ? Nothing(graph, "The list's last pin stays") : new BlueprintEdit("Took an empty pin out", null, graph.Layout, WithoutGapOf(graph, pin));
    }

    // A command wired into a body's pin, and what that makes of the other nodes' keys
    private static (BlueprintEdit Edit, Func<BlueprintNodeKey, BlueprintNodeKey?> Map) WireCommand(BlueprintGraph graph, BlueprintNode source, BlueprintPin input)
    {
        var state = input.Key.Node.Name;
        var body = input.Section;
        var at = input.InsertAt;
        var gaps = WithoutGapOf(graph, input);
        var description = $"Wired {source.Title} into {state}";
        if (source.IsLoose)
        {
            var inserted = BehaviourEdits.InsertCommands(graph.Script, state, body, at, TextOf(graph, source));
            var map = BlueprintKeyMaps.InsertedCommand(state, body, at);
            var key = BlueprintNodeKey.Command(state, body, at);
            var layout = BlueprintKeyMaps.Remap(graph.PlacedLayout(), map).WithoutLoose(source.Key.Name).WithPosition(key, source.Place).WithUnfolded(key, source.IsUnfolded);
            return (new BlueprintEdit(description, inserted, layout, BlueprintKeyMaps.Remap(gaps, map)), map);
        }

        var from = source.Key;
        if (from.Name == state && from.Body == body && (at == from.Index || at == from.Index + 1) && !input.IsEmptySlot)
        {
            return (Nothing(graph, $"{source.Title} is there already"), BlueprintKeyMaps.Same);
        }

        var moved = BlueprintKeyMaps.MovedCommand(from.Name, from.Body, from.Index, state, body, at);
        var change = BehaviourEdits.MoveCommand(graph.Script, from.Name, from.Body, from.Index, state, body, at);
        var placed = BlueprintKeyMaps.Remap(graph.PlacedLayout(), moved).WithPosition(moved(from)!.Value, source.Place);
        return (new BlueprintEdit(description, change, placed, BlueprintKeyMaps.Remap(gaps, moved)), moved);
    }

    private static BlueprintEdit WireCondition(BlueprintGraph graph, BlueprintNode source, string state, int body)
    {
        var target = BlueprintNodeKey.Condition(state, body);
        if (source.Key == target)
        {
            return Nothing(graph, $"{source.Title} is there already");
        }

        // The body keeps its comparison and threshold (or an else body's threshold), read before the condition there goes loose where it
        // is, which makes it an else body
        var syntax = graph.Script.Behaviour!.FindState(state)!.Bodies[body];
        var isNot = syntax.Kind == BodyKind.If && syntax.IsNot;
        var threshold = syntax.Threshold?.Text ?? AgentLabFormat.Float(TwinBehaviourCondition.DefaultThreshold);
        var edit = Nothing(graph, string.Empty);
        var current = graph;
        if (graph.Node(target) is { } before)
        {
            edit = MakeLoose(graph, before, string.Empty).Edit;
            current = edit.GraphAfter(graph);
        }

        var text = TextOf(graph, source);
        var call = AgentLabFragment.Parse(FragmentKind.ConditionCall, text).Condition ?? throw new AgentLabEditException($"{text} isn't a condition's call");
        var change = BehaviourEdits.SetCondition(current.Script, state, body, call.Name, call.ParameterText, isNot, threshold);
        var layout = current.PlacedLayout();
        if (source.IsLoose)
        {
            layout = layout.WithoutLoose(source.Key.Name);
        }
        else
        {
            // Its body before is an else one
            change = change.Then(BehaviourEdits.SetBodyKind(change.NewScript, source.Key.Name, source.Key.Body, BodyKind.Else));
            layout = layout.WithoutPosition(source.Key).WithUnfolded(source.Key, false);
        }

        layout = layout.WithPosition(target, source.Place).WithUnfolded(target, source.IsUnfolded);
        return Join(edit, new BlueprintEdit(string.Empty, change, layout, current.Gaps)) with { Description = $"Wired {source.Title} into {state}" };
    }

    // An assigner wired into the behaviour's pin, and what that makes of the other nodes' keys
    private static (BlueprintEdit Edit, Func<BlueprintNodeKey, BlueprintNodeKey?> Map) WireAssigner(BlueprintGraph graph, BlueprintNode source, BlueprintPin input)
    {
        var at = input.InsertAt;
        var gaps = WithoutGapOf(graph, input);
        if (source.IsLoose)
        {
            var inserted = BehaviourEdits.InsertAssigner(graph.Script, at, TextOf(graph, source));
            var map = BlueprintKeyMaps.InsertedAssigner(at);
            var key = BlueprintNodeKey.Assigner(at);
            var layout = BlueprintKeyMaps.Remap(graph.PlacedLayout(), map).WithoutLoose(source.Key.Name).WithPosition(key, source.Place).WithUnfolded(key, source.IsUnfolded);
            return (new BlueprintEdit("Wired an assigner in", inserted, layout, BlueprintKeyMaps.Remap(gaps, map)), map);
        }

        var index = source.Key.Index;
        var count = graph.Script.Behaviour!.Starter!.Assigners.Count;
        var to = Math.Min(at > index ? at - 1 : at, count - 1);
        if (to == index && !input.IsEmptySlot)
        {
            return (Nothing(graph, "The assigner is there already"), BlueprintKeyMaps.Same);
        }

        var moved = BlueprintKeyMaps.MovedAssigner(index, to);
        var change = BehaviourEdits.MoveAssigner(graph.Script, index, to);
        return (new BlueprintEdit("Moved an assigner", change, BlueprintKeyMaps.Remap(graph.PlacedLayout(), moved).WithPosition(BlueprintNodeKey.Assigner(to), source.Place),
            BlueprintKeyMaps.Remap(gaps, moved)), moved);
    }

    // The behaviour starting on its own with a new starter of one assigner, the object itself, or not: its assigners kept loose where they are
    private static BlueprintEdit SetStarter(BlueprintGraph graph, bool on)
    {
        var starter = graph.Script.Behaviour?.Starter;
        if (on == (starter != null))
        {
            return Nothing(graph, on ? "The behaviour starts on its own already" : "The behaviour starts only when it's run already");
        }

        if (on)
        {
            return Script(graph, BehaviourEdits.AddStarter(graph.Script));
        }

        var layout = BlueprintKeyMaps.Remap(graph.Layout, BlueprintKeyMaps.RemovedAssigners());
        foreach (var assigner in graph.Nodes.Where(node => node.Kind == BlueprintNodeKind.Assigner && !node.IsLoose))
        {
            layout = layout.WithLoose(new BlueprintLooseNode(layout.NewId(), BlueprintNodeKind.Assigner, TextOf(graph, assigner), assigner.Place.X, assigner.Place.Y,
                assigner.IsUnfolded));
        }

        var change = BehaviourEdits.RemoveStarter(graph.Script);
        return new BlueprintEdit(change.Description, change, layout, graph.Gaps.Where(gap => gap.State != null).ToList());
    }

    // A node of the script unwired from it and kept loose where it is with its text: a command taken out of its body, a condition's body
    // made an else one, an assigner taken out of the starter; and what that makes of the other nodes' keys
    private static (BlueprintEdit Edit, Func<BlueprintNodeKey, BlueprintNodeKey?> Map) MakeLoose(BlueprintGraph graph, BlueprintNode node, string description)
    {
        var key = node.Key;
        ScriptChange change;
        Func<BlueprintNodeKey, BlueprintNodeKey?> map;
        switch (node.Kind)
        {
            case BlueprintNodeKind.Command when !node.IsLoose:
                change = BehaviourEdits.RemoveCommand(graph.Script, key.Name, key.Body, key.Index);
                map = BlueprintKeyMaps.RemovedCommand(key.Name, key.Body, key.Index);
                break;
            case BlueprintNodeKind.Condition when !node.IsLoose:
                change = BehaviourEdits.SetBodyKind(graph.Script, key.Name, key.Body, BodyKind.Else);
                map = BlueprintKeyMaps.RemovedCondition(key.Name, key.Body);
                break;
            case BlueprintNodeKind.Assigner when !node.IsLoose:
                CheckNotOnlyAssigner(graph);
                change = BehaviourEdits.RemoveAssigner(graph.Script, key.Index);
                map = BlueprintKeyMaps.RemovedAssigner(key.Index);
                break;
            default:
                throw new AgentLabEditException(node.IsLoose ? $"{node.Title} is loose already" : $"A {node.Kind.ToString().ToLowerInvariant()} isn't kept loose");
        }

        var layout = BlueprintKeyMaps.Remap(graph.Layout, map);
        layout = layout.WithLoose(new BlueprintLooseNode(layout.NewId(), node.Kind, TextOf(graph, node), node.Place.X, node.Place.Y, node.IsUnfolded));
        return (new BlueprintEdit(description.Length > 0 ? description : change.Description, change, layout, BlueprintKeyMaps.Remap(graph.Gaps, map)), map);
    }

    // The game reads every starter's first assigner without counting them: a starter keeps one
    private static void CheckNotOnlyAssigner(BlueprintGraph graph)
    {
        if (graph.Script.Behaviour?.Starter?.Assigners.Count == 1)
        {
            throw new AgentLabEditException("The starter's only assigner stays: turn Starts on its own off to take the starter out");
        }
    }

    // A new command, condition or assigner of its text wired into the pin given, else loose at the place
    private static BlueprintEdit AddLoose(BlueprintGraph graph, BlueprintNodeKind kind, string text, BlueprintPoint place, BlueprintPinKey? into, string description)
    {
        var id = graph.Layout.NewId();
        var snapped = BlueprintMetrics.Snap(place);
        var withLoose = new BlueprintEdit(description, null, graph.Layout.WithLoose(new BlueprintLooseNode(id, kind, text, snapped.X, snapped.Y)), graph.Gaps);
        if (into is not { } pin)
        {
            return withLoose;
        }

        return Wire(withLoose.GraphAfter(graph), new BlueprintPinKey(BlueprintNodeKey.Loose(id), BlueprintGraph.Out), pin) with { Description = description };
    }

    // One node deleted of the graph as it is
    private static BlueprintEdit DeleteOne(BlueprintGraph graph, BlueprintNode node)
    {
        if (node.IsLoose)
        {
            return new BlueprintEdit($"Deleted {node.Title}", null, graph.Layout.WithoutLoose(node.Key.Name), graph.Gaps);
        }

        var key = node.Key;
        switch (node.Kind)
        {
            case BlueprintNodeKind.State:
                return Script(graph, BehaviourEdits.RemoveState(graph.Script, node.Title, keepPacket: true), map: BlueprintKeyMaps.RemovedState(node.Title));
            case BlueprintNodeKind.Command:
                return Script(graph, BehaviourEdits.RemoveCommand(graph.Script, key.Name, key.Body, key.Index), map: BlueprintKeyMaps.RemovedCommand(key.Name, key.Body, key.Index));
            case BlueprintNodeKind.Condition:
                return Script(graph, BehaviourEdits.SetBodyKind(graph.Script, key.Name, key.Body, BodyKind.Else), map: BlueprintKeyMaps.RemovedCondition(key.Name, key.Body));
            case BlueprintNodeKind.Assigner:
                CheckNotOnlyAssigner(graph);
                return Script(graph, BehaviourEdits.RemoveAssigner(graph.Script, key.Index), map: BlueprintKeyMaps.RemovedAssigner(key.Index));
            case BlueprintNodeKind.Const:
                var removed = Script(graph, BehaviourEdits.RemoveConst(graph.Script, node.Title), map: BlueprintKeyMaps.Renamed(BlueprintKeyKind.Const, node.Title, null));
                return InLooseNodes(graph, node, removed, script => BehaviourEdits.RemoveConst(script, node.Title));
            case BlueprintNodeKind.Packet:
                return Script(graph, BehaviourEdits.RemovePacket(graph.Script, node.Title), map: BlueprintKeyMaps.Renamed(BlueprintKeyKind.Packet, node.Title, null));
            default:
                throw new AgentLabEditException("The behaviour's node stays");
        }
    }

    // An edit of a const's done in the texts of the loose nodes naming it too, each in its own script (which declares the script's consts)
    private static BlueprintEdit InLooseNodes(BlueprintGraph graph, BlueprintNode constant, BlueprintEdit edit, Func<AgentLabScript, ScriptChange> change)
    {
        var layout = edit.Layout;
        // Every one naming it, alone at a value's place (wired) or within an operation
        var owners = graph.Nodes.Where(node => node is { IsLoose: true, Problem: null, Script: { } script } && BehaviourEdits.ConstUses(script, constant.Title).Count > 0);
        foreach (var owner in owners)
        {
            layout = layout.WithLoose(layout.FindLoose(owner.Key.Name)! with { Text = LooseText(owner, change) });
        }

        return edit with { Layout = layout };
    }

    // An edit of a loose node's text: made of its own script, the element's text read back
    private static BlueprintEdit LooseEdit(BlueprintGraph graph, BlueprintNode node, Func<AgentLabScript, ScriptChange> edit, string? description)
    {
        var text = LooseText(node, edit, out var change);
        return new BlueprintEdit(description ?? change.Description, null, graph.Layout.WithLoose(graph.Layout.FindLoose(node.Key.Name)! with { Text = text }), graph.Gaps);
    }

    private static string LooseText(BlueprintNode node, Func<AgentLabScript, ScriptChange> edit) => LooseText(node, edit, out _);

    private static string LooseText(BlueprintNode node, Func<AgentLabScript, ScriptChange> edit, out ScriptChange change)
    {
        change = edit(node.Script!);
        var script = change.NewScript;
        var state = script.Behaviour?.FindState(BlueprintGraph.LooseState);
        var element = node.Kind switch
        {
            BlueprintNodeKind.Command => state?.Bodies.FirstOrDefault()?.Commands.FirstOrDefault()?.Span,
            BlueprintNodeKind.Condition => state?.Bodies.FirstOrDefault()?.Condition?.CallSpan,
            _ => script.Behaviour?.Starter?.Assigners.FirstOrDefault()?.Span
        } ?? throw new AgentLabEditException($"{node.Title} wouldn't read after the edit");
        return node.Kind == BlueprintNodeKind.Condition ? BehaviourEdits.ElementText(script, element) : BehaviourEdits.ElementLines(script, element);
    }

    // The text a node is kept as loose: a loose node's own, a script's element's as ElementLines keeps it (a command or assigner with its
    // comments), a condition's call
    private static string TextOf(BlueprintGraph graph, BlueprintNode node)
    {
        if (node.IsLoose)
        {
            return graph.Layout.FindLoose(node.Key.Name)!.Text;
        }

        return node.Kind switch
        {
            BlueprintNodeKind.Command or BlueprintNodeKind.Assigner => BehaviourEdits.ElementLines(graph.Script, node.Span!.Value),
            BlueprintNodeKind.Condition => BehaviourEdits.ElementText(graph.Script, node.Span!.Value),
            _ => throw new AgentLabEditException($"A {node.Kind.ToString().ToLowerInvariant()} isn't kept loose")
        };
    }

    // A command of another definition with the values of the pins of the same names and types the node has
    private static string ReplacedCommand(BlueprintNode node, CommandDefinition command)
    {
        var pins = node.Pins.Where(pin => pin.Site != null && pin.Value != null).ToList();
        var arguments = new List<string>();
        foreach (var argument in command.Arguments)
        {
            if (!argument.IsPacked)
            {
                var kept = pins.FirstOrDefault(pin => pin.Group == null && pin.Label == argument.Name && IsLike(pin, argument.Slot));
                arguments.Add(kept?.Value ?? argument.Slot.NewValue!);
                continue;
            }

            var fields = new List<string>();
            foreach (var field in argument.ReadFields)
            {
                var kept = pins.FirstOrDefault(pin => pin.Group == argument.Name && pin.Label == field.Name && IsLike(pin, field.Slot));
                if (kept != null && !field.Slot.IsNewValue(kept.Value))
                {
                    fields.Add($"{field.Name} = {kept.Value}");
                }
            }

            arguments.Add("{" + string.Join(", ", fields) + "}");
        }

        return $"{command.Name}({string.Join(", ", arguments)});";
    }

    // A pin whose value another place takes as it's written: of the same kind, enum and reference, an instance's property where the place
    // takes one
    private static bool IsLike(BlueprintPin pin, ValueSlot slot)
    {
        return pin.Slot is { } own && own.Kind == slot.Kind && own.EnumName == slot.EnumName && own.Reference?.Kind == slot.Reference?.Kind &&
               (!pin.IsProperty || own.PropertyForm == slot.PropertyForm);
    }

    // What's written as a const of a pin's value: an angle a tagged literal, so the const is of the angle's kind (a plain number's a float's)
    private static string ConstValueOf(BlueprintPinType type, string value)
    {
        return type.Kind == BlueprintPinKind.Angle && !value.StartsWith("Angle(", StringComparison.Ordinal) ? $"Angle({value})" : value;
    }

    private static string? Unquoted(string? reference)
    {
        if (reference is { Length: >= 2 } && reference[0] is '"' or '\'' && reference[^1] == reference[0])
        {
            return reference[1..^1];
        }

        return string.IsNullOrEmpty(reference) ? null : reference;
    }

    // The packet a change of the script declared
    private static string NewPacketOf(AgentLabScript before, ScriptChange change) => NewPacketOf(before, change.NewScript);

    private static string NewPacketOf(AgentLabScript before, AgentLabScript after)
    {
        return after.Behaviour!.ControlPackets.First(packet => before.Behaviour!.FindPacket(packet.Name) == null).Name;
    }

    // The gaps without the one a node is wired into
    private static IReadOnlyList<BlueprintGap> WithoutGapOf(BlueprintGraph graph, BlueprintPin pin)
    {
        if (pin.Gap is not { } gap)
        {
            return graph.Gaps;
        }

        var gaps = graph.Gaps.ToList();
        gaps.Remove(gap);
        return gaps;
    }

    // An edit of the script alone, the layout's keys and the gaps following the renumbering given
    private static BlueprintEdit Script(BlueprintGraph graph, ScriptChange change, string? description = null, Func<BlueprintNodeKey, BlueprintNodeKey?>? map = null)
    {
        map ??= BlueprintKeyMaps.Same;
        return new BlueprintEdit(description ?? change.Description, change, BlueprintKeyMaps.Remap(graph.Layout, map), BlueprintKeyMaps.Remap(graph.Gaps, map));
    }

    private static BlueprintEdit Nothing(BlueprintGraph graph, string description) => new(description, null, graph.Layout, graph.Gaps);

    // Two edits one after the other as one: the second's layout and gaps, both changes joined
    private static BlueprintEdit Join(BlueprintEdit first, BlueprintEdit second)
    {
        var change = first.Change == null ? second.Change : second.Change == null ? first.Change : first.Change.Then(second.Change);
        return new BlueprintEdit(first.Description.Length > 0 ? first.Description : second.Description, change, second.Layout, second.Gaps);
    }
}
