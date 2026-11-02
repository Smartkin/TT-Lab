namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class StarterNode : AgentLabTreeNode
{
    public StarterBodyNode Body { get; }
    public AgentLabToken OpenBrace { get; init; }
    public AgentLabToken CloseBrace { get; init; }
    
    public StarterNode(StarterBodyNode body)
    {
        Body = body;
    }
}
