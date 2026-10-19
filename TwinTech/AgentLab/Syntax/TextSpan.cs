using System;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// Characters of a script: where they start, counted from 0, and how many there are
/// </summary>
public readonly struct TextSpan : IEquatable<TextSpan>
{
    /// <summary>
    /// The characters from <paramref name="start"/> on, <paramref name="length"/> of them
    /// </summary>
    public TextSpan(int start, int length)
    {
        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "A span starts at 0 or after");
        }

        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, "A span takes 0 characters or more");
        }

        Start = start;
        Length = length;
    }

    /// <summary>
    /// The characters from <paramref name="start"/> up to <paramref name="end"/>, which isn't one of them
    /// </summary>
    public static TextSpan FromBounds(int start, int end)
    {
        if (end < start)
        {
            throw new ArgumentOutOfRangeException(nameof(end), end, $"A span ends where it starts ({start}) or after");
        }

        return new TextSpan(start, end - start);
    }

    /// <summary>
    /// Where the span starts in the script, counted in characters from 0
    /// </summary>
    public int Start { get; }

    /// <summary>
    /// How many characters the span takes
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// Where the text after the span starts
    /// </summary>
    public int End => Start + Length;

    /// <summary>
    /// Whether the span takes no characters: it's a place between two characters
    /// </summary>
    public bool IsEmpty => Length == 0;

    /// <summary>
    /// Whether the character at <paramref name="position"/> is one of the span's
    /// </summary>
    public bool Contains(int position)
    {
        return position >= Start && position < End;
    }

    /// <summary>
    /// Whether every character of <paramref name="span"/> is one of this span's, an empty span when it's within this one or at either end
    /// </summary>
    public bool Contains(TextSpan span)
    {
        return span.Start >= Start && span.End <= End;
    }

    /// <summary>
    /// Whether the spans start at the same place and take the same characters
    /// </summary>
    public bool Equals(TextSpan other)
    {
        return Start == other.Start && Length == other.Length;
    }

    /// <summary>
    /// Whether the object is a span of the same characters
    /// </summary>
    public override bool Equals(object obj)
    {
        return obj is TextSpan other && Equals(other);
    }

    /// <summary>
    /// The hash of where the span starts and how long it is
    /// </summary>
    public override int GetHashCode()
    {
        return HashCode.Combine(Start, Length);
    }

    /// <summary>
    /// Whether the spans take the same characters
    /// </summary>
    public static bool operator ==(TextSpan left, TextSpan right)
    {
        return left.Equals(right);
    }

    /// <summary>
    /// Whether the spans take other characters
    /// </summary>
    public static bool operator !=(TextSpan left, TextSpan right)
    {
        return !left.Equals(right);
    }

    /// <summary>
    /// The span as [start..end), for debugging
    /// </summary>
    public override string ToString()
    {
        return $"[{Start}..{End})";
    }
}
