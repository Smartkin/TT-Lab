namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class AliasNode : AgentLabTreeNode
{
    public string Name { get; }
    
    public AliasNode(AgentLabToken token)
    {
        Name = token.GetValue<string>();
    }
}