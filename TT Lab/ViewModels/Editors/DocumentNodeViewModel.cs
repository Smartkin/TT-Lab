using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using ReactiveUI.Validation.Extensions;
using ReactiveUI.Validation.Helpers;
using TT_Lab.Assets;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.ViewModels.Editors;

/// <summary>
/// An editor of a node of a document's property graph: its caption, hint and parameters, and its lifecycle. A plugin's editor derives from
/// <see cref="DocumentDataViewModel{T}"/>, which shows and sets the node's value
/// </summary>
/// <remarks>
/// <para>
/// An editor is made by its desc (<see cref="Descs.EditorDesc"/>) when its row is first shown, <see cref="OnInitialized"/> once its
/// dependencies are, <see cref="OnActivated"/> and <see cref="OnDeactivated"/> as its view is shown and hidden (a list's rows come and go
/// as it scrolls), <see cref="OnClosed"/> when its document closes or its composite makes its editors again. Everything of it runs on the UI
/// thread.
/// </para>
/// <para>
/// What it shows of its property (<see cref="Caption"/>, <see cref="Hint"/>, <see cref="Orientation"/>, <see cref="IsCaptionVisible"/>,
/// <see cref="DocumentBaseViewModel.IsVisible"/>) is what attribute appliers and descs set, a plugin's as well as TT Lab's.
/// </para>
/// </remarks>
public abstract partial class DocumentNodeViewModel : DocumentBaseViewModel, IActivatableViewModel, ILifecycleNode
{
    internal event Action? Closed;
    
    private string _editorName = string.Empty;

    internal string EditorName
    {
        get => _editorName;
        set => this.RaiseAndSetIfChanged(ref _editorName, value);
    }

    private bool _isEditable = true;

    internal bool IsEditable
    {
        get => _isEditable;
        set => this.RaiseAndSetIfChanged(ref _isEditable, value);
    }

    private string? _hint;
    private Avalonia.Controls.Dock _orientation = Avalonia.Controls.Dock.Left;

    /// <summary>
    /// The side of the editor its caption goes on, the property's <see cref="Attributes.EditableAttribute.Orientation"/> to begin with
    /// </summary>
    // What the editor shows of its property (its caption, hint, caption's side and whether it shows it, IsVisible) is public: attribute
    // appliers (EditorAttributeAppliers) and descs (EditorDesc.Finish) set it, a plugin's as well as TT Lab's
    public Avalonia.Controls.Dock Orientation
    {
        get => _orientation;
        set => this.RaiseAndSetIfChanged(ref _orientation, value);
    }

    private Dictionary<string, object> _editorParameters = new();

    internal Dictionary<string, object> EditorParameters
    {
        get => _editorParameters;
        set => this.RaiseAndSetIfChanged(ref _editorParameters, value);
    }

    private int _dataVersion;

    internal int DataVersion
    {
        get => _dataVersion;
        set => this.RaiseAndSetIfChanged(ref _dataVersion, value);
    }

    private bool _isCaptionVisible = true;

    /// <summary>
    /// Whether the editor shows its caption, true by default (a model's editor shows its property's name like a field's when set)
    /// </summary>
    public bool IsCaptionVisible
    {
        get => _isCaptionVisible;
        set => this.RaiseAndSetIfChanged(ref _isCaptionVisible, value);
    }

    // Marks what got selected somewhere else, like in the viewport
    private bool _isHighlighted;

    internal bool IsHighlighted
    {
        get => _isHighlighted;
        set => this.RaiseAndSetIfChanged(ref _isHighlighted, value);
    }

    // Shown in the document's side pane, with all the room of it, instead of among the other editors
    private bool _isInSidePane;

    internal bool IsInSidePane
    {
        get => _isInSidePane;
        set => this.RaiseAndSetIfChanged(ref _isInSidePane, value);
    }

    // The top of a document or of the inspector, an asset: its values are the whole asset's, copied and pasted from its header
    private bool _isAssetRoot;

    internal bool IsAssetRoot
    {
        get => _isAssetRoot;
        set => this.RaiseAndSetIfChanged(ref _isAssetRoot, value);
    }

    private bool _canPasteValues;

    internal bool CanPasteValues
    {
        get => _canPasteValues;
        private set => this.RaiseAndSetIfChanged(ref _canPasteValues, value);
    }

    private string _pasteValuesHint = PasteAssetValuesHint;

    internal string PasteValuesHint
    {
        get => _pasteValuesHint;
        private set => this.RaiseAndSetIfChanged(ref _pasteValuesHint, value);
    }

    internal const string CopyAssetValuesHint = "Copy values: the whole asset's, everything but its name, as JSON on the clipboard";
    private const string PasteAssetValuesHint = "Paste values: the copied asset's into this one, its name stays";

    private string _caption = string.Empty;

