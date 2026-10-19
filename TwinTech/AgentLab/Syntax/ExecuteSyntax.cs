namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A body's <c>execute State;</c>, the state it goes to
/// </summary>
public sealed class ExecuteSyntax
{
    internal ExecuteSyntax(string target, TextSpan targetSpan, TextSpan span)
    {
        Target = target;
        TargetSpan = targetSpan;
        Span = span;
    }

    /// <summary>
    /// The name of the state it goes to
    /// </summary>
    public string Target { get; }

    /// <summary>
    /// Where the state's name is
    /// </summary>
    public TextSpan TargetSpan { get; }

    /// <summary>
    /// The statement, through its ;
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The target and where the statement is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"execute {Target} {Span}";
    }
}
