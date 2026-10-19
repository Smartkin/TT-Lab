using System;
using System.Collections.Generic;

namespace Twinsanity.AgentLab;

/// <summary>
/// Every token of a script with its trivia: each token's leading trivia, its text and its trailing trivia, one token after
/// the other, give back the script exactly. A token's trailing trivia is what follows it on its line, through the end of
/// the line, and its leading trivia the rest before it, so the end of the script carries what's after the last token's line
/// </summary>
public sealed class AgentLabTokenList
{
    private readonly AgentLabTrivia[] _trivia;
    // Token i's leading trivia from [2i] up to [2i + 1], its trailing trivia from there up to [2i + 2]
    private readonly int[] _triviaBounds;

    internal AgentLabTokenList(string text, AgentLabToken[] tokens, AgentLabTrivia[] trivia, int[] triviaBounds)
    {
        Text = text;
        Tokens = Array.AsReadOnly(tokens);
        _trivia = trivia;
        _triviaBounds = triviaBounds;
    }

    /// <summary>
    /// The script the tokens were read from
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// The tokens in the script's order, the comments left out: the last one is the end of the script
    /// </summary>
    public IReadOnlyList<AgentLabToken> Tokens { get; }

    /// <summary>
    /// The trivia before the token: the lines before it that have no token and what's in front of it on its line
    /// </summary>
    public ReadOnlySpan<AgentLabTrivia> LeadingTrivia(int index)
    {
        return TriviaAt(index, 0);
    }

    /// <summary>
    /// The trivia after the token on its line, through the line's end. None for the end of the script
    /// </summary>
    public ReadOnlySpan<AgentLabTrivia> TrailingTrivia(int index)
    {
        return TriviaAt(index, 1);
    }

    /// <summary>
    /// The token's text in the script
    /// </summary>
    public string GetText(AgentLabToken token)
    {
        return Text.Substring(token.Start, token.Length);
    }

    /// <summary>
    /// The trivia's text in the script
    /// </summary>
    public string GetText(AgentLabTrivia trivia)
    {
        return Text.Substring(trivia.Start, trivia.Length);
    }

    private ReadOnlySpan<AgentLabTrivia> TriviaAt(int index, int side)
    {
        if ((uint)index >= (uint)Tokens.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"The script has {Tokens.Count} tokens");
        }

        var from = _triviaBounds[2 * index + side];
        return _trivia.AsSpan(from, _triviaBounds[2 * index + side + 1] - from);
    }
}
