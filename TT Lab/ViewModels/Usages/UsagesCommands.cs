using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Commands;
using TT_Lab.ViewModels.Panels;

namespace TT_Lab.ViewModels.Usages;

// Find usages: the Usages panel, and the entries looking for what links to an asset in the project tree's rows, the Chunk Resources rows, the
// asset header's More menu and the menu of a link to one
internal sealed class UsagesCommands : ICommandSet
{
    public const string FindId = "tt-lab.usages.find";
    public const string FindLinkedId = "tt-lab.usages.find-linked";
    public const string LinksGroup = "Links";

    public void Register()
    {
        DockPanels.Register<UsagesViewModel>(new DockPanelInfo(UsagesViewModel.PanelId, "Usages", DockArea.Bottom) { Order = 190 });
        AssetCommands.Add(new AssetCommand(FindId, "Find usages")
        {
            Group = LinksGroup,
            Order = 700,
            ToolTip = "Lists what links to it in the Usages panel: assets, a chunk's own values, prefabs and build profiles",
            AppliesTo = context => TargetOf(context.Asset) != null,
            Run = context => FindAsync(context, TargetOf(context.Asset)!.URI),
        });
        PropertyCommands.Add(new PropertyCommand(FindLinkedId, "Find usages")
        {
            Group = LinksGroup,
            Order = 400,
            ToolTip = "Lists what links to the linked asset in the Usages panel",
            AppliesTo = context => LinkedBy(context.Property.GetValue()) != null,
            HeaderOf = context => $"Find usages of {LinkedBy(context.Property.GetValue())!.Alias}",
            Run = context => FindAsync(context, LinkedBy(context.Property.GetValue())!.URI),
        });
    }

    /// <summary>
    /// What a row or an editor stands for when usages of it are looked for: a chunk's folder its chunk. Folders, disc files, packages and
    /// the parts of other assets are linked to by nothing of their own
    /// </summary>
    internal static IAsset? TargetOf(IAsset asset)
    {
        if (asset is Folder folder)
        {
            return AssetRelocation.ChunkOf(folder);
        }

        return asset.IsInternal || asset is DiscFile or Package ? null : asset;
    }

    // The asset a link value links to, none for an empty link or one to nothing
    internal static IAsset? LinkedBy(object? value)
    {
        if (value is not LabURI uri || uri == LabURI.Empty)
        {
            return null;
        }

        var assets = AssetManager.Get();
        return assets.DoesAssetExist(uri) && TargetOf(assets.GetAsset(uri)) is { } target ? target : null;
    }

    private static Task FindAsync(CommandContext context, LabURI target)
    {
        context.ShowPanel(UsagesViewModel.PanelId);
        return context.Services.GetService(typeof(UsagesViewModel)) is UsagesViewModel panel ? panel.FindAsync(target) : Task.CompletedTask;
    }
}
