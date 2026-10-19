using System;
using System.Collections.Generic;
using Twinsanity.AgentLab.AbstractSyntaxTree;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// An AgentLab script read into what it's written as: a behaviour's states, bodies, commands and control packets with where each is
/// in the text, the script's comments, and the error its parse stopped at. It never changes, so it can be handed to any thread
/// </summary>
public sealed class AgentLabScript
{
    // The decompiler's
    private const string DefaultIndentUnit = "   ";

    // Where every line starts: lines start after every \n, a \r on its own takes a column like the lexer's
    private readonly int[] _lineStarts;

    private AgentLabScript(string text, int[] lineStarts, AgentLabSyntaxError error, BehaviourSyntax behaviour, IReadOnlyList<CommentSyntax> comments)
    {
        Text = text;
        _lineStarts = lineStarts;
        Error = error;
        Behaviour = behaviour;
        Comments = comments;
        NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        IndentUnit = WorkOutIndentUnit();
    }

    /// <summary>
    /// Reads the script, never throwing: a script that doesn't parse has its <see cref="Error"/> and no <see cref="Behaviour"/>.
    /// Null reads as an empty script
    /// </summary>
    public static AgentLabScript Parse(string text)
    {
        text ??= string.Empty;
        var lineStarts = LineStarts(text);
        var lexer = new AgentLabLexer(text, true);
        IAgentLabTreeNode tree = null;
        Exception failure = null;
        try
        {
            tree = new AgentLabParser(lexer).Parse();
        }
        catch (Exception e)
        {
            failure = e;
        }

        IReadOnlyList<CommentSyntax> comments = Array.Empty<CommentSyntax>();
        BehaviourSyntax behaviour = null;
        try
        {
            // One lexing for both: the parser took the lexer's tokens, the lexer kept their trivia, and it reads what's left of the text
            // when the parse stopped at an error
            var tokens = lexer.ToTokenList();
            comments = SyntaxModelBuilder.Comments(tokens);
            if (failure == null && tree is BehaviourNode node)
            {
                behaviour = new SyntaxModelBuilder(text, tokens, comments).Behaviour(node);
            }
        }
        catch (Exception e)
        {
            failure ??= e;
            behaviour = null;
        }

        return new AgentLabScript(text, lineStarts, failure == null ? null : ErrorOf(failure, text, lineStarts), behaviour, comments);
    }

    /// <summary>
    /// The text the script was read from
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Where and why the script stopped parsing, null when it parsed
    /// </summary>
    public AgentLabSyntaxError Error { get; }

    /// <summary>
    /// The behaviour graph the script is, null for a script of something else (a library, a list of commands, definitions) and for one
    /// that doesn't parse
    /// </summary>
    public BehaviourSyntax Behaviour { get; }

    /// <summary>
    /// Every comment of the script in its order, also of one that doesn't parse
    /// </summary>
    public IReadOnlyList<CommentSyntax> Comments { get; }

    /// <summary>
    /// The script's end of line: \r\n when it has one, \n otherwise
    /// </summary>
    public string NewLine { get; }

    /// <summary>
    /// What the script indents a level with: the indent of the line its behaviour's first state starts on (its first member of another
    /// kind without states) past the indent of the behaviour's line; the decompiler's 3 spaces when there's no such line
    /// </summary>
    public string IndentUnit { get; }

    /// <summary>
    /// The state, body and command at a place of the text, each null where there's none (a command needs its body, a body its state).
    /// An element is at a place when its span has the character there, or failing that when it ends there: a caret right after it
    /// </summary>
    public (StateSyntax State, BodySyntax Body, CommandSyntax Command) ElementAt(int offset)
    {
        var state = Behaviour == null ? null : At(Behaviour.States, offset, element => element.Span);
        if (state == null)
        {
            return default;
        }

        var body = At(state.Bodies, offset, element => element.Span);
        if (body == null)
        {
            return (state, null, null);
        }

        return (state, body, At(body.Commands, offset, element => element.Span));
    }

    /// <summary>
    /// Where a line and column of the text are, both counted from 1 like the lexer's and errors' (lines start after every \n). A
    /// column past its line's end is the line's end, a line past the text's end the text's end
    /// </summary>
    public int OffsetOf(int line, int column)
    {
        if (line < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(line), line, "Lines are counted from 1");
        }

