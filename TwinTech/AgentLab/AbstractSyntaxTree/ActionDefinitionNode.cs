namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ActionDefinitionNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public string Name { get; }
    public IAgentLabTreeNode Parameters { get; } // Can be null
    public IAgentLabTreeNode Index { get; }
    /// <summary>
    /// The names the command went by before, which scripts get an error naming its own for
    /// </summary>
    public IAgentLabTreeNode OldNames { get; }
    /// <summary>
    /// A command the game has no class for, scripts get an error for it
    /// </summary>
    public bool Deleted { get; init; }
    public string Description { get; init; }
    public override AgentLabToken? NameToken => Token;
    
    public ActionDefinitionNode(AgentLabToken token, IAgentLabTreeNode parameters = null, IAgentLabTreeNode actionIndex = null, IAgentLabTreeNode oldNames = null)
    {
        Token = token;
        Name = token.GetValue<string>();
        Parameters = parameters;
        Index = actionIndex;
        OldNames = oldNames;
    }
}