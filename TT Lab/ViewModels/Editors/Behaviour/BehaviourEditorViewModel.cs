using System;
using System.Reactive.Disposables;
using ReactiveUI;
using TT_Lab.Assets;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors.Behaviour;

// What a behaviour graph's editor shows in the document's side pane
internal enum BehaviourEditorMode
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
internal class BehaviourEditorViewModel : DocumentDataViewModel<string>
{
    private BehaviourScriptSession? _session;
    private BlueprintViewModel? _blueprint;
    private BehaviourEditorMode _mode = ModeOf(Preferences.GetPreference<string>(UiPreferences.BehaviourEditorMode));
    private double _split = SplitOf(Preferences.GetPreference<double>(UiPreferences.BehaviourEditorSplit));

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

    /// <summary>
    /// The script's blueprint, of the document's session: in the side pane only
    /// </summary>
    public BlueprintViewModel? Blueprint => Session is { } session
        ? _blueprint ??= new BlueprintViewModel(session, Document, DocumentViewModel.GetOwningAsset(Property) ?? Document.DocumentModel as IAsset)
        : null;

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

    internal override bool CanClose() => Code.CanClose();

    protected override void OnClosed(CompositeDisposable disposables)
    {
        base.OnClosed(disposables);
        _blueprint?.Dispose();
        _session?.Dispose();
    }
}