    /// <summary>
    /// The name the editor shows, the property's caption (its name in words without one) to begin with; what a linked field makes of the
    /// node (its presentation) goes over it
    /// </summary>
    // What a linked field makes of the node (its presentation) goes over the editor's own caption and hint
    public string Caption
    {
        get => Property.Presentation?.Caption ?? _caption;
        set
        {
            if (_caption == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _caption, value);
            this.RaisePropertyChanged(nameof(Title));
        }
    }

    internal string Title => Caption;

    /// <summary>
    /// The tooltip on the editor's caption, the property's hint to begin with, none when null; what a layer has of its own here is said after
    /// it
    /// </summary>
    // What a layer has of its own here is said after the editor's own hint
    public string? Hint
    {
        get
        {
            var hint = Property.Presentation?.Hint ?? _hint;
            return OverrideHint is not { } overrideHint ? hint : hint == null ? overrideHint : $"{hint}\n\n{overrideHint}";
        }
        set => this.RaiseAndSetIfChanged(ref _hint, value);
    }

    // Set while the node's presentation hides the editor, which shows again once it doesn't
    private bool _hiddenByPresentation;
    // The presentation shown, most nodes never have one and their editors show nothing again
    private NodePresentation? _shownPresentation;

    /// <summary>
    /// Shows the node's <see cref="PropertyNode.Presentation"/>: its caption and hint, hidden or not. Its composite applies it, a hidden
    /// editor's view may never be made to hear it
    /// </summary>
    internal void ApplyPresentation()
    {
        if (Property.Presentation == _shownPresentation)
        {
            return;
        }

        _shownPresentation = Property.Presentation;
        this.RaisePropertyChanged(nameof(Caption));
        this.RaisePropertyChanged(nameof(Title));
        this.RaisePropertyChanged(nameof(Hint));
        var hides = Property.Presentation?.IsHidden == true;
        if (hides && !_hiddenByPresentation)
        {
            _hiddenByPresentation = IsVisible;
            IsVisible = false;
        }
        else if (!hides && _hiddenByPresentation)
        {
            _hiddenByPresentation = false;
            IsVisible = true;
        }
    }

    // Where its property is declared among the ones its composite shows, the order the rows go in after any explicit one
    internal int DeclarationOrder { get; set; }
    
    /// <summary>
    /// The node the editor edits
    /// </summary>
    public PropertyNode Property { get; }
    
    private protected readonly CompositeDisposable FullDeactivationDisposables = new();

    /// <summary>
    /// The document the editor is in
    /// </summary>
    protected internal DocumentViewModel Document { get; private set; }
    
    private readonly List<ILifecycleNode> _dependencies = [];

    /// <summary>
    /// An editor of the node in the document
    /// </summary>
    /// <param name="document">The document</param>
    /// <param name="property">The node</param>
    /// <param name="dependencies">Editors of other nodes this one is made of, initialized before it</param>
    protected DocumentNodeViewModel(DocumentViewModel document, PropertyNode property, params DocumentNodeViewModel[] dependencies)
    {
        document.Lifecycle.Register(this);
        Property = property;
        
        Activator = new ViewModelActivator();
        this.WhenActivated(disposables =>
        {
            OnActivated(disposables);
            
            Disposable.Create(this, viewModel => viewModel.OnDeactivated(disposables)).DisposeWith(disposables);
        });

        foreach (var dependency in dependencies)
        {
            DependsOn(dependency);
        }

        Document = document;
    }
    
    internal IReadOnlyList<ILifecycleNode> Dependencies => _dependencies;

    IReadOnlyList<ILifecycleNode> ILifecycleNode.Dependencies => Dependencies;

    void ILifecycleNode.Initialize() => Initialize();

    internal void Initialize()
    {
        OnInitialized(FullDeactivationDisposables);
    }

    /// <summary>
    /// The editor's parameter of the name (<see cref="Attributes.EditorParams"/>, a plugin's own), the property's and what its attributes
    /// gave
    /// </summary>
    /// <param name="parameter">The parameter's name</param>
    /// <param name="defaultValue">What it is when the editor has none</param>
    /// <exception cref="InvalidCastException">The parameter isn't a <typeparamref name="T"/></exception>
    public T? GetEditorParameter<T>(string parameter, T? defaultValue = default)
    {
        if (!_editorParameters.TryGetValue(parameter, out var editorParameter))
        {
            return defaultValue;
        }
        
        return (T?)editorParameter;
    }

    internal void Close()
    {
        Closed?.Invoke();
        OnClosed(FullDeactivationDisposables);
        FullDeactivationDisposables.Dispose();
    }

    internal virtual bool CanClose()
    {
        return true;
    }

    /// <summary>
    /// The editor is initialized, once, after the editors it depends on: set up what lasts until it's closed with the disposables
    /// </summary>
    protected virtual void OnInitialized(CompositeDisposable disposables) { }

