using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Controls;
using TT_Lab.Project;
using TT_Lab.ViewModels.ResourceTree;

namespace TT_Lab.Commands;

// The project's overrides of the game's assets as a whole: Revert override takes one away (the project tree, an asset's header), Put back puts
// an instance taken out of its chunk among its resources again (the tree's Taken out groups)
internal sealed class OverrideCommands : ICommandSet
{
    private const string Group = "Overrides";

    // What's asked before an override is taken away, the answer's index or none: tests answer it themselves
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> Ask { get; set; } = ChoiceDialogue.Ask;

    public void Register()
    {
        AssetCommands.Add(new AssetCommand("tt-lab.overrides.revert", "Revert override")
        {
            Group = Group,
            Order = 100,
            Places = AssetCommandPlaces.ProjectTree | AssetCommandPlaces.AssetHeader,
            ToolTip = "Takes the project's override of the game's asset away, the game's asset comes back: what the project changed of its values, its data file and a chunk's " +
                      "own values go. It can't be undone",
            AppliesTo = context => OverriddenOf(context) != null,
            Run = context => RevertAsync(OverriddenOf(context)!),
        });
        AssetCommands.Add(new AssetCommand("tt-lab.overrides.put-back", "Put back")
        {
            Group = Group,
            Order = 110,
            Places = AssetCommandPlaces.ProjectTree,
            ToolTip = "Puts the instance among its chunk's resources again, a game's instance where the game has it",
            AppliesTo = context => ChunkTakeOut.IsTakenOut(context.Asset),
            WhyDisabled = context => ChunkTakeOut.WhyNotPutBack(context.Asset),
            HeaderOf = context => LevelChunk.Owning(context.Asset) is { } chunk ? $"Put back into {chunk.Alias}" : "Put back",
            Run = context => ChunkTakeOut.PutBackAsync(context.Asset),
        });
    }

    // The asset the project overrides: the row's asset, a chunk's folder's chunk
    private static IAsset? OverriddenOf(AssetCommandContext context)
    {
        var asset = context.Row is FolderElementViewModel { Chunk: { } chunk } ? chunk : context.Asset;
        return ProjectContext.Current?.Overrides.HasProjectOverride(asset) == true ? asset : null;
    }

    // Asked first: a chunk's additions aren't among its resources once its override is gone, they can go with it
    internal static async Task<bool> RevertAsync(IAsset asset)
    {
        if (ProjectContext.Current is not { } project)
        {
            return false;
        }

        var additions = asset is LevelChunk chunk
            ? AssetManager.Get().GetAssets().Where(other => other.Extends != null && other.Package == project.BasePackage.URI && chunk.Owns(other)).ToList()
            : [];
        var question = $"{asset.Alias} goes back to the game's: what {project.Name} changed of it goes, which can't be undone.";
        var answer = additions.Count == 0
            ? await Ask("Revert override", question, ["Revert"])
            : await Ask("Revert override", $"{question}\n\n{project.Name} added {additions.Count} instances to it, which aren't among its resources once it's reverted. " +
                                           "Delete them too?", ["Revert and Delete What Was Added", "Revert, Keep What Was Added"]);
        if (answer is not { } picked || !await project.Overrides.RevertAsync(asset))
        {
            return false;
        }

        Log.WriteLine($"Reverted {asset.Alias} to the game's");
        if (additions.Count == 0 || picked != 0)
        {
            return true;
        }

        foreach (var addition in additions.Where(addition => AssetManager.Get().DoesAssetExist(addition.URI)))
        {
            await AssetDeletion.DeleteAsync(addition);
        }

        return true;
    }
}
