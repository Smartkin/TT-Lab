using System.Collections.Generic;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class StarterAssignerNode : AgentLabTreeNode, IAgentLabListNode
{
    public IList<IAgentLabTreeNode> Children { get; }
    public AgentLabToken OpenBrace { get; set; }
    public AgentLabToken CloseBrace { get; set; }

    public StarterAssignerNode(params StarterAssignNode[] assigns)
    {
        Children = new List<IAgentLabTreeNode>(assigns);
    }
}
