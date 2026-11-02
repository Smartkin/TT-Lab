using System.Collections.Generic;
using System.Linq;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// The values a behaviour's script writes at its places (<see cref="ValueSite"/>): what's written where, and what each place takes read with
/// the definitions the script was read with
/// </summary>
public static class ValueSites
{
    private const string RestartWithoutConstants = "restart takes true or false: the compiler takes no const there";
    private const string ComparisonWithoutConstants = "The comparison is > or <";
    private const string ConstWithoutConstants = "A const's value is typed on it";

    private static readonly string[] Comparisons = { ">", "<" };

    /// <summary>
    /// The value written at the place as it's written, null when nothing is (a field left out of its braces, a statement or packet's data
    /// not written, a place the script hasn't got)
    /// </summary>
    public static string TextOf(AgentLabScript script, ValueSite site)
    {
        return Find(script, site) is { } found ? found.Text : null;
    }

    /// <summary>
    /// Where the value written at the place is, null when nothing is
    /// </summary>
    public static TextSpan? SpanOf(AgentLabScript script, ValueSite site)
    {
        return Find(script, site) is { Text: not null } found ? found.Span : null;
    }

    /// <summary>
    /// Whether the script has the place, written there or not: its state, body, command and argument, its packet, assigner or const
    /// </summary>
    public static bool Has(AgentLabScript script, ValueSite site) => Find(script, site) != null;

    /// <summary>
    /// What the place takes, read with the definitions the script was read with; null for a place the script hasn't got, and for a command's
    /// or condition's whose name the definitions don't have (an old name, a mistake) or that's written with another count of arguments
    /// </summary>
    public static ValueSlot SlotOf(AgentLabScript script, ValueSite site)
    {
        if (Find(script, site) is not { } found)
        {
            return null;
        }

        var definitions = AgentLabDefinitions.Of(script);
        switch (site.Kind)
        {
            case ValueSiteKind.Argument:
            case ValueSiteKind.Field:
                var command = definitions.FindCommand(found.Command.Name);
                if (command == null || command.Arguments.Count != found.Command.Arguments.Count || site.Argument >= command.Arguments.Count)
                {
                    return null;
                }

                var parameter = command.Arguments[site.Argument];
                return site.Kind == ValueSiteKind.Argument ? parameter.Slot : parameter.FindField(site.Field)?.Slot;
            case ValueSiteKind.ConditionParameter:
                return definitions.FindCondition(found.Body.Condition.Name)?.Parameter?.Slot;
            case ValueSiteKind.Threshold:
                return found.Body.Kind == BodyKind.If
                    ? new ValueSlot("Threshold", AgentLabValueKind.Float, AgentLabFormat.Float(TwinBehaviourCondition.DefaultThreshold))
                    : new ValueSlot("Threshold", AgentLabValueKind.Float, defaultValue: AgentLabFormat.Float(TwinBehaviourCondition.DefaultThreshold), isOptional: true);
            case ValueSiteKind.Window:
                return new ValueSlot("Window", AgentLabValueKind.Float, defaultValue: AgentLabFormat.Float(0.0f), isOptional: true);
            case ValueSiteKind.Weight:
                return new ValueSlot("Weight", AgentLabValueKind.Float, defaultValue: DefaultWeight(found.Body), isOptional: true);
            case ValueSiteKind.Restart:
                return new ValueSlot("Restart", AgentLabValueKind.Bool, defaultValue: "false", isOptional: true, whyNoConstants: RestartWithoutConstants);
            case ValueSiteKind.Comparison:
                return new ValueSlot("Comparison", AgentLabValueKind.Comparison, ">", choices: Comparisons, whyNoConstants: ComparisonWithoutConstants);
            case ValueSiteKind.PacketSetting:
                return definitions.FindPacketSetting(site.Name);
            case ValueSiteKind.PacketData:
                return definitions.FindPacketData(site.Name);
            case ValueSiteKind.AssignerField:
                return definitions.FindAssignerField(site.Name);
            case ValueSiteKind.Const:
                return new ValueSlot(site.Name, AgentLabValueKind.Expression, whyNoConstants: ConstWithoutConstants);
            case ValueSiteKind.Priority:
                return definitions.Priority;
            case ValueSiteKind.GraphPriority:
                return definitions.GraphPriority;
            default:
                return null;
        }
    }

