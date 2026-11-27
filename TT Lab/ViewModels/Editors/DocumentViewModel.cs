using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Threading.Tasks;
using DynamicData;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Command;
using TT_Lab.Controls;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.Instance;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;


namespace TT_Lab.ViewModels.Editors;

/// <summary>
/// An editor's document: the model it edits (an asset, a chunk), the property graph of its values and their editors, and its history. What
/// plugins get of it is the model and the history, everything else is TT Lab's
/// </summary>
public partial class DocumentViewModel : ReactiveObject
{
    // Made when they're first bound, like ReactiveUI's generated commands
    private ReactiveCommand<Unit, Unit>? _inspectBackCommand;
    private ReactiveCommand<Unit, Unit>? _inspectForwardCommand;
    private ReactiveCommand<Unit, Unit>? _openSharedAssetCommand;

    /// <summary>
    /// Any document saved, what plays the project's files (PCSX2) builds them again
    /// </summary>
    internal static event Action<DocumentViewModel>? Saved;

    /// <summary>
    /// An asset got changed outside the chunks' documents (<see cref="TellChanged"/>): its own editor, an undo, its changes discarded. What
    /// Blender links to hears of it
    /// </summary>
    internal static event Action<IAsset>? AssetChanged;

    internal ReactiveLifecycle Lifecycle { get; } = new();
    internal DocumentRootViewModel Root { get; }
    /// <summary>
    /// What the document edits: an asset (a chunk for its scene)
    /// </summary>
    public IDocumentModel DocumentModel { get; }
    internal PropertyGraph.PropertyGraph PropertyGraph { get; }
    internal ViewportViewModel? Viewport { get; }

    internal ReadOnlyObservableCollection<LabURI> Uris;

    /// <summary>
    /// Editors of the document's own asset that get a pane of their own next to the other editors: code and text, which need the room
    /// </summary>
    internal IReadOnlyList<DocumentNodeViewModel> SideEditors { get; }

    internal bool HasSideEditors => SideEditors.Count > 0;

    internal Avalonia.Controls.GridLength SidePaneWidth => HasSideEditors ? new Avalonia.Controls.GridLength(3, Avalonia.Controls.GridUnitType.Star) : new Avalonia.Controls.GridLength(0);

    private readonly HashSet<PropertyNode> _sideNodes = [];

    private readonly SourceCache<LabURI, string> _resourcesInDocument;
    private readonly OpenDialogueCommand.DialogueResult _dialogueResult = new();
    // Linked assets are edited within the same document, all of them have to be saved along with it
    private readonly HashSet<IAsset> _changedAssets = new(ReferenceEqualityComparer.Instance);
    private DocumentNodeViewModel? _highlightedNode;

    private bool _isDirty;

    internal bool IsDirty
    {
        get => _isDirty;
        set => this.RaiseAndSetIfChanged(ref _isDirty, value);
    }

    private bool _canUndo;

    internal bool CanUndo
    {
        get => _canUndo;
        private set => this.RaiseAndSetIfChanged(ref _canUndo, value);
    }

    private bool _canRedo;

    internal bool CanRedo
    {
        get => _canRedo;
        private set => this.RaiseAndSetIfChanged(ref _canRedo, value);
    }

    /// <summary>
    /// What the document's editors changed, every document keeps its own: a change set through a node is a step of it
    /// (<see cref="UndoHistory.BeginGroup"/> makes one step of several)
    /// </summary>
    public UndoHistory History { get; }

    private readonly ParticleSystemLinks _particleSystemLinks;

    private bool _isReady;

    internal bool IsReady
    {
        get => _isReady;
        set => this.RaiseAndSetIfChanged(ref _isReady, value);
    }

    private DocumentNodeViewModel? _inspector;

    internal DocumentNodeViewModel? Inspector
    {
        get => _inspector;
        set => this.RaiseAndSetIfChanged(ref _inspector, value);
    }

    private readonly InspectorTrail _inspectorTrail = new();

    /// <summary>
    /// The inspector's trail, what following links went through, the inspected node marked
    /// </summary>
    private IReadOnlyList<InspectorCrumb> _inspectorCrumbs = [];

    internal IReadOnlyList<InspectorCrumb> InspectorCrumbs
    {
        get => _inspectorCrumbs;
        private set => this.RaiseAndSetIfChanged(ref _inspectorCrumbs, value);
    }

