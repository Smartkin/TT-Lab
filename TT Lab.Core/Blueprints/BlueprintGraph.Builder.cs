using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

internal sealed partial class BlueprintGraph
{
    // The names a loose node's own script has its element under, which no script of the game's has
    internal const string LooseBehaviour = "__LOOSE";
    internal const string LooseState = "__loose";

    internal const string In = "in";
    internal const string Out = "out";
    internal const string Start = "start";
    internal const string Priority = "priority";
    internal const string GraphPriority = "graphPriority";
    internal const string StarterSwitch = "starter";
    internal const string PacketPin = "packet";
    internal const string Child = "child";
    internal const string Slot = "slot";
    internal const string Interrupting = "interrupting";
    internal const string Parameter = "parameter";
    internal const string ConstValue = "value";
    // An assigner's pins, its fields of these names
    internal const string AssignType = "AssignType";
    internal const string RefListIndex = "RefListIndex";

    private const string NoConstOnSwitch = "A switch takes no const";
    private const string CompletionValuesUnread = "The game never reads a completion body's threshold, window or weight";
    private const string WeightNotWritten = "Not written: the game weighs the body by one over its threshold";
    private const string RefListIndexUnread = "The game reads RefListIndex only for a GLOBAL_AGENT assigner";
    private const string NoConstOnReference = "A reference takes no const: name what it refers to";

    internal static string AssignerPin(int place) => $"assigner:{place.ToString(CultureInfo.InvariantCulture)}";

    internal static string SectionPin(int body, string name) => $"section:{body.ToString(CultureInfo.InvariantCulture)}/{name}";

    internal static string CommandPin(int body, int place) => SectionPin(body, $"command:{place.ToString(CultureInfo.InvariantCulture)}");

    internal static string ArgumentPin(int argument, string? field = null)
    {
        var name = $"arg:{argument.ToString(CultureInfo.InvariantCulture)}";
        return field == null ? name : $"{name}.{field}";
    }

    internal static string SettingPin(string setting) => $"setting:{setting}";

    internal static string DataPin(string data) => $"data:{data}";

    // A loose node's own script: its text in the place of its kind's element, after the script's consts so names of them read like the script's
    internal static AgentLabScript LooseScript(BlueprintNodeKind kind, string text, AgentLabScript script)
    {
        var consts = string.Concat(script.Behaviour?.Consts.Select(constant => $"   const {constant.Name} = {constant.ValueText};\n") ?? []);
        var element = kind switch
        {
            BlueprintNodeKind.Command => $"   state {LooseState}() {{\n      else {{\n{Indented(text, "         ")}\n      }}\n   }}\n",
            BlueprintNodeKind.Condition => $"   state {LooseState}() {{\n      if {text} > 0.5 {{\n      }}\n   }}\n",
            _ => $"   starter {{\n{Indented(text, "      ")}\n   }}\n"
        };
        return AgentLabScript.Parse($"behaviour {LooseBehaviour} {{\n{consts}{element}}}\n", script.ActionDefinitionsFile);

        static string Indented(string lines, string indent) => string.Join("\n", lines.Replace("\r\n", "\n").Split('\n').Select(line => indent + line));
    }

