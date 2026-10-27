using System;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// The name of an 'if' body's condition, or what's in its parentheses: one line of the head <c>if Condition(parameter) &gt; threshold</c>,
/// committed with the head's other values as they're typed (<see cref="ConditionEditorViewModel.HeadOperation"/>, one step). Its completion,
/// hover and navigation are the script's in the head with the other part as it's typed, the parameter's inside the call of the condition typed
/// (<c>if Condition(</c> ... <c>) &gt; t {</c>), so a reference there gets what the condition's parameter refers to
/// </summary>
internal sealed class ConditionFieldViewModel : ScriptFieldViewModel
{
    private readonly ConditionEditorViewModel _editor;

    public ConditionFieldViewModel(ConditionEditorViewModel editor, bool isParameter) : base(editor.Row, isParameter ? FragmentKind.Factor : FragmentKind.ConditionCall)
    {
        _editor = editor;
        IsParameter = isParameter;
    }

    public bool IsParameter { get; }

    // The context made again for what the other part has typed
    internal void TakeContext()
    {
        if (Row.Card.Script is { } script)
        {
            Context = ContextIn(script);
        }
    }

    protected override string? Read(AgentLabScript script)
    {
        if (ValueFieldViewModel.BodyOf(script, Place) is not { } body)
        {
            return null;
        }

        return IsParameter ? body.Condition?.ParameterText ?? string.Empty : body.Condition?.Name ?? string.Empty;
    }

    protected override AgentLabTextContext? ContextIn(AgentLabScript script)
    {
        if (_editor.CallContext is not { } call)
        {
            return null;
        }

        return IsParameter
            ? new AgentLabTextContext(call.Prefix + _editor.Name.Text.Trim() + "(", ")" + call.Suffix, FragmentKind.Factor)
            : new AgentLabTextContext(call.Prefix, "(" + _editor.Parameter.Text + ")" + call.Suffix, FragmentKind.ConditionCall);
    }

    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        return IsParameter ? _editor.HeadOperation(place, parameter: text) : _editor.HeadOperation(place, name: text);
    }

    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text)
    {
        var condition = ValueFieldViewModel.BodyOf(script, place)?.Condition;
        return IsParameter ? condition?.ParameterSpan : condition?.NameSpan;
    }

    // A name is read the way the head's call reads it, nothing written for an 'if' body's says it needs one
    protected override FieldError? Reads(string text)
    {
        if (IsParameter)
        {
            return base.Reads(text);
        }

        var name = text.Trim();
        if (name.Length == 0)
        {
            return _editor.IsIf ? new FieldError("An 'if' body needs a condition", 0, 0) : null;
        }

        if (AgentLabLexer.IsIdentifier(name) && !AgentLabLexer.IsReservedKeyword(name))
        {
            return null;
        }

        // Where the call's grammar stops in the name, past the spaces before it
        var spaces = text.Length - text.TrimStart().Length;
        return Parsed(name + "()", FragmentKind.ConditionCall) is { } error && error.Offset < name.Length
            ? error with { Offset = spaces + error.Offset, Length = Math.Min(error.Length, name.Length - error.Offset) }
            : new FieldError($"{name} isn't a condition's name: a name is letters, digits and underscores, and no word of the language", spaces, name.Length);
    }
}
