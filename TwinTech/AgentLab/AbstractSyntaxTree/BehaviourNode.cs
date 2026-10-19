using Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class BehaviourNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public string Name { get; }
    public BehaviourBodyNode Body { get; }
    public PriorityAttributeNode Priority { get; } // Can be null
    public GraphPriorityAttributeNode GraphPriority { get; } // Can be null
    public StartFromAttributeNode StartFrom { get; } // Can be null
    public AttributeListNode Attributes { get; init; } // Every attribute written before the behaviour
    public AgentLabToken OpenBrace { get; init; }
    public AgentLabToken CloseBrace { get; init; }
    public override AgentLabToken? NameToken => Token;
    
    public BehaviourNode(AgentLabToken token, BehaviourBodyNode body, PriorityAttributeNode priorityAttributeNode = null, StartFromAttributeNode startFrom = null, GraphPriorityAttributeNode graphPriority = null)
    {
        Token = token;
        Body = body;
        Name = token.GetValue<string>();
        Priority = priorityAttributeNode;
        GraphPriority = graphPriority;
        StartFrom = startFrom;
    }
}