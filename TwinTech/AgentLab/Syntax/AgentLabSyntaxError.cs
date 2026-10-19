namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// Where a script or fragment stopped parsing and why
/// </summary>
public sealed class AgentLabSyntaxError
{
    internal AgentLabSyntaxError(string message, int line, int column, int offset, int length)
    {
        Message = message;
        Line = line;
        Column = column;
        Offset = offset;
        Length = length;
    }

    /// <summary>
    /// What's wrong
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// The line of the error, counted from 1
    /// </summary>
    public int Line { get; }

    /// <summary>
    /// The column of the error, counted from 1
    /// </summary>
    public int Column { get; }

    /// <summary>
    /// Where the error's text starts, counted in characters from 0
    /// </summary>
    public int Offset { get; }

    /// <summary>
    /// How many characters the error is about: the token the parse stopped at, 0 at the end of the text
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// The characters the error is about
    /// </summary>
    public TextSpan Span => new(Offset, Length);

    /// <summary>
    /// The message with the error's line and column in front of it, like the exception's
    /// </summary>
    public override string ToString()
    {
        return $"({Line}:{Column}) {Message}";
    }
}
