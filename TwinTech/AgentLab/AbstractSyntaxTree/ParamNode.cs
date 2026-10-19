namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ParamNode : AgentLabTreeNode
{
    // The binder puts a reference node in place of a value where the parameter refers to something
    public IAgentLabTreeNode Value { get; internal set; }
    
    public ParamNode(IAgentLabTreeNode node)
    {
        Value = node;
    }
}
