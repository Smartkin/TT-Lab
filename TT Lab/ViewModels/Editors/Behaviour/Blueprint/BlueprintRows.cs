using System.Collections.Generic;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// A row of a node under its title (BlueprintMetrics' rows): a pin, a packed argument's name above its fields' pins, a body's head, "Show N
// more" and a state's Add body
internal abstract class BlueprintRowViewModel : ReactiveObject
{
    protected BlueprintRowViewModel(BlueprintNodeViewModel node)
    {
        Node = node;
    }

    public BlueprintNodeViewModel Node { get; }
}

// What's wrong at a node, a pin or a body: its tooltip's lines, and whether any is an error (marked red, else amber)
internal static class BlueprintProblems
{
    public static (string? Text, bool HasErrors) Of(IReadOnlyList<(string Message, bool IsError)>? problems) =>
        problems == null || problems.Count == 0 ? (null, false) : (string.Join("\n", problems.Select(problem => problem.Message)), problems.Any(problem => problem.IsError));
}

/// <summary>
/// A packed argument's name above its fields' pins
/// </summary>
internal sealed class BlueprintGroupRowViewModel(BlueprintNodeViewModel node, string name) : BlueprintRowViewModel(node)
{
    public string Name { get; } = name;
}

/// <summary>
/// "Show N more" under the pins a node shows, of the pins it folds away at a new node's value (decision 5)
/// </summary>
internal sealed partial class BlueprintMoreRowViewModel(BlueprintNodeViewModel node) : BlueprintRowViewModel(node)
{
    [Reactive]
    private string _text = string.Empty;
}

/// <summary>
/// A state's Add body under its sections
/// </summary>
internal sealed class BlueprintAddBodyRowViewModel(BlueprintNodeViewModel node) : BlueprintRowViewModel(node);

/// <summary>
/// A body of a state as a section of its node: its head (its kind, its Condition pin but on a completion body, its Next pin and the handle
/// moving it), the values and command pins under it being rows of their own
/// </summary>
internal sealed partial class BlueprintSectionViewModel : BlueprintRowViewModel
{
    public BlueprintSectionViewModel(BlueprintNodeViewModel node, int index) : base(node)
    {
        Index = index;
    }

    public int Index { get; }

    [Reactive(SetModifier = AccessModifier.Private)]
    private BodyKind _kind;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _title = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _hint = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private BlueprintPinViewModel? _condition;

    [Reactive(SetModifier = AccessModifier.Private)]
    private BlueprintPinViewModel? _next;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isFirst;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isLast;

    // The caret of the code is in the body
    [Reactive]
    private bool _isHighlighted;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _problems;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasErrors;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasWarnings;

    public BodySyntax? Syntax { get; private set; }

    internal void Show(BlueprintSection section, BlueprintPinViewModel? condition, BlueprintPinViewModel next, int count)
    {
        Syntax = section.Syntax;
        Kind = section.Kind;
        Condition = condition;
        Next = next;
        IsFirst = section.Index == 0;
        IsLast = section.Index == count - 1;
        Title = section.Kind switch
        {
            BodyKind.If => "If",
            BodyKind.Else => "Else",
            _ => "On completion"
        };
        var hint = section.Kind switch
        {
            BodyKind.If => "Runs when its condition passes its threshold and it does best of the bodies that pass: unwiring the condition makes it an else body",
            BodyKind.Else => "Runs when no other body passes (the game's fallback condition): wiring a condition into it makes it an if body",
            _ => "Runs once the state's control packet or child behaviour finishes"
        };
        if (hint != Hint)
        {
            Hint = hint;
            this.RaisePropertyChanged(nameof(Tip));
        }
    }

    // The title's tooltip: what the body's kind does and what's wrong in it
    public string Tip => Problems == null ? Hint : $"{Hint}\n{Problems}";

    internal void ShowProblems(IReadOnlyList<(string Message, bool IsError)>? problems)
    {
        var (text, hasErrors) = BlueprintProblems.Of(problems);
        if (text == Problems && hasErrors == HasErrors)
        {
            return;
        }

        Problems = text;
        HasErrors = hasErrors;
        HasWarnings = !hasErrors && text != null;
        this.RaisePropertyChanged(nameof(Tip));
    }

    public override string ToString() => $"{Node.Title} section {Index} {Kind}";
}
