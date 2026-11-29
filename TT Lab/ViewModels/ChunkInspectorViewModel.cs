using System;
using System.Reactive;
using System.Reactive.Linq;
using Dock.Model.ReactiveUI.Controls;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Splat;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.ViewModels.Composite;
using TT_Lab.ViewModels.Editors;

namespace TT_Lab.ViewModels;

/// <summary>
/// Inspector of the chunk whose scene is being edited, or of what's selected in a cutscene's timeline or viewport: the editor last worked on of
/// the two
/// </summary>
internal partial class ChunkInspectorViewModel : Document
{
    [Reactive(SetModifier = AccessModifier.Private)]
    private DocumentNodeViewModel? _inspected;

    // The scene's or cutscene's document, its view keeps the inspector's views while the tab is open
    [Reactive(SetModifier = AccessModifier.Private)]
    private DocumentViewModel? _document;

    private TabbedEditorViewModel? _tab;

    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> UndoCommand { get; }
    public ReactiveCommand<Unit, Unit> RedoCommand { get; }

    public ChunkInspectorViewModel(ScenesEditorsViewModel scenes, ResourcesEditorsViewModel resources)
    {
        // Saving from the panel saves the tab it shows, like saving from the tab
        SaveCommand = ReactiveCommand.Create(() => _tab?.SaveTab());
        UndoCommand = ReactiveCommand.Create(() => Document?.Undo());
        RedoCommand = ReactiveCommand.Create(() => Document?.Redo());
        Id = "ChunkInspector";
        Title = "Inspector";
        // A cutscene's tab has the cutscene's own settings, what's selected in it is inspected here. The other resources' tabs inspect
        // themselves, the scene stays shown while they're worked on
        var cutscenes = ChunkResourcesViewModel.FollowActiveTab(resources).Select(tab => tab?.Document?.DocumentModel is Cutscene ? tab : null);
        ChunkResourcesViewModel.FollowActiveTab(scenes)
            .CombineLatest(cutscenes, EditorsViewerViewModel.FollowLastUsed(scenes, resources).DistinctUntilChanged(),
                (scene, cutscene, used) => used == resources ? cutscene ?? scene : scene ?? cutscene)
            .DistinctUntilChanged(tab => (tab, tab?.Document))
            .Select(tab =>
            {
                _tab = tab;
                return tab?.Document is not { } document
                    ? Observable.Return<(DocumentViewModel?, DocumentNodeViewModel?)>((null, null))
                    : document.WhenAnyValue(x => x.Inspector)
                        .ObserveOn(RxSchedulers.MainThreadScheduler)
                        .Select(_ => ((DocumentViewModel?)document, document.Inspector));
            })
            .Switch()
            .Subscribe(Show);
    }

    // Picking something to inspect brings the panel to the front, switching to another scene only shows what that one inspects
    private void Show((DocumentViewModel? Document, DocumentNodeViewModel? Inspector) inspected)
    {
        var isPicked = inspected.Document != null && inspected.Document == Document && inspected.Inspector != null && inspected.Inspector != Inspected;
        Document = inspected.Document;
        Inspected = inspected.Inspector;
        if (isPicked)
        {
            Locator.Current.GetService<DockFactory>()?.RevealPanel(this);
        }
    }
}
