namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class StarterNode : AgentLabTreeNode
{
    public StarterBodyNode Body { get; }
    
    public StarterNode(StarterBodyNode body)
    {
        Body = body;
    }
}