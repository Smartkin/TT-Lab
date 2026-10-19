namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ObjectSlotNameNode : AgentLabTreeNode
{
    public string SlotName { get; }
    public AgentLabToken Token { get; }
    public override AgentLabToken? NameToken => Token;

    public ObjectSlotNameNode(AgentLabToken token)
    {
        SlotName = token.GetValue<string>();
        Token = token;
    }
}
