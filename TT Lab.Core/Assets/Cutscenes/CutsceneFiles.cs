using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets.Factory;
using TT_Lab.Discs;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets.Cutscenes;

/// <summary>
/// The build's part of cutscenes: every cutscene of the packages a build takes of the version (the project's own package and the ones it
/// depends on, enabled) written as its parts, <c>CutScene\_nnn_ppp.cts</c> in the build folder (the PS2 version's archive is made of it,
/// the Xbox version's files go onto its disc as they are), each kept while nothing it was baked of changed (a cache entry
/// <c>cutscene:&lt;uri&gt;</c>, the parts' names carrying the number), and the part files no cutscene writes any more taken out (a cutscene
/// gone, renumbered or shorter). The whole build, <c>BuildFiles</c> and Play's builds write them
/// </summary>
internal static class CutsceneFiles
{
    private const string CacheKeyPrefix = "cutscene:";

    /// <summary>
    /// The version's cutscenes a build writes, in their numbers' order
    /// </summary>
    public static IReadOnlyList<(Cutscene Cutscene, Int32? Number)> Built(TT_Lab.Project.Project project, GamePlatform platform)
    {
        var packages = project.BuiltPackages(platform).Select(package => package.URI).ToHashSet();
        return CutsceneNumbers.Of(platform).Where(entry => packages.Contains(entry.Key.HomePackage()))
            .OrderBy(entry => entry.Value ?? Int32.MaxValue).ThenBy(entry => entry.Key.URI.ToString(), StringComparer.Ordinal)
            .Select(entry => (entry.Key, entry.Value)).ToList();
    }

    /// <summary>
    /// Why the version's builds refuse every cutscene, none when they take them: the PS2 version of a project of NTSC 1.00, whose game stops
    /// when a cutscene's camera plays
    /// </summary>
    public static string? WhyNoCutscenes(TT_Lab.Project.Project project, GamePlatform platform)
    {
        return platform == GamePlatform.PS2 && project.ReleaseOf(GamePlatform.PS2)?.Id == DiscRelease.Ps2Ntsc100
            ? "the project's PS2 version is NTSC 1.00, which stops when a cutscene's camera plays (the unmodified game too): cutscenes need PAL 1.01 or NTSC 2.00"
            : null;
    }

    /// <summary>
    /// Why a build of its version never writes the cutscene, none when it does: its package is off or the project's package doesn't depend on
    /// it, so a script queuing it would ask the game for a file it hasn't got, or the version's builds take no cutscenes
    /// (<see cref="WhyNoCutscenes"/>)
    /// </summary>
    public static string? WhyNotBuilt(TT_Lab.Project.Project project, Cutscene cutscene)
    {
        var assets = project.AssetManager;
        var home = cutscene.HomePackage();
        if (home == null)
        {
            return $"{cutscene.InvariantName} is of no package, no build writes it";
        }

        if (WhyNoCutscenes(project, project.VersionOf(cutscene)) is { } why)
        {
            return $"{cutscene.InvariantName} can't be built: {why}";
        }

        if (project.BuiltPackages(project.VersionOf(cutscene)).Any(package => package.URI == home))
        {
            return null;
        }

        var name = assets.DoesAssetExist(home) ? assets.GetAsset(home).Name : home.GetPackageName();
        return assets.DoesAssetExist(home) && assets.GetAsset(home) is Package { Enabled: false }
            ? $"{cutscene.InvariantName} is of {name}, which is off: no build writes it"
            : $"{cutscene.InvariantName} is of {name}, which the project's package doesn't depend on: no build writes it";
    }