    private bool _canInspectBack;

    internal bool CanInspectBack
    {
        get => _canInspectBack;
        private set => this.RaiseAndSetIfChanged(ref _canInspectBack, value);
    }

    private bool _canInspectForward;

    internal bool CanInspectForward
    {
        get => _canInspectForward;
        private set => this.RaiseAndSetIfChanged(ref _canInspectForward, value);
    }

    /// <summary>
    /// The asset other chunks share that the inspected node is this chunk's version of, its own editor edits it for every chunk
    /// </summary>
    private IAsset? _inspectedSharedAsset;

    internal IAsset? InspectedSharedAsset
    {
        get => _inspectedSharedAsset;
        private set => this.RaiseAndSetIfChanged(ref _inspectedSharedAsset, value);
    }

    internal enum DocumentClosing
    {
        CloseAndSave,
        CloseAndNotSave,
        DoNotClose,
    }

    internal DocumentViewModel(IDocumentModel documentModel, ViewportViewModel? viewport = null, ChunkOverrideSession? overrides = null)
    {
        _resourcesInDocument = new SourceCache<LabURI, String>(uri => uri);
        _resourcesInDocument.AddOrUpdate(LabURI.Empty);
        Viewport = viewport;
        
        // A scene shows what it's reading while it loads
        PropertyGraph = PropertyGraphBuilder.Build(documentModel, viewport == null ? null : viewport.ReportRead, overrides);
        History = new UndoHistory(PropertyGraph);
        PropertyGraph.Changed += change =>
        {
            if (GetOwningAsset(change.Node) is { } asset)
            {
                // Its loaded data has an edit its files don't have, the data a chunk's view shares with its asset too: a build reads it as
                // no files' until it's saved (BuildCache)
                (asset as SerializableAsset)?.NoteEdited();
                _changedAssets.Add(asset);
                if (asset is SerializableAsset { OverriddenAsset: not null } view)
                {
                    PropertyGraph.Overrides?.Invalidate(view);
                }
                else
                {
                    // What a game's asset has of its own against the layers below is worked out again
                    if (PropertyGraph.Layers is { } layers && layers.IsLayered(asset))
                    {
                        layers.Invalidate(asset);
                    }

                    TellChanged(asset);
                }
            }

            History.Record(change);
            IsDirty = !History.IsApplying || !History.IsAtSavePoint;
            // Once whatever made the change is done, an undo can take a node out and put it back in a step after
            if (Inspector != null && !_isFollowingInspected)
            {
                _isFollowingInspected = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(FollowInspected);
            }
        };
        _particleSystemLinks = new ParticleSystemLinks(PropertyGraph);
        History.Changed += () =>
        {
            CanUndo = History.CanUndo;
            CanRedo = History.CanRedo;
            if (!History.IsApplying)
            {
                IsDirty = !History.IsAtSavePoint;
            }
        };

        foreach (var trackerExploredUri in PropertyGraph.Tracker.ExploredUris)
        {
            _resourcesInDocument.AddOrUpdate(trackerExploredUri);
        }
        
        _resourcesInDocument.Connect().Bind(out Uris).Subscribe();
        
        Root = new DocumentRootViewModel(this, PropertyGraph.Root)
        {
            Caption = documentModel.DocumentName,
            EditorName = documentModel.GetType().Name,
            IsExpanded = true,
            Depth = 0,
            IsAssetRoot = documentModel is IAsset,
        };
        DocumentModel = documentModel;

        // The asset's own editors only, what it links to is edited where the link is
        FindSideNodes(PropertyGraph.Root);
        SideEditors = _sideNodes.Select(node =>
        {
            var editor = EditorDescRegistry.GetDesc(this, node).Construct();
            editor.IsInSidePane = true;
            editor.Depth = 1;
            return editor;
        }).ToList();

        if (PropertyGraph.Overrides != null)
        {
            lock (OpenChunkDocuments)
            {
                OpenChunkDocuments.Add(new WeakReference<DocumentViewModel>(this));
            }
        }

        lock (OpenDocuments)
        {
            OpenDocuments.Add(new WeakReference<DocumentViewModel>(this));
        }
    }

