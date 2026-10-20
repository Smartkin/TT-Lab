using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project.Prefabs;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project;

/// <summary>
/// Switching a project's legacy mode (<see cref="IProject.LegacyMode"/>). On, the project's file says so and the project is opened again in
/// it. Off, what the project wrote of the game's packages in place (<see cref="LegacyWrites"/>, and the files that aren't what unpacking wrote
/// any more, <see cref="RetailManifest"/>) becomes the project's overrides of the game's assets, or goes, and the packages it was written in
/// are unpacked again from the game's files
/// </summary>
/// <remarks>
/// Switching off closes the project and unpacks the packages into the build folder, opens the project again to work out each asset it
/// changed (what it wrote in place and the assets of the files that aren't what unpacking wrote for it, by its own record) against the fresh
/// unpack, the project's overrides of them included, then closes it to write the overrides and put the fresh packages in place of the
/// written ones, and opens it again. What was made in the game's packages becomes the project's, under the game's package's name like what
/// it adds to the game's chunks (<see cref="IAsset.Extends"/>), its links following. A failure leaves the project's files as they were, the
/// fresh unpack deleted
/// </remarks>
public static class LegacyConversion
{
    internal const string FreshFolder = "fresh-retail";
    private const string BackupFolder = "legacy-backup";

    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>
    /// Unpacks the game's packages of the versions into the folder (the project's folder, the versions, where to, its steps), false when the
    /// game's files weren't given: the manager's unpack of the project's game files by default, tests give their own
    /// </summary>
    internal static Func<ProjectManager, string, IReadOnlyCollection<GamePlatform>, string, IProgress<string>, CancellationToken, Task<bool>> Unpack { get; set; } =
        UnpackFreshAsync;

    /// <summary>
    /// Told before each step of putting the overrides and the fresh packages in place (written, swapped, finished): tests fail one
    /// </summary>
    internal static Action<string>? Step { get; set; }

    /// <summary>
    /// What the project changed of the game's packages: the packages, the versions of the game they're of and how many of the game's assets
    /// it changed (none when only their files differ)
    /// </summary>
    public sealed record Changes(IReadOnlyList<string> Packages, IReadOnlyList<GamePlatform> Versions, int Assets)
    {
        public bool IsEmpty => Packages.Count == 0;
    }

    /// <summary>
    /// Turns legacy mode on: the project is closed (its editors asked about their unsaved changes) and opened again writing the game's
    /// packages in place. False when it isn't
    /// </summary>
    public static async Task<bool> TurnOnAsync(ProjectManager manager, CancellationToken cancel = default)
    {
        if (manager.OpenedProject is not { LegacyMode: false })
        {
            return false;
        }

        return await manager.CloseAndReopenAsync("Legacy mode", (folder, _, _) =>
        {
            SetLegacyMode(ProjectFileOf(folder), true);
            return Task.CompletedTask;
        }, cancel);
    }

    /// <summary>
    /// Turns legacy mode off: the editors close first (asked about their unsaved changes), then what the project wrote of the game's packages
    /// in place becomes its overrides of them or goes, as the host's question is answered, and the packages written in are the game's again.
    /// False when legacy mode stays on (cancelled, the game's files not given, what can't become the project's, a failure, which the host is
    /// told of)
    /// </summary>
    public static async Task<bool> TurnOffAsync(ProjectManager manager, CancellationToken cancel = default)
    {
        if (manager.OpenedProject is not Project { LegacyMode: true } project)
        {
            return false;
        }

        // The editors close first, asked about their unsaved changes: what they save still writes the game's files in place, and what the
        // project changed of them is looked at after it
        if (!await manager.CloseEditorsAsync())
        {
            return false;
        }

        LegacyWrites.Flush();
        Changes changes;
        using (var looking = manager.ShowProgress("Legacy mode"))
        {
            looking.Report("Looking at what the project changed of the game's packages");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, looking.CancellationToken);
            changes = await ChangesOfAsync(project, linked.Token);
        }