    private bool _isOverridden;
    private (SerializableAsset View, string Path)? _overrideTarget;
    private bool _hasOverrideTarget;

    /// <summary>
    /// Whether the chunk has a value of its own here, for editors of an asset it shares with other chunks
    /// </summary>
    internal bool IsOverridden
    {
        get => _isOverridden;
        private set => this.RaiseAndSetIfChanged(ref _isOverridden, value);
    }

    /// <summary>
    /// Editors of a chunk's view of an asset it shares, what they edit becomes the chunk's own value
    /// </summary>
    internal bool CanOverride => GetOverrideTarget() != null;

    private (SerializableAsset View, string Path)? GetOverrideTarget()
    {
        if (_hasOverrideTarget)
        {
            return _overrideTarget;
        }

        _hasOverrideTarget = true;
        if (Document.PropertyGraph.Overrides == null)
        {
            return null;
        }

        // The closest link's data node, its asset is what the editor edits
        for (var node = Property.Parent; node != null; node = node.Parent)
        {
            if (!node.Path.EndsWith("[data]"))
            {
                continue;
            }

            var path = Property.Path[(node.Path.Length + 1)..];
            if (node.Target is SerializableAsset { OverriddenAsset: not null } view && !path.Contains("[custom_editor]"))
            {
                _overrideTarget = (view, path);
            }

            break;
        }

        return _overrideTarget;
    }

    // A link to an asset the chunk shares with other chunks, its view is the link's data
    private SerializableAsset? GetLinkedView()
    {
        return Property.Children.FirstOrDefault(child => child.Path.EndsWith("[data]"))?.Target is SerializableAsset { OverriddenAsset: not null } view ? view : null;
    }

    // Links show that the chunk has values of its own in what they link to, which could go unnoticed otherwise. A game's asset's values the
    // project's override has are its own too
    private protected void UpdateIsOverridden()
    {
        var isChunksOwn = false;
        if (Document.PropertyGraph.Overrides is { } overrides)
        {
            var hasOwnValue = GetOverrideTarget() is { } target && ChunkOverrideSession.HasValueAt(overrides.GetOwnValues(target.View).Keys, target.Path);
            isChunksOwn = hasOwnValue || (GetLinkedView() is { } view && overrides.HasOwnValues(view));
        }

        var isProjectsOwn = Document.PropertyGraph.Layers is { } layers && GetLayerTarget() is { } layer && layers.IsLayered(layer.Asset) && layers.Marks(layer.Asset, layer.Path);
        if (isChunksOwn == _isChunksOwn && isProjectsOwn == _isProjectsOwn && IsOverridden == (isChunksOwn || isProjectsOwn))
        {
            return;
        }

        _isChunksOwn = isChunksOwn;
        _isProjectsOwn = isProjectsOwn;
        IsOverridden = isChunksOwn || isProjectsOwn;
        this.RaisePropertyChanged(nameof(OverrideHint));
        this.RaisePropertyChanged(nameof(Hint));
    }

    private void OverridesOnViewChanged(SerializableAsset view)
    {
        if (GetOverrideTarget()?.View == view || GetLinkedView() == view)
        {
            UpdateIsOverridden();
        }
    }

    /// <summary>
    /// Puts the shared asset's value back in place of the chunk's own
    /// </summary>
    internal void RevertOverride()
    {
        if (GetOverrideTarget() is not { } target)
        {
            return;
        }

        Property.SetValue(Document.PropertyGraph.Overrides!.GetAssetValue(target.View, target.Path, Property.PropertyType));
        Document.PropertyGraph.Overrides.Share(target.View, target.Path);
        PropertyOnChanged();
    }

    /// <summary>
    /// Makes the chunk's value the shared asset's, for every chunk without a value of its own there
    /// </summary>
    internal void ApplyOverrideToAsset()
    {
        if (GetOverrideTarget() is not { } target)
        {
            return;
        }

        Document.PropertyGraph.Overrides!.ApplyToAsset(target.View, target.Path);
        // Other chunks without a value of their own there take it
        DocumentViewModel.TellChanged(target.View.OverriddenAsset!);
    }

    /// <summary>
    /// Puts its values and everything under them on the clipboard as JSON, an asset's top the whole asset's
    /// </summary>
    internal Task CopyValuesAsync()
    {
        return ValuesClipboard.WriteTextAsync(IsAssetRoot ? CopiedValues.OfAsset(Property) : CopiedValues.Of(Property));
    }

    /// <summary>
    /// Why the clipboard's values can't be pasted here, none when they can
    /// </summary>
    internal async Task<string?> WhyValuesCantBePastedAsync()
    {
        return ValuesPaste.WhyNot(CopiedValues.Read(await ValuesClipboard.ReadTextAsync()), Property, IsAssetRoot, IsReadOnly);
    }

