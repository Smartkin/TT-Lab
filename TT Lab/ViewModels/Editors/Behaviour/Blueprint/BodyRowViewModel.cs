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

// What a part of an 'if' body's head is
internal enum HeadPartKind
{
    Name,
    Parameter,
    Comparison,
    Threshold
}

// A part of an 'if' body's head: what it is, where it's shown (what a pointer over it outlines, the parentheses with the parameter) and where
// its field's text is in the head's code
internal readonly record struct HeadPart(HeadPartKind Kind, int ShownStart, int ShownEnd, int Start, int End);

/// <summary>
/// A body's row of its state's card: its head, its threshold (an else or completion body's), window, weight and restart, its first commands and
/// the pin wired to the card its <c>execute</c> goes to (a jump to its own state is a loop on the row). Its parts are typed in their place
/// once clicked (<see cref="Editing"/>, the canvas's one field: the head's condition, parameter and threshold, a value's chip, the commands as
/// one text), the comparison and the restart switched by a click. Its head's references are described and opened like a command line's
/// (<see cref="IReferenceLine"/>)
/// </summary>
internal sealed partial class BodyRowViewModel : ReactiveObject, IReferenceLine, IEditableLine
{
    private readonly PointedReference _pointed = new();
    private LazyTip? _headTip;
    private bool _isSelected;
    private ScriptFieldViewModel? _editing;
    private IReadOnlyList<HeadPart>? _headParts;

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

    // An else or completion body's threshold as it's written, none while it isn't (an 'if' body's is in its head)
    [Reactive]
    private string? _threshold;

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

    public bool IsSelected
    {
        get => _isSelected;
        set => this.RaiseAndSetIfChanged(ref _isSelected, value);
    }

    /// <summary>
    /// The field typed in the place of one of the row's parts, none for none (the canvas has one open at a time)
    /// </summary>
    public ScriptFieldViewModel? Editing
    {
        get => _editing;
        internal set
        {
            if (_editing == value)
            {
                return;
            }

            _editing = value;
            this.RaisePropertyChanged();
            RaiseShown();
        }
    }

    // A head part is typed in place of the head's line
    public bool IsEditingHead => _editing is ConditionFieldViewModel or ValueFieldViewModel { IsInHead: true };

    public bool ShowsHead => !IsEditingHead;

    // The parts typed in their place aren't shown meanwhile
    public bool ShowsThreshold => Threshold != null && _editing is not ValueFieldViewModel { Part: FieldPart.Threshold, IsInHead: false };

    public bool ShowsWindow => Window != null && _editing is not { Part: FieldPart.Window };

    public bool ShowsWeight => _editing is not { Part: FieldPart.Weight };

    public bool ShowsCommands => _editing is not { Part: FieldPart.Commands };

    public bool ShowsMore => More != null && ShowsCommands;

    // The head's comparison passes below the threshold
    public bool IsNot => Syntax?.IsNot == true;

    // The head's hover hint and what's wrong with the body, worked out once it's shown
    public LazyTip HeadTip => _headTip ??= new LazyTip(MakeHeadTip);

    public string? TargetText => Target == null ? null : IsSelfLoop ? null : $"→ {Target}";

    internal BodySyntax? Syntax { get; private set; }

    // The body's text as the row last showed it, what its card's rows follow their bodies by
    internal string ShownText { get; private set; } = string.Empty;

    // The connection of the row's execute, none for none or to its own state
    internal ConnectionViewModel? Connection { get; set; }

    /// <summary>
    /// The head's condition typed in its place (an else or completion body's head made an 'if' one's, which it is once a condition is
    /// committed), the caret at a place of its name or the end; picked, its text picked and its completion's list open
    /// </summary>
    public ConditionFieldViewModel? EditCondition(int? caret = null, bool pick = false) => Open(new ConditionFieldViewModel(this, false) { Caret = caret, Picks = pick });

    public ConditionFieldViewModel? EditParameter(int? caret = null) => Open(new ConditionFieldViewModel(this, true) { Caret = caret });

    // A value typed in its place, a value the body doesn't write added so
    public ValueFieldViewModel? EditValue(BodyValue value, int? caret = null) => Open(new ValueFieldViewModel(this, value) { Caret = caret });

    /// <summary>
    /// The body's commands typed as one text over their lines, the caret at a place of the command of the index (its column in its text), at
    /// the end for none
    /// </summary>
    public CommandsTextFieldViewModel? EditCommands(int? command = null, int column = 0) => Open(new CommandsTextFieldViewModel(this, command, column));

