namespace Twinsanity.AgentLab.AbstractSyntaxTree.ControlPacket;

internal class ControlPacketNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public string Name { get; }
    public ControlPacketBodyNode Body { get; }
    public AgentLabToken OpenBrace { get; init; }
    public AgentLabToken CloseBrace { get; init; }
    public override AgentLabToken? NameToken => Token;
    
    public ControlPacketNode(AgentLabToken token, ControlPacketBodyNode body)
    {
        Token = token;
        Name = token.GetValue<string>();
        Body = body;
    }
}