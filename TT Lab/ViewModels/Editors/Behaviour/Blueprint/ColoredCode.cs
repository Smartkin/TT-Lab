using System;
using System.Collections.Generic;
using System.Text;
using Twinsanity.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// What a token of a blueprint's code line is shown as
internal enum CodeColor
{
    Plain,
    Keyword,
    Function,
    Number,
    String,
    Name,
    Field,
    Error
}

// A run of a line as shown, Start where it is in the code it was made of: a token's, or for a space shown in the place of what's between two
// tokens (whitespace, ends of lines, comments) the end of the first
internal readonly record struct CodeRun(string Text, CodeColor Color, int Start = 0, bool IsSpace = false);

/// <summary>
/// A line of AgentLab code coloured by its tokens, what a card's body heads and command lines show: the whitespace, ends of lines and
/// comments between tokens a space each, so a command written over lines shows on one. A slice of a line (<see cref="Slice"/>) is the code
/// it shows
/// </summary>
internal sealed class ColoredCode : IEquatable<ColoredCode>
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "if", "else", "completion", "execute", "true", "false", "none", "any", "window", "weight", "threshold", "restart"
    };

    private ColoredCode(string source, string text, IReadOnlyList<CodeRun> runs)
    {
        Source = source;
        Text = text;
        Runs = runs;
    }

    public static ColoredCode Empty { get; } = new(string.Empty, string.Empty, []);

    // The code the line is made of, which its runs' places are in
    public string Source { get; }

    // The line as shown
    public string Text { get; }

    public IReadOnlyList<CodeRun> Runs { get; }

    public static ColoredCode Of(string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return Empty;
        }

        var tokens = AgentLabLexer.Tokenize(code);
        var list = tokens.Tokens;
        var runs = new List<CodeRun>(list.Count * 2);
        var text = new StringBuilder(code.Length);
        var braces = 0;
        for (var i = 0; i < list.Count; i++)
        {
            var token = list[i];
            if (token.Type == AgentLabToken.TokenType.Eof)
            {
                break;
            }

            if (i > 0 && (tokens.LeadingTrivia(i).Length > 0 || tokens.TrailingTrivia(i - 1).Length > 0))
            {
                runs.Add(new CodeRun(" ", CodeColor.Plain, list[i - 1].End, true));
                text.Append(' ');
            }

            var word = tokens.GetText(token);
            switch (word)
            {
                case "{":
                    braces++;
                    break;
                case "}":
                    braces--;
                    break;
            }

            var color = ColorOf(token, word, i, list, tokens, braces);
            runs.Add(new CodeRun(word, color, token.Start));
            text.Append(word);
        }

        return new ColoredCode(code, text.ToString(), runs);
    }

    /// <summary>
    /// The token at a place of the line as it's shown: its run's index and where the place is in the code the line was made of; none on a space
    /// shown between tokens or past the line's end
    /// </summary>
    public (int Run, int Offset)? TokenAt(int shown)
    {
        var at = 0;
        for (var i = 0; i < Runs.Count; i++)
        {
            var run = Runs[i];
            if (shown >= at && shown < at + run.Text.Length)
            {
                return run.IsSpace ? null : (i, run.Start + shown - at);
            }

            at += run.Text.Length;
        }

        return null;
    }

    /// <summary>
    /// Where a place of the code the line was made of is shown: what's between two tokens is where the second starts
    /// </summary>
    public int ShownAt(int offset)
    {
        var at = 0;
        foreach (var run in Runs)
        {
            if (!run.IsSpace)
            {
                if (offset < run.Start)
                {
                    return at;
                }

                if (offset <= run.Start + run.Text.Length)
                {
                    return at + offset - run.Start;
                }
            }

            at += run.Text.Length;
        }

        return at;
    }

    /// <summary>
    /// The place in the code the line was made of of a place as it's shown: a space shown between tokens is the first token's end
    /// </summary>
    public int SourceAt(int shown)
    {
        var at = 0;
        foreach (var run in Runs)
        {
            if (shown < at + run.Text.Length)
            {
                return run.IsSpace ? run.Start : run.Start + Math.Max(0, shown - at);
            }

            at += run.Text.Length;
        }

        return Source.Length;
    }

    /// <summary>
    /// What the line shows from a place to another, its colours kept: what's shown around a part of a line edited in place
    /// </summary>
    public ColoredCode Slice(int start, int end)
    {
        var runs = new List<CodeRun>();
        var text = new StringBuilder();
        var at = 0;
        foreach (var run in Runs)
        {
            var from = Math.Max(start, at);
            var to = Math.Min(end, at + run.Text.Length);
            if (from < to)
            {
                var part = run.Text.Substring(from - at, to - from);
                runs.Add(run with { Text = part, Start = text.Length });
                text.Append(part);
            }

            at += run.Text.Length;
        }

        var shown = text.ToString();
        return runs.Count == 0 ? Empty : new ColoredCode(shown, shown, runs);
    }

    private static CodeColor ColorOf(AgentLabToken token, string word, int index, IReadOnlyList<AgentLabToken> list, AgentLabTokenList tokens, int braces)
    {
        switch (token.Type)
        {
            case AgentLabToken.TokenType.Integer:
            case AgentLabToken.TokenType.FloatingPoint:
                return CodeColor.Number;
            case AgentLabToken.TokenType.String:
                return CodeColor.String;
            case AgentLabToken.TokenType.Undefined:
                return CodeColor.Error;
        }

        if (word.Length == 0 || !(char.IsLetter(word[0]) || word[0] == '_'))
        {
            return CodeColor.Plain;
        }

        if (Keywords.Contains(word))
        {
            return CodeColor.Keyword;
        }

        var next = index + 1 < list.Count ? tokens.GetText(list[index + 1]) : string.Empty;
        if (index == 0 || next == "(")
        {
            return CodeColor.Function;
        }

        return braces > 0 && next == "=" ? CodeColor.Field : CodeColor.Name;
    }

    // By the code it's made of: the same line shown of other whitespace has its tokens elsewhere
    public bool Equals(ColoredCode? other) => other != null && other.Source == Source;

    public override bool Equals(object? obj) => obj is ColoredCode other && Equals(other);

    public override int GetHashCode() => Source.GetHashCode();

    public override string ToString() => Text;
}

/// <summary>
/// A tooltip's text worked out once it's first shown: a card's hover hints ask AgentLabCompletion about the whole script, too much for
/// every line of every card while the canvas fills
/// </summary>
internal sealed class LazyTip
{
    private readonly Func<string> _make;
    private string? _text;

    public LazyTip(Func<string> make)
    {
        _make = make;
    }

    public override string ToString() => _text ??= _make();
}