    private sealed class Builder(AgentLabScript script, AgentLabDefinitions definitions, BlueprintLayout layout, IReadOnlyList<BlueprintGap> gaps,
        IReadOnlySet<BlueprintPinKey> kept)
    {
        private readonly List<BlueprintNode> _nodes = [];
        private readonly List<BlueprintWire> _wires = [];
        private readonly Dictionary<string, BlueprintPinType> _consts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _taggedConsts = new(StringComparer.Ordinal);

        public (List<BlueprintNode> Nodes, List<BlueprintWire> Wires) Build()
        {
            if (script.Behaviour is not { } behaviour)
            {
                return (_nodes, _wires);
            }

            foreach (var constant in behaviour.Consts)
            {
                _consts.TryAdd(constant.Name, BlueprintPinType.Of(BehaviourEdits.ConstKind(script, constant.Name, out var enumName), enumName));
                if (BehaviourEdits.IsTaggedConst(script, constant.Name))
                {
                    _taggedConsts.Add(constant.Name);
                }
            }

            _nodes.Add(BehaviourNode(behaviour));
            if (behaviour.Starter is { } starter)
            {
                foreach (var assigner in starter.Assigners)
                {
                    _nodes.Add(AssignerNode(BlueprintNodeKey.Assigner(assigner.Index), script, assigner.Index, assigner.Span, false));
                    _wires.Add(new BlueprintWire(new BlueprintPinKey(BlueprintNodeKey.Assigner(assigner.Index), Out),
                        new BlueprintPinKey(BlueprintNodeKey.Behaviour, AssignerPin(PlaceOf(null, -1, assigner.Index)))));
                }
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var constant in behaviour.Consts.Where(constant => names.Add(constant.Name)))
            {
                _nodes.Add(ConstNode(constant));
            }

            var packets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var packet in behaviour.ControlPackets.Where(packet => packets.Add(packet.Name)))
            {
                _nodes.Add(PacketNode(packet));
            }

            var states = new HashSet<string>(StringComparer.Ordinal);
            foreach (var state in behaviour.States.Where(state => states.Add(state.Name)))
            {
                AddState(state, behaviour, packets);
            }

            if (behaviour.StartState is { } start && states.Contains(start.Name))
            {
                _wires.Add(new BlueprintWire(new BlueprintPinKey(BlueprintNodeKey.Behaviour, Start), new BlueprintPinKey(BlueprintNodeKey.State(start.Name), In)));
            }

            foreach (var loose in layout.Loose)
            {
                _nodes.Add(LooseNode(loose));
            }

            // The values naming consts are wired to them, marked where the const isn't of the pin's type
            var constOutputs = _nodes.Where(node => node.Kind == BlueprintNodeKind.Const).ToDictionary(node => node.Title, node => node.Pins[1]);
            foreach (var pin in _nodes.SelectMany(node => node.AllPins))
            {
                if (pin.Site != null && pin.TakesConstants && pin.Value != null && constOutputs.TryGetValue(pin.Value, out var output))
                {
                    _wires.Add(new BlueprintWire(output.Key, pin.Key) { Mismatch = WhyNotConstInto(pin.Value, output, pin) });
                }
            }

            return (_nodes, _wires);
        }

        private BlueprintNode BehaviourNode(BehaviourSyntax behaviour)
        {
            var key = BlueprintNodeKey.Behaviour;
            var unfolded = layout.IsUnfolded(key);
            var pins = new List<BlueprintPin>
            {
                Structural(key, Start, "Start", BlueprintPinDirection.Out, BlueprintPinType.Flow),
                Value(key, Priority, "Priority", script, ValueSite.Priority, unfolded, slot: definitions.Priority),
                Value(key, GraphPriority, "Graph priority", script, ValueSite.GraphPriority, unfolded, slot: definitions.GraphPriority),
                Switch(key, StarterSwitch, "Starts on its own", behaviour.Starter != null, false, unfolded, -1)
            };
            if (behaviour.Starter is { } starter)
            {
                pins.AddRange(ListPins(key, null, -1, starter.Assigners.Count, BlueprintPinType.Assigner, AssignerPin));
            }

            return new BlueprintNode
            {
                Key = key, Kind = BlueprintNodeKind.Behaviour, Title = behaviour.Name, Pins = pins, IsUnfolded = unfolded, Span = behaviour.NameSpan
            };
        }

