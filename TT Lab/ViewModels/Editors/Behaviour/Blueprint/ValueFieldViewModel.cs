using System;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A body's threshold, window or weight as it's written, typed in its place (an 'if' body's threshold in its head, the others on their chips):
/// committed through <see cref="BehaviourEdits.SetBodyValue"/> (the statements where the decompiler writes them), nothing taking a statement
/// out. Empty, it shows what the body has without one (an else or completion body's 0.5, the weight's 1 / threshold, greyed)
/// </summary>
internal sealed class ValueFieldViewModel : ScriptFieldViewModel
{
    // The threshold is typed in the head of an 'if' body, on its chip otherwise: a body of another kind is another place
    private readonly bool _inHead;

    public ValueFieldViewModel(BodyRowViewModel row, BodyValue value) : base(row.Card, row, FragmentKind.Factor)
    {
        Value = value;
        _inHead = value == BodyValue.Threshold && row.Kind == BodyKind.If;
    }

    public BodyValue Value { get; }

    // An 'if' body's threshold, typed in its head
    public bool IsInHead => _inHead;

    public override FieldPart Part => Value switch
    {
        BodyValue.Threshold => FieldPart.Threshold,
        BodyValue.Window => FieldPart.Window,
        _ => FieldPart.Weight
    };

    public string Name => Value.ToString().ToLowerInvariant();

    protected override string? Read(AgentLabScript script)
    {
        return BodyOf(script, Place) is { } body && (Value != BodyValue.Threshold || (body.Kind == BodyKind.If) == _inHead)
            ? ValueOf(body, Value)?.Text ?? string.Empty
            : null;
    }

    protected override AgentLabTextContext? ContextIn(AgentLabScript script)
    {
        try
        {
            return AgentLabTextContext.ForValue(script, Place.State, Place.Body, Value);
        }
        catch (AgentLabEditException)
        {
            return null;
        }
    }

    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        var value = Value;
        var written = text.Trim().Length == 0 ? null : text.Trim();
        return script => BehaviourEdits.SetBodyValue(script, place.State, place.Body, value, written);
    }

    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text) => BodyOf(script, place) is { } body ? ValueOf(body, Value)?.ValueSpan : null;

    // An 'if' body's threshold is in its head, it can't go
    protected override FieldError? WhyNot(string text)
    {
        return text.Trim().Length == 0 && Value == BodyValue.Threshold && Row!.Kind == BodyKind.If
            ? new FieldError("An 'if' body's threshold is in its head, it can't be left out", 0, 0)
            : null;
    }

    protected override void Followed(AgentLabScript script)
    {
        Placeholder = Value switch
        {
            BodyValue.Threshold => Row!.Kind == BodyKind.If ? null : ConditionFieldViewModel.DefaultThreshold,
            BodyValue.Weight => $"1/{(BodyOf(script, Place)?.Threshold?.Text ?? ConditionFieldViewModel.DefaultThreshold)}",
            _ => "none"
        };
    }

    internal static BodySyntax? BodyOf(AgentLabScript script, FieldPlace place)
    {
        var state = script.Behaviour?.FindState(place.State);
        return state != null && place.Body >= 0 && place.Body < state.Bodies.Count ? state.Bodies[place.Body] : null;
    }

    private static ValueSyntax? ValueOf(BodySyntax body, BodyValue value)
    {
        return value switch
        {
            BodyValue.Threshold => body.Threshold,
            BodyValue.Window => body.Window,
            _ => body.Weight
        };
    }
}