        if (changes.IsEmpty)
        {
            return await manager.CloseAndReopenAsync("Legacy mode", (folder, _, _) =>
            {
                File.Delete(Path.Combine(folder, LegacyWrites.FileName));
                LegacyWrites.Forget(folder);
                SetLegacyMode(ProjectFileOf(folder), false);
                return Task.CompletedTask;
            }, cancel);
        }

        var answer = await manager.AskToSwitchLegacyModeOff(changes.Assets);
        if (answer == LegacySwitchOff.Cancel)
        {
            return false;
        }

        var discard = answer == LegacySwitchOff.Discard;
        using var progress = manager.ShowProgress(discard ? "Discarding what legacy mode wrote" : "Making what legacy mode wrote the project's overrides");
        var fresh = Path.Combine(project.ProjectPath, "build", FreshFolder);
        try
        {
            var unpacked = false;
            if (!await manager.CloseAndReopenAsync(progress, async (folder, steps, token) =>
                {
                    DeleteFolder(fresh);
                    unpacked = await Unpack(manager, folder, changes.Versions, fresh, steps, token);
                }, cancel) || !unpacked || manager.OpenedProject is not Project reopened)
            {
                DeleteFolder(fresh);
                return false;
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, progress.CancellationToken);
            var steps = new Progress<string>(step => progress.Report(step));
            var plan = discard ? new Plan(changes.Packages) : await Task.Run(() => PlanAsync(reopened, fresh, changes, steps, linked.Token), linked.Token);
            if (plan.Refusal != null)
            {
                DeleteFolder(fresh);
                manager.Tell("Legacy mode stays on", plan.Refusal);
                return false;
            }

            if (!await manager.CloseAndReopenAsync(progress, (folder, folderSteps, _) =>
                {
                    Apply(folder, fresh, plan, folderSteps);
                    return Task.CompletedTask;
                }, CancellationToken.None))
            {
                DeleteFolder(fresh);
                return false;
            }

            Log.WriteLine(discard
                ? $"Legacy mode is off, {string.Join(", ", changes.Packages)} are the game's again"
                : $"Legacy mode is off: {plan.Overrides} of the game's assets are the project's overrides of them and {plan.Strays} made in the game's packages are the " +
                  $"project's, {string.Join(", ", changes.Packages)} are the game's again");
            return true;
        }
        catch (OperationCanceledException)
        {
            DeleteFolder(fresh);
            Log.WriteLine("Switching legacy mode off was cancelled, the project's files are as they were", Log.LogType.Warning);
            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            DeleteFolder(fresh);
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            manager.Tell("Legacy mode stays on", $"Switching legacy mode off failed, the project's files are as they were: {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// What the project changed of the game's packages: their assets it wrote in place and the files that aren't what unpacking wrote, a
    /// package without a record of that counted as changed (it can't be told)
    /// </summary>
    public static async Task<Changes> ChangesOfAsync(IProject project, CancellationToken cancel = default)
    {
        var written = LegacyWrites.Of(project).Where(RetailPackages.IsRetail).ToList();
        var packages = written.Select(uri => uri.GetPackageName()).ToHashSet(StringComparer.Ordinal);
        var assets = written.Select(uri => uri.ToString()).ToHashSet(StringComparer.Ordinal);
        foreach (var package in RetailPackages.Names)
        {
            if (!Directory.Exists(PackageFolder(project.ProjectPath, package)))
            {
                continue;
            }

            var differences = await RetailManifest.VerifyAsync(project, package, null, cancel);
            if (differences.IsUnchanged)
            {
                continue;
            }

            packages.Add(package);
            assets.UnionWith(AssetsOfFiles(project, package, differences.Changed.Concat(differences.Extra)).Select(asset => asset.URI.ToString()));
        }

        var ordered = RetailPackages.Names.Where(packages.Contains).ToList();
        return new Changes(ordered, ordered.Select(PlatformOf).Distinct().ToList(), assets.Count);
    }

    // What putting the overrides and the fresh packages in place writes, once the project is closed
    private sealed class Plan(IReadOnlyList<string> packages)
    {
        public IReadOnlyList<string> Packages { get; } = packages;
        public List<(string Path, string Text)> Files { get; } = [];
        public List<(string From, string To)> Copies { get; } = [];
        public HashSet<string> Deleted { get; } = new(AssetFileStamps.PathComparer);
        public List<string> Remapped { get; } = [];
        public Dictionary<string, string> Map { get; } = new(StringComparer.Ordinal);
        public int Overrides { get; set; }
        public int Strays { get; set; }
        public string? Refusal { get; set; }
    }

    // The project open again in legacy mode: every changed asset of the game's packages against its fresh unpack
    private static async Task<Plan> PlanAsync(Project project, string fresh, Changes changes, IProgress<string> steps, CancellationToken cancel)
    {
        var plan = new Plan(changes.Packages);
        var store = project.Overrides;
        var layer = store.Layers.Last(each => each.IsWritable);
        var assets = project.AssetManager;
        var collected = LegacyWrites.Of(project).Where(assets.DoesAssetExist).Select(assets.GetAsset)
            .Where(asset => changes.Packages.Contains(asset.Package.GetPackageName())).ToHashSet();
        // By package, the files unpacking didn't write for the project: none without its record of what it wrote
        var notUnpacked = new Dictionary<string, HashSet<string>?>(StringComparer.Ordinal);
        foreach (var package in changes.Packages)
        {
            steps.Report($"Looking at what the project changed of {package}");
            // What the project changed is what isn't what unpacking wrote for it: an unpack of another TT Lab writes some of what the project
            // didn't change otherwise. Without the record, what isn't the fresh unpack's is all that tells
            var differences = await RetailManifest.VerifyAsync(project, package, null, cancel);
            notUnpacked[package] = differences.HasManifest ? differences.Extra.ToHashSet(StringComparer.Ordinal) : null;
            if (!differences.HasManifest)
            {
                Log.WriteLine($"{package} has no record of what unpacking wrote for the project, everything a fresh unpack of the game writes otherwise is taken for the " +
                              "project's change", Log.LogType.Warning);
                differences = await RetailManifest.VerifyAsync(PackageFolder(project.ProjectPath, package), Path.Combine(fresh, "assets", package, RetailManifest.FileName), null, cancel);
            }

            collected.UnionWith(AssetsOfFiles(project, package, differences.Changed.Concat(differences.Extra)));
        }

        var overrides = new List<(string Path, OverrideFile File)>();
        var strays = new List<SerializableAsset>();
        var gone = new List<SerializableAsset>();
        steps.Report("Working out the project's overrides");
        foreach (var asset in collected.OfType<SerializableAsset>().Where(asset => !asset.IsInternal).OrderBy(asset => asset.URI.ToString(), StringComparer.Ordinal))
        {
            cancel.ThrowIfCancellationRequested();
            var freshMetadata = FreshPathOf(project, fresh, MetadataPathOf(asset));
            if (!File.Exists(freshMetadata))
            {
                var package = asset.Package.GetPackageName();
                var made = notUnpacked[package];
                (made == null || made.Contains(InPackage(PackageFolder(project.ProjectPath, package), MetadataPathOf(asset))) ? strays : gone).Add(asset);
                continue;
            }

            if (OverrideOf(project, store, layer, asset, freshMetadata, fresh, plan) is { } written)
            {
                overrides.Add(written);
            }
        }

        // A chunk or package made in the game's packages can't be the project's addition to them
        var refused = strays.Where(stray => stray is LevelChunk or Package).Select(stray => stray.Alias).ToList();
        if (refused.Count > 0)
        {
            plan.Refusal = $"{Named(refused)} {(refused.Count == 1 ? "was" : "were")} made in the game's packages in legacy mode, and only your own packages have chunks and " +
                           "packages: move them into one of your packages first, or discard what legacy mode wrote";
            return plan;
        }

        // Unpacked for the project under a name or in a place a fresh unpack doesn't give it (an earlier TT Lab's unpack, another disc): one of
        // the game's assets, which can't be an addition of the project's next to the fresh one
        if (gone.Count > 0)
        {
            var one = gone.Count == 1;
            plan.Refusal = $"{Named(gone.Select(asset => asset.Alias).ToList())} {(one ? "was" : "were")} unpacked for the project under {(one ? "a name" : "names")} a fresh " +
                           $"unpack of the game doesn't give, so what legacy mode wrote of {(one ? "it" : "them")} can't become the project's overrides: move " +
                           $"{(one ? "it" : "them")} into one of your packages first, or discard what legacy mode wrote";
            return plan;
        }

        var moved = new List<(SerializableAsset Stray, SerializableAsset Moved)>();
        var clashing = new List<string>();
        foreach (var stray in strays)
        {
            var copy = (SerializableAsset)AssetFiles.ReadMetadata(MetadataPathOf(stray), stray.GetType(), store, []);
            copy.Package = project.BasePackage.URI;
            copy.Extends = stray.Package;
            copy.RegenerateUri();
            if (assets.DoesAssetExist(copy.URI) || File.Exists(Path.Combine(copy.FullPath, $"{copy.Name}.json")))
            {
                clashing.Add(stray.Alias);
            }

            plan.Map[stray.URI.ToString()] = copy.URI.ToString();
            moved.Add((stray, copy));
        }

        // Its files would be written over what the project added there already
        if (clashing.Count > 0)
        {
            plan.Refusal = $"{Named(clashing)} made in the game's packages in legacy mode would take the place of what the project added under the same name: " +
                           "rename them first, or discard what legacy mode wrote";
            return plan;
        }

        foreach (var (path, file) in overrides)
        {
            plan.Files.Add((path, Remapped(file.ToText(), plan.Map)));
        }

        foreach (var (stray, copy) in moved)
        {
            plan.Files.Add((Path.Combine(copy.FullPath, $"{copy.Name}.json"), Remapped(JsonConvert.SerializeObject(copy, Formatting.Indented), plan.Map)));
            var data = Path.Combine(project.ProjectPath, stray.RetailDataLoadPath);
            if (File.Exists(data))
            {
                plan.Copies.Add((data, Path.Combine(copy.FullPath, copy.Data)));
            }
        }

        plan.Overrides = overrides.Count;
        plan.Strays = moved.Count;
        if (plan.Map.Count > 0)
        {
            steps.Report("Looking for what links to what was made in the game's packages");
            plan.Remapped.AddRange(LinkingFiles(project, plan.Map).Where(path => !plan.Deleted.Contains(Path.GetFullPath(path))));
        }

        return plan;
    }

    // The project's override of the game's asset: what it is now, the override the project has of it included, against the fresh unpack's,
    // a data file in place of the fresh one's when the data isn't JSON and its bytes differ (the override's own, else a copy of the one
    // written in place). The project's override, or its data file, goes when the asset doesn't need it against the fresh unpack
    private static (string Path, OverrideFile File)? OverrideOf(Project project, OverrideStore store, OverrideLayer layer, SerializableAsset asset, string freshMetadata,
        string fresh, Plan plan)
    {
        var own = store.ProjectOverrideOf(asset);
        var dataType = AssetFiles.DataTypeOf(asset);
        var isJson = dataType != null && AssetOverrides.CanOverrideData(dataType);
        var inPlace = Path.Combine(project.ProjectPath, asset.RetailDataLoadPath);
        // The data the project has: the override's data file takes the place of the one in the game's package
        var current = own?.ReplacementPath ?? inPlace;
        var freshData = FreshPathOf(project, fresh, inPlace);
        var below = AssetFiles.ReadMetadata(freshMetadata, asset.GetType(), store, []);
        AbstractAssetData? belowData = null;
        AbstractAssetData? data = null;
        if (isJson && File.Exists(current) && File.Exists(freshData))
        {
            belowData = (AbstractAssetData)Activator.CreateInstance(dataType!, below)!;
            belowData.ReadLayered(freshData, store, [], null);
            data = ((IAsset)asset).GetData<AbstractAssetData>();
        }

        var delta = LayerDiff.Of(OverrideDocuments.Package(below, belowData), OverrideDocuments.Package(asset, data), ListRules.For(asset, data));
        belowData?.Dispose();
        var path = own?.FilePath ?? OverrideStore.PathOf(layer, asset.URI);
        OverrideReplacement? replacement = null;
        // The data the override's data file has is all the fresh unpack's or all in the values, else it stays
        var replacementNeeded = true;
        if (!isJson && File.Exists(current) && File.Exists(freshData))
        {
            if (own is { ReplacementPath: not null, Override.Data: { } replaced } && File.Exists(inPlace) && FileListing.Sha256OfFile(inPlace) != replaced.BaseSha256)
            {
                Log.WriteLine($"{asset.Alias}'s data file was written in place in legacy mode while the project's override of it has a data file of its own, which " +
                              "stays its data", Log.LogType.Warning);
            }

            var belowHash = FileListing.Sha256OfFile(freshData);
            replacementNeeded = FileListing.Sha256OfFile(current) != belowHash;
            if (replacementNeeded)
            {
                var target = own?.ReplacementPath ?? Path.Combine(Path.GetDirectoryName(path)!, asset.Data);
                if (!AssetFileStamps.PathComparer.Equals(Path.GetFullPath(current), Path.GetFullPath(target)))
                {
                    plan.Copies.Add((current, target));
                }

                replacement = new OverrideReplacement(Path.GetFileName(target), belowHash);
            }
        }
        else if (data != null)
        {
            replacementNeeded = false;
        }

        if (own is { ReplacementPath: not null } && replacement == null)
        {
            if (replacementNeeded)
            {
                replacement = own.Override.Data;
            }
            else
            {
                plan.Deleted.Add(Path.GetFullPath(own.ReplacementPath));
            }
        }

        var file = new OverrideFile { Asset = asset.URI, Type = TypeKeys.KeyOf(asset.GetType()), Delta = delta, Data = replacement };
        if (!file.IsEmpty)
        {
            return (path, file);
        }

        if (own != null)
        {
            plan.Deleted.Add(Path.GetFullPath(own.FilePath));
        }

        return null;
    }

    // The project's files that link to what moves (by the URIs the map has): its own packages' assets, overrides and model files, and its
    // prefabs
    private static IEnumerable<string> LinkingFiles(Project project, IReadOnlyDictionary<string, string> map)
    {
        var folders = Directory.EnumerateDirectories(Path.Combine(project.ProjectPath, "assets"))
            .Where(folder => !RetailPackages.Names.Contains(Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase))
            .Append(Path.Combine(project.ProjectPath, PrefabLibrary.FolderName)).Where(Directory.Exists);
        foreach (var file in folders.SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)).Order(StringComparer.Ordinal))
        {
            var extension = Path.GetExtension(file);
            IEnumerable<string> links;
            if (AssetLinks.IsModelFile(file))
            {
                links = AssetLinks.UrisInModelFile(file);
            }
            else if (AssetLinks.IsJsonFile(file) || extension.Equals(OverrideFile.Extension, StringComparison.OrdinalIgnoreCase))
            {
                links = AssetLinks.UrisIn(AssetLinks.ReadText(file).Text);
            }
            else
            {
                continue;
            }

            if (links.Any(map.ContainsKey))
            {
                yield return file;
            }
        }
    }