        private BlueprintNode AssignerNode(BlueprintNodeKey key, AgentLabScript source, int assigner, TextSpan span, bool isLoose, string? problem = null)
        {
            var unfolded = layout.IsUnfolded(key);
            var pins = new List<BlueprintPin> { Structural(key, Out, "Assigner", BlueprintPinDirection.Out, BlueprintPinType.Assigner) };
            if (problem == null)
            {
                // A const of the type's value names it (a loose assigner's script has the consts too)
                var type = ValueSites.TextOf(source, ValueSite.OfAssignerField(assigner, AssignType)) is { } written
                    ? BehaviourEdits.ConstValue(source, written) ?? written
                    : null;
                pins.Add(Value(key, AssignType, "Assign type", source, ValueSite.OfAssignerField(assigner, AssignType), unfolded));
                pins.Add(Value(key, RefListIndex, RefListIndex, source, ValueSite.OfAssignerField(assigner, RefListIndex), unfolded,
                    whyGrayed: type != "GLOBAL_AGENT" ? RefListIndexUnread : null));
            }

            return new BlueprintNode
            {
                Key = key, Kind = BlueprintNodeKind.Assigner, Title = "Assigner", Pins = pins, IsUnfolded = unfolded, Span = span, IsLoose = isLoose,
                Script = isLoose ? source : null, Problem = problem
            };
        }

        private BlueprintNode ConstNode(ConstSyntax constant)
        {
            var key = BlueprintNodeKey.Const(constant.Name);
            var type = _consts[constant.Name];
            var site = ValueSite.OfConst(constant.Name);
            var slot = ValueSites.SlotOf(script, site)!;
            // A tagged literal's number alone, as a tagged argument's is shown, the script keeping its tag
            var tagged = TaggedLiterals.TryRead(constant.ValueText, out var tag, out var number);
            var value = new BlueprintPin
            {
                Key = new BlueprintPinKey(key, ConstValue), Label = "Value", Direction = BlueprintPinDirection.In, Type = type, Editor = EditorOf(type),
                Site = site, Slot = slot, Value = tagged ? number : constant.ValueText, Tag = tagged ? tag : null,
                Description = tagged ? TaggedLiterals.Describe(tag) : null, WhyNoConstants = slot.WhyNoConstants, Choices = Choices(type)
            };
            return new BlueprintNode
            {
                Key = key, Kind = BlueprintNodeKind.Const, Title = constant.Name, Span = constant.Span, IsUnfolded = true,
                Pins = [value, Structural(key, Out, constant.Name, BlueprintPinDirection.Out, type, int.MaxValue, tagged: _taggedConsts.Contains(constant.Name))]
            };
        }

        private BlueprintNode PacketNode(ControlPacketSyntax packet)
        {
            var key = BlueprintNodeKey.Packet(packet.Name);
            var unfolded = layout.IsUnfolded(key);
            var pins = new List<BlueprintPin> { Structural(key, Out, packet.Name, BlueprintPinDirection.Out, BlueprintPinType.Packet, int.MaxValue) };
            pins.AddRange(definitions.PacketSettings.Select(setting => Value(key, SettingPin(setting.Name), setting.Name, script,
                ValueSite.OfPacketSetting(packet.Name, setting.Name), unfolded, slot: setting)));
            pins.AddRange(definitions.PacketData.Select(data => Value(key, DataPin(data.Name), data.Name, script, ValueSite.OfPacketData(packet.Name, data.Name),
                unfolded, slot: data)));
            return new BlueprintNode { Key = key, Kind = BlueprintNodeKind.Packet, Title = packet.Name, Pins = pins, IsUnfolded = unfolded, Span = packet.Span };
        }

