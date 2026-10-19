using System.Collections.Generic;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A state of a behaviour: its attributes, its child behaviour and its bodies
/// </summary>
public sealed class StateSyntax
{
    internal StateSyntax(int index, string name, TextSpan nameSpan, TextSpan span, TextSpan headerSpan, TextSpan openBrace, TextSpan closeBrace,
        IReadOnlyList<AttributeSyntax> attributes, ChildBehaviourSyntax child, IReadOnlyList<BodySyntax> bodies, IReadOnlyList<CommentSyntax> leadingComments)
    {
        Index = index;
        Name = name;
        NameSpan = nameSpan;
        Span = span;
        HeaderSpan = headerSpan;
        OpenBrace = openBrace;
        CloseBrace = closeBrace;
        Attributes = attributes;
        Child = child;
        Bodies = bodies;
        LeadingComments = leadingComments;
        // The compiler takes the last of each
        foreach (var attribute in attributes)
        {
            switch (attribute.Kind)
            {
                case AttributeKind.UseObjectSlot:
                    ObjectSlot = attribute;
                    break;
                case AttributeKind.ControlPacket:
                    ControlPacket = attribute;
                    break;
                case AttributeKind.Interrupting:
                    Interrupting = attribute;
                    break;
                case AttributeKind.SkipFirstBody:
                    SkipFirstBody = attribute;
                    break;
            }
        }
    }

    /// <summary>
    /// The state's place among the behaviour's states, counted from 0: the index the game knows it by
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// The state's name, which another state of the behaviour can have too (an error the compiler gives)
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The state, from its first attribute to its closing brace
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// Its header, <c>state Name(child)</c>: from its state keyword to the parenthesis after its child, its brace left out
    /// </summary>
    public TextSpan HeaderSpan { get; }

    /// <summary>
    /// The brace opening the state's bodies
    /// </summary>
    public TextSpan OpenBrace { get; }

    /// <summary>
    /// The brace closing the state
    /// </summary>
    public TextSpan CloseBrace { get; }

    /// <summary>
    /// Every attribute written before the state, in their order
    /// </summary>
    public IReadOnlyList<AttributeSyntax> Attributes { get; }

    /// <summary>
    /// What's in the state's parentheses, the behaviour it runs as its child; a reference of none when they're empty
    /// </summary>
    public ChildBehaviourSyntax Child { get; }

    /// <summary>
    /// [UseObjectSlot(slot)]: the state runs the object's behaviour of the slot instead of its child. Null without one, the last one
    /// when it's written several times (the one the compiler takes)
    /// </summary>
    public AttributeSyntax ObjectSlot { get; }

    /// <summary>
    /// [ControlPacket(packet)], null without one, the last one when it's written several times (the one the compiler takes)
    /// </summary>
    public AttributeSyntax ControlPacket { get; }

    /// <summary>
    /// [Interrupting], null when the state isn't
    /// </summary>
    public AttributeSyntax Interrupting { get; }

    /// <summary>
    /// [SkipFirstBody], null when the state doesn't
    /// </summary>
    public AttributeSyntax SkipFirstBody { get; }

    /// <summary>
    /// The bodies in their order, none when the state ends the behaviour
    /// </summary>
    public IReadOnlyList<BodySyntax> Bodies { get; }

    /// <summary>
    /// The comments on the lines right above the state, each on a line of its own with no blank line between them and the state
    /// </summary>
    public IReadOnlyList<CommentSyntax> LeadingComments { get; }

    /// <summary>
    /// The state's name and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Index}: {Name} {Span}";
    }
}
