using Twinsanity.AgentLab.Syntax;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

// What every node has: the tokens of the script it covers and its span, which the parser gives it once it read the node
internal abstract class AgentLabTreeNode : IAgentLabTreeNode
{
    public TextSpan Span { get; private set; }
    public AgentLabToken FirstToken { get; private set; }
    public AgentLabToken LastToken { get; private set; }

    // A node the parser found nothing of for (an empty list, a part not written) covers no tokens
    public bool CoversTokens => FirstToken.Line > 0;

    // The name a node declares or refers to, null for a node without one
    public virtual AgentLabToken? NameToken => null;

    // Errors about a node are about its name where it has one, all of it otherwise
    public (AgentLabToken First, AgentLabToken Last) ErrorTokens => NameToken is { Line: > 0 } name ? (name, name) : (FirstToken, LastToken);

    public void Cover(AgentLabToken first, AgentLabToken last)
    {
        FirstToken = first;
        LastToken = last;
        Span = TextSpan.FromBounds(first.Start, last.End);
    }

    public void Place(int position)
    {
        FirstToken = default;
        LastToken = default;
        Span = new TextSpan(position, 0);
    }
}
