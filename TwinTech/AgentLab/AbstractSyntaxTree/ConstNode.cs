namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ConstNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public string Name { get; }
    public AgentLabToken.TokenType Type { get; protected set; } = AgentLabToken.TokenType.Undefined;
    public override AgentLabToken? NameToken => Token;
    
    public ConstNode(AgentLabToken token)
    {
        Token = token;
        Name = token.GetValue<string>();
    }
}