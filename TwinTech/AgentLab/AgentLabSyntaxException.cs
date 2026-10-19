using System;
using Twinsanity.AgentLab.Syntax;

namespace Twinsanity.AgentLab;

/// <summary>
/// Error in an AgentLab script with the place in the script where it happened
/// </summary>
public class AgentLabSyntaxException : Exception
{
    /// <summary>
    /// Line where the error happened, starting from 1
    /// </summary>
    public int Line { get; }

    /// <summary>
    /// Column where the error happened, starting from 1
    /// </summary>
    public int Column { get; }

    /// <summary>
    /// Where the error's text starts in the script, counted in characters from 0; -1 when only its line and column are known
    /// </summary>
    public int Offset { get; }

    /// <summary>
    /// How many characters of the script the error is about, 0 when only its line and column are known
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// The characters of the script the error is about, null when only its line and column are known
    /// </summary>
    public TextSpan? Span => Offset < 0 ? null : new TextSpan(Offset, Length);

    /// <summary>
    /// Creates the error at the place in the script
    /// </summary>
    public AgentLabSyntaxException(string message, int line, int column, Exception innerException = null) : base(message, innerException)
    {
        Line = line;
        Column = column;
        Offset = -1;
    }

    /// <summary>
    /// Creates the error about the token
    /// </summary>
    public AgentLabSyntaxException(string message, AgentLabToken token, Exception innerException = null) : this(message, token, token, innerException)
    {
    }

    /// <summary>
    /// Creates the error about the tokens from <paramref name="first"/> to <paramref name="last"/>
    /// </summary>
    public AgentLabSyntaxException(string message, AgentLabToken first, AgentLabToken last, Exception innerException = null) : base(message, innerException)
    {
        Line = first.Line;
        Column = first.Column;
        // Tokens that don't come from a script have no place in it
        Offset = first.Line > 0 ? first.Start : -1;
        Length = first.Line > 0 ? Math.Max(last.End, first.End) - first.Start : 0;
    }

    /// <summary>
    /// Message with the error's position in front of it
    /// </summary>
    public override string ToString()
    {
        return $"({Line}:{Column}) {Message}";
    }
}
