using System;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// The name of an 'if' body's condition, or what's in its parentheses, typed in its place in the head <c>if Condition(parameter) &gt; threshold</c>
/// and committed with the head's other parts as the script has them (<see cref="BehaviourEdits.SetCondition"/>, one step: a parameter of a
/// condition named anew that reads none goes). An else or completion body's condition made it an 'if' one (<see cref="IsPendingIf"/>), its
/// threshold the one it has. Its completion, hover and navigation are the script's in the head, the parameter's inside the call (<c>if
/// Condition(</c> ... <c>) &gt; t {</c>), so a reference there gets what the condition's parameter refers to; the name's hint is the
/// condition's signature and what it checks
/// </summary>
internal sealed class ConditionFieldViewModel : ScriptFieldViewModel
{
    internal static readonly string DefaultThreshold = AgentLabFormat.Float(TwinBehaviourCondition.DefaultThreshold);

    public ConditionFieldViewModel(BodyRowViewModel row, bool isParameter) : base(row.Card, row, isParameter ? FragmentKind.Factor : FragmentKind.ConditionCall)
    {
        IsParameter = isParameter;
        IsPendingIf = !isParameter && row.Kind != BodyKind.If;
    }

    public bool IsParameter { get; }

    // An else or completion body's head typed as an 'if' one's: it becomes one once its condition is committed
    public bool IsPendingIf { get; }

    public override FieldPart Part => IsParameter ? FieldPart.Parameter : FieldPart.Condition;

    // Whether the condition of the name reads a parameter, by its signature in the definitions
    internal static bool ReadsParameter(string name, string definitions)
    {
        name = name.Trim();
        if (!AgentLabLexer.IsIdentifier(name))
        {
            return false;
        }

        var call = $"behaviour B {{ state S() {{ if {name}(";
        return AgentLabCompletion.GetSignature(call, call.Length, definitions) is { Parameters.Count: > 0 };
    }

    // An 'if' body's condition's parts, a body whose condition is being typed for its head
    protected override string? Read(AgentLabScript script)
    {
        if (ValueFieldViewModel.BodyOf(script, Place) is not { } body || (body.Kind != BodyKind.If) != IsPendingIf)
        {
            return null;
        }

        return IsParameter ? body.Condition?.ParameterText ?? string.Empty : body.Condition?.Name ?? string.Empty;
    }

    protected override AgentLabTextContext? ContextIn(AgentLabScript script)
    {
        AgentLabTextContext call;
        try
        {
            call = AgentLabTextContext.ForCondition(script, Place.State, Place.Body);
        }
        catch (AgentLabEditException)
        {
            return null;
        }

        var condition = ValueFieldViewModel.BodyOf(script, Place)?.Condition;
        return IsParameter
            ? new AgentLabTextContext(call.Prefix + (condition?.Name ?? string.Empty) + "(", ")" + call.Suffix, FragmentKind.Factor)
            : new AgentLabTextContext(call.Prefix, "(" + condition?.ParameterText + ")" + call.Suffix, FragmentKind.ConditionCall);
    }

    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        var typed = text.Trim();
        var isParameter = IsParameter;
        // Read here: a condition named anew that reads no parameter loses the one written
        var keepsParameter = isParameter || ReadsParameter(typed, Canvas.Definitions);
        return script =>
        {
            var body = ValueFieldViewModel.BodyOf(script, place) ?? throw new AgentLabEditException($"{place.State} has no body {place.Body}");
            var name = isParameter ? body.Condition?.Name ?? string.Empty : typed;
            var parameter = isParameter ? typed : body.Condition?.ParameterText;
            if (!isParameter && name != body.Condition?.Name && !keepsParameter)
            {
                parameter = null;
            }

            return BehaviourEdits.SetCondition(script, place.State, place.Body, name, string.IsNullOrEmpty(parameter) ? null : parameter, body.IsNot,
                body.Threshold?.Text ?? DefaultThreshold);
        };
    }

    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text)
    {
        var condition = ValueFieldViewModel.BodyOf(script, place)?.Condition;
        return IsParameter ? condition?.ParameterSpan : condition?.NameSpan;
    }

    // A name is read the way the head's call reads it, nothing written says an 'if' body needs one
    protected override FieldError? Reads(string text)
    {
        if (IsParameter)
        {
            return base.Reads(text);
        }

        return text.Trim().Length == 0 ? new FieldError("An 'if' body needs a condition", 0, 0) : ReadsAsName(text, "a condition's name");
    }

    protected override void Typed(string text)
    {
        if (!IsParameter)
        {
            Hint = SignatureOf(text, Canvas.Definitions);
        }
    }

    // The condition's signature and what it checks, by hovering its name in a head of it
    internal static string? SignatureOf(string text, string definitions)
    {
        var name = text.Trim();
        var hover = AgentLabLexer.IsIdentifier(name)
            ? AgentLabCompletion.GetHover($"behaviour B {{ state S() {{ if {name}() > 0.5 {{ }} }} }}", "behaviour B { state S() { if ".Length + 1, definitions)
            : null;
        return hover?.Title.StartsWith("condition ", StringComparison.Ordinal) == true
            ? string.IsNullOrEmpty(hover.Description) ? hover.Title : $"{hover.Title}\n{hover.Description}"
            : null;
    }
}