    /// <summary>
    /// Everything that keeps a build from writing the cutscene, as the build and the baker refuse it, the editor's list of why: the version's
    /// builds taking no cutscenes (<see cref="WhyNoCutscenes"/>, NTSC 1.00), no build writing it, no number left in its version, and what the
    /// game can't play of it (<see cref="CutsceneBaker.WhyRefused(CutsceneData, IReadOnlyList{LabURI})"/>, of the queuing object's slots given, its own read without them), but for
    /// an unpacked one still as it was, whose kept parts the build writes whatever a bake would refuse
    /// </summary>
    public static IReadOnlyList<string> Refusals(TT_Lab.Project.Project project, Cutscene cutscene, CutsceneData data, IReadOnlyList<LabURI>? slots = null, bool slotsGiven = false)
    {
        var refusals = new List<string>();
        if (WhyNoCutscenes(project, project.VersionOf(cutscene)) is { } none)
        {
            refusals.Add(none);
        }
        else if (WhyNotBuilt(project, cutscene) is { } notBuilt)
        {
            refusals.Add(notBuilt);
        }

        var number = CutsceneNumbers.NumberOf(cutscene);
        if (number == null)
        {
            refusals.Add($"the {AssetVersions.Describe(project.VersionOf(cutscene))} version has numbers for {TwinCutsceneWord.MostCutscenes} cutscenes, its cutscenes past them can't be queued");
        }

        if ((number is not { } given || CutsceneBaker.KeptParts(data, given) == null) &&
            (slotsGiven ? CutsceneBaker.WhyRefused(data, slots) : CutsceneBaker.WhyRefused(data)) is { } unplayable)
        {
            refusals.Add(unplayable);
        }

        return refusals;
    }

    /// <summary>
    /// What a cutscene playing once does to its chunk's persistent flags (Q19), none when it does nothing: its queuing instance (the one it's
    /// previewed at) has a persistent flag in the chunk's saved store (<see cref="PlaysOnceFlags"/>), and the game hands a chunk's flag slots
    /// out in the order it makes the instances (layout by layout, each in its instances' order), so the instances made after it keeping a
    /// flag in the saved store get the next slot each and games saved before keep their flags in the old slots (the other store is cleared
    /// whenever the chunk loads)
    /// </summary>
    public static string? FlagSlotWarning(CutsceneData data, string name)
    {
        var assets = AssetManager.Get();
        if (!data.PlaysOnce || data.PreviewInstance == LabURI.Empty || !assets.DoesAssetExist(data.PreviewInstance) ||
            assets.GetAsset(data.PreviewInstance) is not Instance.ObjectInstance instance || !HasFlag(instance) ||
            data.PreviewChunk == LabURI.Empty || !assets.DoesAssetExist(data.PreviewChunk) || assets.GetAsset(data.PreviewChunk) is not LevelChunk chunk)
        {
            return null;
        }

        var later = chunk.ChunkResources.Where(assets.DoesAssetExist).Select(assets.GetAsset).OfType<Instance.ObjectInstance>()
            .Count(other => other != instance && (other.LayoutID > instance.LayoutID || other.LayoutID == instance.LayoutID && other.ID > instance.ID) && HasFlag(other));
        return later == 0
            ? null
            : $"{name} plays once through {instance.Alias}'s persistent flag: {chunk.Alias}'s {later} instances made after it keeping a flag in the saved store get the next slot each, games saved before keep their flags in the old slots";

        static bool HasFlag(IAsset each) => each.GetData<AssetData.Instance.ObjectInstanceData>().StateFlags.HasFlag(PlaysOnceFlags);
    }

    /// <summary>
    /// The queuing instance's state bits Plays once gives it: a persistent flag (bit 6, which gets the instance a slot) kept in the chunk's
    /// saved store (bit 7). The template's IsLoadZoneStateSet reads the saved store only with bit 7 (the decomp's conditionchecks.cpp), the
    /// cutscene's natural end always writes it (cutsceneplayer.cpp): with bit 6 alone the cutscene played every time. 323 of the 472
    /// flagged instances of the retail levels have both
    /// </summary>
    public const Twinsanity.TwinsanityInterchange.Enumerations.Enums.InstanceState PlaysOnceFlags =
        Twinsanity.TwinsanityInterchange.Enumerations.Enums.InstanceState.PersistentFlag | Twinsanity.TwinsanityInterchange.Enumerations.Enums.InstanceState.FlagInChunkStore;

