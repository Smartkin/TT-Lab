using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Discs;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.Tools.Engine.Mods;
using TT_Lab.Tools.Install;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Install;

/// <summary>
/// What the player installs: the plan of the mods (<see cref="InstallPlan"/>, resolved on the disc), the disc (an image or a folder of its
/// files), the image to write and the ModManager's data folder, where the release's cache and the extracted mods are kept
/// </summary>
internal sealed class ModInstallRequest
{
    public required InstallPlan Plan { get; init; }

    public required string Disc { get; init; }

    public required string Output { get; init; }

    public required string DataFolder { get; init; }

    /// <summary>
    /// What the player allowed of the plugins the mods carry: a plugin of the plan (the newest version any of its mods carries) runs only
    /// when it's allowed, none allowing none
    /// </summary>
    public PluginConsentStore? Consents { get; init; }

    /// <summary>
    /// Why the image can't be written where it's asked for, none when it can: over the game's disc it's made of or into the folder of its
    /// files (nothing an install reads is written)
    /// </summary>
    public static string? WhyNotOutput(string disc, string output)
    {
        if (string.IsNullOrWhiteSpace(disc) || string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var image = Path.GetFullPath(output);
        var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(disc));
        if (string.Equals(image, source, comparison))
        {
            return "The image can't be written over the game's disc it's made of";
        }

        return Directory.Exists(source) && image.StartsWith(source + Path.DirectorySeparatorChar, comparison)
            ? "The image can't be written into the folder of the game's files it's made of"
            : null;
    }
}

/// <summary>
/// What an install made: the image, the release it's made of, what the mods do to each other and how long it took
/// </summary>
internal sealed record ModInstallResult(string Image, ReleaseRecord Release, ModConflictReport Conflicts, TimeSpan Elapsed);

/// <summary>
/// An install that failed, in the phase it failed in, the reason for the player in its message
/// </summary>
internal sealed class ModInstallException(InstallPhase phase, string message, Exception? inner = null) : Exception(message, inner)
{
    public InstallPhase Phase { get; } = phase;

    /// <summary>
    /// What the mods do to each other, of an install refused for what keeps them from being installed together
    /// </summary>
    public ModConflictReport? Conflicts { get; init; }
}

/// <summary>
/// Installs mods on the player's disc into a new image (the mods design's 4.5): the plan checked, the release's cache made once (the disc's
/// files and the game's packages unpacked of them, <see cref="RetailCache"/>), the mods extracted once (<see cref="ModStore"/>), all of them
/// put together into a project (<see cref="InstallProject"/>), what keeps them from being installed together refused and the rest of what
/// they do to each other listed (<see cref="ModConflicts"/>), the game's files built (the ones nothing changed in since the last install
/// kept), the disc put together of the cache's files and the built ones with an engine mod's executable in place of the game's, and its image
/// written. The image is written next to where it goes and moved there once whole: a failed or cancelled install leaves the last one as it
/// was. Nothing the install reads is written: the player's disc is only read, the cache only by an unpack
/// </summary>
internal sealed class ModInstaller(ProjectManager? manager = null)
{
    private readonly ProjectManager _manager = manager ?? new ProjectManager();

    /// <summary>
    /// Writes a PS2 image of a folder, the composed project's own packer when none (tests give their own, PS2ImageMaker's native library
    /// is the ModManager's)
    /// </summary>
    internal Action<string, string>? MakePs2Image { get; init; }

    /// <summary>
    /// Runs the install on a thread of its own: the phases' steps go to the progress, a failure is a <see cref="ModInstallException"/> of its
    /// phase (logged like a build's failure), cancelling an <see cref="OperationCanceledException"/>
    /// </summary>
    public Task<ModInstallResult> RunAsync(ModInstallRequest request, IProgress<InstallProgress>? progress = null, CancellationToken cancel = default)
    {
        return Task.Run(() => Run(request, progress, cancel), CancellationToken.None);
    }

