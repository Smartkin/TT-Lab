using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.AgentLab;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Code.Resolvers;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// Why a field's text can't be committed, at its place in the text
internal sealed record FieldError(string Message, int Offset, int Length);

// Where a field's element is in the script: its state by name and its body by index (its row of the card), what its edit and the check of
// a copy of the script look the element up by
internal readonly record struct FieldPlace(string State, int Body);

/// <summary>
/// A node editor's field of script text (a body's value, its condition's name or parameter, a command, the body's commands as text): what's
/// typed (<see cref="Text"/>) and what the script has (<see cref="CommittedText"/>). What doesn't read (its fragment's error, checked as
/// it's typed) is never committed; what's wrong with the script it makes is checked on a copy of the script once the typing pauses, what's
/// at the field's place shown under it, and committed all the same. Completion, hover and navigation are the script's at the field's place
/// (<see cref="Context"/>). Each commit is one step of the document's history through the canvas, TwinTech's edit of the element; the field
/// follows the script its row shows, its text too while nothing's typed in it
/// </summary>
internal abstract partial class ScriptFieldViewModel : ReactiveObject, IDisposable
{
    private static readonly TimeSpan CheckDelay = TimeSpan.FromMilliseconds(300);

    private readonly CompositeDisposable _disposables = new();
    private bool _resetting;
    private string _committedText = string.Empty;

    protected ScriptFieldViewModel(BodyRowViewModel row, FragmentKind kind, bool isMultiLine = false)
    {
        Row = row;
        Kind = kind;
        IsMultiLine = isMultiLine;
    }

    public BodyRowViewModel Row { get; }

    public BlueprintViewModel Canvas => Row.Card.Canvas;

    // What the field's text is read as
    public FragmentKind Kind { get; }

    // The body's commands as text: Enter puts in a line, Ctrl+Enter commits
    public bool IsMultiLine { get; }

    // What's typed in the field
    [Reactive]
    private string _text = string.Empty;

    // Why what's typed can't be committed, null when it can
    [Reactive(SetModifier = AccessModifier.Private)]
    private FieldError? _error;

    // Why committing what's typed was refused, the edit's reason
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _commitError;

    // What's wrong at the field's place in the script it makes, once the typing paused
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _problems;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasErrors;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasWarnings;

    // What the script has without the field's text, shown greyed in an empty field (a weight's 1/t)
    [Reactive(SetModifier = AccessModifier.Protected)]
    private string? _placeholder;

    // The script around the field's place, which completion, hover and navigation work in
    [Reactive(SetModifier = AccessModifier.Protected)]
    private AgentLabTextContext? _context;

    // Changed to check the text again: its script, its context or the canvas's check of the script changed
    [Reactive(SetModifier = AccessModifier.Private)]
    private int _checkVersion;

    /// <summary>
    /// What the script has at the field's place, what the field's text goes back to
    /// </summary>
    public string CommittedText
    {
        get => _committedText;
        private set => this.RaiseAndSetIfChanged(ref _committedText, value);
    }

    public bool IsDirty => Text != CommittedText;

    public bool IsReadOnly => Canvas.IsReadOnly;

    // What's said under the field: why it can't be committed first, then what's wrong with what it makes
    public string? Message => CommitError ?? Error?.Message ?? Problems;

    // The message is a warning of what it makes, shown amber
    public bool IsWarning => CommitError == null && Error == null && HasWarnings;

    // The text was set from the script, not typed: the view takes it, its own undo starting over
    public event Action? TextReset;

    // Escape in the field: the editor it's in closes without committing
    public event Action? Escaped;

    // The field takes its first text from the script and starts checking what's typed, once its owner made what it reads
    internal void Start()
    {
        Follow();
        this.WhenAnyValue(field => field.Text).Subscribe(_ => Validate()).DisposeWith(_disposables);
        // What the check works on is read on the main thread as the text changes, the check runs on the task pool once the typing pauses
        this.WhenAnyValue(field => field.Text, field => field.CheckVersion, (text, _) => CheckInputOf(text))
            .Throttle(CheckDelay, RxSchedulers.TaskpoolScheduler)
            .Select(input => Observable.Start(() => (Input: input, Problems: Check(input)), RxSchedulers.TaskpoolScheduler))
            .Switch()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(done =>
            {
                if (done.Input.Text == Text)
                {
                    ShowProblems(done.Problems);
                }
            })
            .DisposeWith(_disposables);
    }

