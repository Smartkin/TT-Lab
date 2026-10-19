using Twinsanity.AgentLab.Syntax;

namespace Twinsanity.AgentLab.AbstractSyntaxTree;

internal enum StateBodyKind
{
    /// <summary>
    /// if Condition(parameter) > threshold { ... }
    /// </summary>
    If,
    /// <summary>
    /// else { ... }, the body that runs when no other passes
    /// </summary>
    Else,
    /// <summary>
    /// completion { ... }, the first body of a state, run when its control packet or child behaviour finishes
    /// </summary>
    Completion
}

internal class StateBodyNode : AgentLabTreeNode
{
    public StateBodyKind Kind { get; }
    public ConditionNode Condition { get; } // Null for else and completion blocks
    public IAgentLabTreeNode Window { get; } // Can be null
    public IAgentLabTreeNode Threshold { get; } // Can be null for else and completion blocks
    public IAgentLabTreeNode Weight { get; } // Can be null
    public IAgentLabTreeNode Restart { get; } // Can be null
    public bool IsNot { get; }
    public ActionListNode ActionList { get; } // Can be null
    public StateExecuteNode StateExecute { get; } // Can be null
    public AgentLabToken Token { get; }
    // The > or < of an if's head, null for else and completion
    public AgentLabToken? Comparison { get; init; }
    public AgentLabToken OpenBrace { get; init; }
    public AgentLabToken CloseBrace { get; init; }
    // The statements the values are written in, through their ;, null for a value not written as one (an if's threshold is its head's)
    public TextSpan? WindowStatement { get; init; }
    public TextSpan? ThresholdStatement { get; init; }
    public TextSpan? WeightStatement { get; init; }
    public TextSpan? RestartStatement { get; init; }

    public StateBodyNode(AgentLabToken token, StateBodyKind kind, ConditionNode condition, IAgentLabTreeNode threshold, bool isNot, IAgentLabTreeNode window, IAgentLabTreeNode weight, IAgentLabTreeNode restart, ActionListNode actions, StateExecuteNode executeNode)
    {
        Token = token;
        Kind = kind;
        Condition = condition;
        Threshold = threshold;
        IsNot = isNot;
        Window = window;
        Weight = weight;
        Restart = restart;
        ActionList = actions;
        StateExecute = executeNode;
    }
}
