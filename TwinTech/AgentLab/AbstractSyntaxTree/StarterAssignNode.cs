namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class StarterAssignNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public AssignNode Assign { get; }
    public override AgentLabToken? NameToken => Token;
    
    public StarterAssignNode(AgentLabToken token, AssignNode assign)
    {
        Token = token;
        Assign = assign;
    }
}