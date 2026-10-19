namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ParamNode : AgentLabTreeNode
{
    public IAgentLabTreeNode Value { get; }
    
    public ParamNode(IAgentLabTreeNode node)
    {
        Value = node;
    }
}