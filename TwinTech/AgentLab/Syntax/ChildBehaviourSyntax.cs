namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// The behaviour a state runs as its child, written in the state's parentheses: a name, or a string for what only the resolver
/// understands (a URI, an index)
/// </summary>
public sealed class ChildBehaviourSyntax
{
    internal ChildBehaviourSyntax(string reference, bool isName, TextSpan span, TextSpan? parenSpan)
    {
        Reference = reference;
        IsName = isName;
        Span = span;
        ParenSpan = parenSpan;
    }

    /// <summary>
    /// The name, or the string without its quotes; null when the parentheses are empty
    /// </summary>
    public string Reference { get; }

    /// <summary>
    /// Whether it's written bare (a name, or a number), not as a string
    /// </summary>
    public bool IsName { get; }

    /// <summary>
    /// The reference, a string's quotes included; an empty span where it would be written when there's none
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The state's parentheses and what's between them, null for a reference parsed on its own (a fragment)
    /// </summary>
    public TextSpan? ParenSpan { get; }

    /// <summary>
    /// The reference and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return Reference == null ? $"none {Span}" : $"{(IsName ? Reference : $"\"{Reference}\"")} {Span}";
    }
}
