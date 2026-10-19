using Twinsanity.AgentLab.Syntax;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

/// <summary>
/// A node of the tree the parser reads a script into
/// </summary>
public interface IAgentLabTreeNode
{
    /// <summary>
    /// Where the node is in the script: from its first token's start to its last token's end, the trivia around them left out.
    /// A node of no tokens (an empty list, an optional part not written) is an empty span where it would be
    /// </summary>
    TextSpan Span { get; }

    /// <summary>
    /// The first of the tokens the node covers, a default token (line 0) when it covers none
    /// </summary>
    AgentLabToken FirstToken { get; }

    /// <summary>
    /// The last of the tokens the node covers, a default token (line 0) when it covers none
    /// </summary>
    AgentLabToken LastToken { get; }
}