    // The project closed: the overrides and what was made in the game's packages written, the fresh packages put in place of the written
    // ones, the project out of legacy mode. Undone when anything fails, the fresh unpack deleted either way
    private static void Apply(string folder, string fresh, Plan plan, IProgress<string> steps)
    {
        var journal = new Journal();
        var backup = Path.Combine(folder, "build", $"{BackupFolder}-{DateTime.Now:yyyyMMdd-HHmmss}");
        try
        {
            steps.Report("Writing the project's overrides");
            foreach (var (from, to) in plan.Copies)
            {
                journal.Copy(from, to, plan.Map);
            }

            foreach (var (path, text) in plan.Files)
            {
                journal.Write(path, text);
            }

            foreach (var path in plan.Deleted)
            {
                journal.Delete(path);
            }

            foreach (var path in plan.Remapped)
            {
                journal.Remap(path, plan.Map);
            }

            Step?.Invoke("written");
            steps.Report("Putting the game's packages back");
            foreach (var package in plan.Packages)
            {
                var current = PackageFolder(folder, package);
                if (Directory.Exists(current))
                {
                    journal.MoveDirectory(current, Path.Combine(backup, package));
                }

                journal.MoveDirectory(Path.Combine(fresh, "assets", package), current);
            }

            Step?.Invoke("swapped");
            var legacy = Path.Combine(folder, LegacyWrites.FileName);
            if (File.Exists(legacy))
            {
                journal.Delete(legacy);
            }

            var projectFile = ProjectFileOf(folder);
            journal.Remember(projectFile);
            SetLegacyMode(projectFile, false);
            Step?.Invoke("finished");
        }
        catch
        {
            // What couldn't be moved back stays in the backup for the user, the log says what
            journal.Undo();
            throw;
        }
        finally
        {
            DeleteFolder(fresh);
        }

        LegacyWrites.Forget(folder);
        DeleteFolder(backup);
    }

