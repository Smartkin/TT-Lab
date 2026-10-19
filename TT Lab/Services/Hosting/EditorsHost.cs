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

    public IReadOnlyList<string> UnsavedEditorsReferencing(IReadOnlySet<LabURI> assets)
    {
        return Editors?.GetUnsavedEditors().Where(editor => editor.GetReferencedAssets().Any(assets.Contains)).Select(editor => editor.AssetName).ToList() ?? [];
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
