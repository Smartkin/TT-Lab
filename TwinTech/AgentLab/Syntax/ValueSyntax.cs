namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A value of a body: its threshold, window, weight or restart
/// </summary>
public sealed class ValueSyntax
{
    internal ValueSyntax(string text, TextSpan valueSpan, TextSpan? statementSpan)
    {
        Text = text;
        ValueSpan = valueSpan;
        StatementSpan = statementSpan;
    }

    /// <summary>
    /// The value as it's written (-0.0, 0x3F800000, (0.25), true), the parentheses it's written in included
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Where the value is
    /// </summary>
    public TextSpan ValueSpan { get; }

    /// <summary>
    /// The statement it's written in (threshold = 1;) through its ;, null for an if's threshold, which its head has
    /// </summary>
    public TextSpan? StatementSpan { get; }

    /// <summary>
    /// Whether the value is written in the body's head, an if's threshold
    /// </summary>
    public bool InHead => StatementSpan == null;

    /// <summary>
    /// The value and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Text} {ValueSpan}{(InHead ? " in the head" : "")}";
    }
}
