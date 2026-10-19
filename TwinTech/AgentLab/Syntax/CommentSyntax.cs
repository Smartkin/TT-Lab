namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A // comment of a script
/// </summary>
public sealed class CommentSyntax
{
    internal CommentSyntax(TextSpan span, string text, bool isTrailing)
    {
        Span = span;
        Text = text;
        IsTrailing = isTrailing;
    }

    /// <summary>
    /// The comment's characters, from its // to the end of its line, the end of line left out
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The comment as it's written, its // included
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Whether the comment follows something else on its line, otherwise it stands on a line of its own
    /// </summary>
    public bool IsTrailing { get; }

    /// <summary>
    /// The comment and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Text} {Span}{(IsTrailing ? " trailing" : "")}";
    }
}