    // Chunks' documents, whose views of the assets they share take what other editors change in them. Weak, documents tests make are
    // never closed
    private static readonly List<WeakReference<DocumentViewModel>> OpenChunkDocuments = [];

    // Every document, whose editors show what the project's overrides have of the game's assets
    private static readonly List<WeakReference<DocumentViewModel>> OpenDocuments = [];

    /// <summary>
    /// The chunk's open document, none while no editor has it open: its views keep the chunk's own values of what it shares until it's saved
    /// </summary>
    internal static DocumentViewModel? OpenDocumentOf(LevelChunk chunk)
    {
        lock (OpenChunkDocuments)
        {
            OpenChunkDocuments.RemoveAll(reference => !reference.TryGetTarget(out _));
            return OpenChunkDocuments.Select(reference => reference.TryGetTarget(out var document) ? document : null)
                .FirstOrDefault(document => ReferenceEquals(document?.PropertyGraph.Overrides?.Chunk, chunk));
        }
    }

    [ThreadStatic]
    private static bool _isSaving;

    /// <summary>
    /// Whether a document is saving what it changed on this thread: what its saves write of the project's overrides its editors already show
    /// </summary>
    internal static bool IsSaving => _isSaving;

    /// <summary>
    /// The project's overrides of the assets changed (reverted, given other links, written by a move, saved): the documents work out again
    /// what the assets have of their own, and what shows them follows like it does an edit of another editor unless a document's save
    /// wrote them (<paramref name="tellChanged"/> false): it showed them already, and the Blender link heard of its save
    /// </summary>
    internal static void TellLayersChanged(IReadOnlyCollection<IAsset> assets, bool tellChanged = true)
    {
        List<DocumentViewModel> documents;
        lock (OpenDocuments)
        {
            OpenDocuments.RemoveAll(reference => !reference.TryGetTarget(out _));
            documents = OpenDocuments.Select(reference => reference.TryGetTarget(out var document) ? document : null).OfType<DocumentViewModel>().ToList();
        }

        foreach (var asset in assets)
        {
            foreach (var document in documents)
            {
                document.PropertyGraph.Layers?.Invalidate(asset);
            }

            if (tellChanged)
            {
                TellChanged(asset);
            }
        }
    }

