namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class LinearBehaviourNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public ActionListNode Actions { get; } // Can be null
    public string Name { get; }
    public override AgentLabToken? NameToken => Token;
    
    public LinearBehaviourNode(AgentLabToken token, ActionListNode actions = null)
    {
        Token = token;
        Name = token.GetValue<string>();
        Actions = actions;
    }
}