using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Plugins;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project.Build;

/// <summary>
/// The steps builds run (<see cref="BuildStep"/>): TT Lab's in every build, a plugin's in the builds of the projects that need the plugin, in
/// their order (<see cref="BuildStep.Order"/>, then their plugin's ID, TT Lab's first, then their own)
/// </summary>
public static class BuildSteps
{
    // A chunk's entry of the build cache keeps every step's ChunkFingerprint as step:<id> <chunk URI>
    internal const string FingerprintPrefix = "step:";

    private static readonly object Lock = new();
    private static volatile BuildStep[] _steps = [];

    static BuildSteps()
    {
        ExtensionLedger.AddRegistry(nameof(BuildSteps), id => Remove((string)id));
    }

    internal static IReadOnlyList<BuildStep> All => _steps;

    /// <summary>
    /// Adds a step, owned by the plugin registering it (call it from its core part's entry point); an ID registered again is the last
    /// step's, in the first one's place. A plugin can't take the ID of TT Lab's or another plugin's step: that's refused with a warning
    /// naming both. Safe from any thread
    /// </summary>
    /// <exception cref="ArgumentException">The step has no ID</exception>
    public static void Register(BuildStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentException.ThrowIfNullOrWhiteSpace(step.Id, nameof(step));
        if (!ExtensionLedger.Claim(nameof(BuildSteps), step.Id, ExtensionLedger.OwnerOf(step), step.Name, idKey: true))
        {
            return;
        }

        lock (Lock)
        {
            var steps = _steps.ToList();
            var index = steps.FindIndex(registered => registered.Id == step.Id);
            if (index >= 0)
            {
                steps[index] = step;
            }
            else
            {
                steps.Add(step);
            }

            _steps = steps.ToArray();
        }
    }

    // Tests take what they registered out again
    internal static bool Remove(string id)
    {
        ExtensionLedger.Release(nameof(BuildSteps), id);
        lock (Lock)
        {
            var steps = _steps.Where(step => step.Id != id).ToArray();
            var removed = steps.Length != _steps.Length;
            _steps = steps;
            return removed;
        }
    }

    // The steps a build of the project runs, in their order
    internal static IReadOnlyList<BuildStep> For(IProject project)
    {
        var needed = PluginNeeds.Of(project).Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        return _steps.Select(step => (Step: step, Owner: OwnerOf(step)))
            .Where(step => step.Owner == null || needed.Contains(step.Owner.Id))
            .OrderBy(step => step.Step.Order)
            .ThenBy(step => step.Owner?.Id ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(step => step.Step.Id, StringComparer.Ordinal)
            .Select(step => step.Step)
            .ToList();
    }

    // The plugins whose steps those are
    internal static IReadOnlyList<PluginInfo> PluginsOf(IProject project) => For(project).Select(OwnerOf).OfType<PluginInfo>().DistinctBy(plugin => plugin.Id).ToList();

    internal static void Starting(BuildRun run) => Each(run.Steps, step => step.Starting(run), null);

    internal static void FilesWritten(BuildRun run) => Each(run.Steps, step => step.FilesWritten(run), null);

    // After a build that failed the steps' failures only go to the log: what failed the build is what it throws
    internal static void Finished(BuildRun run, bool succeeded)
    {
        if (succeeded)
        {
            Each(run.Steps, step => step.Finished(run, true), null);
            return;
        }

        foreach (var step in run.Steps)
        {
            try
            {
                step.Finished(run, false);
            }
            catch (Exception exception)
            {
                Log.WriteLine($"{NameOf(step)} failed after the build had failed: {exception.Message}", Log.LogType.Error);
            }
        }
    }

    internal static void ChunkResolved(IReadOnlyList<BuildStep> steps, ChunkBuild chunk) => Each(steps, step => step.ChunkResolved(chunk), chunk.Chunk.Alias);

    internal static void ImageStaging(IReadOnlyList<BuildStep> steps, ImageRun run) => Each(steps, step => step.ImageStaging(run), "the image");

    // The project's steps told of the image about to be made of the staging folder, right before the image maker: WritePs2Image and
    // WriteXboxImage, and what makes images of its own (the ModManager's installer)
    internal static void RunImageStaging(IProject project, GamePlatform platform, string stagingFolder) =>
        ImageStaging(For(project), new ImageRun(project, platform, stagingFolder));

    // The steps' fingerprints of the chunk the build cache keeps with it, of every step that ran, one that said nothing of the chunk too: the
    // cache only compares what it kept, and a chunk stayed as it was built once its step said something of it
    internal static IReadOnlyDictionary<string, string> Fingerprints(IReadOnlyList<BuildStep> steps, LevelChunk chunk, GamePlatform platform)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var step in steps)
        {
            values[$"{FingerprintPrefix}{step.Id} {chunk.URI}"] = Kept(Fingerprint(step, chunk, platform));
        }

        return values;
    }

    // The cache asks the steps again what they'd record: a chunk is built again when a step's fingerprint of it changed, and when the step is
    // gone
    internal static void Track(BuildCache cache, IReadOnlyList<BuildStep> steps, GamePlatform platform, AssetManager assets)
    {
        var byId = steps.ToDictionary(step => step.Id, StringComparer.Ordinal);
        cache.TrackValues(FingerprintPrefix, suffix =>
        {
            var space = suffix.IndexOf(' ');
            if (space < 0 || !byId.TryGetValue(suffix[..space], out var step))
            {
                return null;
            }

            var chunk = new LabURI(suffix[(space + 1)..]);
            return assets.DoesAssetExist(chunk) && assets.GetAsset(chunk) is LevelChunk levelChunk ? Kept(Fingerprint(step, levelChunk, platform)) : null;
        });
    }

    // What the cache keeps of a fingerprint: none and every string (an empty one included) told apart
    private static string Kept(string? fingerprint) => fingerprint == null ? "-" : $"={fingerprint}";

    private static string? Fingerprint(BuildStep step, LevelChunk chunk, GamePlatform platform)
    {
        try
        {
            return step.ChunkFingerprint(chunk, platform);
        }
        catch (Exception exception)
        {
            throw new BuildException($"{NameOf(step)} for {chunk.Alias}", exception);
        }
    }

    private static void Each(IReadOnlyList<BuildStep> steps, Action<BuildStep> hook, string? what)
    {
        foreach (var step in steps)
        {
            try
            {
                hook(step);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new BuildException(what == null ? NameOf(step) : $"{NameOf(step)} for {what}", exception);
            }
        }
    }

    private static PluginInfo? OwnerOf(BuildStep step) => ExtensionLedger.OwnerOfKey(nameof(BuildSteps), step.Id);

    // "<step> of <plugin>"
    private static string NameOf(BuildStep step) => $"{step.Name} of {OwnerOf(step)?.Name ?? "TT Lab"}";
}
