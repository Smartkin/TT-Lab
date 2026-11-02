using System.Collections.Generic;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A behaviour graph's script: its attributes, consts, starter, control packets and states
/// </summary>
public sealed class BehaviourSyntax
{
    internal BehaviourSyntax(string name, TextSpan nameSpan, TextSpan span, TextSpan openBrace, TextSpan closeBrace, IReadOnlyList<AttributeSyntax> attributes,
        IReadOnlyList<StateSyntax> states, IReadOnlyList<ControlPacketSyntax> controlPackets, IReadOnlyList<ConstSyntax> consts, StarterSyntax starter)
    {
        Name = name;
        NameSpan = nameSpan;
        Span = span;
        OpenBrace = openBrace;
        CloseBrace = closeBrace;
        Attributes = attributes;
        States = states;
        ControlPackets = controlPackets;
        Consts = consts;
        Starter = starter;
        // The parser takes the first of each
        foreach (var attribute in attributes)
        {
            switch (attribute.Kind)
            {
                case AttributeKind.StartFrom:
                    StartFrom ??= attribute;
                    break;
                case AttributeKind.Priority:
                    Priority ??= attribute;
                    break;
                case AttributeKind.GraphPriority:
                    GraphPriority ??= attribute;
                    break;
            }
        }

        StartState = StartFrom != null ? FindState(StartFrom.Value) : states.Count > 0 ? states[0] : null;
    }

    /// <summary>
    /// The behaviour's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The behaviour, from its first attribute to its closing brace
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The brace opening the behaviour's body
    /// </summary>
    public TextSpan OpenBrace { get; }

    /// <summary>
    /// The brace closing the behaviour
    /// </summary>
    public TextSpan CloseBrace { get; }

    /// <summary>
    /// Every attribute written before the behaviour, in their order
    /// </summary>
    public IReadOnlyList<AttributeSyntax> Attributes { get; }

    /// <summary>
    /// [StartFrom(state)], null without one, the first one when it's written several times (the one the parser takes)
    /// </summary>
    public AttributeSyntax StartFrom { get; }

    /// <summary>
    /// [Priority(n)], null without one, the first one when it's written several times
    /// </summary>
    public AttributeSyntax Priority { get; }

    /// <summary>
    /// [GraphPriority(n)], null without one, the first one when it's written several times
    /// </summary>
    public AttributeSyntax GraphPriority { get; }

    /// <summary>
    /// The state the behaviour starts in: the one [StartFrom] names, the first without it; null when it has no states or names one
    /// it doesn't have
    /// </summary>
    public StateSyntax StartState { get; }

    /// <summary>
    /// The states in their order, the order the game numbers them in; two of a name are both there
    /// </summary>
    public IReadOnlyList<StateSyntax> States { get; }

    /// <summary>
    /// The control packets in the order they're declared
    /// </summary>
    public IReadOnlyList<ControlPacketSyntax> ControlPackets { get; }

    /// <summary>
    /// The consts in the order they're declared
    /// </summary>
    public IReadOnlyList<ConstSyntax> Consts { get; }

    /// <summary>
    /// The starter with its assigners, null when the behaviour has none
    /// </summary>
    public StarterSyntax Starter { get; }

    /// <summary>
    /// The first state of the name, null when there's none
    /// </summary>
    public StateSyntax FindState(string name)
    {
        foreach (var state in States)
        {
            if (state.Name == name)
            {
                return state;
            }
        }

        return null;
    }

    /// <summary>
    /// The first const of the name, null when there's none
    /// </summary>
    public ConstSyntax FindConst(string name)
    {
        foreach (var constant in Consts)
        {
            if (constant.Name == name)
            {
                return constant;
            }
        }

        return null;
    }

    /// <summary>
    /// The first control packet of the name, null when there's none
    /// </summary>
    public ControlPacketSyntax FindPacket(string name)
    {
        foreach (var packet in ControlPackets)
        {
            if (packet.Name == name)
            {
                return packet;
            }
        }

        return null;
    }

    /// <summary>
    /// The behaviour's name and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"behaviour {Name} {Span}";
    }
}
