using Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class BehaviourLibraryNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public string Name { get; }
    public LinearBehaviourListNode LinearBehaviours { get; }
    public ActionNode CreationAction { get; }
    public IAttributeNode GlobalIndex { get; } // Can be null
    public IAttributeNode InstanceType { get; } // Can be null
    public AttributeListNode Attributes { get; init; } // Every attribute written before the library
    public override AgentLabToken? NameToken => Token;
    
    public BehaviourLibraryNode(AgentLabToken token, LinearBehaviourListNode linearBehaviours, ActionNode creationAction, IAttributeNode globalIndex = null, IAttributeNode instanceType = null)
    {
        Token = token;
        Name = token.GetValue<string>();
        LinearBehaviours = linearBehaviours;
        CreationAction = creationAction;
        GlobalIndex = globalIndex;
        InstanceType = instanceType;
    }
}