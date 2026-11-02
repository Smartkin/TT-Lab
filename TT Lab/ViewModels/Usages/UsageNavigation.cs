using System;
using System.Linq;
using System.Threading.Tasks;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Project.Links;
using TT_Lab.ViewModels.Composite;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.ViewModels.Usages;

// Opens where a holder keeps a link: the holder's editor (a chunk's resource's chunk, inspecting the resource) with the link's node revealed
// as far as the editor has nodes of it, a prefab's folder in the Prefabs panel, a build profile in the Build dialogue
internal static class UsageNavigation
{
    private static readonly TimeSpan LongestLoading = TimeSpan.FromSeconds(30);

    private static ShellViewModel? Shell => Locator.Current.GetService<ILabManager>() as ShellViewModel;

    private static EditorsViewModel? Editors => Shell?.EditorsViewModel ?? Locator.Current.GetService<EditorsViewModel>();

    public static async Task OpenAsync(UsageRow row)
    {
        if (row.Holder.Asset is not { } asset)
        {
            await OpenFileAsync(row.Holder);
            return;
        }

        if (await OpenEditorOfAsync(asset) is not var (document, root))
        {
            return;
        }

        var node = NodeAt(root, asset, row.Usage.Location) ?? root;
        if (document.DocumentModel is LevelChunk)
        {
            document.OpenInspector(root, node);
            return;
        }

        document.Root.Reveal(node);
    }

    /// <summary>
    /// Opens a level chunk's resource in its chunk's scene inspecting it (the project tree's listing of the project's changes), the startup
    /// chunk's in its own editor
    /// </summary>
    public static async Task OpenInspectingAsync(IAsset asset)
    {
        if (await OpenEditorOfAsync(asset) is var (document, root) && document.DocumentModel is LevelChunk && asset is not LevelChunk)
        {
            document.OpenInspector(root);
        }
    }

    // The editor of the asset opened, a level chunk's resource's chunk's scene, and the asset's node in it once it's loaded: none when it
    // doesn't load or the chunk doesn't list the resource
    private static async Task<(DocumentViewModel Document, PropertyNode Root)?> OpenEditorOfAsync(IAsset asset)
    {
        if (Editors is not { } editors)
        {
            return null;
        }

        // A level chunk's resources are edited in its scene, the startup chunk's in their own editors
        var opened = LevelChunk.Owning(asset) is { IsGlobalDefaultChunk: false } chunk && asset is not LevelChunk ? chunk : asset;
        if (Shell is { } shell)
        {
            shell.OpenEditor(opened);
        }
        else
        {
            editors.OpenEditor(opened);
        }

        if (await LoadedDocumentOf(editors, opened) is not { } document)
        {
            return null;
        }

        var root = opened == asset ? document.PropertyGraph.Root : document.FindChunkResource(asset.URI);
        return root == null ? null : (document, root);
    }

    private static async Task<DocumentViewModel?> LoadedDocumentOf(EditorsViewModel editors, IAsset asset)
    {
        var started = DateTime.UtcNow;
        while (DateTime.UtcNow - started < LongestLoading)
        {
            var tab = editors.AllTabs.FirstOrDefault(tab => tab.EditableResource == asset.URI);
            if (tab == null)
            {
                return null;
            }

            if (tab is { IsLoaded: true, Document: { } document })
            {
                return document;
            }

            await Task.Delay(50);
        }

        return null;
    }

    // The node of the link in the editor of its holder (its root the holder's own), as far down as the editor has nodes of the path: the
    // metadata's from the root, the data's from its node, an object's command pack's reference its pack's, a chunk's own value's in the
    // chunk's metadata. A model file's or script file's link has no node of its own, its holder's root is it
    internal static PropertyNode? NodeAt(PropertyNode root, IAsset holder, LinkLocation location)
    {
        var inPack = LinkExtractors.IsScriptKind(location.Kind) && location.InString;
        var isData = location.Kind == LinkExtractors.Data || inPack && holder is not LevelChunk;
        if (!isData && location.Kind != LinkExtractors.Metadata && !inPack)
        {
            return root;
        }

        var node = isData ? root.FindChild($".{nameof(SerializableAsset.AssetData)}") : root;
        if (node == null)
        {
            return root;
        }

        foreach (var step in LinkPlaces.Walk(isData ? AssetFiles.DataTypeOf(holder) : holder.GetType(), location.Path))
        {
            // Nodes are named after the properties, which JSON may name otherwise
            var child = node.FindChild(step.Property != null ? $".{step.Property.Name}" : step.Segment);
            if (child == null)
            {
                break;
            }

            node = child;
        }

        return node;
    }

    private static async Task OpenFileAsync(UsageHolderRow holder)
    {
        if (!LinkHolder.IsFileKey(holder.Key))
        {
            return;
        }

        var file = holder.Key[LinkHolder.FilePrefix.Length..];
        if (file.StartsWith($"{TT_Lab.Project.Prefabs.PrefabLibrary.FolderName}/", StringComparison.Ordinal))
        {
            if (Locator.Current.GetService<PrefabsViewModel>() is not { } prefabs)
            {
                return;
            }

            Shell?.DockFactory.ShowPanel(prefabs);
            var folder = file[(TT_Lab.Project.Prefabs.PrefabLibrary.FolderName.Length + 1)..];
            var slash = folder.LastIndexOf('/');
            prefabs.OpenFolder(slash < 0 ? string.Empty : folder[..slash]);
            return;
        }

        if (Shell is { } shell)
        {
            await shell.OpenBuildDialog();
        }
    }
}
