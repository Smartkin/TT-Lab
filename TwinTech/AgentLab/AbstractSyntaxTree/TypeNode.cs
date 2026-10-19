namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class TypeNode : AgentLabTreeNode
{
    // A packed parameter's is made up, its fields are its type
    public AgentLabToken Token { get; }
    public AgentLabToken.TokenType Type { get; }
    
    public TypeNode(AgentLabToken token)
    {
        Token = token;
        Type = token.Type;
    }
}