using System;
using System.Collections.Generic;
using Twinsanity.AgentLab.Syntax;

namespace Twinsanity.AgentLab;

/// <summary>
/// What a diagnostic means for its script
/// </summary>
public enum AgentLabDiagnosticSeverity
{
    /// <summary>
    /// The script doesn't compile
    /// </summary>
    Error,
    /// <summary>
    /// The script compiles, but to something else than it says
    /// </summary>
    Warning
}

/// <summary>
/// An error or a warning about a script, with the place in the script it's about
/// </summary>
public sealed class AgentLabDiagnostic
{
    /// <summary>
    /// A diagnostic about the characters from <paramref name="offset"/> on, <paramref name="length"/> of them, which start at the
    /// line and column given; an offset of -1 for one whose place is only its line and column, or none (line 0)
    /// </summary>
    public AgentLabDiagnostic(AgentLabDiagnosticSeverity severity, string message, int line, int column, int offset = -1, int length = 0)
    {
        Severity = severity;
        Message = message ?? throw new ArgumentNullException(nameof(message));
        Line = line;
        Column = column;
        Offset = offset < 0 ? -1 : offset;
        Length = offset < 0 ? 0 : length;
    }

    /// <summary>
    /// Whether the script doesn't compile or only compiles to something else than it says
    /// </summary>
    public AgentLabDiagnosticSeverity Severity { get; }

    /// <summary>
    /// What's wrong, without the place
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// Line where the diagnostic's text starts, starting from 1. 0 when it's about no place in the script (the definitions it's checked with)
    /// </summary>
    public int Line { get; }

    /// <summary>
    /// Column where the diagnostic's text starts, starting from 1. 0 when it's about no place in the script
    /// </summary>
    public int Column { get; }

    /// <summary>
    /// Where the diagnostic's text starts in the script, counted in characters from 0; -1 when only its line and column are known
    /// </summary>
    public int Offset { get; }

    /// <summary>
    /// How many characters of the script the diagnostic is about, 0 when only its line and column are known
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// The characters of the script the diagnostic is about, null when only its line and column are known
    /// </summary>
    public TextSpan? Span => Offset < 0 ? null : new TextSpan(Offset, Length);

    /// <summary>
    /// The message with the place in front of it, the way <see cref="AgentLabSyntaxException"/> writes it
    /// </summary>
    public override string ToString()
    {
        return Line > 0 ? $"({Line}:{Column}) {Message}" : Message;
    }

    // An error thrown checking a script, at the place it has
    internal static AgentLabDiagnostic Of(Exception exception, AgentLabDiagnosticSeverity severity = AgentLabDiagnosticSeverity.Error)
    {
        return exception is AgentLabSyntaxException syntax
            ? new AgentLabDiagnostic(severity, syntax.Message, syntax.Line, syntax.Column, syntax.Offset, syntax.Length)
            : new AgentLabDiagnostic(severity, exception.Message, 0, 0);
    }

    internal static AgentLabDiagnostic Warning(string message, AgentLabToken first, AgentLabToken last)
    {
        return Of(new AgentLabSyntaxException(message, first, last), AgentLabDiagnosticSeverity.Warning);
    }
}

/// <summary>
/// Everything a check found wrong with a script: the syntax error its parse stopped at, or every error and warning of what it says
/// </summary>
public sealed class AgentLabDiagnostics
{
    private static readonly AgentLabDiagnostic[] None = Array.Empty<AgentLabDiagnostic>();

    internal AgentLabDiagnostics(AgentLabDiagnostic syntaxError, IReadOnlyList<AgentLabDiagnostic> found)
    {
        SyntaxError = syntaxError;
        if (found == null || found.Count == 0)
        {
            Errors = None;
            Warnings = None;
            return;
        }

        var errors = new List<AgentLabDiagnostic>();
        var warnings = new List<AgentLabDiagnostic>();
        foreach (var diagnostic in found)
        {
            (diagnostic.Severity == AgentLabDiagnosticSeverity.Error ? errors : warnings).Add(diagnostic);
        }

        Errors = errors;
        Warnings = warnings;
    }

    /// <summary>
    /// The error the script's parse stopped at, null when it parsed; nothing else is checked of a script that doesn't parse
    /// </summary>
    public AgentLabDiagnostic SyntaxError { get; }

    /// <summary>
    /// Every error of a script that parsed, in the order the checks find them, the one <see cref="AgentLabCompiler.Check"/> gives first:
    /// the behaviour's name, its consts (their names, then their values in the order they're worked out), its packets, its states' heads,
    /// each state's bodies and attributes, the starter and the behaviour's attributes. One per statement at most (a const, a command, a
    /// body's condition or value, an execute, an attribute, a packet's or starter's line), and none where what has an error of its own
    /// gets used (a const whose value has one, a const, state or packet named like something there was already)
    /// </summary>
    public IReadOnlyList<AgentLabDiagnostic> Errors { get; }

    /// <summary>
    /// Every warning of a script that parsed, in the order the checks find them: what the script says that compiles to something else
    /// </summary>
    public IReadOnlyList<AgentLabDiagnostic> Warnings { get; }

    /// <summary>
    /// Whether the script doesn't compile: it doesn't parse or has an error
    /// </summary>
    public bool HasErrors => SyntaxError != null || Errors.Count > 0;

    /// <summary>
    /// The first error, the syntax error when there's one: what <see cref="AgentLabCompiler.Check"/> tells. Null without errors
    /// </summary>
    public AgentLabDiagnostic FirstError => SyntaxError ?? (Errors.Count > 0 ? Errors[0] : null);
}
