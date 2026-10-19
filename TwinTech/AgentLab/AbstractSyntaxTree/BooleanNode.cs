using System;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal class BooleanNode : AgentLabTreeNode
{
    public AgentLabToken Token { get; }
    public Boolean Value { get; }
    
    public BooleanNode(AgentLabToken token)
    {
        Token = token;
        Value = bool.Parse(token.GetValue<String>());
    }
}