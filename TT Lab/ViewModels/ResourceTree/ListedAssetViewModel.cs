using System;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.ViewModels.Usages;

namespace TT_Lab.ViewModels.ResourceTree;

/// <summary>
/// A row of the project's package's listing of what it changed of the other packages (<see cref="OverridesListing"/>): an asset the
/// project overrides, one it added to a chunk or one taken out of a chunk, with the marks and menu of the asset's own row. The listing's own:
/// an asset's row of the tree (<see cref="ResourceTreeRows"/>) is under one row
/// </summary>
internal sealed class ListedAssetViewModel : ResourceTreeElementViewModel
{
    internal ListedAssetViewModel(IAsset asset, ResourceTreeElementViewModel? parent) : base(asset, parent)
    {
    }

    internal override bool IsOverrideListing => true;

    /// <summary>
    /// A chunk's own part, which the rows of the game's chunks give none of an asset's tree items (rename, delete, move): edited in the scene
    /// </summary>
    internal bool IsChunksOwnPart => Asset is Scenery or ChunkLinks or Collision or DynamicScenery or Particles;

    // A level chunk's resource opens its chunk's scene inspecting it, like a usage of it does, the rest opens as its own row opens it
    internal override void CreateEditor()
    {
        if (LevelChunk.Owning(Asset) is { IsGlobalDefaultChunk: false } && Asset is not LevelChunk)
        {
            OpenInScene();
            return;
        }

        base.CreateEditor();
    }

    private async void OpenInScene()
    {
        try
        {
            await UsageNavigation.OpenInspectingAsync(Asset);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"Opening {Alias} failed: {exception.Message}", Log.LogType.Error);
        }
    }
}
