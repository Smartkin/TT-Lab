using System;
using System.Collections.Generic;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using ReactiveUI;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets;
using TT_Lab.Assets.Code.Resolvers.Compiler;
using TT_Lab.Blueprints;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour;

/// <summary>
/// What a behaviour graph's document knows of its script, which its code editor and its blueprint share: the text, its model once it's
/// parsed (<see cref="Current"/>, the last one that parsed for a blueprint locked on a syntax error), what's wrong with it and the layout
/// </summary>
/// <remarks>
/// Typing is parsed on the task pool once it pauses, then checked once for both; undo, redo and the session's own edits are parsed right
/// away. An edit of the blueprint is a step of the document's history of its own, never part of the typing before it, and a rename typed in
/// the code takes the layout's card along in the typing's step
/// </remarks>
public sealed class BehaviourScriptSession : IDisposable
{
    private static readonly TimeSpan ParseDelay = TimeSpan.FromMilliseconds(200);
    private static readonly IReadOnlyDictionary<string, string> NoRenames = new Dictionary<string, string>();

    private readonly DocumentViewModel _document;
    private readonly PropertyNode _graph;
    private readonly PropertyNode? _layout;
    private readonly IAsset? _asset;
    private readonly Subject<string> _typed = new();
    private readonly Subject<(string Text, string Definitions)> _checks = new();
    private readonly CompositeDisposable _disposables = new();
    private string? _parsedText;
    private AgentLabScript? _current;
    // The history's entry the typing went into, which the layout's card follows a rename in
    private UndoHistory.Entry? _typingEntry;
    private bool _isApplying;
    private bool _disposed;
    private int _diagnoses;

    public BehaviourScriptSession(DocumentViewModel document, PropertyNode graph)
    {
        _document = document;
        _graph = graph;
        _layout = graph.Parent?.FindChild($".{nameof(BehaviourGraphData.Blueprint)}");
        _asset = DocumentViewModel.GetOwningAsset(graph) ?? document.DocumentModel as IAsset;
        Definitions = Project.Project.GetActionDefinitionsFile(_asset);

        _typed.Throttle(ParseDelay, RxSchedulers.TaskpoolScheduler)
            .Select(text => Observable.Start(() => (Text: text, Script: Parse(text, Definitions)), RxSchedulers.TaskpoolScheduler))
            .Switch()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(parsed =>
            {
                if (parsed.Text == Text && _parsedText != Text)
                {
                    Take(parsed.Text, parsed.Script, true);
                }
            })
            .DisposeWith(_disposables);
        // The references are looked up like the build looks them up, a resolver per check
        _checks.Select(check => Observable.Start(() => (check.Text, Diagnostics: Diagnose(check.Text, check.Definitions)), RxSchedulers.TaskpoolScheduler))
            .Switch()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(diagnosed =>
            {
                if (diagnosed.Text != Text)
                {
                    return;
                }

                Diagnostics = diagnosed.Diagnostics;
                DiagnosticsChanged?.Invoke();
            })
            .DisposeWith(_disposables);

        _graph.Changed += OnGraphChanged;
        Disposable.Create(() => _graph.Changed -= OnGraphChanged).DisposeWith(_disposables);
        if (_layout != null)
        {
            _layout.Changed += OnLayoutChanged;
            Disposable.Create(() => _layout.Changed -= OnLayoutChanged).DisposeWith(_disposables);
        }

        FollowDefinitions();
        Take(Text, Parse(Text, Definitions), false);
    }

    /// <summary>
    /// The script as the document has it now
    /// </summary>
    public string Text => _graph.GetValue<string>() ?? string.Empty;

    /// <summary>
    /// The model of <see cref="Text"/>, null while what was typed last isn't parsed yet (<see cref="EnsureCurrent"/>). A script that doesn't
    /// parse has its <see cref="AgentLabScript.Error"/>
    /// </summary>
    public AgentLabScript? Current => _parsedText == Text ? _current : null;

