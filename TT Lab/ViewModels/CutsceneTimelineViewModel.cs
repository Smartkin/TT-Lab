using System;
using System.Reactive;
using System.Reactive.Linq;
using System.Runtime.CompilerServices;
using Dock.Model.ReactiveUI.Controls;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Splat;
using TT_Lab.ViewModels.Composite;
using TT_Lab.ViewModels.Editors.Cutscenes;

namespace TT_Lab.ViewModels;

/// <summary>
/// The timeline of the cutscene whose tab is the Resources panel's active one, a panel of its own so the tab has the cutscene's settings
/// and its viewport
/// </summary>
internal partial class CutsceneTimelineViewModel : Document
{
    // The tabs whose cutscene the panel showed: a tab's first one (the cutscene opened) brings the panel to the front with the focus,
    // switching back to the tab only brings it to the front. Its editor made again (a hot reload) is the same tab's
    private readonly ConditionalWeakTable<TabbedEditorViewModel, object> _shownTabs = new();
    private readonly ResourcesEditorsViewModel _resources;
    private TabbedEditorViewModel? _tab;
    private bool _focusPending;

    [Reactive(SetModifier = AccessModifier.Private)]
    private CutsceneEditorViewModel? _editor;

    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> UndoCommand { get; }
    public ReactiveCommand<Unit, Unit> RedoCommand { get; }

    public CutsceneTimelineViewModel(ResourcesEditorsViewModel resources)
    {
        _resources = resources;
        // Saving and undoing from the panel are the cutscene's, like from its tab
        SaveCommand = ReactiveCommand.Create(() => _tab?.SaveTab());
        UndoCommand = ReactiveCommand.Create(() => Editor?.Document.Undo());
        RedoCommand = ReactiveCommand.Create(() => Editor?.Document.Redo());
        Id = "CutsceneTimeline";
        Title = "Cutscene Timeline";
        FollowActiveCutscene(resources).Subscribe(Show);
    }

    /// <summary>
    /// A cutscene was opened: the view gives its timeline the keyboard focus once it's shown (<see cref="TakeFocusRequest"/>)
    /// </summary>
    internal event Action? FocusRequested;

    internal bool TakeFocusRequest()
    {
        var pending = _focusPending;
        _focusPending = false;
        return pending && Editor != null;
    }

    /// <summary>
    /// Working in the panel is working on the cutscene: the Inspector and History panels follow the Resources panel's editor then
    /// </summary>
    internal void NoteUsed()
    {
        if (Editor != null)
        {
            _resources.NoteUsed();
        }
    }

    // The tab's cutscene editor is made once its document is loaded, looked at again on the UI thread like the chunk panels' documents
    private static IObservable<(TabbedEditorViewModel? Tab, CutsceneEditorViewModel? Editor)> FollowActiveCutscene(EditorsViewerViewModel editors)
    {
        return editors.WhenAnyValue(x => x.ActiveEditor)
            .Select(tab => tab == null
                ? Observable.Return<(TabbedEditorViewModel?, CutsceneEditorViewModel?)>((null, null))
                : tab.WhenAnyValue(x => x.CutsceneEditor)
                    .ObserveOn(RxSchedulers.MainThreadScheduler)
                    .Select(_ => ((TabbedEditorViewModel?)tab, tab.CutsceneEditor)))
            .Switch()
            .DistinctUntilChanged(shown => shown.Item2);
    }

    private void Show((TabbedEditorViewModel? Tab, CutsceneEditorViewModel? Editor) shown)
    {
        _tab = shown.Editor == null ? null : shown.Tab;
        Editor = shown.Editor;
        if (shown.Tab == null || shown.Editor == null)
        {
            return;
        }

        var factory = Locator.Current.GetService<DockFactory>();
        if (_shownTabs.TryGetValue(shown.Tab, out _))
        {
            factory?.RevealPanel(this);
            return;
        }

        _shownTabs.Add(shown.Tab, this);
        factory?.ShowPanel(this);
        _focusPending = true;
        FocusRequested?.Invoke();
    }
}
