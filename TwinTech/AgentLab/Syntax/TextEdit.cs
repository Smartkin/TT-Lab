using System;
using System.Collections.Generic;
using System.Text;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A change of a text: the characters from <see cref="Start"/>, <see cref="Length"/> of them, replaced by <see cref="NewText"/>; an
/// insertion takes no characters
/// </summary>
public readonly struct TextEdit : IEquatable<TextEdit>
{
    /// <summary>
    /// The characters from <paramref name="start"/> on, <paramref name="length"/> of them, replaced by <paramref name="newText"/>
    /// </summary>
    public TextEdit(int start, int length, string newText)
    {
        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "An edit starts at 0 or after");
        }

        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, "An edit takes 0 characters or more");
        }

        Start = start;
        Length = length;
        NewText = newText ?? string.Empty;
    }

    /// <summary>
    /// Where the characters replaced start, counted from 0
    /// </summary>
    public int Start { get; }

    /// <summary>
    /// How many characters are replaced, 0 for an insertion
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// Where the text after the characters replaced starts
    /// </summary>
    public int End => Start + Length;

    /// <summary>
    /// The characters replaced
    /// </summary>
    public TextSpan Span => new(Start, Length);

    /// <summary>
    /// What takes their place, empty for a removal
    /// </summary>
    public string NewText { get; }

    /// <summary>
    /// The text with the edits made: they're ordered by where they start, none takes characters another one takes (an insertion where
    /// another edit ends or starts is fine; insertions at one place go in their order)
    /// </summary>
    /// <exception cref="ArgumentException">An edit is out of the text, out of order or takes characters another one takes</exception>
    public static string Apply(string text, IEnumerable<TextEdit> edits)
    {
        if (text == null)
        {
            throw new ArgumentNullException(nameof(text));
        }

        if (edits == null)
        {
            throw new ArgumentNullException(nameof(edits));
        }

        var result = new StringBuilder(text.Length);
        var position = 0;
        foreach (var edit in edits)
        {
            if (edit.Start < position)
            {
                throw new ArgumentException($"The edit {edit.Span} starts before the end of the one before it, {position}", nameof(edits));
            }

            if (edit.End > text.Length)
            {
                throw new ArgumentException($"The edit {edit.Span} goes past the text's end, {text.Length}", nameof(edits));
            }

            result.Append(text, position, edit.Start - position);
            result.Append(edit.NewText);
            position = edit.End;
        }

        result.Append(text, position, text.Length - position);
        return result.ToString();
    }

    /// <summary>
    /// Whether the edits replace the same characters with the same text
    /// </summary>
    public bool Equals(TextEdit other)
    {
        return Start == other.Start && Length == other.Length && NewText == other.NewText;
    }

    /// <summary>
    /// Whether the object is an edit replacing the same characters with the same text
    /// </summary>
    public override bool Equals(object obj)
    {
        return obj is TextEdit other && Equals(other);
    }

    /// <summary>
    /// The hash of the characters replaced and their replacement
    /// </summary>
    public override int GetHashCode()
    {
        return HashCode.Combine(Start, Length, NewText);
    }

    /// <summary>
    /// Whether the edits replace the same characters with the same text
    /// </summary>
    public static bool operator ==(TextEdit left, TextEdit right)
    {
        return left.Equals(right);
    }

    /// <summary>
    /// Whether the edits replace other characters or with other text
    /// </summary>
    public static bool operator !=(TextEdit left, TextEdit right)
    {
        return !left.Equals(right);
    }

    /// <summary>
    /// The characters replaced and their replacement, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Span} -> \"{NewText.Replace("\r", "\\r").Replace("\n", "\\n")}\"";
    }

    // The edit without what the characters it replaces and its text start and end with alike
    internal TextEdit Minimized(string text)
    {
        var old = text.AsSpan(Start, Length);
        var replacement = NewText;
        var prefix = 0;
        while (prefix < old.Length && prefix < replacement.Length && old[prefix] == replacement[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < old.Length - prefix && suffix < replacement.Length - prefix && old[old.Length - 1 - suffix] == replacement[replacement.Length - 1 - suffix])
        {
            suffix++;
        }

        return new TextEdit(Start + prefix, Length - prefix - suffix, replacement.Substring(prefix, replacement.Length - prefix - suffix));
    }

    // The edits of the text that make what the second edits make of what the first ones made of it: the characters both keep stay,
    // everything else is replaced by what's in their place at the end
    internal static IReadOnlyList<TextEdit> Compose(string text, IReadOnlyList<TextEdit> first, IReadOnlyList<TextEdit> second)
    {
        var middle = Apply(text, first);
        var end = Apply(middle, second);
        var keptFirst = KeptRuns(text.Length, first);
        var keptSecond = KeptRuns(middle.Length, second);
        // Runs of the text both keep: where they are in it and at the end
        var kept = new List<(int From, int To, int Length)>();
        int i = 0, j = 0;
        while (i < keptFirst.Count && j < keptSecond.Count)
        {
            var a = keptFirst[i];
            var b = keptSecond[j];
            var low = Math.Max(a.To, b.From);
            var high = Math.Min(a.To + a.Length, b.From + b.Length);
            if (low < high)
            {
                kept.Add((a.From + low - a.To, b.To + low - b.From, high - low));
            }

            if (a.To + a.Length < b.From + b.Length)
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        var edits = new List<TextEdit>();
        var position = 0;
        var endPosition = 0;
        kept.Add((text.Length, end.Length, 0));
        foreach (var run in kept)
        {
            if (run.From > position || run.To > endPosition)
            {
                var edit = new TextEdit(position, run.From - position, end.Substring(endPosition, run.To - endPosition)).Minimized(text);
                if (edit.Length > 0 || edit.NewText.Length > 0)
                {
                    edits.Add(edit);
                }
            }

            position = run.From + run.Length;
            endPosition = run.To + run.Length;
        }

        return edits;
    }

    // The runs of characters the edits keep: where each starts in the text, where in what the edits make of it, and how long it is
    private static List<(int From, int To, int Length)> KeptRuns(int length, IReadOnlyList<TextEdit> edits)
    {
        var runs = new List<(int From, int To, int Length)>();
        var position = 0;
        var shift = 0;
        foreach (var edit in edits)
        {
            if (edit.Start > position)
            {
                runs.Add((position, position + shift, edit.Start - position));
            }

            position = edit.End;
            shift += edit.NewText.Length - edit.Length;
        }

        if (length > position)
        {
            runs.Add((position, position + shift, length - position));
        }

        return runs;
    }
}