    // The commands' text with a new last line to type on
    public CommandsTextFieldViewModel? AddCommands() => Open(new CommandsTextFieldViewModel(this, addsLine: true));

    // Enter on the row picked: an 'if' body's condition, else the commands
    public ScriptFieldViewModel? EditFirstPart() => Kind == BodyKind.If ? EditCondition() : EditCommands();

    /// <summary>
    /// What a click on the head does at a place of what it shows (the character under the pointer) with the caret's place nearest it: the
    /// part's field with its caret there, the comparison switched; null off the parts, an else's or a completion's head, or while the card
    /// can't be edited
    /// </summary>
    internal Action? HeadClick(int under, int caret)
    {
        if (!Card.IsEditable || HeadPartAt(under) is not { } part)
        {
            return null;
        }

        var at = Math.Clamp(Head.SourceAt(caret) - part.Start, 0, part.End - part.Start);
        return part.Kind switch
        {
            HeadPartKind.Name => () => EditCondition(at),
            HeadPartKind.Parameter => () => EditParameter(at),
            HeadPartKind.Threshold => () => EditValue(BodyValue.Threshold, at),
            _ => () => Card.SwitchComparison(this)
        };
    }

    // A click on a command line at a place of what it shows: the commands typed, the caret there
    internal Action? CommandClick(CommandLineViewModel line, int caret)
    {
        var index = Commands.IndexOf(line);
        return Card.IsEditable && index >= 0 ? () => EditCommands(index, line.Code.SourceAt(caret)) : null;
    }

    // "+N more": every command typed, the caret at the first the row didn't show
    internal Action? MoreClick() => Card.IsEditable ? () => EditCommands(BlueprintMetrics.MaxCommandLines) : null;

    // A click on a value's chip at a place of what it shows ("window 0.2"): its field, the caret there in its value
    internal Action? ValueClick(BodyValue value, int caret)
    {
        if (!Card.IsEditable)
        {
            return null;
        }

        var written = value switch
        {
            BodyValue.Threshold => Syntax?.Threshold?.Text,
            BodyValue.Window => Syntax?.Window?.Text,
            _ => Syntax?.Weight?.Text
        };
        var at = written == null ? 0 : Math.Clamp(caret - LabelOf(value).Length, 0, written.Length);
        return () => EditValue(value, at);
    }

    // The restart chip switched off
    internal Action? RestartClick() => Card.IsEditable ? () => Card.SetRestart(Index, false) : null;

    // What a value's chip says before the value
    internal static string LabelOf(BodyValue value) => $"{value.ToString().ToLowerInvariant()} ";

    public (int Start, int End, bool IsSwitch)? EditablePartAt(int shown) =>
        Card.IsEditable && HeadPartAt(shown) is { } part ? (part.ShownStart, part.ShownEnd, part.Kind == HeadPartKind.Comparison) : null;

    /// <summary>
    /// What the head shows around the part a field is typed in: before it, after it and where that starts in what the head shows (none for a
    /// head made an 'if' one, whose code the head doesn't have)
    /// </summary>
    internal (ColoredCode Before, ColoredCode After, int? AfterAt) HeadAround(ScriptFieldViewModel field)
    {
        if (field is ConditionFieldViewModel { IsPendingIf: true })
        {
            var (before, after) = HeadAroundCondition(Syntax?.Threshold?.Text ?? ConditionFieldViewModel.DefaultThreshold);
            return (before, after, null);
        }

        var body = Syntax;
        var span = field.Part switch
        {
            FieldPart.Condition => body?.Condition?.NameSpan,
            FieldPart.Parameter => body?.Condition?.ParameterSpan,
            _ => body?.Threshold?.ValueSpan
        };
        if (body == null || span is not { } part)
        {
            return (Head, ColoredCode.Empty, null);
        }

        var start = Head.ShownAt(part.Start - body.HeadSpan.Start);
        var end = Head.ShownAt(part.End - body.HeadSpan.Start);
        return (Head.Slice(0, start), Head.Slice(end, Head.Text.Length), end);
    }

    // What an 'if' body's head shows around a condition typed before the head has one: "if " and "() > threshold"
    internal static (ColoredCode Before, ColoredCode After) HeadAroundCondition(string threshold)
    {
        const string name = "Condition";
        var head = ColoredCode.Of($"if {name}() > {threshold}");
        return (head.Slice(0, 3), head.Slice(3 + name.Length, head.Text.Length));
    }

