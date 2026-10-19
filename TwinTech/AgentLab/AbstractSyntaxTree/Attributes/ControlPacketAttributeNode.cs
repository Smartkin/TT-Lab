namespace Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;

internal class ControlPacketAttributeNode : AgentLabTreeNode, IAttributeNode
{
    public AgentLabToken Token { get; }
    public override AgentLabToken? NameToken => Token;
    
    public ControlPacketAttributeNode(AgentLabToken token)
    {
        Token = token;
    }
}