    // What putting things in place wrote, made, moved and deleted, put back when it fails
    private sealed class Journal
    {
        private readonly List<string> _created = [];
        private readonly Dictionary<string, byte[]> _before = new(AssetFileStamps.PathComparer);
        private readonly List<(string From, string To)> _moves = [];
        private readonly List<string> _directories = [];

        // The file as it is, put back when it's undone
        public void Remember(string path)
        {
            if (!_before.ContainsKey(path) && !_created.Contains(path, AssetFileStamps.PathComparer) && File.Exists(path))
            {
                _before[path] = File.ReadAllBytes(path);
            }
        }

        public void Write(string path, string text)
        {
            Prepare(path);
            File.WriteAllText(path, text, Utf8);
        }

        // A copy with the URIs the map has, as it is when it's no JSON or model file
        public void Copy(string from, string to, IReadOnlyDictionary<string, string> map)
        {
            Prepare(to);
            File.Delete(to);
            if (map.Count > 0 && AssetLinks.IsModelFile(from))
            {
                AssetLinks.RemapModelFile(from, map, to);
            }
            else if (map.Count > 0 && AssetLinks.IsJsonFile(from))
            {
                AssetLinks.RemapJsonFile(from, map, to);
            }
            else
            {
                File.Copy(from, to);
            }
        }

