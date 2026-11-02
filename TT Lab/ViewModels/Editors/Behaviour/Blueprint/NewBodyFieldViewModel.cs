using System;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// The condition of an 'if' body being added to a state, typed in a row under the card's others (<c>if Condition() &gt; 0.5</c>): committed,
/// the body is added with it after the state's last (<see cref="BehaviourEdits.AddBody"/>, one step), and its row takes the place of this
/// one. Its completion, hover and hint are the condition name's in that body's head
/// </summary>
internal sealed class NewBodyFieldViewModel : ScriptFieldViewModel
{
    public NewBodyFieldViewModel(StateCardViewModel card) : base(card, null, FragmentKind.ConditionCall)
    {
    }

    public override FieldPart Part => FieldPart.NewBody;

    protected override string? Read(AgentLabScript script) => script.Behaviour?.FindState(Place.State) != null ? string.Empty : null;

    protected override AgentLabTextContext? ContextIn(AgentLabScript script)
    {
        try
        {
            var call = AgentLabTextContext.ForNewBody(script, Place.State);
            return new AgentLabTextContext(call.Prefix, "()" + call.Suffix, FragmentKind.ConditionCall);
        }
        catch (AgentLabEditException)
        {
            return null;
        }
    }

    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        var condition = text.Trim();
        return script => BehaviourEdits.AddBody(script, place.State, BodyKind.If, condition);
    }

    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text) =>
        script.Behaviour?.FindState(place.State)?.Bodies is { Count: > 0 } bodies ? bodies[^1].Condition?.NameSpan : null;

    protected override FieldError? Reads(string text) =>
        text.Trim().Length == 0 ? new FieldError("An 'if' body needs a condition", 0, 0) : ReadsAsName(text, "a condition's name");

    protected override void Typed(string text) => Hint = ConditionFieldViewModel.SignatureOf(text, Canvas.Definitions);
}
