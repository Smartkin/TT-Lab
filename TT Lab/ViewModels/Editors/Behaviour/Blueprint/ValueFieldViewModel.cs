using System;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A body's threshold, window or weight as it's written: committed through <see cref="BehaviourEdits.SetBodyValue"/> (an 'if' body's threshold
/// in its head, the others as statements where the decompiler writes them), nothing taking a statement out. Empty, it shows what the body
/// has without one (an else or completion body's 0.5, the weight's 1 / threshold, greyed)
/// </summary>
internal sealed class ValueFieldViewModel : ScriptFieldViewModel
{
    public ValueFieldViewModel(BodyRowViewModel row, BodyValue value) : base(row, FragmentKind.Factor)
    {
        Value = value;
    }

    public BodyValue Value { get; }

    public string Name => Value.ToString().ToLowerInvariant();

    protected override string? Read(AgentLabScript script) => BodyOf(script, Place) is { } body ? ValueOf(body, Value)?.Text ?? string.Empty : null;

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
        return text.Trim().Length == 0 && Value == BodyValue.Threshold && Row.Kind == BodyKind.If
            ? new FieldError("An 'if' body's threshold is in its head, it can't be left out", 0, 0)
            : null;
    }

    protected override void Followed(AgentLabScript script)
    {
        Placeholder = Value switch
        {
            BodyValue.Threshold => Row.Kind == BodyKind.If ? null : "0.5",
            BodyValue.Weight => $"1/{(BodyOf(script, Place)?.Threshold?.Text ?? "0.5")}",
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
