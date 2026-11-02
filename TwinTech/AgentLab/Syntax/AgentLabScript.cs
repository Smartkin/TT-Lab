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

    private AgentLabScript(string text, int[] lineStarts, AgentLabSyntaxError error, BehaviourSyntax behaviour, IReadOnlyList<CommentSyntax> comments,
        IReadOnlyList<AgentLabReferenceSite> references, string actionDefinitionsFile)
    {
        Text = text;
        _lineStarts = lineStarts;
        Error = error;
        Behaviour = behaviour;
        Comments = comments;
        References = references;
        ActionDefinitionsFile = actionDefinitionsFile;
        NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        IndentUnit = WorkOutIndentUnit();
    }

    /// <summary>
    /// Reads the script, never throwing: a script that doesn't parse has its <see cref="Error"/>, no <see cref="Behaviour"/> and no
    /// <see cref="References"/>. Null reads as an empty script. With definitions the values that refer to something are read as the
    /// compiler binds them (<see cref="AgentLabReferences.Find(string, string, bool)"/>): a command's argument, a packed argument's
    /// field and a condition's parameter that refer to an object, a collision surface or a particle system are a
    /// <see cref="ArgumentKind.Reference"/>; without them a name there is a <see cref="ArgumentKind.Const"/>, a string a
    /// <see cref="ArgumentKind.String"/> and a number a <see cref="ArgumentKind.Number"/>. States' child behaviours are references
    /// either way
    /// </summary>
    /// <param name="text">AgentLab code</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions, null to read the script without
    /// them; definitions that don't read are none</param>
    public static AgentLabScript Parse(string text, string actionDefinitionsFile = null)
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
        IReadOnlyList<AgentLabReferenceSite> references = Array.Empty<AgentLabReferenceSite>();
        // Kept whether the script parses or not, so its text read again with them once it's fixed is bound
        var definitions = AgentLabDefinitionTables.TryOf(actionDefinitionsFile);
        BehaviourSyntax behaviour = null;
        try
        {
            // One lexing for both: the parser took the lexer's tokens, the lexer kept their trivia, and it reads what's left of the text
            // when the parse stopped at an error
            var tokens = lexer.ToTokenList();
            comments = SyntaxModelBuilder.Comments(tokens);
            Dictionary<ReferenceNode, AgentLabReferenceSite> sites = null;
            if (failure == null && tree != null)
            {
                if (definitions != null)
                {
                    AgentLabReferenceBinder.Bind(tree, definitions);
                }

                var found = AgentLabReferences.SitesOf(tree, definitions);
                sites = new Dictionary<ReferenceNode, AgentLabReferenceSite>(found.Count);
                var list = new AgentLabReferenceSite[found.Count];
                for (var i = 0; i < list.Length; i++)
                {
                    sites[found[i].Node] = found[i].Site;
                    list[i] = found[i].Site;
                }

                references = list.Length == 0 ? Array.Empty<AgentLabReferenceSite>() : Array.AsReadOnly(list);
            }

            if (failure == null && tree is BehaviourNode node)
            {
                behaviour = new SyntaxModelBuilder(text, tokens, comments, sites).Behaviour(node);
            }
        }
        catch (Exception e)
        {
            failure ??= e;
            behaviour = null;
            references = Array.Empty<AgentLabReferenceSite>();
        }

        return new AgentLabScript(text, lineStarts, failure == null ? null : ErrorOf(failure, text, lineStarts), behaviour, comments, references,
            definitions == null ? null : actionDefinitionsFile);
    }

    /// <summary>
    /// The text the script was read from
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Where and why the script stopped parsing, null when it parsed: the error the compiler's checks give
    /// (<see cref="AgentLabCompiler.Diagnose(string, string, Resolvers.Interfaces.Compiler.IReferenceResolver)"/>'s <see cref="AgentLabDiagnostics.SyntaxError"/>)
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
    /// Every reference the script writes, in its order: the states' child behaviours and, read with definitions, the objects, collision
    /// surfaces and particle systems its commands, packed arguments' fields and conditions refer to (of a library and a list of commands
    /// too), what <see cref="AgentLabReferences.Find(string, string, bool)"/> finds; none for a script that doesn't parse
    /// </summary>
    public IReadOnlyList<AgentLabReferenceSite> References { get; }

    /// <summary>
    /// The definitions the script was read with, null for none (none given, or ones that don't read). A script that doesn't parse has
    /// them too, so its text read again with them once it's fixed is bound, and so is what an edit (<see cref="BehaviourEdits"/>) makes
    /// of a script read with them
    /// </summary>
    public string ActionDefinitionsFile { get; }

    /// <summary>
    /// The script's end of line: \r\n when it has one, \n otherwise
    /// </summary>
    public string NewLine { get; }

    /// <summary>
    /// What the script indents a level with: the indent a line has past the line it's nested in, measured first where edits nest. That's
    /// the first body (in the script's order) starting its own line past its state's line, of a state starting its own line (its
    /// attributes included); without one, the behaviour's first state (with no state, its first starter, const or packet) starting its
    /// own line past the line of the behaviour's name. A line is only past another when its indent goes on from the other's (starts with
    /// it and is longer); the decompiler's 3 spaces when no line is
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

    // The error a parse of the text threw, told the way the compiler's checks tell it (AgentLabCompiler's parse and Diagnose): a
    // character no token is made of named, the place AgentLabDiagnostic.Of gives; one of only a line and column gets the place they
    // name, one of none (no syntax error, a bug) the text's start
    internal static AgentLabSyntaxError ErrorOf(Exception exception, string text, int[] lineStarts)
    {
        if (exception is AgentLabSyntaxException syntax && AgentLabLexer.IsUnknownCharacterAt(text, syntax.Offset))
        {
            exception = AgentLabLexer.UnknownCharacterError(text, syntax);
        }

        var diagnostic = AgentLabDiagnostic.Of(exception);
        if (diagnostic.Offset >= 0)
        {
            return new AgentLabSyntaxError(diagnostic.Message, diagnostic.Line, diagnostic.Column, diagnostic.Offset, diagnostic.Length);
        }

        var offset = diagnostic.Line > 0 ? OffsetOf(text, lineStarts, diagnostic.Line, Math.Max(diagnostic.Column, 1)) : 0;
        var (line, column) = PositionOf(lineStarts, offset);
        return new AgentLabSyntaxError(diagnostic.Message, line, column, offset, 0);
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

        // A state's bodies first, where edits nest: a top level indented otherwise than the levels under it (5 spaces over 4 in the new
        // graph template) doesn't spill into them
        foreach (var state in Behaviour.States)
        {
            if (!StartsLine(state.Span.Start))
            {
                continue;
            }

            var stateLine = LineIndex(_lineStarts, state.Span.Start);
            foreach (var body in state.Bodies)
            {
                if (IndentPast(stateLine, body.Span.Start) is { } unit)
                {
                    return unit;
                }
            }
        }

        var member = Behaviour.States.Count > 0 ? Behaviour.States[0].Span.Start : FirstOtherMember();
        return member >= 0 && IndentPast(LineIndex(_lineStarts, Behaviour.NameSpan.Start), member) is { } memberUnit ? memberUnit : DefaultIndentUnit;
    }

    // The indent of the line an element starts past the indent of a line before it, null when the element doesn't start its line or
    // its line's indent doesn't go on from the other's
    private string IndentPast(int outerLine, int inner)
    {
        var innerLine = LineIndex(_lineStarts, inner);
        if (innerLine <= outerLine || !StartsLine(inner))
        {
            return null;
        }

        var innerIndent = IndentOf(innerLine);
        var outerIndent = IndentOf(outerLine);
        return innerIndent.Length > outerIndent.Length && innerIndent.StartsWith(outerIndent, StringComparison.Ordinal) ? innerIndent[outerIndent.Length..] : null;
    }

    // Whether only whitespace is before a place on its line
    private bool StartsLine(int offset)
    {
        var line = LineIndex(_lineStarts, offset);
        return _lineStarts[line] + IndentOf(line).Length == offset;
    }

    // Where the behaviour's first const, starter or packet starts, -1 for a behaviour of none
    private int FirstOtherMember()
    {
        var first = int.MaxValue;
        if (Behaviour.Starter is { } starter)
        {
            first = starter.Span.Start;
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