    /// <summary>
    /// The last model of the script without a syntax error, what the blueprint shows while the script doesn't parse
    /// </summary>
    public AgentLabScript? LastGood { get; private set; }

    /// <summary>
    /// What's wrong with the script, of the last text checked: null until the first check is done
    /// </summary>
    public AgentLabDiagnostics? Diagnostics { get; private set; }

    /// <summary>
    /// The blueprint's layout as the document has it, null when the graph has none yet (the blueprint places every state)
    /// </summary>
    public BlueprintLayout? Layout => _layout?.GetValue<BlueprintLayout>();

    /// <summary>
    /// The edit the session made of the script last, while the text is what it made: the code editor applies its edits instead of the
    /// difference of the texts
    /// </summary>
    public ScriptChange? LastChange { get; private set; }

    /// <summary>
    /// The action definitions of the graph's version, the project's engine additions merged in for the PS2 version's
    /// </summary>
    public string Definitions { get; private set; }

    /// <summary>
    /// The script's model changed: the model before (null for none), after and the states renamed on the way
    /// </summary>
    public event Action<AgentLabScript?, AgentLabScript, IReadOnlyDictionary<string, string>>? ModelChanged;

    public event Action? DiagnosticsChanged;

    public event Action? LayoutChanged;

    // How many times the script got checked, which the tests count (once per pause of the typing)
    internal int Diagnoses => Volatile.Read(ref _diagnoses);

    /// <summary>
    /// The model of the text as it is now, parsed right away when what was typed last isn't yet
    /// </summary>
    public AgentLabScript EnsureCurrent()
    {
        if (Current is { } current)
        {
            return current;
        }

        var text = Text;
        Take(text, Parse(text, Definitions), _typingEntry != null);
        return _current!;
    }

    /// <summary>
    /// The layout every state has a place in: the graph's own with what it lacks placed, what a first edit of the layout makes the graph's
    /// (the states placed automatically aren't written until then)
    /// </summary>
    public BlueprintLayout PlacedLayout()
    {
        var script = LastGood ?? EnsureCurrent();
        return BlueprintPlacement.PlaceMissing(BlueprintGraphShape.Of(script), Layout ?? BlueprintLayout.Empty);
    }

    /// <summary>
    /// Makes an edit of the script, and of the layout when given (handed the placed layout, the states the edit renamed following),
    /// one step of the document's history named after the edit. An edit the script can't take is an <see cref="AgentLabEditException"/>,
    /// which changes nothing
    /// </summary>
    public ScriptChange Apply(Func<AgentLabScript, ScriptChange> edit, Func<BlueprintLayout, BlueprintLayout>? layout = null)
    {
        var script = EnsureCurrent();
        var change = edit(script);
        var newLayout = layout != null ? layout(Renamed(PlacedLayout(), change.Renames)) : Layout is { } own ? Renamed(own, change.Renames) : null;
        if (change.IsEmpty && Equals(newLayout, Layout))
        {
            return change;
        }

        // Typing goes on changing its step until something else changes, an edit of the blueprint is never part of it
        _document.History.CloseStep();
        _isApplying = true;
        try
        {
            LastChange = change;
            using (_document.History.BeginGroup(change.Description))
            {
                _graph.SetValue(change.NewText);
                if (_layout != null && !Equals(newLayout, Layout))
                {
                    _layout.SetValue(newLayout);
                }
            }
        }
        finally
        {
            _isApplying = false;
        }

        var before = _current;
        _parsedText = change.NewText;
        _current = change.NewScript;
        LastGood = change.NewScript;
        _typingEntry = null;
        ModelChanged?.Invoke(before, change.NewScript, change.Renames);
        Check(change.NewText);
        return change;
    }

