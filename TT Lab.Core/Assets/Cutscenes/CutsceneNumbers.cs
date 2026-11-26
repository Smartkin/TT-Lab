using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Project;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets.Cutscenes;

/// <summary>
/// The numbers of a version's cutscenes (the <c>nnn</c> of <c>CutScene\_nnn_ppp.cts</c>, what QueueObjectVideo's word queues). A cutscene
/// keeps the number it's given as it's made or copied (<see cref="Free"/> into <see cref="Cutscene.KeptNumber"/>, an unpacked one the disc's),
/// so making, renaming and deleting others never renumbers it: a chunk a build leaves out or Play didn't build keeps queuing the cutscene
/// it named. Of every cutscene of the version in the project (whichever package, whether it's built), by its URI's order, one keeping a number
/// has it while no cutscene before it kept it, then the others (a collision: a copy made outside TT Lab, a mod's) the lowest numbers left,
/// 0 to 999; past those a cutscene has none, which the build refuses. The same project gives the same numbers whatever is loaded, so
/// scripts compiled anywhere, the build and the PC package agree. Nothing is recorded for a build (a chunk depends on the word its scripts
/// compiled to, a cutscene's files on their names)
/// </summary>
internal static class CutsceneNumbers
{
    /// <summary>
    /// Every cutscene of the version with its number, none past the 1000 a version has room for
    /// </summary>
    public static IReadOnlyDictionary<Cutscene, Int32?> Of(GamePlatform version)
    {
        var cutscenes = CutscenesOf(version);
        var numbers = new Dictionary<Cutscene, Int32?>(cutscenes.Count);
        var taken = new bool[TwinCutsceneWord.MostCutscenes];
        foreach (var cutscene in cutscenes)
        {
            if (cutscene.KeptNumber is { } kept and >= 0 and < TwinCutsceneWord.MostCutscenes && !taken[kept])
            {
                taken[kept] = true;
                numbers[cutscene] = kept;
            }
        }

        var next = 0;
        foreach (var cutscene in cutscenes.Where(cutscene => !numbers.ContainsKey(cutscene)))
        {
            while (next < taken.Length && taken[next])
            {
                next++;
            }

            if (next == taken.Length)
            {
                numbers[cutscene] = null;
                continue;
            }

            taken[next] = true;
            numbers[cutscene] = next;
        }

        return numbers;
    }

    /// <summary>
    /// The lowest number no cutscene of the version has but the one given, nor the ones given, for a new cutscene to keep; none once a
    /// version's 1000 are taken
    /// </summary>
    public static Int32? Free(GamePlatform version, Cutscene? except = null, IEnumerable<Int32>? taken = null)
    {
        var used = Of(version).Where(entry => !ReferenceEquals(entry.Key, except)).Select(entry => entry.Value).OfType<Int32>().Concat(taken ?? []).ToHashSet();
        var free = Enumerable.Range(0, TwinCutsceneWord.MostCutscenes).FirstOrDefault(number => !used.Contains(number), -1);
        return free < 0 ? null : free;
    }

    /// <summary>
    /// The cutscene's number among its version's, none past the 1000 a version has or without a project
    /// </summary>
    public static Int32? NumberOf(Cutscene cutscene)
    {
        if (ProjectContext.Current is not TT_Lab.Project.Project project)
        {
            return null;
        }

        return Of(project.VersionOf(cutscene)).GetValueOrDefault(cutscene);
    }

    /// <summary>
    /// The version's cutscene of the number, none when no cutscene has it
    /// </summary>
    public static Cutscene? WithNumber(GamePlatform version, Int32 number)
    {
        return Of(version).FirstOrDefault(entry => entry.Value == number).Key;
    }

    /// <summary>
    /// The version's cutscenes in their URIs' order
    /// </summary>
    public static IReadOnlyList<Cutscene> CutscenesOf(GamePlatform version)
    {
        if (ProjectContext.Current is not TT_Lab.Project.Project project)
        {
            return [];
        }

        var assets = project.AssetManager;
        using (assets.Unrecorded())
        {
            return assets.GetAllAssetsOf<Cutscene>().Where(cutscene => !cutscene.IsInternal && project.VersionOf(cutscene) == version)
                .OrderBy(cutscene => cutscene.URI.ToString(), StringComparer.Ordinal).ToList();
        }
    }
}