    internal void Show(AgentLabScript script, BodySyntax body)
    {
        Syntax = body;
        _headParts = null;
        ShownText = script.Text.Substring(body.Span.Start, body.Span.Length);
        Index = body.Index;
        Kind = body.Kind;
        var head = script.Text.Substring(body.HeadSpan.Start, body.HeadSpan.Length);
        if (head != Head.Source)
        {
            Head = ColoredCode.Of(head);
        }

        Threshold = body.Kind != BodyKind.If && body.Threshold != null ? $"{LabelOf(BodyValue.Threshold)}{body.Threshold.Text}" : null;
        Window = body.Window == null ? null : $"{LabelOf(BodyValue.Window)}{body.Window.Text}";
        if (body.Weight != null)
        {
            Weight = $"{LabelOf(BodyValue.Weight)}{body.Weight.Text}";
            IsWeightDefault = false;
        }
        else
        {
            Weight = $"{LabelOf(BodyValue.Weight)}1/{body.Threshold?.Text ?? ConditionFieldViewModel.DefaultThreshold}";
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
        RaiseShown();
        FollowEditing();
    }

    // The same text in a new model: only its spans move
    internal void Retarget(BodySyntax body)
    {
        Syntax = body;
        _headParts = null;
        for (var i = 0; i < Commands.Count; i++)
        {
            Commands[i].Retarget(body.Commands[i]);
        }

        _pointed.Forget();
        ResetTip();
        FollowEditing();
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

    private T? Open<T>(T field) where T : ScriptFieldViewModel => Syntax == null ? null : Card.Canvas.OpenEditor(field);

    // The field typed in the row's place reads its place in the script the row shows now, closed once it isn't there
    private void FollowEditing()
    {
        if (_editing is { } field && !field.Follow())
        {
            Card.Canvas.CloseEditor(field);
        }
    }

    private void RaiseShown()
    {
        this.RaisePropertyChanged(nameof(IsEditingHead));
        this.RaisePropertyChanged(nameof(ShowsHead));
        this.RaisePropertyChanged(nameof(ShowsThreshold));
        this.RaisePropertyChanged(nameof(ShowsWindow));
        this.RaisePropertyChanged(nameof(ShowsWeight));
        this.RaisePropertyChanged(nameof(ShowsCommands));
        this.RaisePropertyChanged(nameof(ShowsMore));
    }

    // The head's part at a place of what it shows, none for the part typed in its place (what's shown around it is the head's)
    private HeadPart? HeadPartAt(int shown)
    {
        foreach (var part in _headParts ??= MakeHeadParts())
        {
            if (shown >= part.ShownStart && shown < part.ShownEnd)
            {
                return IsTyped(part.Kind) ? null : part;
            }
        }

        return null;
    }

    private bool IsTyped(HeadPartKind kind) => kind switch
    {
        HeadPartKind.Name => _editing is ConditionFieldViewModel { IsParameter: false },
        HeadPartKind.Parameter => _editing is ConditionFieldViewModel { IsParameter: true },
        HeadPartKind.Threshold => _editing is ValueFieldViewModel { IsInHead: true },
        _ => false
    };

    // An 'if' body's head's parts: its condition's name, what's in its parentheses with them (the name's for a condition that reads none and
    // has none written), its comparison and its threshold
    private IReadOnlyList<HeadPart> MakeHeadParts()
    {
        if (Syntax is not { Kind: BodyKind.If, Condition: { } condition } body)
        {
            return [];
        }

        var head = body.HeadSpan.Start;
        var parts = new List<HeadPart>(4);
        void Add(HeadPartKind kind, TextSpan shown, TextSpan field) =>
            parts.Add(new HeadPart(kind, Head.ShownAt(shown.Start - head), Head.ShownAt(shown.End - head), field.Start - head, field.End - head));

        if (condition.ParameterText != null || ConditionFieldViewModel.ReadsParameter(condition.Name, Card.Canvas.Definitions))
        {
            Add(HeadPartKind.Name, condition.NameSpan, condition.NameSpan);
            Add(HeadPartKind.Parameter, TextSpan.FromBounds(condition.NameSpan.End, condition.CallSpan.End), condition.ParameterSpan);
        }
        else
        {
            Add(HeadPartKind.Name, condition.CallSpan, condition.NameSpan);
        }

        if (body.ComparisonSpan is { } comparison)
        {
            Add(HeadPartKind.Comparison, comparison, comparison);
        }

        if (body.Threshold is { InHead: true } threshold)
        {
            Add(HeadPartKind.Threshold, threshold.ValueSpan, threshold.ValueSpan);
        }

        return parts;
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
