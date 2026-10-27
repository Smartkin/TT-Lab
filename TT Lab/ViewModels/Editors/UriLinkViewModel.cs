using System;
using System.Collections.Generic;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Threading.Tasks;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Attributes;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.Views;

namespace TT_Lab.ViewModels.Editors;

internal partial class UriLinkViewModel : DocumentDataViewModel<LabURI>
{
    [Reactive(SetModifier = AccessModifier.Private)]
    private string _linkText = "Empty";

    /// <summary>
    /// What a link field says when the asset it links is in a package the one its value is kept in doesn't depend on
    /// </summary>
    public const string MissingDependencyWarning = "The referenced asset belongs to a package that the current one doesn't depend on!";

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isMissingDependency;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _addDependencyHint = string.Empty;

    /// <summary>
    /// What the warning sign says: the missing dependency, or why the other version's asset can't be used at all
    /// </summary>
    [Reactive(SetModifier = AccessModifier.Private)]
    private string _missingDependencyText = MissingDependencyWarning;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canAddDependency;

    private (Package Current, Package Referenced)? _missingDependency;

    public UriLinkViewModel(DocumentViewModel document, PropertyNode data, params DocumentNodeViewModel[] dependencies) : base(document, data, dependencies)
    {
    }

    private protected override void ApplyEditorAttributes()
    {
        base.ApplyEditorAttributes();

        // A link of no particular kind takes its value's
        _rule = FieldRule.Of(EditorParameters).ForValue(CurrentValue);
        _openInInspector = GetEditorParameter(OpenInInspector, false);
    }

