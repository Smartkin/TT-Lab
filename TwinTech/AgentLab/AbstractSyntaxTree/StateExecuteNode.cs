namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class StateExecuteNode : AgentLabTreeNode
{
    public string StateName { get; }
    public AgentLabToken Token { get; }
    public override AgentLabToken? NameToken => Token;
    
    public StateExecuteNode(AgentLabToken token)
    {
        Token = token;
        StateName = token.GetValue<string>();
    }
}