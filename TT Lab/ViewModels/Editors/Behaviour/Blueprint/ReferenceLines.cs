using System.Collections.Generic;
using Twinsanity.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A line of a card's code whose references the pointer finds (a command's object, surface or particle system, a condition's object):
/// hovering one makes the line's tooltip what it finds and Ctrl+click opens it, the code editor's callbacks at the line's place in the script
/// </summary>
internal interface IReferenceLine
{
    /// <summary>
    /// The pointer is over the place of what the line shows, none for off its text
    /// </summary>
    void PointAt(int? shown);

    /// <summary>
    /// Ctrl+click at a place of what the line shows: what the reference there finds opens, false for no reference or nothing found
    /// </summary>
    bool OpenAt(int shown);
}

/// <summary>
/// A line of a card's code whose parts a click types in their place (a body's head, a command): a pointer over one outlines it and shows
/// what a click does there
/// </summary>
internal interface IEditableLine
{
    /// <summary>
    /// The part of what the line shows at a place, where it's shown and whether a click switches it rather than typing it; none off the parts
    /// or while the card can't be edited
    /// </summary>
    (int Start, int End, bool IsSwitch)? EditablePartAt(int shown);
}

/// <summary>
/// What a card's line of code refers to under the pointer, looked for in the card's script at the line's place: a token at a time, moving
/// within one asks nothing again
/// </summary>
internal sealed class PointedReference
{
    private int? _run;
    private int _offset;

    public AgentLabReference? Reference { get; private set; }

    /// <summary>
    /// The pointer over a place of the line, which starts at the offset of the card's script, none for off it: true when the reference it's on
    /// changed
    /// </summary>
    public bool Point(StateCardViewModel card, int lineStart, ColoredCode code, int? shown)
    {
        var token = shown is { } place ? code.TokenAt(place) : null;
        if (token?.Run == _run)
        {
            return false;
        }

        _run = token?.Run;
        var before = Reference;
        _offset = token is { } at ? lineStart + at.Offset : 0;
        Reference = token == null ? null : Find(card, _offset);
        return Reference?.Span != before?.Span;
    }

    // The line shows another model: what the pointer was on is looked for again once it moves
    public void Forget()
    {
        _run = null;
        Reference = null;
    }

    /// <summary>
    /// What hovering the reference the pointer is on says in the code: the word there and what the reference finds or why it finds nothing,
    /// none while it's on no reference
    /// </summary>
    public IReadOnlyList<string>? Describe(StateCardViewModel card)
    {
        if (Reference is not { } reference || card.Script is not { } script)
        {
            return null;
        }

        var title = AgentLabCompletion.GetHover(script.Text, _offset, card.Canvas.Definitions)?.Title;
        var description = card.Canvas.DescribeReference(reference);
        return title == null ? [description] : [title, description];
    }

    /// <summary>
    /// Ctrl+click at a place of the line: what the reference there finds opens, false for none
    /// </summary>
    public static bool Open(StateCardViewModel card, int lineStart, ColoredCode code, int shown)
    {
        if (code.TokenAt(shown) is not { } token || Find(card, lineStart + token.Offset) is not { } reference || card.Canvas.FindReference(reference) is not { } target)
        {
            return false;
        }

        card.Canvas.OpenTarget(target);
        return true;
    }

    // The reference the place of the card's script is in, not one it only ends at (which GetReference takes too)
    private static AgentLabReference? Find(StateCardViewModel card, int offset)
    {
        return card.Script is { } script && AgentLabCompletion.GetReference(script.Text, offset, card.Canvas.Definitions) is { } reference && offset < reference.End
            ? reference
            : null;
    }
}
