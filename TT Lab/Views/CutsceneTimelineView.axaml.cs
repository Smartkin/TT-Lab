using System;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Avalonia;
using TT_Lab.Controls;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.Cutscenes;
using TT_Lab.Views.Editors.Cutscenes;

namespace TT_Lab.Views;

internal partial class CutsceneTimelineView : ReactiveUserControl<CutsceneTimelineViewModel>
{
    // Each cutscene keeps its timeline's view while its tab is open, the views go with their editors
    private readonly ConditionalWeakTable<CutsceneEditorViewModel, CutsceneTimelineEditorView> _views = new();

    public CutsceneTimelineView()
    {
        InitializeComponent();
        FocusKeeper.KeepFocusIn(this);
        // Working in the timeline is working on its cutscene, which the Inspector and History panels follow
        AddHandler(PointerPressedEvent, (_, _) => ViewModel?.NoteUsed(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(GotFocusEvent, (_, _) => ViewModel?.NoteUsed(), handledEventsToo: true);
        this.WhenActivated(disposables =>
        {
            var viewModel = ViewModel!;
            viewModel.WhenAnyValue(x => x.Editor)
                .Subscribe(ShowEditor)
                .DisposeWith(disposables);
            viewModel.FocusRequested += FocusTimeline;
            Disposable.Create(() => viewModel.FocusRequested -= FocusTimeline).DisposeWith(disposables);
            // The panel shown for the cutscene just opened
            FocusTimeline();
        });
    }

    internal CutsceneTimelineEditorView? EditorView => EditorHost.Child as CutsceneTimelineEditorView;

    private void ShowEditor(CutsceneEditorViewModel? editor)
    {
        EditorHost.Child = editor == null ? null : _views.GetValue(editor, made => new CutsceneTimelineEditorView { DataContext = made });
    }

    // Once the panel is laid out: a panel shown for the first time gets its view during the layout pass after it went into the dock
    private void FocusTimeline()
    {
        if (ViewModel?.TakeFocusRequest() != true)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => EditorView?.Timeline.Focus(), DispatcherPriority.Loaded);
    }
}
