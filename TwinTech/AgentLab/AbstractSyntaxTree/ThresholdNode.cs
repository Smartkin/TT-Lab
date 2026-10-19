namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ThresholdNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public IAgentLabTreeNode Value { get; }
    
    public ThresholdNode(AgentLabToken token, IAgentLabTreeNode value)
    {
        Token = token;
        Value = value;
    }
}