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
using TT_Lab.Tools.Install;

namespace TT_Lab.Mods.Install;

/// <summary>
/// What the player installs: the plan of the mods (<see cref="InstallPlan"/>, resolved on the disc), the disc (an image or a folder of its
/// files), what's made of them (the disc's image unless another target is given) and where it goes, the target's to say what that is (the
/// image to write), and the ModManager's data folder, where the release's cache and the extracted mods are kept
/// </summary>
internal sealed class ModInstallRequest
{
    public required InstallPlan Plan { get; init; }

    public required string Disc { get; init; }

    public InstallTarget Target { get; init; } = new ImageTarget();

    public required string Output { get; init; }

    public required string DataFolder { get; init; }

    /// <summary>
    /// What the player allowed of the plugins the mods carry: a plugin of the plan (the newest version any of its mods carries) runs only
    /// when it's allowed, none allowing none
    /// </summary>
    public PluginConsentStore? Consents { get; init; }

    /// <summary>
    /// Why a file an install makes can't be written where it's asked for, none when it can: over the game's disc it's made of or into the
    /// folder of its files (nothing an install reads is written)
    /// </summary>
    /// <param name="disc">The disc, an image or a folder of its files</param>
    /// <param name="output">The file</param>
    /// <param name="what">What it is, the way the reason starts with it</param>
    public static string? WhyNotOutput(string disc, string output, string what = "The image")
    {
        if (string.IsNullOrWhiteSpace(disc) || string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var file = Path.GetFullPath(output);
        var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(disc));
        if (string.Equals(file, source, comparison))
        {
            return $"{what} can't be written over the game's disc it's made of";
        }

        return Directory.Exists(source) && file.StartsWith(source + Path.DirectorySeparatorChar, comparison)
            ? $"{what} can't be written into the folder of the game's files it's made of"
            : null;
    }
}

/// <summary>
/// What an install made: the file (the image), the release it's made of, what the mods do to each other and how long it took
/// </summary>
internal sealed record ModInstallResult(string Output, ReleaseRecord Release, ModConflictReport Conflicts, TimeSpan Elapsed)
{
    /// <summary>
    /// What the target left out of the mods, a line each for the player
    /// </summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];
}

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
/// Installs mods on the player's disc (the mods design's 4.5): the plan checked, the release's cache made once (the disc's files and the
/// game's packages unpacked of them, <see cref="RetailCache"/>), the mods extracted once (<see cref="ModStore"/>), all of them put together
/// into a project (<see cref="InstallProject"/>), what keeps them from being installed together refused and the rest of what they do to each
/// other listed (<see cref="ModConflicts"/>), and what the request's target makes of it (<see cref="InstallTarget"/>, a new image of the disc
/// unless another is given). A failed or cancelled install leaves what the last one made as it was. Nothing the install reads is written: the
/// player's disc is only read, the cache only by an unpack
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
            var target = request.Target;
            if ((plan.WhyNotReady ?? target.WhyNotOutput(plan, request.Disc, request.Output)) is { } whyNot)
            {
                throw new ModInstallException(InstallPhase.Plan, whyNot);
            }

            // Before the composed project moves the current directory
            var output = Path.GetFullPath(request.Output);
            var detected = plan.Disc!.Release;
            var record = new ReleaseRecord(detected.Platform.ToString(), detected.Id, detected.Name, detected.Executable, detected.ExecutableSha256, plan.Disc.Fingerprint!);
            var cache = new RetailCache(request.DataFolder);
            using var disc = DiscSource.Open(request.Disc);
            CheckFreeSpace(request, disc, cache, record);
            Log.WriteLine($"Installing {Mods(plan)} on {record.Name} into {output}");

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

            var made = target.Make(new InstallRun(project, release, plan, mods, output, new InlineProgress<InstallProgress>(step => Report(step.Phase, step.Step, step.Fraction)), cancel));
            foreach (var line in made.LeftOut)
            {
                Log.WriteLine($"Left out: {line}", Log.LogType.Warning);
            }

            Report(InstallPhase.Done, $"Made {made.File}", 1);
            Log.WriteLine($"Installed {Mods(plan)} on {record.Name} in {elapsed.Elapsed}: {made.File}");
            return new ModInstallResult(made.File, record, conflicts, elapsed.Elapsed) { LeftOut = made.LeftOut };
        }
        catch (OperationCanceledException)
        {
            Log.WriteLine($"Installing was cancelled, {request.Target.Name} is as it was", Log.LogType.Warning);
            throw;
        }
        catch (Exception exception)
        {
            var doing = InstallProgress.NameOf(phase);
            var title = $"Installing failed while {char.ToLowerInvariant(doing[0])}{doing[1..]}";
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

    // What the target needs, and about twice the disc's room for a new cache
    private static void CheckFreeSpace(ModInstallRequest request, IDiscSource disc, RetailCache cache, ReleaseRecord record)
    {
        var discBytes = disc.Files.Sum(file => file.Length);
        var needs = request.Target.RoomNeeded(request, discBytes).ToList();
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
