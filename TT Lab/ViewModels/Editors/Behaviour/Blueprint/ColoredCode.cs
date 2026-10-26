using System;
using System.Collections.Generic;
using System.Text;
using Twinsanity.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// What a token of a blueprint's code line is shown as
public enum CodeColor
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

// A run of a line as shown, Start where it is in the code it was made of (the whitespace and comments a space shows are at their start)
public readonly record struct CodeRun(string Text, CodeColor Color, int Start = 0);

/// <summary>
/// A line of AgentLab code coloured by its tokens, what a card's body heads and command lines show: the whitespace, ends of lines and
/// comments between tokens a space each, so a command written over lines shows on one
/// </summary>
public sealed class ColoredCode : IEquatable<ColoredCode>
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "if", "else", "completion", "execute", "true", "false", "none", "any", "window", "weight", "threshold", "restart"
    };

    private ColoredCode(string text, IReadOnlyList<CodeRun> runs)
    {
        Text = text;
        Runs = runs;
    }

    public static ColoredCode Empty { get; } = new(string.Empty, []);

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
                runs.Add(new CodeRun(" ", CodeColor.Plain, list[i - 1].End));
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

        return new ColoredCode(text.ToString(), runs);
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

    public bool Equals(ColoredCode? other) => other != null && other.Text == Text;

    public override bool Equals(object? obj) => obj is ColoredCode other && Equals(other);

    public override int GetHashCode() => Text.GetHashCode();

    public override string ToString() => Text;
}

/// <summary>
/// A tooltip's text worked out once it's first shown: a card's hover hints ask AgentLabCompletion about the whole script, too much for
/// every line of every card while the canvas fills
/// </summary>
public sealed class LazyTip
{
    private readonly Func<string> _make;
    private string? _text;

    public LazyTip(Func<string> make)
    {
        _make = make;
    }

    public override string ToString() => _text ??= _make();
}