        private void AddState(StateSyntax state, BehaviourSyntax behaviour, HashSet<string> packets)
        {
            var key = BlueprintNodeKey.State(state.Name);
            var unfolded = layout.IsUnfolded(key);
            var child = state.Child.Reference == null ? null : script.Text.Substring(state.Child.Span.Start, state.Child.Span.Length);
            var pins = new List<BlueprintPin>
            {
                Structural(key, In, "In", BlueprintPinDirection.In, BlueprintPinType.Flow, int.MaxValue),
                Structural(key, PacketPin, "Control packet", BlueprintPinDirection.In, BlueprintPinType.Packet),
                new()
                {
                    Key = new BlueprintPinKey(key, Child), Label = "Child behaviour", Direction = BlueprintPinDirection.In,
                    Type = new BlueprintPinType(BlueprintPinKind.Reference, AgentLabReferenceKind.Behaviour.ToString()), Editor = BlueprintPinEditor.Reference, Value = child,
                    IsDefault = child == null, IsFolded = Folds(key, Child, !unfolded && child == null && state.ObjectSlot == null),
                    IsKept = IsKept(key, Child, !unfolded && child == null && state.ObjectSlot == null), WhyNoConstants = NoConstOnReference
                },
                new()
                {
                    Key = new BlueprintPinKey(key, Slot), Label = "Object slot", Direction = BlueprintPinDirection.In,
                    Type = new BlueprintPinType(BlueprintPinKind.Enum, "ObjectBehaviourSlot"), Editor = BlueprintPinEditor.Choices, Value = state.ObjectSlot?.Value,
                    Choices = definitions.ObjectSlots, IsDefault = state.ObjectSlot == null, IsFolded = Folds(key, Slot, !unfolded && child == null && state.ObjectSlot == null),
                    IsKept = IsKept(key, Slot, !unfolded && child == null && state.ObjectSlot == null),
                    WhyNoConstants = "An attribute takes a slot's name: the compiler takes no const there"
                },
                Switch(key, Interrupting, "Interrupting", state.Interrupting != null, false, unfolded, -1)
            };
            var sections = new List<BlueprintSection>();
            var columns = new List<BlueprintNode>();
            foreach (var body in state.Bodies)
            {
                sections.Add(Section(key, state, body, unfolded, columns));
            }

            _nodes.Add(new BlueprintNode
            {
                Key = key, Kind = BlueprintNodeKind.State, Title = state.Name, Pins = pins, Sections = sections, IsUnfolded = unfolded, Span = state.Span
            });
            _nodes.AddRange(columns);
            if (state.ControlPacket?.Value is { } packet && packets.Contains(packet))
            {
                _wires.Add(new BlueprintWire(new BlueprintPinKey(BlueprintNodeKey.Packet(packet), Out), new BlueprintPinKey(key, PacketPin)));
            }

            foreach (var body in state.Bodies)
            {
                if (body.Execute?.Target is { } target && behaviour.FindState(target) != null)
                {
                    _wires.Add(new BlueprintWire(new BlueprintPinKey(key, SectionPin(body.Index, "next")), new BlueprintPinKey(BlueprintNodeKey.State(target), In)));
                }
            }
        }

        private BlueprintSection Section(BlueprintNodeKey state, StateSyntax syntax, BodySyntax body, bool unfolded, List<BlueprintNode> columns)
        {
            var index = body.Index;
            var pins = new List<BlueprintPin>();
            if (body.Kind != BodyKind.Completion)
            {
                pins.Add(Structural(state, SectionPin(index, "condition"), "Condition", BlueprintPinDirection.In, BlueprintPinType.Condition, section: index));
            }

            if (index == 0)
            {
                pins.Add(Switch(state, SectionPin(index, "completion"), "Runs on completion", body.Kind == BodyKind.Completion, false, unfolded, index));
            }

            if (body.Kind == BodyKind.If)
            {
                pins.Add(Value(state, SectionPin(index, "comparison"), "Comparison", script, ValueSite.OfBody(ValueSiteKind.Comparison, syntax.Name, index), unfolded,
                    section: index));
            }

            // The game never reads a completion body's values (RunBody reads none of it), kept where they're written
            var unread = body.Kind == BodyKind.Completion ? CompletionValuesUnread : null;
            pins.Add(Value(state, SectionPin(index, "threshold"), "Threshold", script, ValueSite.OfBody(ValueSiteKind.Threshold, syntax.Name, index), unfolded,
                section: index, whyGrayed: unread));
            pins.Add(Value(state, SectionPin(index, "window"), "Window", script, ValueSite.OfBody(ValueSiteKind.Window, syntax.Name, index), unfolded, section: index,
                whyGrayed: unread));
            pins.Add(Value(state, SectionPin(index, "weight"), "Weight", script, ValueSite.OfBody(ValueSiteKind.Weight, syntax.Name, index), unfolded, section: index,
                whyGrayed: unread ?? (body.Weight == null ? WeightNotWritten : null)));
            pins.Add(Value(state, SectionPin(index, "restart"), "Restart", script, ValueSite.OfBody(ValueSiteKind.Restart, syntax.Name, index), unfolded,
                section: index));
            pins.AddRange(ListPins(state, syntax.Name, index, body.Commands.Count, BlueprintPinType.Command, place => CommandPin(index, place), index));
            pins.Add(Structural(state, SectionPin(index, "next"), "Next", BlueprintPinDirection.Out, BlueprintPinType.Flow, section: index));

            if (body.Condition is { } condition)
            {
                var key = BlueprintNodeKey.Condition(syntax.Name, index);
                columns.Add(ConditionNode(key, script, syntax.Name, index, condition, false));
                _wires.Add(new BlueprintWire(new BlueprintPinKey(key, Out), new BlueprintPinKey(state, SectionPin(index, "condition"))));
            }

            for (var i = 0; i < body.Commands.Count; i++)
            {
                var key = BlueprintNodeKey.Command(syntax.Name, index, i);
                columns.Add(CommandNode(key, script, syntax.Name, index, i, body.Commands[i], false));
                _wires.Add(new BlueprintWire(new BlueprintPinKey(key, Out), new BlueprintPinKey(state, CommandPin(index, PlaceOf(syntax.Name, index, i)))));
            }

            return new BlueprintSection { Index = index, Kind = body.Kind, Pins = pins, Syntax = body };
        }

