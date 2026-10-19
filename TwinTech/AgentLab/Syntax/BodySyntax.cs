using System.Collections.Generic;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// What a body's head is
/// </summary>
public enum BodyKind
{
    /// <summary>
    /// <c>if Condition(parameter) &gt; threshold</c>, or &lt; for the inverted comparison
    /// </summary>
    If,

    /// <summary>
    /// <c>else</c>, the body that runs when no other passes
    /// </summary>
    Else,

    /// <summary>
    /// <c>completion</c>, a state's first body, run when its control packet or child behaviour finishes
    /// </summary>
    Completion
}

/// <summary>
/// A body of a state: its head, its values, its commands and the state it goes to
/// </summary>
public sealed class BodySyntax
{
    internal BodySyntax(int index, BodyKind kind, TextSpan span, TextSpan headSpan, TextSpan openBrace, TextSpan closeBrace, ConditionSyntax condition, bool isNot,
        TextSpan? comparisonSpan, ValueSyntax threshold, ValueSyntax window, ValueSyntax weight, ValueSyntax restart, IReadOnlyList<CommandSyntax> commands, ExecuteSyntax execute)
    {
        Index = index;
        Kind = kind;
        Span = span;
        HeadSpan = headSpan;
        OpenBrace = openBrace;
        CloseBrace = closeBrace;
        Condition = condition;
        IsNot = isNot;
        ComparisonSpan = comparisonSpan;
        Threshold = threshold;
        Window = window;
        Weight = weight;
        Restart = restart;
        Commands = commands;
        Execute = execute;
    }

    /// <summary>
    /// The body's place among its state's bodies, counted from 0
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// What its head is
    /// </summary>
    public BodyKind Kind { get; }

    /// <summary>
    /// The body, from its head to its closing brace
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// Its head: <c>if Condition(parameter) &gt; threshold</c>, <c>else</c> or <c>completion</c>, its brace left out
    /// </summary>
    public TextSpan HeadSpan { get; }

    /// <summary>
    /// The brace opening the body
    /// </summary>
    public TextSpan OpenBrace { get; }

    /// <summary>
    /// The brace closing the body
    /// </summary>
    public TextSpan CloseBrace { get; }

    /// <summary>
    /// The condition an if calls, null for else and completion, which aren't written with one
    /// </summary>
    public ConditionSyntax Condition { get; }

    /// <summary>
    /// Whether an if compares with &lt;, which inverts the condition
    /// </summary>
    public bool IsNot { get; }

    /// <summary>
    /// The &gt; or &lt; of an if, null for else and completion
    /// </summary>
    public TextSpan? ComparisonSpan { get; }

    /// <summary>
    /// The threshold: an if's head has it, else and completion write it as a statement. Null when it isn't written
    /// </summary>
    public ValueSyntax Threshold { get; }

    /// <summary>
    /// <c>window = value;</c>, null when it isn't written
    /// </summary>
    public ValueSyntax Window { get; }

    /// <summary>
    /// <c>weight = value;</c>, null when it isn't written
    /// </summary>
    public ValueSyntax Weight { get; }

    /// <summary>
    /// <c>restart = true;</c> or false, null when it isn't written
    /// </summary>
    public ValueSyntax Restart { get; }

    /// <summary>
    /// The commands, in the order they run
    /// </summary>
    public IReadOnlyList<CommandSyntax> Commands { get; }

    /// <summary>
    /// The <c>execute State;</c> the body ends with, null when it goes nowhere
    /// </summary>
    public ExecuteSyntax Execute { get; }

    /// <summary>
    /// The body's head and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        var head = Kind switch
        {
            BodyKind.If => $"if {Condition?.Name}({Condition?.ParameterText}) {(IsNot ? "<" : ">")} {Threshold?.Text}",
            BodyKind.Else => "else",
            _ => "completion"
        };
        return $"{Index}: {head} {Span}";
    }
}