    /// <summary>
    /// Writes the version's cutscenes into the build folder and takes the parts nothing writes out of it
    /// </summary>
    /// <exception cref="BuildException">A cutscene the game can't play, or past the numbers a version has, or of a version whose builds
    /// take none (<see cref="WhyNoCutscenes"/>), naming it</exception>
    public static void Write(TT_Lab.Project.Project project, GamePlatform platform, ITwinItemFactory factory, BuildCache cache, String filesPath, CancellationToken ct = default)
    {
        var folder = Path.Combine(filesPath, TwinCutscene.Folder);
        var written = new HashSet<String>(StringComparer.OrdinalIgnoreCase);
        var cutscenes = Built(project, platform);
        if (cutscenes.Count > 0 && WhyNoCutscenes(project, platform) is { } why)
        {
            throw new BuildException(cutscenes[0].Cutscene.Name, new InvalidOperationException(why));
        }
        var assets = project.AssetManager;
        foreach (var (cutscene, number) in cutscenes)
        {
            ct.ThrowIfCancellationRequested();
            if (number is not { } given)
            {
                throw new BuildException(cutscene.Name, new InvalidOperationException(
                    $"the {AssetVersions.Describe(platform)} version has numbers for {TwinCutsceneWord.MostCutscenes} cutscenes, its cutscenes past them can't be queued"));
            }

            var key = CacheKeyPrefix + cutscene.URI;
            var accessed = new ConcurrentDictionary<IAsset, byte>();
            using (assets.RecordAccessedAssets(accessed))
            using (new AssetDataScope())
            {
                try
                {
                    var data = assets.GetAsset(cutscene.URI).GetData<CutsceneData>();
                    // A warning, nothing the parts are made of
                    using (assets.Unrecorded())
                    {
                        if (FlagSlotWarning(data, cutscene.Name) is { } shifted)
                        {
                            Log.WriteLine(shifted, Log.LogType.Warning);
                        }

                        if (CutsceneTemplate.TimeoutWarning(cutscene, data) is { } cancelled)
                        {
                            Log.WriteLine(cancelled, Log.LogType.Warning);
                        }
                    }

                    // Worked out once a build: the data's hash reads the OGIs its actors are
                    var kept = CutsceneBaker.KeptParts(data, given);
                    var outputs = OutputsOf(folder, data, kept, given);
                    factory.Run?.Wrote(outputs);
                    written.UnionWith(outputs);
                    if (outputs.Count > 0 && cache.IsUpToDate(key, outputs))
                    {
                        Log.WriteLine($"{cutscene.Name} didn't change since the last build, keeping it", Log.LogType.Debug);
                        continue;
                    }

                    Log.WriteLine($"Writing cutscene {cutscene.Name} as number {given}...");
                    var parts = kept ?? CutsceneBaker.Bake(data, given).Select(part => part.ToBytes()).ToList();
                    Directory.CreateDirectory(folder);
                    for (var part = 0; part < parts.Count; part++)
                    {
                        File.WriteAllBytes(Path.Combine(folder, TwinCutscene.FileName(given, part)), parts[part]);
                    }

                    cache.Record(key, accessed.Keys, outputs);
                }
                catch (Exception ex) when (ex is not BuildException and not OperationCanceledException)
                {
                    throw new BuildException(cutscene.Name, ex);
                }
            }
        }

        RemoveStaleParts(folder, written);
    }

    // The parts' files of the cutscene of the number, its length's count of them (an unedited unpacked one's the disc's); none for a length
    // the game can't have, which baking refuses
    private static List<String> OutputsOf(String folder, CutsceneData data, IReadOnlyList<Byte[]>? kept, Int32 number)
    {
        if (kept == null && (data.Frames is < 1 or > CutsceneData.MostFrames || data.WrittenFrames > CutsceneData.MostFrames))
        {
            return [];
        }

        var parts = kept?.Count ?? TwinCutscene.PartFramesOf(data.WrittenFrames).Count;
        return Enumerable.Range(0, parts).Select(part => Path.GetFullPath(Path.Combine(folder, TwinCutscene.FileName(number, part)))).ToList();
    }

    // A part no cutscene wrote is of a cutscene that's gone, got another number or fewer parts: the PS2 archive would have it and the game
    // could read it as a part of another
    private static void RemoveStaleParts(String folder, IReadOnlySet<String> written)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder).Where(file => TwinCutscene.TryParseFileName(Path.GetFileName(file), out _, out _)).ToList())
        {
            if (written.Contains(Path.GetFullPath(file)))
            {
                continue;
            }

            File.Delete(file);
            Log.WriteLine($"Took {TwinCutscene.Folder}/{Path.GetFileName(file)} out of the build, no cutscene of the project writes it");
        }

        if (!Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }
    }
}