    // Views whose assets other editors changed, followed once those changes are done
    private readonly HashSet<SerializableAsset> _viewsToFollow = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The asset got changed outside the chunks' documents (its own editor, its changes discarded, a chunk's value shared with it): their
    /// views of it take what the chunk has no value of its own of
    /// </summary>
    internal static void TellChanged(IAsset asset)
    {
        AssetChanged?.Invoke(asset);
        List<DocumentViewModel> documents;
        lock (OpenChunkDocuments)
        {
            OpenChunkDocuments.RemoveAll(reference => !reference.TryGetTarget(out _));
            documents = OpenChunkDocuments.Select(reference => reference.TryGetTarget(out var document) ? document : null).OfType<DocumentViewModel>().ToList();
        }

        foreach (var document in documents)
        {
            document.QueueFollow(asset);
        }
    }

    private void QueueFollow(IAsset asset)
    {
        if (PropertyGraph.Overrides?.ViewOf(asset) is not { } view || !_viewsToFollow.Add(view) || _viewsToFollow.Count > 1)
        {
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(FollowViews, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void FollowViews()
    {
        var views = _viewsToFollow.ToList();
        _viewsToFollow.Clear();
        if (PropertyGraph.Overrides is not { } overrides)
        {
            return;
        }

        var followed = false;
        foreach (var view in views)
        {
            var paths = overrides.Follow(view);
            if (paths.Count == 0)
            {
                continue;
            }

            PropertyGraph.Follow(view, paths);
            followed = true;
        }

        // What the inspector showed can have been made again
        if (followed && Inspector != null)
        {
            FollowInspected();
        }
    }

    /// <summary>
    /// Replaces an asset's data whole (the node of its data, the document's own asset's or one it links, a chunk's scenery) as a step of
    /// the history that keeps the data before and after it as the bytes of its file (a picture painted in Blender, a model Blender wrote):
    /// undone, the data before is read back
    /// </summary>
    /// <summary>
    /// An asset's data replaced whole in a document's graph (a picture or model Blender wrote, that step undone or redone): the viewports of
    /// other documents draw it anew
    /// </summary>
    internal static event Action<PropertyGraph.PropertyGraph, IAsset>? DataReplaced;

    // The other documents showing the asset show its new data first, the viewports then draw what they show
    internal static void TellDataReplaced(PropertyGraph.PropertyGraph graph, IAsset asset)
    {
        Tools.Blender.LinkedDocuments.FollowReplacedData(graph, asset);
        DataReplaced?.Invoke(graph, asset);
    }

    /// <summary>
    /// The asset's data replaced whole, a step keeping its file before and after. Data writing the same file is no step: whether it replaced it
    /// </summary>
    internal bool ReplaceData(PropertyNode node, AbstractAssetData data, string description)
    {
        if (node.Target is not IAsset asset || node.Metadata?.PropertyInfo.Name != nameof(SerializableAsset.AssetData))
        {
            throw new InvalidOperationException($"{description}: {node.Path} isn't an asset's data");
        }

        var before = AssetDataBytes.Of(asset.GetData<AbstractAssetData>(), asset);
        var after = AssetDataBytes.Of(data, asset);
        if (before.AsSpan().SequenceEqual(after))
        {
            return false;
        }

        History.ExpectData(new UndoHistory.DataStep(node.Path, asset, data.GetType(), before, after, description));
        node.ReplaceValue(data);
        TellDataReplaced(PropertyGraph, asset);
        return true;
    }

    /// <summary>
    /// The document's editor closed, its views stop following their assets
    /// </summary>
    internal void Close()
    {
        lock (OpenChunkDocuments)
        {
            OpenChunkDocuments.RemoveAll(reference => !reference.TryGetTarget(out var document) || document == this);
        }

        lock (OpenDocuments)
        {
            OpenDocuments.RemoveAll(reference => !reference.TryGetTarget(out var document) || document == this);
        }

        // The side pane's editors are no composite's: a behaviour graph's script session followed the project's definitions until the
        // project closed
        foreach (var editor in SideEditors)
        {
            editor.Close();
        }

        _viewsToFollow.Clear();
        History.Close();
    }

    private void FindSideNodes(PropertyNode node)
    {
        foreach (var child in node.Children)
        {
            if (child.Path.EndsWith("[data]"))
            {
                continue;
            }

            if (EditorDescRegistry.GetDesc(this, child).ShowsInSidePane)
            {
                _sideNodes.Add(child);
                continue;
            }

            FindSideNodes(child);
        }
    }

    /// <summary>
    /// Whether the node's editor is in the side pane, and so left out of the editors of what it's in
    /// </summary>
    internal bool ShowsInSidePane(PropertyNode node) => _sideNodes.Contains(node);

    internal void Initialize()
    {
        Lifecycle.Initialize();
        IsReady = true;
    }

    /// <summary>
    /// Shows the node expanded in the inspector, expanding it down to the focused node below it which then gets highlighted and expanded
    /// </summary>
    private bool _isFollowingInspected;

    // The inspected node taken out of the graph: the data of a resource that got deleted or whose placing got undone, or of a link
    // pointed elsewhere. Editing it changed nothing the document has, and its steps' paths pointed at whatever came to its place, so
    // the inspector goes to what took its place, or closes when nothing did
    internal void FollowInspected()
    {
        _isFollowingInspected = false;
        if (Inspector?.Property is not { } inspected || IsInGraph(inspected))
        {
            return;
        }

        var detached = new Stack<PropertyNode>();
        var anchor = inspected;
        while (anchor.Parent != null && !IsInGraph(anchor))
        {
            detached.Push(anchor);
            anchor = anchor.Parent;
        }

        PropertyNode? replacement = anchor;
        while (replacement != null && detached.Count > 0)
        {
            var node = detached.Pop();
            if (node.Index == null)
            {
                replacement = replacement.FindChild(node.Segment);
                continue;
            }

            // Another element may have come to the index of one taken out, and a node out of the graph has no value to ask for. Links are
            // known again by the asset their data is, like a resource put back by undo
            var asset = node.FindChild("[data]")?.Target as IAsset;
            replacement = asset == null ? null : replacement.Children.FirstOrDefault(child => child.FindChild("[data]")?.Target == asset);
        }

        if (replacement != null && replacement != anchor)
        {
            _inspectorTrail.ReplaceCurrent(replacement);
            ShowInInspector(replacement, null);
            return;
        }

        // Nothing took its place: back along the trail to what's still there, or nothing
        _inspectorTrail.Prune(IsInGraph);
        ShowInInspector(_inspectorTrail.Current, null);
    }

    private bool IsInGraph(PropertyNode node) => PropertyGraph.Contains(node);

    /// <summary>
    /// Inspects what got picked (in the scene, among the resources), the inspector's trail starts over. Picking what's already inspected
    /// keeps the trail
    /// </summary>
    internal void OpenInspector(PropertyNode? docToInspect, PropertyNode? focus = null)
    {
        if (docToInspect == null || Inspector?.Property != docToInspect)
        {
            _inspectorTrail.Start(docToInspect);
        }

        ShowInInspector(docToInspect, focus);
    }

    /// <summary>
    /// Inspects where a link of what's inspected leads, a step along the trail the inspector goes back on
    /// </summary>
    internal void FollowInInspector(PropertyNode node, PropertyNode? focus = null)
    {
        if (Inspector == null)
        {
            _inspectorTrail.Start(node);
        }
        else
        {
            _inspectorTrail.Follow(node);
        }

        ShowInInspector(node, focus);
    }

    internal void InspectBack() => GoAlongTrail(trail => trail.Back());

    internal ReactiveCommand<Unit, Unit> InspectBackCommand => _inspectBackCommand ??= ReactiveCommand.Create(InspectBack, CanInspectBackChanges);

    internal void InspectForward() => GoAlongTrail(trail => trail.Forward());

    internal ReactiveCommand<Unit, Unit> InspectForwardCommand => _inspectForwardCommand ??= ReactiveCommand.Create(InspectForward, CanInspectForwardChanges);

    internal void InspectCrumb(InspectorCrumb crumb) =>
        GoAlongTrail(trail => crumb.Index < trail.Nodes.Count && trail.Nodes[crumb.Index] == crumb.Node ? trail.GoTo(crumb.Index) : null);

    internal ReactiveCommand<Unit, Unit> OpenSharedAssetCommand => _openSharedAssetCommand ??= ReactiveCommand.Create(OpenSharedAsset);

    /// <summary>
    /// The shared asset the inspector shows this chunk's version of, in its own editor
    /// </summary>
    internal void OpenSharedAsset()
    {
        if (InspectedSharedAsset is { } shared)
        {
            Locator.Current.GetService<ILabManager>()?.OpenEditor(shared);
        }
    }

    private IObservable<bool> CanInspectBackChanges => this.WhenAnyValue(x => x.CanInspectBack);

    private IObservable<bool> CanInspectForwardChanges => this.WhenAnyValue(x => x.CanInspectForward);

    // What left the graph since is passed over, there's nothing of it to inspect
    private void GoAlongTrail(Func<InspectorTrail, PropertyNode?> step)
    {
        step(_inspectorTrail);
        _inspectorTrail.Prune(IsInGraph);
        ShowInInspector(_inspectorTrail.Current, null);
    }

    private void ShowInInspector(PropertyNode? docToInspect, PropertyNode? focus)
    {
        Highlight(null);
        // Selecting another part of what's already inspected keeps everything expanded the way it is
        if (docToInspect != null && Inspector?.Property == docToInspect)
        {
            RevealInInspector(focus);
            UpdateInspectorTrail();
            return;
        }

        if (Inspector != null)
        {
            Inspector.IsVisible = false;
        }
        Inspector?.Close();

        if (docToInspect != null)
        {
            var inspector = EditorDescRegistry.GetDesc(this, docToInspect).Construct();
            // An inspected asset's top is the whole asset, named like its tab. Set before it's shown: the Inspector panel's view of the
            // last one takes it over right away
            if (docToInspect.Target is IAsset asset && (docToInspect.Parent == null || docToInspect.Segment == "[data]"))
            {
                inspector.Caption = asset.Alias;
                inspector.IsAssetRoot = true;
            }

            Inspector = inspector;
            Lifecycle.Register(Inspector);
        }
        else
        {
            Inspector = null;
        }

        if (Inspector != null)
        {
            Inspector.IsVisible = true;
            RevealInInspector(focus);
        }

        UpdateInspectorTrail();
    }

    private void UpdateInspectorTrail()
    {
        CanInspectBack = _inspectorTrail.CanGoBack;
        CanInspectForward = _inspectorTrail.CanGoForward;
        InspectorCrumbs = _inspectorTrail.Nodes.Select((node, index) => InspectorCrumb.Of(index, node, index == _inspectorTrail.Position)).ToList();
        InspectedSharedAsset = Inspector?.Property.GetValue() is SerializableAsset { OverriddenAsset: { } shared } ? shared : null;
    }

    /// <summary>
    /// A resource of the chunk the document is of, where the chunk's resources have it: what the scene and the resources panel inspect
    /// </summary>
    internal PropertyNode? FindChunkResource(LabURI uri)
    {
        if (DocumentModel is not LevelChunk)
        {
            return null;
        }

        return PropertyGraph.Root.FindChild($".{nameof(LevelChunk.ChunkResources)}")?.Children.FirstOrDefault(element => Equals(element.GetValue(), uri))?.FindChild("[data]");
    }

    private void RevealInInspector(PropertyNode? focus)
    {
        if (Inspector is DocumentCompositeViewModel composite)
        {
            if (focus == null)
            {
                composite.IsExpanded = true;
            }
            else
            {
                composite.Reveal(focus);
            }

            return;
        }

        if (focus != null && Inspector?.Property == focus)
        {
            Highlight(Inspector);
        }
    }

    internal void Highlight(DocumentNodeViewModel? node)
    {
        if (_highlightedNode != null)
        {
            _highlightedNode.IsHighlighted = false;
        }

        _highlightedNode = node;
        if (node != null)
        {
            node.IsHighlighted = true;
        }
    }

    internal void AddResource(LabURI uri)
    {
        if (uri == LabURI.Empty)
        {
            return;
        }
        
        _resourcesInDocument.AddOrUpdate(uri);
    }

    internal void RemoveResource(LabURI? uri)
    {
        if (uri == null || uri == LabURI.Empty)
        {
            return;
        }
        
        _resourcesInDocument.Remove((string)uri);
    }

    internal Boolean CanClose()
    {
        return Root.CanClose();
    }

    internal async Task<DocumentClosing> CanCloseDocument()
    {
        if (!Root.CanClose())
        {
            return DocumentClosing.DoNotClose;
        }
        
        if (!IsDirty)
        {
            return DocumentClosing.CloseAndNotSave;
        }
        
        // Created on demand, every window holds on to a native window until it's closed
        var unsavedChangesDialogue = new UnsavedChangesDialogue(_dialogueResult, DocumentModel.DocumentName);
        await unsavedChangesDialogue.ShowDialog(UiUtils.GetMainWindow());

        var result = MiscUtils.ConvertEnum<UnsavedChangesDialogue.AnswerResult>(_dialogueResult.Result);
        switch (result)
        {
            case UnsavedChangesDialogue.AnswerResult.YES:
                return DocumentClosing.CloseAndSave;
            case UnsavedChangesDialogue.AnswerResult.DISCARD:
                return DocumentClosing.CloseAndNotSave;
            case UnsavedChangesDialogue.AnswerResult.CANCEL:
            default:
                return DocumentClosing.DoNotClose;
        }
    }

    /// <summary>
    /// What a document made again over the same data keeps (another program changed files it shows): the assets its unsaved changes are
    /// in, a chunk's views with what got edited in them and the history, unless a step of it changed what's read again
    /// </summary>
    internal sealed record Carried(bool IsDirty, IReadOnlyList<IAsset> ChangedAssets, ChunkOverrideSession? Overrides, UndoHistory? History, string Reloaded);

    /// <summary>
    /// Whether the unsaved changes are in any of the assets, a chunk's views standing for theirs
    /// </summary>
    internal bool HasChangesIn(IReadOnlySet<LabURI> assets) =>
        _changedAssets.Any(asset => assets.Contains(asset.URI) || asset is SerializableAsset { OverriddenAsset: { } shared } && assets.Contains(shared.URI));

    internal Carried Carry(IReadOnlySet<LabURI> reread, string reloaded)
    {
        PropertyGraph.Overrides?.Forget(reread);
        var rereadNodes = new List<string>();
        FindNodesOf(PropertyGraph.Root, reread, rereadNodes);
        var history = History.Touches(path => rereadNodes.Any(node => IsWithin(path, node))) ? null : History;
        return new Carried(IsDirty, _changedAssets.ToList(), PropertyGraph.Overrides, history, reloaded);
    }

    // The nodes of the assets, a chunk's views of them included
    private static void FindNodesOf(PropertyNode node, IReadOnlySet<LabURI> assets, List<string> found)
    {
        if (node.Target is IAsset asset && (assets.Contains(asset.URI) || asset is SerializableAsset { OverriddenAsset: { } shared } && assets.Contains(shared.URI)))
        {
            found.Add(node.Path);
            return;
        }

        foreach (var child in node.Children)
        {
            FindNodesOf(child, assets, found);
        }
    }

    private static bool IsWithin(string path, string node) =>
        path.StartsWith(node, StringComparison.Ordinal) && (path.Length == node.Length || path[node.Length] is '.' or '[');

    internal void TakeOver(Carried carried)
    {
        foreach (var asset in carried.ChangedAssets)
        {
            _changedAssets.Add(asset);
        }

        if (carried.History != null)
        {
            History.Adopt(carried.History);
        }
        else
        {
            // Unsaved changes stay unsaved however far back the history goes
            History.Clear($"Reloaded {carried.Reloaded}");
            if (!carried.IsDirty)
            {
                History.MarkSaved();
            }
        }

        IsDirty = carried.IsDirty;
    }

    internal void Save()
    {
        var wasSaving = _isSaving;
        _isSaving = true;
        // A raw item whose bytes changed is written back from its save on (RawItem.Serialize sets it), which its editors show once it's saved
        var notWrittenBack = (DocumentModel is IAsset model ? _changedAssets.Append(model) : _changedAssets).OfType<Assets.Raw.RawItem>()
            .Where(item => !item.WrittenBack).Distinct().ToList();
        try
        {
            // A chunk's assets go into its file together
            using var chunkFiles = TT_Lab.Assets.Chunks.ChunkWriteBatch.Begin();
            // What the chunk's views of shared assets differ in becomes the chunk's overrides, which get saved with the chunk
            foreach (var view in _changedAssets.OfType<SerializableAsset>().Where(asset => asset.OverriddenAsset != null))
            {
                PropertyGraph.Overrides?.Save(view);
            }

            DocumentModel.Save();
            foreach (var asset in _changedAssets.Where(asset => asset != DocumentModel && !asset.MarkedForDeletion && asset is not SerializableAsset { OverriddenAsset: not null } &&
                                                                 !IsSavedWithItsChunk(asset)))
            {
                asset.Save();
            }
        }
        finally
        {
            _isSaving = wasSaving;
        }

        // What's saved of the game's assets is their overrides now, what they have of their own is worked out again
        if (PropertyGraph.Layers is { } layers)
        {
            var saved = DocumentModel is IAsset own ? _changedAssets.Append(own) : _changedAssets;
            foreach (var asset in saved.Where(layers.IsLayered).Distinct())
            {
                layers.Invalidate(asset);
            }
        }

        _changedAssets.Clear();
        foreach (var item in notWrittenBack.Where(item => item.WrittenBack))
        {
            PropertyGraph.FollowSaved(item, [$".{nameof(Assets.Raw.RawItem.WrittenBack)}"]);
        }

        History.MarkSaved();
        IsDirty = false;
        Saved?.Invoke(this);
    }

    // An instance placed in a chunk and not saved yet is written with the chunk (LevelChunk.Save), by the chunk's scene that placed it: a
    // cutscene's Plays once ticked after its queuing instance was placed changed the instance's flags in the cutscene's step, and saving the
    // cutscene wrote the instance into the chunk's file while the placement was still an unsaved step of the chunk's scene
    private bool IsSavedWithItsChunk(IAsset asset)
    {
        return asset is SerializableAsset { IsUnsaved: true } && LevelChunk.Owning(asset) is { } chunk && chunk != DocumentModel;
    }

    internal void Undo()
    {
        History.Undo();
    }

    internal void Redo()
    {
        History.Redo();
    }

    // The closest asset up the graph, linked assets are nodes of the graph that target the asset itself
    internal static IAsset? GetOwningAsset(PropertyNode? node)
    {
        while (node != null)
        {
            if (node.Target is IAsset asset)
            {
                return asset;
            }

            node = node.Parent;
        }

        return null;
    }
    
}