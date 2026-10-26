using System;
using System.Collections.Generic;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour;

// What a behaviour graph's editor shows in the document's side pane
public enum BehaviourEditorMode
{
    Code,
    Blueprint,
    Both
}

/// <summary>
/// A behaviour graph's script: in the document's side pane its code and its blueprint (which the mode and split, editor preferences, say),
/// sharing the document's session of the script (<see cref="BehaviourScriptSession"/>); inline in an inspector (a graph under a link) the
/// code alone, checked by itself
/// </summary>
public partial class BehaviourEditorViewModel : DocumentDataViewModel<string>
{
    private BehaviourScriptSession? _session;
    private BehaviourEditorMode _mode = ModeOf(Preferences.GetPreference<string>(UiPreferences.BehaviourEditorMode));
    private double _split = SplitOf(Preferences.GetPreference<double>(UiPreferences.BehaviourEditorSplit));

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _blueprintStatus = string.Empty;

    public BehaviourEditorViewModel(DocumentViewModel document, PropertyNode graph) : base(document, graph)
    {
        Code = new CodeEditorViewModel(document, graph)
        {
            SessionSource = () => Session,
            EditorParameters = { { CodeEditorViewModel.ValidateAgentLabCode, true } }
        };
        // In the side pane the code takes the room the blueprint leaves it
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(IsInSidePane))
            {
                return;
            }

            Code.IsInSidePane = IsInSidePane;
            this.RaisePropertyChanged(nameof(ShowsCode));
            this.RaisePropertyChanged(nameof(ShowsBlueprint));
        };
    }

    /// <summary>
    /// What the editor shows in the side pane, which every behaviour editor opened after starts with (an editor preference)
    /// </summary>
    public BehaviourEditorMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _mode, value);
            Preferences.SetPreference(UiPreferences.BehaviourEditorMode, value.ToString());
            this.RaisePropertyChanged(nameof(ShowsCode));
            this.RaisePropertyChanged(nameof(ShowsBlueprint));
            this.RaisePropertyChanged(nameof(IsCodeMode));
            this.RaisePropertyChanged(nameof(IsBlueprintMode));
            this.RaisePropertyChanged(nameof(IsBothMode));
        }
    }

    /// <summary>
    /// The blueprint's share of the height with both shown, an editor preference too
    /// </summary>
    public double Split
    {
        get => _split;
        set
        {
            var split = SplitOf(value);
            if (Math.Abs(_split - split) < 0.0001)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _split, split);
            Preferences.SetPreference(UiPreferences.BehaviourEditorSplit, split);
        }
    }

    /// <summary>
    /// The script's code editor, its status the session's check in the side pane
    /// </summary>
    public CodeEditorViewModel Code { get; }

    /// <summary>
    /// The document's session of the script, made once the editor's in the side pane: inline it shows the code alone
    /// </summary>
    public BehaviourScriptSession? Session => IsInSidePane ? _session ??= new BehaviourScriptSession(Document, Property) : null;

    public bool ShowsCode => !IsInSidePane || Mode != BehaviourEditorMode.Blueprint;

    public bool ShowsBlueprint => IsInSidePane && Mode != BehaviourEditorMode.Code;

    public bool IsCodeMode
    {
        get => Mode == BehaviourEditorMode.Code;
        set => TakeMode(value, BehaviourEditorMode.Code);
    }

    public bool IsBlueprintMode
    {
        get => Mode == BehaviourEditorMode.Blueprint;
        set => TakeMode(value, BehaviourEditorMode.Blueprint);
    }

    public bool IsBothMode
    {
        get => Mode == BehaviourEditorMode.Both;
        set => TakeMode(value, BehaviourEditorMode.Both);
    }

    private void TakeMode(bool isChosen, BehaviourEditorMode mode)
    {
        if (isChosen)
        {
            Mode = mode;
        }
    }

    internal static BehaviourEditorMode ModeOf(string? text) => Enum.TryParse<BehaviourEditorMode>(text, true, out var mode) ? mode : BehaviourEditorMode.Both;

    // Neither half shrinks to nothing
    private static double SplitOf(double split) => double.IsFinite(split) ? Math.Clamp(split, 0.1, 0.9) : 0.5;

    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);
        if (Session is not { } session)
        {
            return;
        }

        void Show(AgentLabScript? before, AgentLabScript after, IReadOnlyDictionary<string, string> renames) => ShowStatus();
        session.ModelChanged += Show;
        Disposable.Create(() => session.ModelChanged -= Show).DisposeWith(disposables);
        ShowStatus();
    }

    // What the blueprint's half says until the blueprint takes its place: a script that doesn't parse locks it on the last one that did
    private void ShowStatus()
    {
        if (Session is not { } session)
        {
            return;
        }

        var script = session.Current ?? session.EnsureCurrent();
        if (script.Error is { } error)
        {
            BlueprintStatus = $"Line {error.Line}, column {error.Column}: {error.Message}. The blueprint shows the script as it last parsed.";
            return;
        }

        BlueprintStatus = script.Behaviour is { } behaviour
            ? $"{behaviour.Name}: {behaviour.States.Count} state{(behaviour.States.Count == 1 ? string.Empty : "s")}"
            : "Not a behaviour, the blueprint shows behaviours";
    }

    public override bool CanClose() => Code.CanClose();

    protected override void OnClosed(CompositeDisposable disposables)
    {
        base.OnClosed(disposables);
        _session?.Dispose();
    }
}
