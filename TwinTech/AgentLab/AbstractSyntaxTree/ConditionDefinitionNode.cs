namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class ConditionDefinitionNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public string Name { get; }
    public IAgentLabTreeNode Parameter { get; } // Can be null
    public IAgentLabTreeNode Index { get; } // Can be null
    /// <summary>
    /// The names the condition went by before, which scripts get an error naming its own for. Can be null
    /// </summary>
    public IAgentLabTreeNode OldNames { get; }
    /// <summary>
    /// A condition the game has no class for, scripts get an error for it
    /// </summary>
    public bool Deleted { get; init; }
    public string Description { get; init; }
    public override AgentLabToken? NameToken => Token;
    
    public ConditionDefinitionNode(AgentLabToken token, IAgentLabTreeNode parameter = null, IAgentLabTreeNode conditionIndex = null, IAgentLabTreeNode oldNames = null)
    {
        Token = token;
        Name = token.GetValue<string>();
        Parameter = parameter;
        Index = conditionIndex;
        OldNames = oldNames;
    }
}