    /// <summary>
    /// Commits what's typed: one step of the document's history, nothing for what doesn't read (false) or what the script has already
    /// </summary>
    public bool Commit()
    {
        if (Error != null || IsReadOnly)
        {
            return false;
        }

        if (!IsDirty)
        {
            return true;
        }

        if (Operation(Text, Place) is not { } operation)
        {
            Reset(CommittedText);
            return true;
        }

        if (!Canvas.Edit(operation))
        {
            SetCommitError(Canvas.Notice);
            return false;
        }

        // The script it made: the row followed it while the field still had what was typed
        SetCommitError(null);
        Reset(CommittedText);
        return true;
    }

    // Leaving the field (the focus elsewhere, its editor closing) commits what reads, what doesn't stays typed
    public void CommitIfItReads()
    {
        if (IsDirty && Error == null)
        {
            Commit();
        }
    }

    /// <summary>
    /// The script's text back in the field, what's typed dropped
    /// </summary>
    public void Cancel()
    {
        SetCommitError(null);
        Reset(CommittedText);
    }

    // Escape: the field's editor closes, dropping what's typed
    public void Escape()
    {
        Cancel();
        Escaped?.Invoke();
    }

    // Ctrl+Z and Ctrl+Y with nothing typed to undo in the field are the document's
    public void UndoDocument()
    {
        if (!IsReadOnly)
        {
            Canvas.Document.Undo();
        }
    }

    public void RedoDocument()
    {
        if (!IsReadOnly)
        {
            Canvas.Document.Redo();
        }
    }

    // What completion, hover and navigation ask the project for: what the script can refer to of a kind, what a reference finds
    public IEnumerable<AgentLabCompletionItem> ReferenceSuggestions(AgentLabReferenceKind kind) => Canvas.GetReferenceSuggestions(kind);

    public string DescribeReference(AgentLabReference reference) => Canvas.DescribeReference(reference);

    public ScriptTarget? FindReference(AgentLabReference reference) => Canvas.FindReference(reference);

    public void OpenTarget(ScriptTarget target) => Canvas.OpenTarget(target);

    /// <summary>
    /// The script its row shows changed: what it has at the field's place and the context around it are read again, the text with them while
    /// nothing's typed. False when the field's element isn't there any more
    /// </summary>
    public bool Follow()
    {
        if (Row.Card.Script is not { } script || Read(script) is not { } committed)
        {
            return false;
        }

        var typed = IsDirty;
        CommittedText = committed;
        Context = ContextIn(script);
        if (!typed)
        {
            Reset(committed);
        }

        Followed(script);
        Validate();
        CheckVersion++;
        return true;
    }

    // The canvas's check of the script changed: a field showing what the script has looks at it again
    internal void Recheck() => CheckVersion++;

    public void Dispose() => _disposables.Dispose();

    // Where the field's element is, by its row's state and body as they are now
    protected FieldPlace Place => new(Row.Card.Name, Row.Index);

    /// <summary>
    /// What the script has at the field's place, null when the element isn't there
    /// </summary>
    protected abstract string? Read(AgentLabScript script);

    /// <summary>
    /// The script around the field's place for what's typed in it
    /// </summary>
    protected abstract AgentLabTextContext? ContextIn(AgentLabScript script);

