namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ActionNode : AgentLabTreeNode
{
    public ParamListNode Parameters { get; } // Can be null
    public AgentLabToken Token { get; }
    public string Name { get; }
    public AgentLabToken LeftParen { get; init; }
    public AgentLabToken RightParen { get; init; }
    public override AgentLabToken? NameToken => Token;
    
    public ActionNode(AgentLabToken token, ParamListNode parameters = null)
    {
        Token = token;
        Parameters = parameters;
        Name = token.GetValue<string>();
    }
}