    private async Task<ModInstallResult> Run(ModInstallRequest request, IProgress<InstallProgress>? progress, CancellationToken cancel)
    {
        var elapsed = Stopwatch.StartNew();
        // Opening the composed project works from its folder, which is the cache's: the process goes on where it was
        var directory = Directory.GetCurrentDirectory();
        var phase = InstallPhase.Plan;
        CachedRelease? release = null;
        // Held until the stage is emptied: another install of the release stages into the same folder
        IDisposable? held = null;
        void Report(InstallPhase next, string step, double? fraction = null)
        {
            phase = next;
            progress?.Report(new InstallProgress(next, step, fraction));
        }

        try
        {
            Report(InstallPhase.Plan, "Checking the mods");
            var plan = request.Plan;
            if ((plan.WhyNotReady ?? ModInstallRequest.WhyNotOutput(request.Disc, request.Output)) is { } whyNot)
            {
                throw new ModInstallException(InstallPhase.Plan, whyNot);
            }

            var detected = plan.Disc!.Release;
            var record = new ReleaseRecord(detected.Platform.ToString(), detected.Id, detected.Name, detected.Executable, detected.ExecutableSha256, plan.Disc.Fingerprint!);
            var cache = new RetailCache(request.DataFolder);
            using var disc = DiscSource.Open(request.Disc);
            CheckFreeSpace(request, disc, cache, record);
            Log.WriteLine($"Installing {Mods(plan)} on {record.Name} into {request.Output}");

            Report(InstallPhase.Release, $"Preparing the game's files of {record.Name}");
            held = await cache.LockAsync(record, progress, cancel).ConfigureAwait(false);
            release = cache.Ensure(disc, record, _manager, progress, cancel);

            Report(InstallPhase.Mods, "Extracting the mods");
            var store = new ModStore(request.DataFolder);
            var manifests = plan.Mods.Select(mod => mod.Manifest).ToList();
            var mods = new List<LoadedMod>();
            foreach (var (mod, index) in plan.Mods.Select((mod, index) => (mod, index)))
            {
                cancel.ThrowIfCancellationRequested();
                Report(InstallPhase.Mods, $"Extracting {mod.Manifest.Name} {mod.Version}", (double)index / Math.Max(1, plan.Mods.Count));
                mods.Add(store.Extract(mod.Source, cancel));
            }

            // Before the mods' files are checked: they can be of the plugins' types
            if (plan.Plugins.Count > 0)
            {
                Report(InstallPhase.Plugins, "Loading the plugins the mods carry");
                LoadPlugins(plan, mods, request);
            }

            Report(InstallPhase.Mods, "Checking the mods' files");
            foreach (var (mod, loaded) in plan.Mods.Zip(mods))
            {
                ModStore.Check(loaded, ModLayers.DependencyPackages(mod.Manifest, manifests), mod.Source.Path);
            }

            Report(InstallPhase.Compose, "Putting the game's files and the mods together");
            var project = InstallProject.Open(_manager, release, mods);
            if (MakePs2Image != null)
            {
                project.MakePs2Image = MakePs2Image;
            }

            Report(InstallPhase.Checks, "Checking what the mods change");
            var conflicts = ModConflicts.Compute(project, new InlineProgress<double>(fraction => Report(InstallPhase.Checks, "Checking what the mods change", fraction)), cancel);
            if (conflicts.Blocks)
            {
                throw new ModInstallException(InstallPhase.Checks, $"The mods can't be installed together: {string.Join("; ", conflicts.Blocking)}") { Conflicts = conflicts };
            }

            foreach (var conflict in conflicts.Conflicts)
            {
                Log.WriteLine(conflict.Description, Log.LogType.Warning);
            }

            Report(InstallPhase.Build, "Building the game's files");
            var files = project.BuildFiles(release.Platform, cancel);

            Report(InstallPhase.Image, "Putting the disc together");
            if (release.Platform == GamePlatform.Xbox)
            {
                project.WriteXboxImage(release.DiscFolder, files, release.StageFolder, request.Output, cancel);
            }
            else
            {
                var replacements = EngineExecutable(plan, mods, release);
                project.WritePs2Image(release.DiscFolder, files, release.StageFolder, request.Output, replacements, cancel);
            }

            Report(InstallPhase.Done, $"Made {request.Output}", 1);
            Log.WriteLine($"Installed {Mods(plan)} on {record.Name} in {elapsed.Elapsed}: {request.Output}");
            return new ModInstallResult(request.Output, record, conflicts, elapsed.Elapsed);
        }
        catch (OperationCanceledException)
        {
            Log.WriteLine("Installing was cancelled, the image is as it was", Log.LogType.Warning);
            throw;
        }
        catch (Exception exception)
        {
            var title = $"Installing failed while {InstallProgress.NameOf(phase).ToLowerInvariant()}";
            foreach (var line in ProjectManager.BuildFailureLines(title, exception))
            {
                Log.WriteLine(line, Log.LogType.Error);
            }

            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            throw exception as ModInstallException ?? new ModInstallException(phase, ProjectManager.BuildFailureLines(title, exception)[0], exception);
        }
        finally
        {
            if (_manager.OpenedProject != null)
            {
                _manager.CloseProject();
            }

            if (release != null)
            {
                EmptyFolder(release.StageFolder);
            }

            held?.Dispose();
            if (Directory.Exists(directory))
            {
                Directory.SetCurrentDirectory(directory);
            }
        }
    }