        public void Remap(string path, IReadOnlyDictionary<string, string> map)
        {
            Remember(path);
            if (AssetLinks.IsModelFile(path))
            {
                AssetLinks.RemapModelFile(path, map);
            }
            else
            {
                AssetLinks.RemapJsonFile(path, map);
            }
        }

        public void Delete(string path)
        {
            Remember(path);
            File.Delete(path);
        }

        public void MoveDirectory(string from, string to)
        {
            CreateDirectory(Path.GetDirectoryName(to)!);
            Directory.Move(from, to);
            _moves.Add((from, to));
        }

        private void Prepare(string path)
        {
            CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
            {
                Remember(path);
            }
            else if (!_created.Contains(path, AssetFileStamps.PathComparer))
            {
                _created.Add(path);
            }
        }

        private void CreateDirectory(string path)
        {
            var missing = new Stack<string>();
            for (var directory = path; !string.IsNullOrEmpty(directory) && !Directory.Exists(directory); directory = Path.GetDirectoryName(directory))
            {
                missing.Push(directory);
            }

            while (missing.Count > 0)
            {
                var directory = missing.Pop();
                Directory.CreateDirectory(directory);
                _directories.Add(directory);
            }
        }

        public void Undo()
        {
            foreach (var (from, to) in Enumerable.Reverse(_moves))
            {
                Try(() => Directory.Move(to, from), to);
            }

            foreach (var path in Enumerable.Reverse(_created))
            {
                Try(() => File.Delete(path), path);
            }

            foreach (var (path, bytes) in _before)
            {
                Try(() => File.WriteAllBytes(path, bytes), path);
            }

            foreach (var directory in Enumerable.Reverse(_directories))
            {
                Try(() =>
                {
                    if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                    }
                }, directory);
            }
        }

