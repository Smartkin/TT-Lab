using System;
using System.Collections.Generic;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A body's head and values to edit, opened from its row: its kind ('if', else, completion), an 'if' body's condition (its name, and what's in
/// its parentheses where the condition reads a parameter), &gt; or &lt;, its threshold, window and weight (empty, the weight's 1 / threshold
/// shows greyed) and its restart. A field commits on Enter or once it's left, the head's parts as they're typed together; a choice right away,
/// each one step of the document's history through TwinTech's edits of the body
/// </summary>
internal sealed partial class ConditionEditorViewModel : ReactiveObject, IBodyEditor
{
    private static readonly IReadOnlyList<string> ComparisonChoices = [">", "<"];
    private static readonly string DefaultThreshold = AgentLabFormat.Float(TwinBehaviourCondition.DefaultThreshold);

    private readonly IReadOnlyList<ScriptFieldViewModel> _fields;
    private readonly CompositeDisposable _subscriptions = new();
    private BodyKind _kind;
    private bool _isNot;
    private bool _restarts;
    private bool _closed;

    public ConditionEditorViewModel(BodyRowViewModel row, BodyValue? focus = null)
    {
        Row = row;
        Focus = focus;
        Name = new ConditionFieldViewModel(this, false);
        Parameter = new ConditionFieldViewModel(this, true);
        Threshold = new ValueFieldViewModel(row, BodyValue.Threshold);
        Window = new ValueFieldViewModel(row, BodyValue.Window);
        Weight = new ValueFieldViewModel(row, BodyValue.Weight);
        _fields = [Name, Parameter, Threshold, Window, Weight];
        ReadBody();
        foreach (var field in _fields)
        {
            field.Escaped += Escape;
            field.Start();
        }

        // The head's parts take each other's text for their contexts, the parameter shows for a condition that reads one
        Name.WhenAnyValue(field => field.Text).Subscribe(_ =>
        {
            Parameter.TakeContext();
            ShowCondition();
        }).DisposeWith(_subscriptions);
        Parameter.WhenAnyValue(field => field.Text).Subscribe(_ => Name.TakeContext()).DisposeWith(_subscriptions);
    }

    public BodyRowViewModel Row { get; }

    // What gets the focus as the editor opens: a value, else the condition's name ('if') or the threshold
    public BodyValue? Focus { get; }

    public ConditionFieldViewModel Name { get; }

    public ConditionFieldViewModel Parameter { get; }

    public ValueFieldViewModel Threshold { get; }

    public ValueFieldViewModel Window { get; }

    public ValueFieldViewModel Weight { get; }

    public string Title => $"Body {Row.Index} of {Row.Card.Name}";

    // An else or completion body made an 'if' one once its condition's name is committed
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isPendingIf;

    // The condition typed's signature and what it checks
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _signature;

    // The script around the head's call, what the condition's parts' contexts are made of
    internal AgentLabTextContext? CallContext { get; private set; }

    public bool IsIf
    {
        get => _kind == BodyKind.If || IsPendingIf;
        set
        {
            if (value && !IsIf)
            {
                IsPendingIf = true;
                Name.Cancel();
                RaiseKind();
            }
        }
    }

    public bool IsElse
    {
        get => _kind == BodyKind.Else && !IsPendingIf;
        set => TakeKind(value, BodyKind.Else);
    }

    public bool IsCompletion
    {
        get => _kind == BodyKind.Completion && !IsPendingIf;
        set => TakeKind(value, BodyKind.Completion);
    }

    // Only a state's first body runs on completion
    public bool CanBeCompletion => Row.Index == 0;

    public bool ShowsParameter => IsIf && (ReadsParameter(Name.Text) || Parameter.Text.Trim().Length > 0 || Parameter.CommittedText.Length > 0);

    public IReadOnlyList<string> Comparisons => ComparisonChoices;

    // > passes above the threshold, < below it
    public string Comparison
    {
        get => _isNot ? "<" : ">";
        set
        {
            var isNot = value == "<";
            if (isNot == _isNot)
            {
                return;
            }

            // An else body made an 'if' one takes it with its condition
            if (_kind != BodyKind.If)
            {
                _isNot = isNot;
                return;
            }

            if (HeadOperation(new FieldPlace(Row.Card.Name, Row.Index), isNot: isNot) is not { } operation || !Row.Card.Canvas.Edit(operation))
            {
                this.RaisePropertyChanged();
            }
        }
    }

    // restart = true: a jump to its own state enters it again
    public bool Restarts
    {
        get => _restarts;
        set
        {
            if (value == _restarts)
            {
                return;
            }

            Row.Card.SetRestart(Row.Index, value);
            if (_restarts != value)
            {
                this.RaisePropertyChanged();
            }
        }
    }

    /// <summary>
    /// TwinTech's edit of the body's head as it's typed: the condition's name and what's in its parentheses (the typed ones that read, the
    /// script's otherwise; a parameter of a condition named anew that reads none goes), &gt; or &lt; and the threshold. Null without a name
    /// </summary>
    internal Func<AgentLabScript, ScriptChange>? HeadOperation(FieldPlace place, string? name = null, string? parameter = null, bool? isNot = null)
    {
        var condition = (name ?? Typed(Name, false)).Trim();
        if (condition.Length == 0)
        {
            return null;
        }

        var written = (parameter ?? Typed(Parameter, true)).Trim();
        if (parameter == null && condition != Name.CommittedText && !ReadsParameter(condition))
        {
            written = string.Empty;
        }

        var not = isNot ?? _isNot;
        var threshold = Typed(Threshold, false);
        if (threshold.Length == 0)
        {
            threshold = DefaultThreshold;
        }

        return script => BehaviourEdits.SetCondition(script, place.State, place.Body, condition, written.Length == 0 ? null : written, not, threshold);
    }

    // Whether the condition of the name reads a parameter, by its signature in the definitions
    internal bool ReadsParameter(string name)
    {
        name = name.Trim();
        if (!AgentLabLexer.IsIdentifier(name))
        {
            return false;
        }

        var call = $"behaviour B {{ state S() {{ if {name}(";
        return AgentLabCompletion.GetSignature(call, call.Length, Row.Card.Canvas.Definitions) is { Parameters.Count: > 0 };
    }

    public void Follow()
    {
        if (_closed)
        {
            return;
        }

        ReadBody();
        foreach (var field in _fields)
        {
            field.Follow();
        }

        Name.TakeContext();
        Parameter.TakeContext();
        this.RaisePropertyChanged(nameof(Title));
        this.RaisePropertyChanged(nameof(Restarts));
        this.RaisePropertyChanged(nameof(Comparison));
        this.RaisePropertyChanged(nameof(CanBeCompletion));
        RaiseKind();
    }

    public void Recheck()
    {
        foreach (var field in _fields)
        {
            field.Recheck();
        }
    }

    public void Close(bool commit)
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        if (commit)
        {
            // The head's parts as one step, from whichever reads
            if (Name.IsDirty && Name.Error == null)
            {
                Name.Commit();
            }
            else
            {
                Parameter.CommitIfItReads();
            }

            Threshold.CommitIfItReads();
            Window.CommitIfItReads();
            Weight.CommitIfItReads();
        }

        _subscriptions.Dispose();
        foreach (var field in _fields)
        {
            field.Escaped -= Escape;
            field.Dispose();
        }
    }

    private void Escape() => Row.CloseEditor(false);

    private void TakeKind(bool chosen, BodyKind kind)
    {
        if (!chosen || (_kind == kind && !IsPendingIf))
        {
            return;
        }

        IsPendingIf = false;
        if (_kind != kind)
        {
            Row.Card.SetBodyKind(Row.Index, kind);
        }

        RaiseKind();
    }

    private void ReadBody()
    {
        var body = Row.Syntax;
        _kind = body?.Kind ?? BodyKind.If;
        _isNot = body?.IsNot ?? false;
        _restarts = body?.Restart?.Text == "true";
        if (_kind == BodyKind.If)
        {
            IsPendingIf = false;
        }

        try
        {
            CallContext = Row.Card.Script is { } script ? AgentLabTextContext.ForCondition(script, Row.Card.Name, Row.Index) : null;
        }
        catch (AgentLabEditException)
        {
            CallContext = null;
        }
    }

    private void RaiseKind()
    {
        this.RaisePropertyChanged(nameof(IsIf));
        this.RaisePropertyChanged(nameof(IsElse));
        this.RaisePropertyChanged(nameof(IsCompletion));
        ShowCondition();
    }

    private void ShowCondition()
    {
        this.RaisePropertyChanged(nameof(ShowsParameter));
        var name = Name.Text.Trim();
        var hover = AgentLabLexer.IsIdentifier(name)
            ? AgentLabCompletion.GetHover($"behaviour B {{ state S() {{ if {name}() > 0.5 {{ }} }} }}", "behaviour B { state S() { if ".Length + 1, Row.Card.Canvas.Definitions)
            : null;
        Signature = hover?.Title.StartsWith("condition ", StringComparison.Ordinal) == true
            ? string.IsNullOrEmpty(hover.Description) ? hover.Title : $"{hover.Title}\n{hover.Description}"
            : null;
    }

    // A field's text as it's typed when it reads (nothing typed is nothing when it can be), else the script's
    private static string Typed(ScriptFieldViewModel field, bool emptyIsNone)
    {
        var text = field.Text.Trim();
        return field.Error == null && (text.Length > 0 || emptyIsNone) ? text : field.CommittedText;
    }
}
