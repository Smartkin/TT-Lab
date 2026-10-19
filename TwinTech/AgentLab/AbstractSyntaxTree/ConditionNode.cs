namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ConditionNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public IAgentLabTreeNode Number { get; } // Can be null
    public string Name { get; }
    // Null for else's and completion's conditions, which only their keyword stands for
    public AgentLabToken? LeftParen { get; init; }
    public AgentLabToken? RightParen { get; init; }
    public override AgentLabToken? NameToken => Token;

    public ConditionNode(AgentLabToken token, IAgentLabTreeNode number = null)
    {
        Token = token;
        Number = number;
        Name = token.GetValue<string>();
    }
}