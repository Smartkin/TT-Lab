using System;

namespace Twinsanity.AgentLab;

/// <summary>
/// Text between tokens the parser never sees, with where it is in the script
/// </summary>
public readonly struct AgentLabTrivia : IEquatable<AgentLabTrivia>
{
    /// <summary>
    /// What the trivia is
    /// </summary>
    public enum TriviaKind
    {
        /// <summary>
        /// Whitespace on a line, a \r without a \n after it included
        /// </summary>
        Whitespace,

        /// <summary>
        /// The end of a line, \n or \r\n
        /// </summary>
        EndOfLine,

        /// <summary>
        /// A // comment, up to the end of its line
        /// </summary>
        Comment
    }

    /// <summary>
    /// Trivia of the kind over the script's characters from <paramref name="start"/>
    /// </summary>
    public AgentLabTrivia(TriviaKind kind, int start, int length)
    {
        Kind = kind;
        Start = start;
        Length = length;
    }

    /// <summary>
    /// What the trivia is
    /// </summary>
    public TriviaKind Kind { get; }

    /// <summary>
    /// Where the trivia starts in the script, counted in characters from 0
    /// </summary>
    public int Start { get; }

    /// <summary>
    /// How many characters of the script the trivia takes
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// Where the text after the trivia starts in the script
    /// </summary>
    public int End => Start + Length;

    /// <summary>
    /// Whether the trivia is of the same kind over the same characters
    /// </summary>
    public bool Equals(AgentLabTrivia other)
    {
        return Kind == other.Kind && Start == other.Start && Length == other.Length;
    }

    /// <summary>
    /// Whether the object is trivia of the same kind over the same characters
    /// </summary>
    public override bool Equals(object obj)
    {
        return obj is AgentLabTrivia other && Equals(other);
    }

    /// <summary>
    /// The hash of the kind and the characters
    /// </summary>
    public override int GetHashCode()
    {
        return HashCode.Combine(Kind, Start, Length);
    }

    /// <summary>
    /// The kind and the characters, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Kind} {Start}..{End}";
    }
}