    /// <summary>
    /// TwinTech's edit of the element that the text makes, null for nothing to change. Made on the main thread, it runs on the task pool for
    /// the check: it only looks at the script it's given (and what it captured)
    /// </summary>
    protected abstract Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place);

    /// <summary>
    /// Where the field's text is in a script (the one its edit of the text made, or the script as it is), what the check's diagnostics are
    /// looked for at. It runs on the task pool: it only looks at the script, the place and the text
    /// </summary>
    protected abstract TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text);

    // What a text can't be besides not reading, null for nothing
    protected virtual FieldError? WhyNot(string text) => null;

    // Why the text doesn't read as the field's fragment, null when it does (nothing written reads)
    protected virtual FieldError? Reads(string text) => text.Trim().Length == 0 ? null : Parsed(text, Kind);

    protected virtual void Followed(AgentLabScript script)
    {
    }

    // The text read as a fragment of the kind
    protected static FieldError? Parsed(string text, FragmentKind kind)
    {
        var error = AgentLabFragment.Parse(kind, text).Error;
        return error == null ? null : new FieldError(error.Message, Math.Clamp(error.Offset, 0, text.Length), error.Length);
    }

    // The text set from the script, not as it's typed
    protected void Reset(string text)
    {
        _resetting = true;
        try
        {
            Text = text;
        }
        finally
        {
            _resetting = false;
        }

        TextReset?.Invoke();
    }

    // Asked again after something it goes by changed (a sibling field's text)
    protected void Revalidate() => Validate();

    private void SetCommitError(string? error)
    {
        CommitError = error;
        RaiseMessage();
    }

    private void RaiseMessage()
    {
        this.RaisePropertyChanged(nameof(Message));
        this.RaisePropertyChanged(nameof(IsWarning));
    }

    private void Validate()
    {
        if (!_resetting)
        {
            CommitError = null;
        }

        Error = ErrorOf(Text);
        RaiseMessage();
        this.RaisePropertyChanged(nameof(IsDirty));
    }

    private void ShowProblems((string? Text, bool HasErrors) problems)
    {
        Problems = problems.Text;
        HasErrors = problems.HasErrors;
        HasWarnings = !problems.HasErrors && problems.Text != null;
        RaiseMessage();
    }

    // What the check needs, read here on the main thread: a copy of the script is only made of a text that isn't the script's, else the
    // canvas's check of the script the row shows is looked at (nothing while it's of another text)
    private CheckInput CheckInputOf(string text)
    {
        var script = Row.Card.Script;
        var place = Place;
        var committed = text == CommittedText;
        var doesntRead = ErrorOf(text) != null;
        return new CheckInput(text, script, committed || doesntRead ? null : Operation(text, place), at => PlaceIn(at, place, text), Canvas.Definitions,
            Canvas.Asset, committed ? Canvas.DiagnosticsOf(script) : null, committed, doesntRead);
    }

    private FieldError? ErrorOf(string text) => WhyNot(text) ?? Reads(text);

    private static (string? Text, bool HasErrors) Check(CheckInput input)
    {
        if (input.Script == null || input.DoesntRead)
        {
            return (null, false);
        }

        try
        {
            AgentLabScript script;
            AgentLabDiagnostics diagnostics;
            if (input.IsCommitted)
            {
                if (input.Diagnosed == null)
                {
                    return (null, false);
                }

                script = input.Script;
                diagnostics = input.Diagnosed;
            }
            else
            {
                if (input.Operation == null)
                {
                    return (null, false);
                }

                script = input.Operation(input.Script).NewScript;
                diagnostics = AgentLabCompiler.Diagnose(script.Text, input.Definitions, input.Asset == null ? null : new LabReferenceResolver(input.Asset));
            }

            if (input.PlaceIn(script) is not { } place)
            {
                return (null, false);
            }

            var found = diagnostics.Errors.Select(error => (Diagnostic: error, IsError: true))
                .Concat(diagnostics.Warnings.Select(warning => (Diagnostic: warning, IsError: false)))
                .Where(pair => pair.Diagnostic.Offset >= 0 && pair.Diagnostic.Offset <= place.End && pair.Diagnostic.Offset + pair.Diagnostic.Length >= place.Start)
                .ToList();
            return found.Count == 0 ? (null, false) : (string.Join("\n", found.Select(pair => pair.Diagnostic.Message)), found.Any(pair => pair.IsError));
        }
        catch (AgentLabEditException e)
        {
            return (e.Message, true);
        }
    }

    private sealed record CheckInput(string Text, AgentLabScript? Script, Func<AgentLabScript, ScriptChange>? Operation, Func<AgentLabScript, TextSpan?> PlaceIn,
        string Definitions, IAsset? Asset, AgentLabDiagnostics? Diagnosed, bool IsCommitted, bool DoesntRead);
}
