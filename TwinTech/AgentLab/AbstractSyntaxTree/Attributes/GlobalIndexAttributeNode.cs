namespace Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;

internal class GlobalIndexAttributeNode : AgentLabTreeNode, IAttributeNode
{
    public NumberNode Index { get; }
    
    public GlobalIndexAttributeNode(NumberNode indexNode)
    {
        Index = indexNode;
    }
}