        if (column < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(column), column, "Columns are counted from 1");
        }

        return OffsetOf(Text, _lineStarts, line, column);
    }

    /// <summary>
    /// The line and column of a place of the text, both counted from 1 like the lexer's (a place past the text is its end)
    /// </summary>
    public (int Line, int Column) PositionOf(int offset)
    {
        return PositionOf(_lineStarts, Math.Clamp(offset, 0, Text.Length));
    }

    internal static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = text.IndexOf('\n'); i >= 0; i = text.IndexOf('\n', i + 1))
        {
            starts.Add(i + 1);
        }

        return starts.ToArray();
    }

    internal static int OffsetOf(string text, int[] lineStarts, int line, int column)
    {
        if (line > lineStarts.Length)
        {
            return text.Length;
        }

        var start = lineStarts[line - 1];
        // The line's end, its \n or \r\n left out
        var end = line < lineStarts.Length ? lineStarts[line] - 1 : text.Length;
        if (end > start && end < text.Length && text[end - 1] == '\r')
        {
            end--;
        }

        return start + Math.Min(column - 1, end - start);
    }

    internal static (int Line, int Column) PositionOf(int[] lineStarts, int offset)
    {
        var line = LineIndex(lineStarts, offset);
        return (line + 1, offset - lineStarts[line] + 1);
    }

    // The index of the line a place is on
    private static int LineIndex(int[] lineStarts, int offset)
    {
        var index = Array.BinarySearch(lineStarts, offset);
        return index >= 0 ? index : ~index - 1;
    }

    // An exception of the parser has its token's place, one of a line and column (or none) gets the place they name
    internal static AgentLabSyntaxError ErrorOf(Exception exception, string text, int[] lineStarts)
    {
        if (exception is not AgentLabSyntaxException syntax)
        {
            return new AgentLabSyntaxError(exception.Message, 1, 1, 0, 0);
        }

        if (syntax.Offset >= 0)
        {
            return new AgentLabSyntaxError(syntax.Message, syntax.Line, syntax.Column, syntax.Offset, syntax.Length);
        }

        var offset = syntax.Line > 0 ? OffsetOf(text, lineStarts, syntax.Line, Math.Max(syntax.Column, 1)) : 0;
        var (line, column) = PositionOf(lineStarts, offset);
        return new AgentLabSyntaxError(syntax.Message, line, column, offset, 0);
    }

    private static T At<T>(IReadOnlyList<T> elements, int offset, Func<T, TextSpan> spanOf) where T : class
    {
        T endingThere = null;
        foreach (var element in elements)
        {
            var span = spanOf(element);
            if (span.Contains(offset))
            {
                return element;
            }

            if (span.End == offset)
            {
                endingThere = element;
            }
        }

        return endingThere;
    }

    private string WorkOutIndentUnit()
    {
        if (Behaviour == null)
        {
            return DefaultIndentUnit;
        }

        var member = Behaviour.States.Count > 0 ? Behaviour.States[0].Span.Start : FirstOtherMember();
        if (member < 0)
        {
            return DefaultIndentUnit;
        }

        var memberLine = LineIndex(_lineStarts, member);
        var behaviourLine = LineIndex(_lineStarts, Behaviour.NameSpan.Start);
        var memberIndent = IndentOf(memberLine);
        var behaviourIndent = IndentOf(behaviourLine);
        // Only a member that starts its line indents it
        if (memberLine == behaviourLine || _lineStarts[memberLine] + memberIndent.Length != member || memberIndent.Length <= behaviourIndent.Length
            || !memberIndent.StartsWith(behaviourIndent, StringComparison.Ordinal))
        {
            return DefaultIndentUnit;
        }

        return memberIndent[behaviourIndent.Length..];
    }

    // Where the behaviour's first const, starter or packet starts, -1 for a behaviour of none
    private int FirstOtherMember()
    {
        var first = int.MaxValue;
        if (Behaviour.Starter is { } starter)
        {
            first = starter.Start;
        }

        if (Behaviour.Consts.Count > 0)
        {
            first = Math.Min(first, Behaviour.Consts[0].Span.Start);
        }

        if (Behaviour.ControlPackets.Count > 0)
        {
            first = Math.Min(first, Behaviour.ControlPackets[0].Span.Start);
        }

        return first == int.MaxValue ? -1 : first;
    }

    // The whitespace the line starts with, its end of line left out
    private string IndentOf(int line)
    {
        var start = _lineStarts[line];
        var end = start;
        while (end < Text.Length && Text[end] != '\n' && Text[end] != '\r' && char.IsWhiteSpace(Text[end]))
        {
            end++;
        }

        return Text[start..end];
    }
}