    protected override void OnCurrentValueChanged()
    {
        base.OnCurrentValueChanged();
        
        UpdateLinkText();
        UpdateIsOverridden();
        UpdateMissingDependency();
    }

    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);

        SelectUriFromLinkCommand.InvokeCommand(SetValueCommand).DisposeWith(disposables);
        PackageDependencies.Changed += UpdateMissingDependency;
        Disposable.Create(() => PackageDependencies.Changed -= UpdateMissingDependency).DisposeWith(disposables);

        UpdateLinkText();
        UpdateMissingDependency();
    }

    private void UpdateMissingDependency()
    {
        // Game objects, their instances and behaviours of the other version can't be used whatever the dependencies
        var uri = CurrentValue;
        var refusal = uri == null || uri == LabURI.Empty ? null : _rule.WhyNot(ContextOf(Property), uri, LinkChecks.Version | LinkChecks.Dependency);
        if (refusal?.Check == LinkChecks.Version)
        {
            _missingDependency = null;
            IsMissingDependency = true;
            CanAddDependency = false;
            MissingDependencyText = refusal.Reason;
            AddDependencyHint = string.Empty;
            return;
        }

        _missingDependency = refusal is { Keeping: { } keeping, Dependency: { } dependency } ? (keeping, dependency) : null;
        IsMissingDependency = refusal != null;
        CanAddDependency = _missingDependency != null;
        MissingDependencyText = MissingDependencyWarning;
        AddDependencyHint = _missingDependency is { } missing
            ? $"Makes {missing.Current.Alias} depend on {missing.Referenced.Alias}, which {LinkText} belongs to. {missing.Current.Alias} gets saved right away and it can't be undone"
            : string.Empty;
    }

    /// <summary>
    /// Where the link is: the asset holding it, the package keeping its value and the chunk it's in, by the targets of the nodes above it
    /// </summary>
    internal static HolderContext ContextOf(PropertyNode link) => HolderContext.Of(TargetsAbove(link), link.Graph?.Overrides);

    private static IEnumerable<object?> TargetsAbove(PropertyNode link)
    {
        for (var node = link.Parent; node != null; node = node.Parent)
        {
            yield return node.Target;
        }
    }

    /// <summary>
    /// The package a link's value is kept in: its asset's, or for a chunk's view of an asset it shares the chunk's, which keeps the value as
    /// its own
    /// </summary>
    internal static Package? PackageKeeping(PropertyNode link) => ContextOf(link).KeepingPackage;

    [ReactiveCommand]
    private async Task AddDependency()
    {
        if (_missingDependency is not { } missing)
        {
            return;
        }

        var answer = await ValuesPaste.Ask("Add a package dependency",
            $"{missing.Current.Alias} gets to depend on {missing.Referenced.Alias} and is saved right away. This can't be undone.", ["Add the dependency"]);
        if (answer == 0)
        {
            PackageDependencies.Add(missing.Current, missing.Referenced);
        }
    }

    private void UpdateLinkText()
    {
        var assetManager = AssetManager.Get();
        if (CurrentValue == null || CurrentValue == LabURI.Empty)
        {
            LinkText = "Empty";
        }
        else
        {
            LinkText = assetManager.GetAsset(CurrentValue).Alias;
        }
    }

    /// <summary>
    /// What the link browser offers: the assets of the link's type in its scope, without the excluded ones
    /// </summary>
    internal List<LabURI> GetBrowseCandidates() => _rule.Candidates(BrowseContext());

    // Where the link is, with the document's assets for a link browsing them
    internal HolderContext BrowseContext() => ContextOf(Property).WithDocumentAssets(Document.Uris);

    [ReactiveCommand]
    private async Task<LabURI> SelectUriFromLink()
    {
        var uri = CurrentValue;
        var resourcesToBrowse = GetBrowseCandidates();
        var linkBrowser = new ResourceBrowserViewModel(_rule.Kind, resourcesToBrowse, uri);
        var linkBrowserDialogue = new ResourceBrowserView
        {
            DataContext = linkBrowser
        };
        var result = await linkBrowserDialogue.ShowDialog<bool?>(UiUtils.GetMainWindow());
        if (result.HasValue && result.Value)
        {
            Document.RemoveResource(uri);
            Document.AddResource(linkBrowser.SelectedLink);
            return linkBrowser.SelectedLink;
        }

        return uri!;
    }

    /// <summary>
    /// The chunk the asset a link is in belongs to: the chunk itself or the instance's chunk
    /// </summary>
    internal static LabURI OwnerChunkOf(PropertyNode link) => ContextOf(link).OwnerChunk;

    [ReactiveCommand]
    private void OpenDocument()
    {
        var uri = CurrentValue;
        if (uri == LabURI.Empty)
        {
            return;
        }

        // A chunk's document edits the assets it shares with other chunks through its views of them and its own resources where its list
        // has them, both in its inspector, a step along the trail it goes back on. The assets' own editors edit them for every chunk
        var data = Property.Find("[data]");
        if (data != null && (_openInInspector || data.Target is SerializableAsset { OverriddenAsset: not null }))
        {
            Document.FollowInInspector(data);
            return;
        }

        if (Document.FindChunkResource(uri!) is { } resource)
        {
            Document.FollowInInspector(resource);
            return;
        }

        var shell = Locator.Current.GetService<ILabManager>()!;
        shell.OpenEditor(AssetManager.Get().GetAsset(uri!));
    }

    public const string BrowseType = EditorParams.BrowseType;
    public const string BrowseScope = EditorParams.BrowseScope;
    public const string OpenInInspector = EditorParams.OpenInInspector;
    public const string BrowseExcludeWhen = EditorParams.BrowseExcludeWhen;
    public const string BrowseExcludeOwnerChunk = EditorParams.BrowseExcludeOwnerChunk;
    public const string IncludeEmpty = EditorParams.IncludeEmpty;
    
    private FieldRule _rule = FieldRule.Any;
    private bool _openInInspector = false;

    // The kind of asset the link takes, its rules read without the field being shown (replacing many links at once), what it takes is
    // GetBrowseCandidates
    internal Type ReadReplacementKind() => ReadRule().Kind;

    internal FieldRule ReadRule()
    {
        ApplyEditorAttributes();
        return _rule;
    }
}