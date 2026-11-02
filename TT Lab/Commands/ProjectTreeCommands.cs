using System;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Tools;
using TT_Lab.Tools.Blender;
using TT_Lab.ViewModels.ResourceTree;

namespace TT_Lab.Commands;

// TT Lab's own items of the project tree's rows, their bodies the rows'. One group in the order every kind of row had them: a disc file's, an
// instance's copy, a chunk's builds, a folder's and a package folder's, then what any asset has (rename, delete, duplicate, move, Blender)
// and a package's switch. The rows of a chunk's own resources (its scenery, links, particles, collision, dynamic scenery) have none: they're
// edited in the chunk's scene
internal sealed class ProjectTreeCommands : ICommandSet
{
    private const string Group = "Project tree";

    public void Register()
    {
        Add("disc-file.open", "Open with", 100, row => row is DiscFileElementViewModel, row => ((DiscFileElementViewModel)row).OpenWithTool(),
            headerOf: row => $"Open with {ExternalTools.ToolName(((DiscFileElementViewModel)row).File.Tool)}");
        Add("disc-file.copy-path", "Copy path", 110, row => row is DiscFileElementViewModel, row => ((DiscFileElementViewModel)row).CopyMainPath());
        Add("disc-file.show-in-folder", "Show in folder", 120, row => row is DiscFileElementViewModel, row => ((DiscFileElementViewModel)row).ShowInFolder());
        Add("instance.duplicate", "Duplicate", 200, row => row is InstanceElementViewModel, row => ((InstanceElementViewModel)row).DuplicateInstance());
        Add("chunk.build", "Build chunk", 300, IsChunk, row => Build(row, links: false));
        Add("chunk.build-with-links", "Build with neighbouring chunks", 310, IsChunk, row => Build(row, links: true));
        // Nothing's made in the game's folders while they're read-only, but for what's added to their chunks
        Add("folder.create-asset", "Create Asset", 400, row => row is FolderElementViewModel folder && !folder.IsChunkFolder,
            row => ((FolderElementViewModel)row).CreateItem(), whyDisabled: row => AssetPlacement.WhyNotIn((Folder)row.Asset));
        Add("package-folder.settings", "Open Settings", 410, IsPackageFolder, row => ((FolderElementViewModel)row).OpenPackageSettings());
        Add("package-folder.enabled", "Is Enabled", 420, IsPackageFolder, row =>
        {
            var folder = (FolderElementViewModel)row;
            folder.IsPackageEnabled = !folder.IsPackageEnabled;
        }, isChecked: row => ((FolderElementViewModel)row).IsPackageEnabled);
        Add("folder.build-chunks", "Build contained chunks", 430, row => row is FolderElementViewModel { IsChunkFolder: false, IsPackageFolder: false },
            row => ((FolderElementViewModel)row).BuildContainedChunks());
        Add("rename", "Rename", 500, HasAssetItems, row => row.PerformAssetRename());
        Add("delete", "Delete", 510, row => HasAssetItems(row) || row is FolderElementViewModel { IsChunkFolder: true } folder && folder.IsLevelChunkFolder,
            row => row.StartDeletingAsset());
        Add("duplicate", "Duplicate", 520, row => (HasAssetItems(row) || row is FolderElementViewModel { IsChunkFolder: true } || IsPackageFolder(row))
                                                   && AssetRelocation.WhyNotDuplicable(row.Asset) == null, row => row.DuplicateAsset());
        Add("move-to", "Move To...", 530, row => (HasAssetItems(row) || row is FolderElementViewModel { IsChunkFolder: true })
                                                 && AssetRelocation.WhyNotMovable(row.Asset) == null, row => row.MoveTo());
        Add("blender.edit", "Edit in Blender", 540, row => HasAssetItems(row) && BlenderEditing.CanEdit(row.Asset), row => row.EditInBlender());
        Add("blender.use-existing", BlenderEditing.UseExistingHeader, 550, row => HasAssetItems(row) && BlenderEditing.CanEdit(row.Asset),
            row => row.UseBlendFile(), toolTip: BlenderEditing.UseExistingHint);
        Add("package.enabled", "Is Enabled", 600, row => row is PackageElementViewModel, row =>
        {
            var package = (PackageElementViewModel)row;
            package.IsPackageEnabled = !package.IsPackageEnabled;
        }, isChecked: row => ((PackageElementViewModel)row).IsPackageEnabled);
    }

    // What every asset's row offers: the rows of assets and of folders that aren't a chunk's or locked (packages' folders are locked), a row
    // of the project's package's listing of its changes like its asset's own row
    private static bool HasAssetItems(ResourceTreeElementViewModel row) => row switch
    {
        FolderElementViewModel folder => !folder.IsChunkFolder && !folder.IsLocked,
        ListedAssetViewModel listed => !listed.IsChunksOwnPart,
        DiscFileElementViewModel or ChunkElementViewModel or ChunkLinksElementViewModel or CollisionElementViewModel or DynamicSceneryElementViewModel
            or ParticlesElementViewModel or SceneryElementViewModel or TakenOutGroupViewModel or ListedFolderViewModel => false,
        _ => true,
    };

    private static bool IsChunk(ResourceTreeElementViewModel row) => row is ChunkElementViewModel or FolderElementViewModel { IsChunkFolder: true };

    private static bool IsPackageFolder(ResourceTreeElementViewModel row) => row is FolderElementViewModel { IsChunkFolder: false, IsPackageFolder: true };

    private static void Build(ResourceTreeElementViewModel row, bool links)
    {
        switch (row, links)
        {
            case (ChunkElementViewModel chunk, false):
                chunk.RebuildChunk();
                break;
            case (ChunkElementViewModel chunk, true):
                chunk.RebuildChunkAndLinks();
                break;
            case (FolderElementViewModel folder, false):
                _ = folder.RebuildChunk();
                break;
            case (FolderElementViewModel folder, true):
                folder.RebuildChunkAndLinks();
                break;
        }
    }

    private static void Add(string id, string header, int order, Func<ResourceTreeElementViewModel, bool> appliesTo, Action<ResourceTreeElementViewModel> run,
        Func<ResourceTreeElementViewModel, string>? headerOf = null, Func<ResourceTreeElementViewModel, bool>? isChecked = null, string? toolTip = null,
        Func<ResourceTreeElementViewModel, string?>? whyDisabled = null)
    {
        AssetCommands.Add(new AssetCommand($"tt-lab.tree.{id}", header)
        {
            Group = Group,
            Order = order,
            Places = AssetCommandPlaces.ProjectTree,
            ToolTip = toolTip,
            AppliesTo = context => context.Row is { } row && appliesTo(row),
            HeaderOf = headerOf == null ? null : context => headerOf(context.Row!),
            WhyDisabled = whyDisabled == null ? null : context => whyDisabled(context.Row!),
            IsChecked = isChecked == null ? null : context => isChecked(context.Row!),
            Run = context =>
            {
                run(context.Row!);
                return Task.CompletedTask;
            },
        });
    }
}
