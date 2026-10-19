namespace Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;

internal class InstanceTypeAttributeNode : AgentLabTreeNode, IAttributeNode
{
    public ConstNode Key { get; }
    
    public InstanceTypeAttributeNode(ConstNode key)
    {
        Key = key;
    }
}