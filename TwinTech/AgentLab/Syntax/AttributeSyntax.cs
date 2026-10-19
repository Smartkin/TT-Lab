namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// Which attribute an <see cref="AttributeSyntax"/> is
/// </summary>
public enum AttributeKind
{
    /// <summary>
    /// [StartFrom(state)], the state a behaviour starts in
    /// </summary>
    StartFrom,

    /// <summary>
    /// [Priority(n)], a behaviour's priority, its starter's when it has one
    /// </summary>
    Priority,

    /// <summary>
    /// [GraphPriority(n)], the priority of a behaviour with a starter of its own
    /// </summary>
    GraphPriority,

    /// <summary>
    /// [ControlPacket(packet)], the packet moving the object while a state lasts
    /// </summary>
    ControlPacket,

    /// <summary>
    /// [UseObjectSlot(slot)], the object's behaviour slot a state runs as its child
    /// </summary>
    UseObjectSlot,

    /// <summary>
    /// [Interrupting], a state's conditions evaluated while its child behaviour runs
    /// </summary>
    Interrupting,

    /// <summary>
    /// [SkipFirstBody], a state's first body run only when its control packet or child behaviour finishes
    /// </summary>
    SkipFirstBody,

    /// <summary>
    /// [GlobalIndex(n)], a library's place in the game's table
    /// </summary>
    GlobalIndex,

    /// <summary>
    /// [InstanceType(type)], the kind of instance a library is for
    /// </summary>
    InstanceType
}

/// <summary>
/// An attribute written before a behaviour, a library or a state
/// </summary>
public sealed class AttributeSyntax
{
    internal AttributeSyntax(AttributeKind kind, TextSpan span, string value, TextSpan? valueSpan)
    {
        Kind = kind;
        Span = span;
        Value = value;
        ValueSpan = valueSpan;
    }

    /// <summary>
    /// Which attribute it is
    /// </summary>
    public AttributeKind Kind { get; }

    /// <summary>
    /// The attribute, its brackets included
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// What's in its parentheses as it's written (a state's or packet's name, a slot's name, a number), null for an attribute without
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Where <see cref="Value"/> is, null for an attribute without one
    /// </summary>
    public TextSpan? ValueSpan { get; }

    /// <summary>
    /// The attribute and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return Value == null ? $"[{Kind}] {Span}" : $"[{Kind}({Value})] {Span}";
    }
}