    /// <summary>
    /// Every place the script writes a value at, with where the value is, in the text's order: commands' arguments (a packed one's
    /// fields), conditions' parameters, bodies' values, packets' settings and data, assigners' fields, consts' values and the priorities.
    /// None of a script that doesn't parse
    /// </summary>
    public static IReadOnlyList<(ValueSite Site, TextSpan Span)> Written(AgentLabScript script)
    {
        var written = new List<(ValueSite Site, TextSpan Span)>();
        if (script?.Behaviour is not { } behaviour)
        {
            return written;
        }

        void Add(ValueSite site, TextSpan? span)
        {
            if (span is { } value)
            {
                written.Add((site, value));
            }
        }

        Add(ValueSite.Priority, behaviour.Priority?.ValueSpan);
        Add(ValueSite.GraphPriority, behaviour.GraphPriority?.ValueSpan);
        foreach (var constant in behaviour.Consts)
        {
            Add(ValueSite.OfConst(constant.Name), constant.ValueSpan);
        }

        if (behaviour.Starter is { } starter)
        {
            foreach (var assigner in starter.Assigners)
            {
                foreach (var field in assigner.Fields)
                {
                    Add(ValueSite.OfAssignerField(assigner.Index, field.Name), field.ValueSpan);
                }
            }
        }

        foreach (var packet in behaviour.ControlPackets)
        {
            foreach (var setting in packet.Settings)
            {
                Add(ValueSite.OfPacketSetting(packet.Name, setting.Name), setting.ValueSpan);
            }

            foreach (var data in packet.Data)
            {
                Add(ValueSite.OfPacketData(packet.Name, data.Name), data.ValueSpan);
            }
        }

        foreach (var state in behaviour.States)
        {
            foreach (var body in state.Bodies)
            {
                if (body.Condition?.Parameter is { } parameter)
                {
                    Add(ValueSite.OfConditionParameter(state.Name, body.Index), parameter.Span);
                }

                Add(ValueSite.OfBody(ValueSiteKind.Threshold, state.Name, body.Index), body.Threshold?.ValueSpan);
                Add(ValueSite.OfBody(ValueSiteKind.Window, state.Name, body.Index), body.Window?.ValueSpan);
                Add(ValueSite.OfBody(ValueSiteKind.Weight, state.Name, body.Index), body.Weight?.ValueSpan);
                Add(ValueSite.OfBody(ValueSiteKind.Restart, state.Name, body.Index), body.Restart?.ValueSpan);
                for (var c = 0; c < body.Commands.Count; c++)
                {
                    var arguments = body.Commands[c].Arguments;
                    for (var a = 0; a < arguments.Count; a++)
                    {
                        if (arguments[a].Kind != ArgumentKind.Fields)
                        {
                            Add(ValueSite.OfArgument(state.Name, body.Index, c, a), arguments[a].Span);
                            continue;
                        }

                        foreach (var field in arguments[a].Fields)
                        {
                            Add(ValueSite.OfField(state.Name, body.Index, c, a, field.Name), field.Value.Span);
                        }
                    }
                }
            }
        }

        written.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));
        return written;
    }

    // The weight a body has without a statement: the inverse of its threshold, when the threshold is a number
    private static string DefaultWeight(BodySyntax body)
    {
        var threshold = body.Threshold?.Text ?? AgentLabFormat.Float(TwinBehaviourCondition.DefaultThreshold);
        return ValueText.TryFloat(threshold, out var value) ? AgentLabFormat.Float(TwinBehaviourCondition.DefaultWeight(value)) : null;
    }

    // What a place is in the script: its elements, and what's written there with where; null for a place the script hasn't got
    internal sealed class Found
    {
        public StateSyntax State { get; init; }
        public BodySyntax Body { get; init; }
        public CommandSyntax Command { get; init; }
        public ArgumentSyntax Argument { get; init; }
        public ControlPacketSyntax Packet { get; init; }
        public AssignerSyntax Assigner { get; init; }
        public ConstSyntax Const { get; init; }
        public string Text { get; init; }
        public TextSpan Span { get; init; }
    }

    internal static Found Find(AgentLabScript script, ValueSite site)
    {
        if (script?.Behaviour is not { } behaviour)
        {
            return null;
        }

        switch (site.Kind)
        {
            case ValueSiteKind.Priority:
                return new Found { Text = behaviour.Priority?.Value, Span = behaviour.Priority?.ValueSpan ?? default };
            case ValueSiteKind.GraphPriority:
                return new Found { Text = behaviour.GraphPriority?.Value, Span = behaviour.GraphPriority?.ValueSpan ?? default };
            case ValueSiteKind.Const:
                return behaviour.FindConst(site.Name) is { } constant ? new Found { Const = constant, Text = constant.ValueText, Span = constant.ValueSpan } : null;
            case ValueSiteKind.PacketSetting:
            case ValueSiteKind.PacketData:
                if (behaviour.FindPacket(site.Packet) is not { } packet)
                {
                    return null;
                }

                var line = (site.Kind == ValueSiteKind.PacketSetting ? packet.Settings : packet.Data).LastOrDefault(value => value.Name == site.Name);
                return new Found { Packet = packet, Text = line?.ValueText, Span = line?.ValueSpan ?? default };
            case ValueSiteKind.AssignerField:
                if (behaviour.Starter is not { } starter || site.Assigner < 0 || site.Assigner >= starter.Assigners.Count)
                {
                    return null;
                }

                var assigner = starter.Assigners[site.Assigner];
                var field = assigner.FindField(site.Name);
                return new Found { Assigner = assigner, Text = field?.ValueText, Span = field?.ValueSpan ?? default };
        }

        if (site.State == null || behaviour.FindState(site.State) is not { } state || site.Body < 0 || site.Body >= state.Bodies.Count)
        {
            return null;
        }

        var body = state.Bodies[site.Body];
        switch (site.Kind)
        {
            case ValueSiteKind.ConditionParameter:
                return body.Condition == null ? null : new Found
                {
                    State = state, Body = body, Text = body.Condition.ParameterText, Span = body.Condition.ParameterSpan
                };
            case ValueSiteKind.Threshold:
                return Value(state, body, body.Threshold);
            case ValueSiteKind.Window:
                return Value(state, body, body.Window);
            case ValueSiteKind.Weight:
                return Value(state, body, body.Weight);
            case ValueSiteKind.Restart:
                return Value(state, body, body.Restart);
            case ValueSiteKind.Comparison:
                return body.Kind == BodyKind.If
                    ? new Found { State = state, Body = body, Text = body.IsNot ? "<" : ">", Span = body.ComparisonSpan ?? default }
                    : null;
        }

        if (site.Command < 0 || site.Command >= body.Commands.Count)
        {
            return null;
        }

        var command = body.Commands[site.Command];
        if (site.Argument < 0 || site.Argument >= command.Arguments.Count)
        {
            return null;
        }

        var argument = command.Arguments[site.Argument];
        if (site.Kind == ValueSiteKind.Argument)
        {
            return new Found { State = state, Body = body, Command = command, Argument = argument, Text = argument.Text, Span = argument.Span };
        }

        if (argument.Kind != ArgumentKind.Fields)
        {
            return null;
        }

        var given = argument.Fields.LastOrDefault(candidate => candidate.Name == site.Field);
        return new Found { State = state, Body = body, Command = command, Argument = argument, Text = given?.Value.Text, Span = given?.Value.Span ?? default };
    }

    private static Found Value(StateSyntax state, BodySyntax body, ValueSyntax value)
    {
        return new Found { State = state, Body = body, Text = value?.Text, Span = value?.ValueSpan ?? default };
    }
}
