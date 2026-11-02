using System;
using System.Collections.Generic;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// What a fragment is parsed as, each the grammar's own production
/// </summary>
public enum FragmentKind
{
    /// <summary>
    /// A value: a body's threshold, window or weight (-0.5, 0x3F800000, Prop(3), (1 + 2), a const)
    /// </summary>
    Factor,

    /// <summary>
    /// A condition's call, <c>Name(parameter)</c>
    /// </summary>
    ConditionCall,

    /// <summary>
    /// One command or more, each through its ;
    /// </summary>
    Commands,

    /// <summary>
    /// What a state's parentheses hold: a behaviour's name, a string, or nothing
    /// </summary>
    BehaviourReference,

    /// <summary>
    /// Any value, operations of values included: a const's (2 * SPEED, -0.5)
    /// </summary>
    Expression
}

/// <summary>
/// A part of a script parsed on its own, the way the script's parse reads it where it's written: what an editor of one element
/// checks its text with
/// </summary>
public sealed class AgentLabFragment
{
    private AgentLabFragment(FragmentKind kind, string text, AgentLabSyntaxError error, ArgumentSyntax value, ConditionSyntax condition,
        IReadOnlyList<CommandSyntax> commands, ChildBehaviourSyntax reference)
    {
        Kind = kind;
        Text = text;
        Error = error;
        Value = value;
        Condition = condition;
        Commands = commands;
        Reference = reference;
    }

    /// <summary>
    /// Parses the text as the kind of fragment, never throwing for what's written: a fragment that doesn't parse has its
    /// <see cref="Error"/>, its place counted in the fragment. Null reads as an empty text
    /// </summary>
    public static AgentLabFragment Parse(FragmentKind kind, string text)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of fragment");
        }

        text ??= string.Empty;
        ArgumentSyntax value = null;
        ConditionSyntax condition = null;
        IReadOnlyList<CommandSyntax> commands = Array.Empty<CommandSyntax>();
        ChildBehaviourSyntax reference = null;
        try
        {
            var builder = new SyntaxModelBuilder(text);
            var parser = new AgentLabParser(new AgentLabLexer(text));
            switch (kind)
            {
                case FragmentKind.Factor:
                    value = builder.Value(parser.ParseFactor());
                    break;
                case FragmentKind.Expression:
                    value = builder.Value(parser.ParseExpression());
                    break;
                case FragmentKind.ConditionCall:
                    condition = builder.Condition(parser.ParseCondition());
                    break;
                case FragmentKind.Commands:
                    commands = builder.Commands(parser.ParseActionList());
                    break;
                case FragmentKind.BehaviourReference:
                    // Nothing is a reference of none, where the text's first token would be
                    var noneAt = new AgentLabLexer(text).GetNextToken().Start;
                    reference = SyntaxModelBuilder.Child(parser.ParseBehaviourReference(), noneAt, null);
                    break;
                default:
                    throw new InvalidOperationException($"No fragment of the kind {kind} is read");
            }
        }
        catch (Exception e)
        {
            return new AgentLabFragment(kind, text, AgentLabScript.ErrorOf(e, text, AgentLabScript.LineStarts(text)), null, null, Array.Empty<CommandSyntax>(), null);
        }

        return new AgentLabFragment(kind, text, null, value, condition, commands, reference);
    }

    /// <summary>
    /// What the fragment was parsed as
    /// </summary>
    public FragmentKind Kind { get; }

    /// <summary>
    /// The fragment's text
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Where and why the fragment stopped parsing, its place counted in the fragment, told like a script's
    /// (<see cref="AgentLabScript.Error"/>); null when it parsed
    /// </summary>
    public AgentLabSyntaxError Error { get; }

    /// <summary>
    /// The value of a <see cref="FragmentKind.Factor"/> or <see cref="FragmentKind.Expression"/> fragment, null for another kind or an error
    /// </summary>
    public ArgumentSyntax Value { get; }

    /// <summary>
    /// The call of a <see cref="FragmentKind.ConditionCall"/> fragment, null for another kind or an error
    /// </summary>
    public ConditionSyntax Condition { get; }

    /// <summary>
    /// The commands of a <see cref="FragmentKind.Commands"/> fragment in their order, none for another kind or an error
    /// </summary>
    public IReadOnlyList<CommandSyntax> Commands { get; }

    /// <summary>
    /// The reference of a <see cref="FragmentKind.BehaviourReference"/> fragment, without parentheses (one of none for an empty text),
    /// null for another kind or an error
    /// </summary>
    public ChildBehaviourSyntax Reference { get; }

    /// <summary>
    /// The kind and the text, or the error, for debugging
    /// </summary>
    public override string ToString()
    {
        return Error == null ? $"{Kind} {Text}" : $"{Kind} {Text}: {Error}";
    }
}
