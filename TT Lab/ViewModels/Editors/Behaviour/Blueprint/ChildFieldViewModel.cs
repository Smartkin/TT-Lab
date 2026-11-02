using System;
using System.Globalization;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// What a state runs as its child, typed in the place of its chip as the state's parentheses have it (a name, a string with its quotes, a
/// number): committed through <see cref="BehaviourEdits.SetChild(AgentLabScript, string, string)"/> (a name or a string's text written by the
/// writing rule, a number as one, nothing or none taking the child away; the object slot it ran instead taken off), one step. Its completion
/// is the code's in the state's parentheses: the behaviours of the graph's scope, a name several of them have by each one's URI
/// </summary>
internal sealed class ChildFieldViewModel : ScriptFieldViewModel
{
    // The game's children are 15 bits
    private const int MostChild = Int16.MaxValue;

    public ChildFieldViewModel(StateCardViewModel card) : base(card, null, FragmentKind.BehaviourReference)
    {
    }

    public override FieldPart Part => FieldPart.Child;

    protected override string? Read(AgentLabScript script) =>
        script.Behaviour?.FindState(Place.State) is { } state ? script.Text.Substring(state.Child.Span.Start, state.Child.Span.Length) : null;

    protected override AgentLabTextContext? ContextIn(AgentLabScript script) =>
        script.Behaviour?.FindState(Place.State) is { } state ? AgentLabTextContext.Of(script, state.Child) : null;

    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        var child = AgentLabFragment.Parse(FragmentKind.BehaviourReference, text.Trim()).Reference;
        return child?.Form switch
        {
            null or AgentLabReferenceForm.None => script => BehaviourEdits.SetChild(script, place.State, (string?)null),
            AgentLabReferenceForm.Number when NumberOf(child.Reference) is { } number => script => BehaviourEdits.SetChild(script, place.State, number),
            AgentLabReferenceForm.Name or AgentLabReferenceForm.String => script => BehaviourEdits.SetChild(script, place.State, child.Reference),
            _ => null
        };
    }

    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text) => script.Behaviour?.FindState(place.State)?.Child.Span;

    // What the game reads as every behaviour is no child, a number past what a child can be isn't one
    protected override FieldError? WhyNot(string text)
    {
        var child = AgentLabFragment.Parse(FragmentKind.BehaviourReference, text.Trim()).Reference;
        return child?.Form switch
        {
            AgentLabReferenceForm.Any => new FieldError("A state's child behaviour can't be any", 0, text.Length),
            AgentLabReferenceForm.Number when NumberOf(child.Reference) == null =>
                new FieldError($"{child.Reference} isn't a behaviour a state can run: a child is 0 to {MostChild}", 0, text.Length),
            _ => null
        };
    }

    private static int? NumberOf(string number)
    {
        var hex = number.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        return int.TryParse(hex ? number[2..] : number, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var value)
               && value is >= 0 and <= MostChild
            ? value
            : null;
    }
}

/// <summary>
/// The object's behaviour slot a state runs instead of a child, typed in the place of its chip (<c>Slot</c> and the slot's name): committed
/// through <see cref="BehaviourEdits.SetObjectSlot"/>, nothing taking it off, one step. Its completion is the code's in
/// <c>[UseObjectSlot(</c> ... <c>)]</c>, the slots' names
/// </summary>
internal sealed class SlotFieldViewModel : ScriptFieldViewModel
{
    public SlotFieldViewModel(StateCardViewModel card) : base(card, null, FragmentKind.Factor)
    {
    }

    public override FieldPart Part => FieldPart.Slot;

    protected override string? Read(AgentLabScript script) =>
        script.Behaviour?.FindState(Place.State) is { } state ? state.ObjectSlot?.Value ?? string.Empty : null;

    protected override AgentLabTextContext? ContextIn(AgentLabScript script)
    {
        try
        {
            return AgentLabTextContext.ForObjectSlot(script, Place.State);
        }
        catch (AgentLabEditException)
        {
            return null;
        }
    }

    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        var slot = text.Trim().Length == 0 ? null : text.Trim();
        return script => BehaviourEdits.SetObjectSlot(script, place.State, slot);
    }

    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text) => script.Behaviour?.FindState(place.State)?.ObjectSlot?.ValueSpan;

    protected override FieldError? Reads(string text) => text.Trim().Length == 0 ? null : ReadsAsName(text, "an object slot's name");
}
