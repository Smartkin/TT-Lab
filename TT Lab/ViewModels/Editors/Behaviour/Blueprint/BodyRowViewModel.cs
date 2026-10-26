using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A body's row of its state's card: its head, its window, weight and restart, its first commands and the pin wired to the card its
/// <c>execute</c> goes to (a jump to its own state is a loop on the row). Its head's references are described and opened like a command
/// line's (<see cref="IReferenceLine"/>)
/// </summary>
internal sealed partial class BodyRowViewModel : ReactiveObject, IReferenceLine
{
    private readonly PointedReference _pointed = new();
    private LazyTip? _headTip;
    private bool _isSelected;

    public BodyRowViewModel(StateCardViewModel card)
    {
        Card = card;
    }

    public StateCardViewModel Card { get; }

    [Reactive]
    private int _index;

    [Reactive]
    private BodyKind _kind;

    [Reactive]
    private ColoredCode _head = ColoredCode.Empty;

    [Reactive]
    private string? _window;

    [Reactive]
    private string _weight = string.Empty;

    // The weight isn't written: 1 / the threshold, shown greyed
    [Reactive]
    private bool _isWeightDefault;

    [Reactive]
    private bool _restarts;

    // "+N more" past the commands the row shows
    [Reactive]
    private string? _more;

    [Reactive]
    private string? _target;

    [Reactive]
    private bool _isSelfLoop;

    // Where the row's output pin is on the canvas, which its connection goes from
    [Reactive]
    private Point _outputAnchor;

    [Reactive]
    private bool _isHighlighted;

    // What's wrong with the body that no command it shows has
    [Reactive]
    private string? _problems;

    [Reactive]
    private bool _hasErrors;

    [Reactive]
    private bool _hasWarnings;

    public ObservableCollection<CommandLineViewModel> Commands { get; } = [];

    // The node editor open on the row (its condition and values, or its commands), made when it's opened
    [Reactive(SetModifier = AccessModifier.Private)]
    private IBodyEditor? _editor;

    public bool IsSelected
    {
        get => _isSelected;
        set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }

    /// <summary>
    /// Opens the editor of the body's head and values, the value given getting the focus first; none while the blueprint is read-only
    /// </summary>
    public ConditionEditorViewModel? EditCondition(BodyValue? focus = null) => Open(() => new ConditionEditorViewModel(this, focus));

    /// <summary>
    /// Opens the editor of the body's commands, the command of the index getting the focus first (the new command's line for none)
    /// </summary>
    public CommandListViewModel? EditCommands(int? focus = null) => Open(() => new CommandListViewModel(this, focus));

    /// <summary>
    /// Closes the row's editor: what's typed in it and reads committed when it was left, dropped otherwise (Escape, the row or its script gone)
    /// </summary>
    public void CloseEditor(bool commit)
    {
        if (Editor is not { } editor)
        {
            return;
        }

        Editor = null;
        editor.Close(commit);
    }

    private T? Open<T>(Func<T> make) where T : class, IBodyEditor
    {
        if (!Card.IsEditable || Syntax == null)
        {
            Card.Canvas.Notice = BlueprintViewModel.ReadOnlyNotice;
            return null;
        }

        CloseEditor(true);
        Card.Canvas.EditorOpened(this);
        var editor = make();
        Editor = editor;
        return editor;
    }

    // The head's hover hint and what's wrong with the body, worked out once it's shown
    public LazyTip HeadTip => _headTip ??= new LazyTip(MakeHeadTip);

    public string? TargetText => Target == null ? null : IsSelfLoop ? null : $"→ {Target}";

    internal BodySyntax? Syntax { get; private set; }

    // The body's text as the row last showed it, what its card's rows follow their bodies by
    internal string ShownText { get; private set; } = string.Empty;

    // The connection of the row's execute, none for none or to its own state
    internal ConnectionViewModel? Connection { get; set; }

