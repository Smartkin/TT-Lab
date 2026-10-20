using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Hosting;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Services.Hosting;

// TT Lab's open editors for the core. The editors are looked up on every call (tests make theirs or none at all), without them no editor
// is open
internal sealed class EditorsHost : IEditorHost
{
    private static EditorsViewModel? Editors => Locator.Current.GetService<EditorsViewModel>();

    public Task<bool> CloseEditorsReferencing(IReadOnlySet<LabURI> assets) => Editors?.CloseEditorsReferencing(assets) ?? Task.FromResult(true);

    public void ForgetDeletedAssets(IReadOnlySet<LabURI> assets) => Editors?.ForgetDeletedAssets(assets);

    public void FollowMovedAssets(IReadOnlyDictionary<LabURI, LabURI> moved) => Editors?.FollowMovedAssets(moved);

    // A linked Blender's changes in a document no tab shows are unsaved changes too
    public IReadOnlyList<string> UnsavedEditorsReferencing(IReadOnlySet<LabURI> assets)
    {
        var editors = Editors?.GetUnsavedEditors().Where(editor => editor.GetReferencedAssets().Any(assets.Contains)).Select(editor => editor.AssetName).ToList() ?? [];
        editors.AddRange(HeadlessDocumentsReading(assets).Where(document => document.IsDirty).Select(document => $"Blender's changes of {document.DocumentModel.DocumentName}"));
        return editors;
    }

    public void ReleaseLinkedDocuments(IReadOnlySet<LabURI> assets)
    {
        foreach (var document in HeadlessDocumentsReading(assets).ToList())
        {
            if (document.DocumentModel is IAsset asset)
            {
                Tools.Blender.LinkedDocuments.Forget(asset.URI);
            }
        }
    }

    // The documents of no tab whose asset is one of the assets or reads one
    private static IEnumerable<DocumentViewModel> HeadlessDocumentsReading(IReadOnlySet<LabURI> assets)
    {
        var tabs = Editors?.AllTabs.Select(tab => tab.Document).OfType<DocumentViewModel>().ToHashSet() ?? [];
        return Tools.Blender.LinkedDocuments.Documents().Where(document => !tabs.Contains(document) && document.DocumentModel is IAsset asset
                                                                            && (assets.Contains(asset.URI) || document.PropertyGraph.Tracker.ExploredUris.Any(assets.Contains)));
    }

    public bool? TryEdit(LabURI asset, string nodePath, Func<object?, object?> change)
    {
        if (DocumentOf(asset)?.PropertyGraph.Find(nodePath) is not { } node)
        {
            return null;
        }

        var current = node.GetValue();
        var changed = change(current);
        if (PropertyNode.IsSameValue(current, changed))
        {
            return false;
        }

        node.SetValue(changed);
        return true;
    }

    public bool TryAddDependency(LabURI package, LabURI dependency)
    {
        var document = DocumentOf(package);
        if (document?.PropertyGraph.Find($"Root.{nameof(Package.Dependencies)}") is not { } dependencies || dependencies.GetValue() is not IList list)
        {
            return false;
        }

        dependencies.InsertElement(list.Count, dependency);
        document.Save();
        return true;
    }

    public bool IsShown(LabURI asset) => Editors?.IsShown(asset) == true;

    public Task ShowChangedAssets(IReadOnlyCollection<IAsset> assets) => Editors?.ShowChangedAssets(assets) ?? Task.CompletedTask;

    public IReadOnlySet<string> LinksKeptByHistory(IReadOnlySet<string> links) => UndoHistory.LinksKept(links);

    // The project's overrides of the assets changed outside the editors, which show what they have of their own again
    internal static void TellLayersChanged(IReadOnlyCollection<IAsset> assets, bool tellChanged) => DocumentViewModel.TellLayersChanged(assets, tellChanged);

    // The asset's own tab's, once it's loaded
    private static DocumentViewModel? DocumentOf(LabURI asset)
    {
        return Editors?.ResourcesEditorsViewModel.Tabs.FirstOrDefault(tab => tab.EditableResource == asset)?.Document;
    }
}
