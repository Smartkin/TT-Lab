namespace Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;

internal class StartFromAttributeNode : AgentLabTreeNode, IAttributeNode
{
    public AgentLabToken Token { get; }
    public string StateName { get; }
    public override AgentLabToken? NameToken => Token;
    
    public StartFromAttributeNode(AgentLabToken token)
    {
        Token = token;
        StateName = token.GetValue<string>();
    }
}