    internal void Show(AgentLabScript script, BodySyntax body)
    {
        Syntax = body;
        ShownText = script.Text.Substring(body.Span.Start, body.Span.Length);
        Index = body.Index;
        Kind = body.Kind;
        var head = script.Text.Substring(body.HeadSpan.Start, body.HeadSpan.Length);
        if (head != Head.Source)
        {
            Head = ColoredCode.Of(head);
        }

        Window = body.Window == null ? null : $"window {body.Window.Text}";
        if (body.Weight != null)
        {
            Weight = $"weight {body.Weight.Text}";
            IsWeightDefault = false;
        }
        else
        {
            Weight = $"weight 1/{body.Threshold?.Text ?? "0.5"}";
            IsWeightDefault = true;
        }

        Restarts = body.Restart?.Text == "true";
        Target = body.Execute?.Target;
        IsSelfLoop = Target != null && Target == Card.Name;
        this.RaisePropertyChanged(nameof(TargetText));
        var shown = BlueprintMetrics.CommandLines(body.Commands.Count) > BlueprintMetrics.MaxCommandLines ? BlueprintMetrics.MaxCommandLines : body.Commands.Count;
        for (var i = 0; i < shown; i++)
        {
            if (i < Commands.Count)
            {
                Commands[i].Show(body.Commands[i]);
            }
            else
            {
                var command = new CommandLineViewModel(this);
                command.Show(body.Commands[i]);
                Commands.Add(command);
            }
        }

        while (Commands.Count > shown)
        {
            Commands.RemoveAt(Commands.Count - 1);
        }

        More = body.Commands.Count > shown ? $"+{body.Commands.Count - shown} more" : null;
        _pointed.Forget();
        ResetTip();
        Editor?.Follow();
    }

    // The same text in a new model: only its spans move
    internal void Retarget(BodySyntax body)
    {
        Syntax = body;
        for (var i = 0; i < Commands.Count; i++)
        {
            Commands[i].Retarget(body.Commands[i]);
        }

        _pointed.Forget();
        ResetTip();
        Editor?.Follow();
    }

    // The pointer over the head
    public void PointAt(int? shown)
    {
        if (Syntax != null && _pointed.Point(Card, Syntax.HeadSpan.Start, Head, shown))
        {
            ResetTip();
        }
    }

    public bool OpenAt(int shown) => Syntax != null && PointedReference.Open(Card, Syntax.HeadSpan.Start, Head, shown);

    internal void ShowProblems(IReadOnlyList<(string Message, bool IsError)>? problems)
    {
        var text = problems == null || problems.Count == 0 ? null : string.Join("\n", problems.Select(problem => problem.Message));
        var hasErrors = problems?.Any(problem => problem.IsError) == true;
        if (text == Problems && hasErrors == HasErrors)
        {
            return;
        }

        Problems = text;
        HasErrors = hasErrors;
        HasWarnings = !hasErrors && text != null;
        ResetTip();
    }

    private void ResetTip()
    {
        if (_headTip == null)
        {
            return;
        }

        _headTip = null;
        this.RaisePropertyChanged(nameof(HeadTip));
    }

    private string MakeHeadTip()
    {
        var lines = new List<string>();
        if (Problems != null)
        {
            lines.Add(Problems);
        }

        if (_pointed.Describe(Card) is { } reference)
        {
            lines.AddRange(reference);
        }
        else if (Syntax?.Condition is { } condition && Card.Script is { } script &&
                 AgentLabCompletion.GetHover(script.Text, condition.NameSpan.Start, Card.Canvas.Definitions) is { } hover)
        {
            lines.Add(hover.Title);
            if (!string.IsNullOrEmpty(hover.Description))
            {
                lines.Add(hover.Description);
            }
        }

        if (lines.Count == 0)
        {
            lines.Add(Kind switch
            {
                BodyKind.Else => "else: runs when no other body of the state passes",
                BodyKind.Completion => "completion: runs when the state's control packet or child behaviour finishes",
                _ => Head.Text
            });
        }

        return string.Join("\n", lines);
    }

    public override string ToString() => $"Row {Index} of {Card.Name}: {Head}";
}