        private BlueprintNode ConditionNode(BlueprintNodeKey key, AgentLabScript source, string state, int body, ConditionSyntax condition, bool isLoose,
            string? problem = null)
        {
            var unfolded = layout.IsUnfolded(key);
            var definition = definitions.FindCondition(condition.Name);
            var pins = new List<BlueprintPin> { Structural(key, Out, "Condition", BlueprintPinDirection.Out, BlueprintPinType.Condition) };
            if (definition?.Parameter != null || (definition == null && condition.Parameter != null))
            {
                pins.Add(Value(key, Parameter, definition?.Parameter?.Name ?? "parameter", source, ValueSite.OfConditionParameter(state, body), unfolded));
            }

            return new BlueprintNode
            {
                Key = key, Kind = BlueprintNodeKind.Condition, Title = condition.Name, Description = definition?.Description, Pins = pins, IsUnfolded = unfolded,
                Span = condition.CallSpan, IsLoose = isLoose, Script = isLoose ? source : null, Problem = problem
            };
        }

        private BlueprintNode CommandNode(BlueprintNodeKey key, AgentLabScript source, string state, int body, int index, CommandSyntax command, bool isLoose)
        {
            var unfolded = layout.IsUnfolded(key);
            var definition = definitions.FindCommand(command.Name);
            var pins = new List<BlueprintPin> { Structural(key, Out, "Command", BlueprintPinDirection.Out, BlueprintPinType.Command) };
            if (definition != null && definition.Arguments.Count == command.Arguments.Count)
            {
                foreach (var argument in definition.Arguments)
                {
                    if (!argument.IsPacked)
                    {
                        pins.Add(Value(key, ArgumentPin(argument.Argument), argument.Name, source, ValueSite.OfArgument(state, body, index, argument.Argument), unfolded));
                        continue;
                    }

                    pins.AddRange(argument.ReadFields.Select(field => Value(key, ArgumentPin(argument.Argument, field.Name), field.Name, source,
                        ValueSite.OfField(state, body, index, argument.Argument, field.Name), unfolded, group: argument.Name)));
                }
            }
            else
            {
                // What the definitions don't have (an old name, a mistake, another count of arguments) is its arguments as they're written
                for (var a = 0; a < command.Arguments.Count; a++)
                {
                    pins.Add(Value(key, ArgumentPin(a), $"argument {a + 1}", source, ValueSite.OfArgument(state, body, index, a), unfolded));
                }
            }

            return new BlueprintNode
            {
                Key = key, Kind = BlueprintNodeKind.Command, Title = command.Name, Description = definition?.Description, Pins = pins, IsUnfolded = unfolded,
                Span = command.Span, IsLoose = isLoose, Script = isLoose ? source : null
            };
        }

