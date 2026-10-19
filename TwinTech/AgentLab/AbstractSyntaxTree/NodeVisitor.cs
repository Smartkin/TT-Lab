using System;
using System.Collections.Generic;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class NodeVisitor
{
    protected readonly Dictionary<Type, Func<IAgentLabTreeNode, object>> Visitors = new();
    private readonly List<IAgentLabTreeNode> deferredVisits = new();
    
    public object Visit(IAgentLabTreeNode node)
    {
        try
        {
            return VisitNode(node);
        }
        catch (Exception e) when (e is not AgentLabSyntaxException && TryGetPosition(node, out var first, out var last))
        {
            // Errors get the place of the innermost node that covers tokens of the script: its name where it has one, all of it otherwise
            throw new AgentLabSyntaxException(e.Message, first, last, e);
        }
    }

    private static bool TryGetPosition(IAgentLabTreeNode node, out AgentLabToken first, out AgentLabToken last)
    {
        if (node is not AgentLabTreeNode { CoversTokens: true } spanned)
        {
            first = default;
            last = default;
            return false;
        }

        (first, last) = spanned.ErrorTokens;
        return true;
    }

    private object VisitNode(IAgentLabTreeNode node)
    {
        if (node == null)
        {
            // Skip optional nodes
            return null;
        }
        
        if (!Visitors.ContainsKey(node.GetType()) && node is not IAgentLabListNode)
        {
            return null;
        }

        // Special fallback case for lists of nodes
        if (!Visitors.ContainsKey(node.GetType()) && Visitors.ContainsKey(typeof(IAgentLabListNode)) && node is IAgentLabListNode)
        {
            return Visitors[typeof(IAgentLabListNode)](node);
        }
        
        return Visitors[node.GetType()](node);
    }

    protected void DeferredVisit(IAgentLabTreeNode node)
    {
        deferredVisits.Add(node);
    }

    protected void DoDeferredVisits()
    {
        foreach (var deferred in deferredVisits)
        {
            Visit(deferred);
        }
        
        deferredVisits.Clear();
    }
}