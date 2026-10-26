using System;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A command of a body in its list's one line editor, or the line a new one is typed on (<see cref="IsNew"/>): committed in the command's
/// place (<see cref="BehaviourEdits.ReplaceCommand"/>, a line of two commands becoming two), nothing taking the command out, a new one put in
/// after the body's last (<see cref="BehaviourEdits.InsertCommands"/>). Its completion, hover and navigation are the script's at the command's
/// place, a body's other statements left out of what's offered
/// </summary>
internal sealed class CommandEditorViewModel : ScriptFieldViewModel
{
    public CommandEditorViewModel(CommandListViewModel list, int index) : base(list.Row, FragmentKind.Commands)
    {
        List = list;
        Index = index;
    }

    public CommandListViewModel List { get; }

    // The command's index in its body, -1 for the line a new one is typed on: the list moves the editor with its command
    public int Index { get; internal set; }

    public bool IsNew => Index < 0;

    public void Remove() => List.Remove(this);

    protected override string? Read(AgentLabScript script)
    {
        if (ValueFieldViewModel.BodyOf(script, Place) is not { } body)
        {
            return null;
        }

        return IsNew ? string.Empty : Index < body.Commands.Count ? body.Commands[Index].Text : null;
    }

    protected override AgentLabTextContext? ContextIn(AgentLabScript script)
    {
        if (ValueFieldViewModel.BodyOf(script, Place) is not { } body)
        {
            return null;
        }

        try
        {
            return IsNew ? AgentLabTextContext.ForNewCommand(script, Place.State, Place.Body, body.Commands.Count)
                : Index < body.Commands.Count ? AgentLabTextContext.Of(script, body.Commands[Index]) : null;
        }
        catch (AgentLabEditException)
        {
            return null;
        }
    }

    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        var index = Index;
        var written = text.Trim().Length == 0 ? null : text;
        if (IsNew)
        {
            return written == null ? null : script => BehaviourEdits.InsertCommands(script, place.State, place.Body, CountIn(script, place), written);
        }

        return written == null
            ? script => BehaviourEdits.RemoveCommand(script, place.State, place.Body, index)
            : script => BehaviourEdits.ReplaceCommand(script, place.State, place.Body, index, written);
    }

    // The commands the text makes in their place: from the command's index, a new one's after the commands before it. A text making none (the
    // new command's empty line, a line emptied to take its command out) is at no place: the body's last command's problems, or the next one's,
    // were said under it
    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text)
    {
        var count = AgentLabFragment.Parse(FragmentKind.Commands, text).Commands.Count;
        if (count == 0 || ValueFieldViewModel.BodyOf(script, place) is not { Commands.Count: > 0 } body)
        {
            return null;
        }

        var first = IsNew ? Math.Max(0, body.Commands.Count - count) : Index;
        if (first >= body.Commands.Count)
        {
            return null;
        }

        var last = Math.Min(first + count, body.Commands.Count) - 1;
        return TextSpan.FromBounds(body.Commands[first].Span.Start, body.Commands[last].Span.End);
    }

    protected override void Followed(AgentLabScript script) => Placeholder = IsNew ? "A new command: Enter puts it in after the others" : null;

    private static int CountIn(AgentLabScript script, FieldPlace place) => ValueFieldViewModel.BodyOf(script, place)?.Commands.Count ?? 0;
}
