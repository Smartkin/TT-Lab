namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ObjectSlotNameNode : IAgentLabTreeNode
{
    public string SlotName { get; }
    public AgentLabToken Token { get; }

    public ObjectSlotNameNode(AgentLabToken token)
    {
        SlotName = token.GetValue<string>();
        Token = token;
    }
}
