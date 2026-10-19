using System.Collections.Generic;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class StarterBodyNode : AgentLabTreeNode, IAgentLabListNode
{
    public IList<IAgentLabTreeNode> Children { get; }
    
    public StarterBodyNode(params StarterAssignerNode[] assigns)
    {
        Children = new List<IAgentLabTreeNode>(assigns);
    }
}