    // The plugins the mods carry (the plan's: the newest version of each and the mod whose part is taken) loaded from the mods' extracted
    // folders through the ModManager's plugins folder (copied, checked and loaded from there, CarriedParts), each once the player allowed it:
    // one not allowed or that doesn't load refuses the install. A copy of a plugin loaded by an earlier install stays (one a process)
    private static void LoadPlugins(InstallPlan plan, IReadOnlyList<LoadedMod> mods, ModInstallRequest request)
    {
        var catalog = PluginsOf(request.DataFolder);
        foreach (var plugin in plan.Plugins)
        {
            var carriedBy = plugin.CarriedBy.Select(id => plan.Find(id)?.Manifest.Name ?? id).ToList();
            var names = string.Join(" and ", carriedBy);
            if (request.Consents?.IsAllowed(CarriedParts.ConsentOf(plugin.Part, carriedBy)) != true)
            {
                throw new ModInstallException(InstallPhase.Plugins, $"The plugin {plugin.Id} {plugin.Version} that {names} {(carriedBy.Count > 1 ? "carry" : "carries")} isn't allowed to run");
            }

            var entry = CarriedParts.Prepare(catalog, mods.Single(mod => mod.Id == plugin.Carrier).Root, plugin.Part, carriedBy);
            if (entry.State != PluginState.Loaded)
            {
                throw new ModInstallException(InstallPhase.Plugins, $"The plugin {plugin.Id} {plugin.Version} that {names} {(carriedBy.Count > 1 ? "carry" : "carries")} didn't load: {entry.Reason}");
            }
        }
    }

    // The plugins the ModManager loads, mods' parts alone: their copies and data in the data folder's plugins folder
    internal static PluginCatalog PluginsOf(string dataFolder) => new(Path.Combine(dataFolder, PluginsFolder), [], PluginApiRange.Current, checksEditors: false);

    internal const string PluginsFolder = "plugins";

    private static string Mods(InstallPlan plan)
    {
        return plan.Mods.Count == 0 ? "no mods" : string.Join(", ", plan.Mods.Select(mod => $"{mod.Manifest.Name} {mod.Version}"));
    }

    // The image needs about the disc's room where it goes, a new cache about twice it more
    private static void CheckFreeSpace(ModInstallRequest request, IDiscSource disc, RetailCache cache, ReleaseRecord record)
    {
        var discBytes = disc.Files.Sum(file => file.Length);
        var needs = new List<(string Folder, long Bytes)> { (Path.GetDirectoryName(Path.GetFullPath(request.Output))!, discBytes) };
        if (!Directory.Exists(Path.Combine(cache.FolderOf(record), "retail")))
        {
            needs.Add((Path.GetFullPath(request.DataFolder), discBytes * 2));
        }

        foreach (var group in needs.GroupBy(need => RootOf(need.Folder), StringComparer.Ordinal))
        {
            if (group.Key == null)
            {
                continue;
            }

            var needed = group.Sum(need => need.Bytes);
            long free;
            try
            {
                free = new DriveInfo(group.Key).AvailableFreeSpace;
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
            {
                continue;
            }

            if (free < needed)
            {
                throw new ModInstallException(InstallPhase.Plan, $"Installing needs about {needed / (1 << 20)} MB free on {group.Key}, it has {free / (1 << 20)} MB");
            }
        }
    }

    // The drive a folder is on, as DriveInfo takes it: its mount point on Linux, which a path's root isn't
    private static string? RootOf(string folder)
    {
        var path = folder;
        try
        {
            var drives = DriveInfo.GetDrives().Select(drive => drive.RootDirectory.FullName).Where(root => path.StartsWith(root, StringComparison.Ordinal))
                .OrderByDescending(root => root.Length).ToList();
            return drives.FirstOrDefault() ?? Path.GetPathRoot(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Path.GetPathRoot(path);
        }
    }

    // The engine mod's executable in place of the disc's (the last of the chain's patch applied to the game's, EngineInstall): the mod's files
    // checked against its section first and the patched executable after, written into the install's build folder: none without an engine mod
    private static IReadOnlyDictionary<string, string>? EngineExecutable(InstallPlan plan, IReadOnlyList<LoadedMod> mods, CachedRelease release)
    {
        if (plan.Engine.Mod is not { Engine: { } engine } mod)
        {
            return null;
        }

        var folder = mods.Single(loaded => loaded.Id == mod.Id).Root;
        var problems = EngineInstall.Verify(mod.Name, engine, entry => File.Exists(EngineMods.FileOf(folder, entry)) ? File.OpenRead(EngineMods.FileOf(folder, entry)) : null);
        if (problems.Count > 0)
        {
            throw new ModInstallException(InstallPhase.Image, string.Join("; ", problems));
        }

        var retail = File.ReadAllBytes(DiscStaging.PathFor(release.DiscFolder, engine.RetailExecutable.Name));
        byte[] built;
        try
        {
            using var patch = File.OpenRead(EngineMods.FileOf(folder, engine.BinaryPatch.File));
            built = EngineInstall.BuildExecutable(mod.Name, engine, patch, retail);
        }
        catch (InvalidDataException exception)
        {
            throw new ModInstallException(InstallPhase.Image, exception.Message, exception);
        }

        // In the build folder: a folder named engine is a project's engine sources
        var executable = Path.Combine(release.InstallFolder, "build", "engine", engine.RetailExecutable.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllBytes(executable, built);
        Log.WriteLine($"{mod.Name}'s engine: {engine.RetailExecutable.Name} patched");
        return new Dictionary<string, string> { [engine.RetailExecutable.Name] = executable };
    }

    private static void EmptyFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                ToolFolders.DeleteTree(folder);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{folder} couldn't be emptied: {exception.Message}", Log.LogType.Warning);
        }
    }
}