        private BlueprintNode LooseNode(BlueprintLooseNode loose)
        {
            var key = BlueprintNodeKey.Loose(loose.Id);
            var source = LooseScript(loose.Kind, loose.Text, script);
            var state = source.Behaviour?.FindState(LooseState);
            switch (loose.Kind)
            {
                case BlueprintNodeKind.Command when state?.Bodies.FirstOrDefault()?.Commands is { Count: 1 } commands:
                    return CommandNode(key, source, LooseState, 0, 0, commands[0], true);
                case BlueprintNodeKind.Condition when state?.Bodies.FirstOrDefault()?.Condition is { } condition:
                    return ConditionNode(key, source, LooseState, 0, condition, true);
                case BlueprintNodeKind.Assigner when source.Behaviour?.Starter?.Assigners is { Count: 1 } assigners:
                    return AssignerNode(key, source, 0, assigners[0].Span, true);
            }

            // A text that isn't one of its kind (the file edited by hand) is kept, a node of no pins saying so
            var problem = source.Error?.ToString() ?? $"It isn't one {loose.Kind.ToString().ToLowerInvariant()}";
            return loose.Kind == BlueprintNodeKind.Assigner
                ? AssignerNode(key, source, 0, default, true, problem)
                : new BlueprintNode
                {
                    Key = key, Kind = loose.Kind, Title = loose.Text, IsLoose = true, Script = source, Problem = problem,
                    Pins = [Structural(key, Out, loose.Kind.ToString(), BlueprintPinDirection.Out, loose.Kind == BlueprintNodeKind.Command ? BlueprintPinType.Command : BlueprintPinType.Condition)]
                };
        }

        // A numbered list's pins: an empty one before an element for each gap there, an element's, and the empty one at its end
        private List<BlueprintPin> ListPins(BlueprintNodeKey node, string? state, int body, int count, BlueprintPinType type, Func<int, string> name, int section = -1)
        {
            var pins = new List<BlueprintPin>();
            for (var element = 0; element <= count; element++)
            {
                // A gap past the list's end (its element gone) is before its end
                foreach (var gap in gaps.Where(gap => gap.State == state && gap.Body == body && (gap.Before == element || (element == count && gap.Before > count))))
                {
                    pins.Add(ListPin(node, name(pins.Count), pins.Count, -1, element, type, section, gap));
                }

                pins.Add(ListPin(node, name(pins.Count), pins.Count, element < count ? element : -1, element, type, section));
            }

            return pins;
        }

        private static BlueprintPin ListPin(BlueprintNodeKey node, string name, int place, int element, int insertAt, BlueprintPinType type, int section,
            BlueprintGap? gap = null)
        {
            return new BlueprintPin
            {
                Key = new BlueprintPinKey(node, name), Label = (place + 1).ToString(CultureInfo.InvariantCulture), Direction = BlueprintPinDirection.In, Type = type,
                Section = section, ListIndex = place, Element = element, InsertAt = insertAt, Gap = gap
            };
        }

        // The pin of an element of a list among the list's pins, the gaps before it counted
        private int PlaceOf(string? state, int body, int element) => element + gaps.Count(gap => gap.State == state && gap.Body == body && gap.Before <= element);

