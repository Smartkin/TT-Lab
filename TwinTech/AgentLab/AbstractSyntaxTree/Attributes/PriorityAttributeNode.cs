namespace Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;

internal class PriorityAttributeNode : AgentLabTreeNode, IAttributeNode
{
    public NumberNode Priority { get; }
    
    public PriorityAttributeNode(NumberNode numberNode)
    {
        Priority = numberNode;
    }
}