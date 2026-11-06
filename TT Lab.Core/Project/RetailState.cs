using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets.Overrides;

namespace TT_Lab.Project;

/// <summary>
/// Whether the project's game's packages are still what unpacking the game made of them, everything the project changed kept in its
/// overrides: what a mod is made of (its overrides of the game's assets) means nothing over packages of other files
/// </summary>
internal static class RetailState
{
    /// <summary>
    /// Why the project's changes of the game's assets can't be exported as a mod, none when they can: legacy mode, the game's assets written
    /// in place, files of the game's packages that aren't what unpacking wrote (or a package without a record of it), overrides of assets
    /// the project doesn't have
    /// </summary>
    /// <param name="progress">The share of the game's packages' files checked</param>
    public static async Task<string?> WhyNotExportableAsync(IProject project, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (project.LegacyMode)
        {
            return "The project is in legacy mode, it writes the game's packages in place: switch legacy mode off (Project > Legacy mode), what it wrote becomes " +
                   "the project's overrides";
        }

        var written = LegacyWrites.Of(project);
        if (written.Count > 0)
        {
            return $"{Counted(written.Count, "asset")} of the game's packages {(written.Count == 1 ? "was" : "were")} written in place in legacy mode " +
                   $"({Named(written.Select(uri => uri.ToString()).ToList())}): switch legacy mode on and off again to make them the project's overrides";
        }

        var packages = RetailPackages.Names.Where(package => Directory.Exists(Path.Combine(project.ProjectPath, "assets", package))).ToList();
        for (var index = 0; index < packages.Count; index++)
        {
            var package = packages[index];
            var first = index;
            var differences = await RetailManifest.VerifyAsync(project, package,
                progress == null ? null : new Progress<double>(share => progress.Report((first + share) / packages.Count)), cancel);
            if (!differences.HasManifest)
            {
                return $"The game's package {package} has no record of what unpacking wrote of it ({RetailManifest.FileName}), whether it's the game's can't be told: " +
                       "create the project again from the game's files";
            }

            var changed = differences.Changed.Concat(differences.Extra).Concat(differences.Missing).ToList();
            if (changed.Count > 0)
            {
                return $"{Counted(changed.Count, "file")} of the game's package {package} {(changed.Count == 1 ? "isn't" : "aren't")} what unpacking the game wrote " +
                       $"({Named(changed)}): another program changed them, switch legacy mode on and off again to make what changed the project's overrides or " +
                       "discard it";
            }
        }

        var orphans = project.Overrides.Orphans;
        if (orphans.Count > 0)
        {
            return $"{Counted(orphans.Count, "override")} of the project {(orphans.Count == 1 ? "names an asset" : "name assets")} it doesn't have " +
                   $"({Named(orphans.Select(Path.GetFileName).OfType<string>().ToList())}): take what names them out of {(orphans.Count == 1 ? "it" : "them")}, " +
                   "deleting a chunk's override takes everything changed and added in the chunk with it, or bring the assets back";
        }

        return null;
    }

    /// <summary>
    /// Tells the project's manager's host once about files of the game's packages that aren't what unpacking wrote any more (another
    /// program's changes while TT Lab wasn't running), when the project is out of legacy mode: in the background once it's ready
    /// </summary>
    public static async Task TellIfChangedAsync(ProjectManager manager, IProject project, CancellationToken cancel = default)
    {
        if (project.LegacyMode)
        {
            return;
        }

        var changed = new List<string>();
        foreach (var package in RetailPackages.Names)
        {
            var folder = Path.Combine(project.ProjectPath, "assets", package);
            if (manager.OpenedProject != project || !Directory.Exists(folder))
            {
                continue;
            }

            var differences = await RetailManifest.VerifyAsync(project, package, null, cancel);
            changed.AddRange(differences.Changed.Concat(differences.Extra).Concat(differences.Missing).Select(path => Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar))));
        }

        if (changed.Count > 0 && manager.OpenedProject == project)
        {
            manager.TellRetailFiles(changed);
        }
    }

    private static string Counted(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";

    private static string Named(IReadOnlyList<string> names)
    {
        const int shown = 3;
        var named = string.Join(", ", names.Take(shown));
        return names.Count > shown ? $"{named} and {names.Count - shown} more" : named;
    }
}