        private BlueprintPin Value(BlueprintNodeKey node, string name, string label, AgentLabScript source, ValueSite site, bool unfolded, int section = -1,
            string? group = null, ValueSlot? slot = null, string? whyGrayed = null)
        {
            var value = ValueSites.TextOf(source, site);
            slot ??= ValueSites.SlotOf(source, site);
            var type = slot == null ? new BlueprintPinType(BlueprintPinKind.Text) : BlueprintPinType.Of(slot.Kind, slot.EnumName, slot.Reference?.Kind);
            var isDefault = slot?.IsNewValue(value) ?? value == null;
            var isConst = value != null && _consts.ContainsKey(value) && slot?.TakesConstants == true;
            return new BlueprintPin
            {
                Key = new BlueprintPinKey(node, name), Label = label, Direction = BlueprintPinDirection.In, Type = type, Editor = slot == null ? BlueprintPinEditor.Text : EditorOf(slot),
                Section = section, Group = group, Description = slot?.Description, Site = site, Slot = slot, Value = value, NewValue = slot?.NewValue, Choices = slot?.Choices ?? [],
                IsTagged = slot?.PropertyForm == AgentLabPropertyForm.Prop,
                Reference = slot?.Reference, IsDefault = isDefault, IsFolded = Folds(node, name, !unfolded && !isConst && isDefault),
                IsKept = IsKept(node, name, !unfolded && !isConst && isDefault), WhyGrayed = whyGrayed,
                WhyNoConstants = slot == null ? "The definitions don't say what it takes" : slot.WhyNoConstants
            };
        }

        private BlueprintPin Switch(BlueprintNodeKey node, string name, string label, bool on, bool newValue, bool unfolded, int section)
        {
            var isDefault = on == newValue;
            return new BlueprintPin
            {
                Key = new BlueprintPinKey(node, name), Label = label, Direction = BlueprintPinDirection.In, Type = BlueprintPinType.Bool, Editor = BlueprintPinEditor.CheckBox,
                Section = section, Value = on ? "true" : "false", NewValue = newValue ? "true" : "false", IsDefault = isDefault,
                IsFolded = Folds(node, name, !unfolded && isDefault && name != StarterSwitch), IsKept = IsKept(node, name, !unfolded && isDefault && name != StarterSwitch),
                WhyNoConstants = NoConstOnSwitch
            };
        }

        // A pin at a new node's value folds away but where the canvas keeps it shown
        private bool Folds(BlueprintNodeKey node, string name, bool atNewValue) => atNewValue && !kept.Contains(new BlueprintPinKey(node, name));

        private bool IsKept(BlueprintNodeKey node, string name, bool atNewValue) => atNewValue && kept.Contains(new BlueprintPinKey(node, name));

        private static BlueprintPin Structural(BlueprintNodeKey node, string name, string label, BlueprintPinDirection direction, BlueprintPinType type,
            int mostWires = 1, int section = -1, bool tagged = false)
        {
            return new BlueprintPin
            {
                Key = new BlueprintPinKey(node, name), Label = label, Direction = direction, Type = type, MostWires = mostWires, Section = section, IsTagged = tagged
            };
        }

        private IReadOnlyList<string> Choices(BlueprintPinType type)
        {
            return type.Kind == BlueprintPinKind.Enum ? definitions.EnumValues(type.Name) ?? [] : type.Kind == BlueprintPinKind.Bool ? ["true", "false"] : [];
        }

        private static BlueprintPinEditor EditorOf(ValueSlot slot)
        {
            return slot.Kind switch
            {
                AgentLabValueKind.Float or AgentLabValueKind.Angle => BlueprintPinEditor.Number,
                AgentLabValueKind.Int => slot.Choices.Count > 0 ? BlueprintPinEditor.Choices : BlueprintPinEditor.Number,
                AgentLabValueKind.Hex => BlueprintPinEditor.Hex,
                AgentLabValueKind.Bool => BlueprintPinEditor.CheckBox,
                AgentLabValueKind.Enum or AgentLabValueKind.Comparison => BlueprintPinEditor.Choices,
                AgentLabValueKind.Reference => BlueprintPinEditor.Reference,
                _ => BlueprintPinEditor.Text
            };
        }

        private static BlueprintPinEditor EditorOf(BlueprintPinType type)
        {
            return type.Kind switch
            {
                BlueprintPinKind.Float or BlueprintPinKind.Int or BlueprintPinKind.Angle => BlueprintPinEditor.Number,
                BlueprintPinKind.Hex => BlueprintPinEditor.Hex,
                BlueprintPinKind.Bool => BlueprintPinEditor.CheckBox,
                BlueprintPinKind.Enum => BlueprintPinEditor.Choices,
                _ => BlueprintPinEditor.Text
            };
        }
    }
}