        private static void Try(Action undo, string path)
        {
            try
            {
                undo();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"Couldn't put {path} back: {exception.Message}", Log.LogType.Error);
            }
        }
    }

    // The game's files of the project unpacked into the folder: the project's own disc folders, asked for where they aren't
    private static async Task<bool> UnpackFreshAsync(ProjectManager manager, string projectFolder, IReadOnlyCollection<GamePlatform> versions, string destination,
        IProgress<string> steps, CancellationToken cancel)
    {
        var stored = Project.ReadProjectFile(ProjectFileOf(projectFolder));
        var folders = new Dictionary<GamePlatform, string>();
        foreach (var version in versions)
        {
            var path = version == GamePlatform.Xbox ? stored.DiscContentPathXbox : stored.DiscContentPathPS2;
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
            {
                folders[version] = path;
            }
        }

        if (folders.Count < versions.Count)
        {
            var check = new RetailAssets.Check(stored.Name, new[] { GamePlatform.PS2, GamePlatform.Xbox }
                .Select(version => new RetailAssets.Version(version, versions.Contains(version), versions.Contains(version))).ToList(), null);
            var answer = await manager.AskForRetailDiscs(new RetailDiscsRequest(check, folders));
            if (answer == null)
            {
                Log.WriteLine("Legacy mode stays on: the game's files to unpack the game's packages from again weren't given", Log.LogType.Warning);
                return false;
            }

            folders = answer.Where(pair => versions.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        manager.UnpackRetail(new RetailUnpack { Destination = destination, Versions = versions, DiscFolders = folders }, steps, cancel);
        return true;
    }

    // The JSON with the URIs the map has
    private static string Remapped(string json, IReadOnlyDictionary<string, string> map) => map.Count == 0 ? json : AssetLinks.Remap(json, map, AssetLinks.QuoteNewtonsoft) ?? json;

    // The assets of the package whose metadata or data files are the files (by their paths in the package's folder, '/' between)
    private static IEnumerable<IAsset> AssetsOfFiles(IProject project, string package, IEnumerable<string> files)
    {
        var wanted = files.ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0)
        {
            yield break;
        }

        var folder = PackageFolder(project.ProjectPath, package);
        foreach (var asset in project.AssetManager.GetAssets().OfType<SerializableAsset>())
        {
            if (asset.IsInternal || asset.Package.GetPackageName() != package)
            {
                continue;
            }

            if (wanted.Contains(InPackage(folder, MetadataPathOf(asset))) || wanted.Contains(InPackage(folder, Path.Combine(project.ProjectPath, asset.RetailDataLoadPath))))
            {
                yield return asset;
            }
        }
    }

    private static string InPackage(string folder, string path) => Path.GetRelativePath(folder, path).Replace(Path.DirectorySeparatorChar, '/');

    private static string MetadataPathOf(SerializableAsset asset) => Path.Combine(asset.FullPath, $"{asset.Name}.json");

    private static string FreshPathOf(IProject project, string fresh, string path) => Path.Combine(fresh, Path.GetRelativePath(project.ProjectPath, path));

    private static string PackageFolder(string projectFolder, string package) => Path.Combine(projectFolder, "assets", package);

    private static GamePlatform PlatformOf(string package)
    {
        return RetailPackages.NameOf(GamePlatform.Xbox, true) == package || RetailPackages.NameOf(GamePlatform.Xbox, false) == package ? GamePlatform.Xbox : GamePlatform.PS2;
    }

    // The project's file in its folder, the one opening it takes
    private static string ProjectFileOf(string folder) => Directory.GetFiles(folder, "*.tson")[0];

    private static void SetLegacyMode(string projectFile, bool legacy)
    {
        var stored = Project.ReadProjectFile(projectFile);
        stored.LegacyMode = legacy;
        stored.WriteProjectFile();
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"Couldn't delete {folder}: {exception.Message}", Log.LogType.Warning);
        }
    }

    private static string Named(IReadOnlyList<string> names)
    {
        const int shown = 5;
        var named = string.Join(", ", names.Take(shown));
        return names.Count > shown ? $"{named} and {names.Count - shown} more" : named;
    }
}