    internal Task<bool> PasteValuesAsync()
    {
        return ValuesPaste.PasteAsync(Document, Property, IsAssetRoot, IsReadOnly);
    }

    // Replaces the links ticked in a dialogue, one undo step, how many got replaced
    internal Task<int> ReplaceLinksAsync()
    {
        return LinkReplacement.ReplaceAsync(Document, Property);
    }

    /// <summary>
    /// Looks at the clipboard again for what an asset's header shows
    /// </summary>
    internal async Task RefreshPasteStateAsync()
    {
        var whyNot = await WhyValuesCantBePastedAsync();
        CanPasteValues = whyNot == null;
        PasteValuesHint = whyNot == null ? PasteAssetValuesHint : $"Can't paste values: {whyNot}";
    }

    private async void ValuesCopied()
    {
        await RefreshPasteStateAsync();
    }

    /// <summary>
    /// The editor's view is shown: it hears its node from now on (<see cref="PropertyOnChanged"/>). Call the base when overriding it, and set
    /// up what lasts while it's shown with the disposables, disposed when it's hidden
    /// </summary>
    protected virtual void OnActivated(CompositeDisposable disposables)
    {
        if (Document.PropertyGraph.Overrides is { } overrides && (GetOverrideTarget() != null || Property.PropertyType == typeof(LabURI)))
        {
            overrides.ViewChanged += OverridesOnViewChanged;
            Disposable.Create(() => overrides.ViewChanged -= OverridesOnViewChanged).DisposeWith(disposables);
            UpdateIsOverridden();
        }

        // An asset of the game's in legacy mode is the project's own once the project has an override of it
        if (Document.PropertyGraph.Layers is { } layers && GetLayerTarget() != null)
        {
            layers.Changed += LayersOnChanged;
            Disposable.Create(() => layers.Changed -= LayersOnChanged).DisposeWith(disposables);
            UpdateIsOverridden();
        }

        if (IsAssetRoot)
        {
            ValuesClipboard.Copied += ValuesCopied;
            Disposable.Create(() => ValuesClipboard.Copied -= ValuesCopied).DisposeWith(disposables);
            ValuesCopied();
        }

        Property.Changed += PropertyOnChanged;
        Property.ReadOnlyChanged += PropertyOnReadOnlyChanged;
        ApplyEditorAttributes();
        RxSchedulers.MainThreadScheduler.Schedule(this, (_, state) =>
        {
            state.ApplyValidationRules(disposables);
            return Disposable.Empty;
        }).DisposeWith(disposables);
    }

    private void PropertyOnReadOnlyChanged()
    {
        IsReadOnly = Property.IsReadOnly;
    }

    /// <summary>
    /// The node's value changed while the editor is shown (an edit, undo, another editor, a value under it replaced)
    /// </summary>
    protected virtual void PropertyOnChanged()
    {
    }

    /// <summary>
    /// The editor's view is hidden: it stops hearing its node. Call the base when overriding it
    /// </summary>
    protected virtual void OnDeactivated(CompositeDisposable disposables)
    {
        Property.ReadOnlyChanged -= PropertyOnReadOnlyChanged;
        Property.Changed -= PropertyOnChanged;
        RxSchedulers.MainThreadScheduler.Schedule(this, (_, state) =>
        {
            if (state.HasValidationContext)
            {
                state.ClearValidationRules();
            }

            return Disposable.Empty;
        }).DisposeWith(disposables);
    }

    /// <summary>
    /// The editor is done with (its document closes, its composite makes its editors again), the disposables of
    /// <see cref="OnInitialized"/> disposed after it
    /// </summary>
    protected virtual void OnClosed(CompositeDisposable disposables) { }

    /// <summary>
    /// Sets up the editor's validation rules (ReactiveUI.Validation, its <see cref="DocumentBaseViewModel.ValidationContext"/>) once it's
    /// shown, cleared when it's hidden. Nothing by default
    /// </summary>
    protected virtual void ApplyValidationRules(CompositeDisposable disposables) { }
    
    private protected virtual void ApplyEditorAttributes() {}

    [ObservableAsProperty]
    internal Avalonia.Controls.Dock EditorOrientation => _orientation switch
    {
        Avalonia.Controls.Dock.Left => Avalonia.Controls.Dock.Right,
        Avalonia.Controls.Dock.Right => Avalonia.Controls.Dock.Left,
        Avalonia.Controls.Dock.Top => Avalonia.Controls.Dock.Bottom,
        _ => Avalonia.Controls.Dock.Top
    };

    /// <summary>
    /// ReactiveUI's activator, which the editor's view activates as it's shown
    /// </summary>
    public ViewModelActivator Activator { get; }
    
    private void DependsOn(DocumentNodeViewModel node)
    {
        _dependencies.Add(node);
    }
}