    /// <summary>
    /// Sets the layout alone, one step of the document's history of its own
    /// </summary>
    public void ApplyLayout(string description, BlueprintLayout layout)
    {
        if (_layout == null || Equals(layout, Layout))
        {
            return;
        }

        _document.History.CloseStep();
        using (_document.History.BeginGroup(description))
        {
            _layout.SetValue(layout);
        }
    }

    /// <summary>
    /// Renames the state everywhere the script names it, its card following
    /// </summary>
    public ScriptChange RenameState(string state, string newName)
    {
        return Apply(script => BehaviourEdits.RenameState(script, state, newName, Definitions));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _disposables.Dispose();
        _typed.Dispose();
        _checks.Dispose();
    }

    private static BlueprintLayout Renamed(BlueprintLayout layout, IReadOnlyDictionary<string, string> renames)
    {
        foreach (var (from, to) in renames)
        {
            layout = layout.WithRenamedState(from, to);
        }

        return layout;
    }

    private static AgentLabScript Parse(string text, string definitions) => AgentLabScript.Parse(text, definitions);

    private AgentLabDiagnostics Diagnose(string text, string definitions)
    {
        Interlocked.Increment(ref _diagnoses);
        return AgentLabCompiler.Diagnose(text, definitions, _asset == null ? null : new LabStateGraphResolver(_asset));
    }

    private void Check(string text)
    {
        if (!_disposed)
        {
            _checks.OnNext((text, Definitions));
        }
    }

    // The undo and redo of the document's history and the session's own edits are parsed now, typing once it pauses
    private void OnGraphChanged()
    {
        if (_isApplying || Text == _parsedText)
        {
            return;
        }

        LastChange = null;
        if (_document.History.IsApplying)
        {
            _typingEntry = null;
            Take(Text, Parse(Text, Definitions), false);
            return;
        }

        _typingEntry = _document.History.Current;
        _typed.OnNext(Text);
    }

    private void OnLayoutChanged() => LayoutChanged?.Invoke();

    // A typed rename takes the card along as part of the typing's step while that's still the history's last one, undone with it. The
    // states renamed are told from the last model that parsed: a rename typed through a syntax error is one all the same
    private void Take(string text, AgentLabScript script, bool typed)
    {
        var before = _current;
        var lastGood = LastGood;
        _parsedText = text;
        _current = script;
        if (script.Error == null)
        {
            LastGood = script;
        }

        var renames = NoRenames;
        if (typed && lastGood != null && script.Error == null)
        {
            renames = BlueprintContinuity.Renames(lastGood, script);
            if (renames.Count > 0 && Layout is { } layout && _layout?.Graph is { } graph && _document.History.Current == _typingEntry)
            {
                var carried = BlueprintContinuity.Carry(lastGood, script, layout);
                if (!Equals(carried, layout))
                {
                    graph.BeginConsequences();
                    try
                    {
                        _layout.SetValue(carried);
                    }
                    finally
                    {
                        graph.EndConsequences();
                    }
                }
            }
        }

        _typingEntry = null;
        ModelChanged?.Invoke(before, script, renames);
        Check(text);
    }

    // The project's definitions of the graph's version: an engine/agentlab.json changed while the document is open checks the script with
    // the new ones
    private void FollowDefinitions()
    {
        if (Project.ProjectContext.Current is not Project.Project project)
        {
            return;
        }

        var agentLab = project.AgentLab;
        void OnDefinitionsChanged() => RxSchedulers.MainThreadScheduler.Schedule(() =>
        {
            var definitions = Project.Project.GetActionDefinitionsFile(_asset);
            if (_disposed || definitions == Definitions)
            {
                return;
            }

            Definitions = definitions;
            Take(Text, Parse(Text, definitions), false);
        });

        agentLab.DefinitionsChanged += OnDefinitionsChanged;
        Disposable.Create(() => agentLab.DefinitionsChanged -= OnDefinitionsChanged).DisposeWith(_disposables);
    }
}
