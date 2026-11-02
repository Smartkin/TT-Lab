using System;
using System.Collections.Generic;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace TT_Lab.AgentLab;

// Where an editor's text is in a behaviour script: the script's text before it and after it. A blueprint's field shows a part of the script
// (a condition, a value, a command line), and its completion, hover hints and navigation are the whole script's at that place
// (AgentLabCodeCompletion, AgentLabHoverHints and AgentLabNavigation take one): they work on the prefix, the editor's text and the suffix,
// and map their places back. The places of new elements are what the blueprint's edits (BehaviourEdits) make of the script
internal sealed class AgentLabTextContext
{
    // What a body has besides commands, which an editor of commands doesn't write
    private static readonly HashSet<string> BodyKeywords = ["window", "weight", "threshold", "restart", "execute"];

    // A command or condition no script has, in the place of a new one while the place is worked out
    private const string Placeholder = "TtLabPlaceholder";

    public AgentLabTextContext(string prefix, string suffix, FragmentKind? kind = null)
    {
        Prefix = prefix;
        Suffix = suffix;
        Kind = kind;
    }

    public string Prefix { get; }

    public string Suffix { get; }

    // What the editor's text is, for what's offered in it: an editor of commands gets none of a body's other statements
    public FragmentKind? Kind { get; }

    public string ScriptOf(string text) => string.Concat(Prefix, text, Suffix);

    public int ToScript(int offset) => Prefix.Length + offset;

    // Past the editor's text either way for a place outside it
    public int ToEditor(int scriptOffset) => scriptOffset - Prefix.Length;

    // The span in the editor's text, null for one that isn't all in it
    public TextSpan? ToEditor(TextSpan span, int textLength)
    {
        return span.Start >= Prefix.Length && span.End <= Prefix.Length + textLength ? new TextSpan(span.Start - Prefix.Length, span.Length) : null;
    }

    public (string Script, int Offset) InScript(string text, int offset) => (ScriptOf(text), ToScript(offset));

    public bool Offers(AgentLabCompletionItem item)
    {
        return Kind != FragmentKind.Commands || item.Kind != AgentLabCompletionKind.Keyword || !BodyKeywords.Contains(item.Text);
    }

    // The script's text around a span, which the editor's text takes the place of
    public static AgentLabTextContext Around(string script, TextSpan span, FragmentKind? kind = null)
    {
        if (span.End > script.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(span), span, $"The script has {script.Length} characters");
        }

        return new AgentLabTextContext(script[..span.Start], script[span.End..], kind);
    }

    // A command line, through its ;
    public static AgentLabTextContext Of(AgentLabScript script, CommandSyntax command) => Around(script.Text, command.Span, FragmentKind.Commands);

    // An if body's condition's call, Name(parameter)
    public static AgentLabTextContext Of(AgentLabScript script, ConditionSyntax condition) => Around(script.Text, condition.CallSpan, FragmentKind.ConditionCall);

    // What's in a condition's parentheses
    public static AgentLabTextContext OfParameter(AgentLabScript script, ConditionSyntax condition) => Around(script.Text, condition.ParameterSpan, FragmentKind.Factor);

    // A body's threshold, window or weight
    public static AgentLabTextContext Of(AgentLabScript script, ValueSyntax value) => Around(script.Text, value.ValueSpan, FragmentKind.Factor);

    // What's in a state's parentheses, the behaviour it runs
    public static AgentLabTextContext Of(AgentLabScript script, ChildBehaviourSyntax child) => Around(script.Text, child.Span, FragmentKind.BehaviourReference);

    // A body's commands as text, from its first to its last; where a command goes when it has none
    public static AgentLabTextContext OfCommands(AgentLabScript script, string state, int body)
    {
        var commands = BodyOf(script, state, body).Commands;
        return commands.Count == 0
            ? ForNewCommand(script, state, body, 0)
            : Around(script.Text, TextSpan.FromBounds(commands[0].Span.Start, commands[^1].Span.End), FragmentKind.Commands);
    }

    // A command put into the body before its command of the index (after its last for the number of commands), on a line of its own the
    // way the blueprint's edit puts it in (BehaviourEdits.InsertCommands, which the commit makes with the editor's text)
    public static AgentLabTextContext ForNewCommand(AgentLabScript script, string state, int body, int index)
    {
        var change = BehaviourEdits.InsertCommands(script, state, body, index, Placeholder + "();");
        return Around(change.NewText, BodyOf(change.NewScript, state, body).Commands[index].Span, FragmentKind.Commands);
    }

    // The body's condition's call: an if body's, else what an else or completion body's head becomes once it's given one
    // (BehaviourEdits.SetCondition, its threshold the body's or the default)
    public static AgentLabTextContext ForCondition(AgentLabScript script, string state, int body)
    {
        var target = BodyOf(script, state, body);
        if (target.Condition is { } condition)
        {
            return Of(script, condition);
        }

        var change = BehaviourEdits.SetCondition(script, state, body, Placeholder, null, false,
            target.Threshold?.Text ?? AgentLabFormat.Float(TwinBehaviourCondition.DefaultThreshold));
        return Of(change.NewScript, BodyOf(change.NewScript, state, body).Condition!);
    }

    // A body's threshold, window or weight: where it's written, else where the blueprint's edit writes it (BehaviourEdits.SetBodyValue)
    public static AgentLabTextContext ForValue(AgentLabScript script, string state, int body, BodyValue value)
    {
        if (ValueOf(BodyOf(script, state, body), value) is { } written)
        {
            return Of(script, written);
        }

        var change = BehaviourEdits.SetBodyValue(script, state, body, value, "0");
        return Of(change.NewScript, ValueOf(BodyOf(change.NewScript, state, body), value)!);
    }

    // The condition's call of an 'if' body put into the state, where the blueprint's edit puts it (BehaviourEdits.AddBody, after its last body)
    public static AgentLabTextContext ForNewBody(AgentLabScript script, string state)
    {
        var change = BehaviourEdits.AddBody(script, state, BodyKind.If, Placeholder);
        return Of(change.NewScript, StateOf(change.NewScript, state).Bodies[^1].Condition!);
    }

    // The object slot a state runs, [UseObjectSlot(slot)]: where it's written, else where the blueprint's edit writes it
    // (BehaviourEdits.SetObjectSlot)
    public static AgentLabTextContext ForObjectSlot(AgentLabScript script, string state)
    {
        if (StateOf(script, state).ObjectSlot?.ValueSpan is { } span)
        {
            return Around(script.Text, span);
        }

        var change = BehaviourEdits.SetObjectSlot(script, state, Placeholder);
        return Around(change.NewText, StateOf(change.NewScript, state).ObjectSlot!.ValueSpan!.Value);
    }

    private static StateSyntax StateOf(AgentLabScript script, string state) =>
        script.Behaviour?.FindState(state) ?? throw new AgentLabEditException($"The script has no state {state}");

    private static BodySyntax BodyOf(AgentLabScript script, string state, int body)
    {
        var found = StateOf(script, state);
        if (body < 0 || body >= found.Bodies.Count)
        {
            throw new AgentLabEditException($"{state} has {found.Bodies.Count} bodies, none at {body}");
        }

        return found.Bodies[body];
    }

    private static ValueSyntax? ValueOf(BodySyntax body, BodyValue value)
    {
        return value switch
        {
            BodyValue.Threshold => body.Threshold,
            BodyValue.Window => body.Window,
            BodyValue.Weight => body.Weight,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Not a value of a body")
        };
    }
}
