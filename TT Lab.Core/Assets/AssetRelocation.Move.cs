using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Links;

using Path = System.IO.Path;

namespace TT_Lab.Assets;

internal static partial class AssetRelocation
{
    // A folder (a chunk's as well) or an asset and where it goes
    internal sealed class Unit
    {
        public required IAsset Item { get; init; }
        public required LabURI OldPackage { get; init; }
        // A folder's path, an asset's directory
        public required string OldDirectory { get; init; }
        public required LabURI NewPackage { get; init; }
        // The folder's new path, the directory the asset goes into
        public required string NewDirectory { get; init; }
        // The folder it goes into, what comes along finds or makes its own
        public Folder? Target { get; set; }
        // A folder and every folder in it
        public List<Folder> Folders { get; init; } = [];
    }

    // A script of an asset (ScriptHolders) with the references that matter and what each name found before anything moved
    internal sealed record Script(ScriptText Text, List<(BehaviourScriptLinks.Reference Reference, IAsset? Before)> References)
    {
        public IAsset Holder => Text.Holder;
    }

    internal sealed class MovePlan
    {
        public required IAsset Item { get; init; }
        public required Folder Target { get; init; }
        public required LabURI Package { get; init; }
        // A folder going into the folder it's in under another name
        public bool IsRename { get; init; }
        public List<string> Errors { get; } = [];
        public List<Unit> Units { get; } = [];
        // Every asset that moves: where it was and where it goes
        public Dictionary<IAsset, (LabURI OldUri, Place Place, LabURI NewUri)> Moved { get; } = new();
        // Old URIs to new ones, the folders' and command sequences' behaviour packs' as well
        public Dictionary<LabURI, LabURI> Map { get; } = new();
        // What comes along from packages the target package can't link to
        public List<IAsset> Brought { get; } = [];
        // Who links to what moves, through the project's link index
        public Linking Linking { get; set; } = new();
        public List<(Package Package, Package Dependency)> NewDependencies { get; } = [];
        // Prefabs and build profiles
        public List<string> LinkingFiles { get; set; } = [];
        public List<Script> Scripts { get; } = [];
        public List<(LevelChunk Chunk, string OldPath)> Chunks { get; } = [];
    }

    /// <summary>
    /// What moving the tree's item into the folder takes, the errors say why it can't. What links to what moves is found through the
    /// project's link index
    /// </summary>
    internal static async Task<MovePlan> PlanMoveAsync(IAsset item, Folder target, string? newName = null, CancellationToken cancel = default)
    {
        item = RowItem(item);
        var plan = new MovePlan { Item = item, Target = target, Package = target.Package, IsRename = newName != null && item is Folder folder && folder.Parent == target.URI };
        if (WhyNotMovable(item) is { } whyNot)
        {
            plan.Errors.Add($"{item.Alias} can't move: {whyNot}.");
            return plan;
        }

        if (WhyNotInto(item, target, newName) is { } whyNotInto)
        {
            plan.Errors.Add($"{item.Alias} can't go into {target.Alias}: {whyNotInto}.");
            return plan;
        }

        var targetPath = PathInPackage(target)!;
        var unit = AddUnit(plan, item, item is Folder ? JoinPath(targetPath, newName ?? item.Alias) : targetPath);
        unit.Target = target;
        if (unit.OldPackage != plan.Package)
        {
            BringAlong(plan);
        }

        if (plan.Errors.Count > 0)
        {
            return plan;
        }

        CheckPlaces(plan);
        if (plan.Errors.Count > 0)
        {
            return plan;
        }

        await FindLinkingAsync(plan, cancel);
        return plan;
    }

    private static Unit AddUnit(MovePlan plan, IAsset item, string newDirectory)
    {
        var folder = item as Folder;
        var unit = new Unit
        {
            Item = item,
            OldPackage = folder?.Package ?? item.Package,
            OldDirectory = folder != null ? PathInPackage(folder)! : DirectoryOf(item),
            NewPackage = plan.Package,
            NewDirectory = newDirectory,
            Folders = folder != null ? FoldersIn(folder) : []
        };
        plan.Units.Add(unit);
        var paths = new PathMap();
        if (folder != null)
        {
            paths.Add(unit.OldDirectory, newDirectory);
        }

        var newPackageName = plan.Package.GetPackageName();
        foreach (var moved in unit.Folders)
        {
            var path = paths.Map(PathInPackage(moved)!);
            plan.Map[moved.URI] = new LabURI($"res://__GLOBAL_FOLDER__/assets/{newPackageName}/{path}");
        }

        foreach (var asset in folder != null ? AssetsUnder(unit.OldPackage, unit.OldDirectory) : [item])
        {
            var directory = folder != null ? paths.Map(DirectoryOf(asset)) : newDirectory;
            var place = PlaceOf(asset, plan.Package, directory, paths.MapOrKeep);
            var uri = UriAt(plan.Package, directory, asset.Name);
            plan.Moved[asset] = (asset.URI, place, uri);
            plan.Map[asset.URI] = uri;
            foreach (var (old, packLink) in PackLinks(asset, plan.Package, asset.ID))
            {
                plan.Map[old] = packLink;
            }

            if (asset is LevelChunk chunk && NormalizePath(chunk.AdditionalPath) != directory)
            {
                plan.Chunks.Add((chunk, chunk.AdditionalPath ?? string.Empty));
            }
        }

        return unit;
    }

    private static List<Folder> FoldersIn(Folder folder)
    {
        var folders = new List<Folder> { folder };
        for (var i = 0; i < folders.Count; i++)
        {
            folders.AddRange(folders[i].Children.Where(Assets.DoesAssetExist).Select(Assets.GetAsset).OfType<Folder>());
        }

        return folders;
    }

    // What moves to another package takes along what it links to that the package can't link to, to the same place in the package, and
    // what that links to in turn
    private static void BringAlong(MovePlan plan)
    {
        var chunkDirectories = new Dictionary<LabURI, List<string>>();
        var queue = new Queue<IAsset>(plan.Moved.Keys);
        while (queue.Count > 0)
        {
            var asset = queue.Dequeue();
            foreach (var dependency in DependenciesOf(asset).ToList())
            {
                // The other version's game objects, instances and behaviours come along whatever the package depends on
                if (plan.Moved.ContainsKey(dependency)
                    || (Assets.IsOwnOrDependency(plan.Package, dependency.Package) && AssetVersions.WhyNotUsableBy(plan.Package, dependency) == null))
                {
                    continue;
                }

                var link = $"{asset.Alias} links to {dependency.Alias} of {PackageName(dependency.Package)}, which {PackageName(plan.Package)} can't link to";
                if ((WhyNotOnItsOwn(dependency) ?? StaysReason(dependency)) is { } why)
                {
                    plan.Errors.Add($"{link}, and it can't come along: {why}.");
                    continue;
                }

                if (!chunkDirectories.TryGetValue(dependency.Package, out var chunks))
                {
                    chunks = ChunkDirectories(dependency.Package);
                    chunkDirectories[dependency.Package] = chunks;
                }

                var directory = DirectoryOf(dependency);
                if (dependency is not LevelChunk && chunks.FirstOrDefault(chunk => IsUnder(directory, chunk)) is { } chunkDirectory)
                {
                    plan.Errors.Add($"{link}, and it's part of the chunk at {chunkDirectory}.");
                    continue;
                }

                var item = RowItem(dependency);
                if (dependency is LevelChunk && item is not Folder)
                {
                    plan.Errors.Add($"{link}, and the project tree has no folder of it.");
                    continue;
                }

                var before = plan.Moved.Count;
                AddUnit(plan, item, item is Folder folder ? PathInPackage(folder)! : directory);
                plan.Brought.Add(dependency);
                foreach (var added in plan.Moved.Keys.Skip(before))
                {
                    queue.Enqueue(added);
                }
            }
        }
    }

    private static void CheckPlaces(MovePlan plan)
    {
        var target = PackageName(plan.Package);
        var moving = plan.Moved.Values.Select(moved => moved.OldUri).ToHashSet();
        foreach (var (asset, (oldUri, _, newUri)) in plan.Moved)
        {
            if (newUri != oldUri && Assets.DoesAssetExist(newUri) && !moving.Contains(newUri))
            {
                plan.Errors.Add($"{target} already has {newUri.GetFilePathInPackage()}/{asset.Name}.");
            }
        }

        // What comes along goes to its place in the package, which has to be free
        foreach (var unit in plan.Units.Skip(1))
        {
            var place = AbsoluteDirectory(plan.Package.GetPackageName(), unit.NewDirectory);
            var taken = unit.Item is Folder ? Directory.Exists(place) : File.Exists(Path.Combine(place, $"{unit.Item.Name}.json"));
            if (taken)
            {
                plan.Errors.Add($"{target} already has {JoinPath(unit.NewDirectory, unit.Item is Folder ? string.Empty : unit.Item.Name).TrimEnd('/')}.");
            }
        }

        var movingChunks = plan.Chunks.Select(moved => moved.Chunk).ToHashSet();
        foreach (var (chunk, _) in plan.Chunks)
        {
            var path = plan.Moved[chunk].Place.AdditionalPath!;
            if (ChunkAt(path, plan.Package, movingChunks) is { } other)
            {
                plan.Errors.Add($"{PackageName(other.Package)} already has a chunk at {path}, the game has one file of a path.");
            }
        }
    }

    // The chunk of a version of the game at the path, besides the ones left out
    private static LevelChunk? ChunkAt(string path, LabURI package, IReadOnlySet<LevelChunk> except)
    {
        var project = OpenedProject!;
        var platform = project.GetPlatform(package);
        return Assets.GetAllAssetsOf<LevelChunk>().FirstOrDefault(chunk => !except.Contains(chunk) && project.VersionOf(chunk) == platform
                                                                          && string.Equals(NormalizePath(chunk.AdditionalPath), path, StringComparison.OrdinalIgnoreCase));
    }

    // Who links to what moves and where, through the project's link index: what links to its URIs (a command sequence's through its pack
    // aliases, what scripts name by a name finding it too), the prefabs and build profiles among them, and the scripts that name what moves
    // (a behaviour, an object), whatever the name finds now: once it's moved the name can find it or another of the name. Then the scripts of
    // the packages a new dependency gives what moves, whose names can find others too
    private static async Task FindLinkingAsync(MovePlan plan, CancellationToken cancel)
    {
        var index = await ProjectLinks.IndexAsync(cancel);
        var oldStrings = plan.Map.Keys.Select(uri => uri.ToString()).ToHashSet(StringComparer.Ordinal);
        plan.Linking = Linking.Of(await index.HoldersOf(plan.Map.Keys, cancel), plan.Moved.ContainsKey);
        plan.LinkingFiles = plan.Linking.FilePaths(OpenedProject!.ProjectPath);
        var movedNames = plan.Moved.Keys.Where(IsNamedByScripts).Select(asset => (Kind: ScriptKindOf(asset), asset.InvariantName)).ToHashSet();
        var scripted = new HashSet<IAsset>(plan.Moved.Keys.Where(ScriptHolders.HoldsScripts).Concat(plan.Linking.Scripts));
        foreach (var (kind, name) in movedNames)
        {
            foreach (var link in await index.HoldersOfName(name, cancel: cancel))
            {
                if (link.Kind == kind && LinkHolder.AssetOf(link.Holder) is { } holder && ScriptHolders.HoldsScripts(holder))
                {
                    scripted.Add(holder);
                }
            }
        }

        CheckVersions(plan);
        AddDependencies(plan);
        // A package's scripts name what's in its scope, which grows with a dependency
        var widened = plan.NewDependencies.Select(dependency => dependency.Package.URI).ToHashSet();
        scripted.UnionWith(Assets.GetAssets().Where(asset => ScriptHolders.HoldsScripts(asset) && widened.Contains(asset.Package)));
        foreach (var script in ReadScripts(scripted))
        {
            var everything = plan.Moved.ContainsKey(script.Holder) || widened.Contains(script.Holder.Package);
            var references = script.References.Where(entry => everything || oldStrings.Contains(entry.Reference.Text)
                                                               || entry.Reference.IsName && movedNames.Contains((LinkExtractors.KindOf(entry.Reference.Kind), entry.Reference.Text)))
                .Select(entry => (entry.Reference, FoundBefore(script.Text, entry.Reference))).ToList();
            if (references.Count > 0)
            {
                plan.Scripts.Add(script with { References = references });
            }
        }
    }

    // Behaviours and objects are found by their names: what moving can make a name find another of
    private static bool IsNamedByScripts(IAsset asset) => asset is BehaviourGraph or GameObject or Cutscenes.Cutscene && !asset.IsInternal;

    private static string ScriptKindOf(IAsset asset) => asset switch
    {
        GameObject => LinkExtractors.ScriptObject,
        Cutscenes.Cutscene => LinkExtractors.ScriptCutscene,
        _ => LinkExtractors.ScriptChild
    };

    // What a name of a script finds now, from the script's holder, of what moving or copying can make it find another of or nothing: a
    // behaviour, an object, a collision surface (the default chunk's, which a script moved to a package of another scope may not see). A
    // particle system is named among its version's default chunk's whatever the scope
    private static IAsset? FoundBefore(ScriptText script, BehaviourScriptLinks.Reference reference)
    {
        return reference is { IsName: true, Kind: { } kind } && kind != Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem
            ? ScriptReferences.Lookup(script.Requester, kind, reference.Text, true).Target?.Asset
            : null;
    }

    // Every script of the holders with its references, what they find is worked out for the ones that matter
    private static List<Script> ReadScripts(IEnumerable<IAsset> holders)
    {
        var scripts = new List<Script>();
        foreach (var holder in holders.Where(ScriptHolders.HoldsScripts))
        {
            foreach (var text in ScriptHolders.Read(holder))
            {
                var references = text.Find().References;
                if (references.Count > 0)
                {
                    scripts.Add(new Script(text, references.Select(reference => (reference, (IAsset?)null)).ToList()));
                }
            }
        }

        return scripts;
    }

    // Game objects, their instances and behaviours that move to the other version can't be used by what stays in theirs
    private static void CheckVersions(MovePlan plan)
    {
        if (OpenedProject is not { } project)
        {
            return;
        }

        var version = project.GetPlatform(plan.Package);
        var rebound = plan.Moved.Keys.Where(asset => AssetVersions.IsVersionBound(asset) && project.VersionOf(asset) != version).ToList();
        if (rebound.Count == 0)
        {
            return;
        }

        var uris = rebound.Select(asset => asset.URI).ToHashSet();
        var named = rebound.Any(IsNamedByScripts);
        foreach (var linker in plan.Linking.All)
        {
            if (project.VersionOf(linker) == version || !(AssetLinks.MetadataLinks(linker).Any(uris.Contains) || named && plan.Linking.Scripts.Contains(linker)))
            {
                continue;
            }

            plan.Errors.Add($"{linker.Alias} of {PackageName(linker.Package)} uses what moves, which would be the {AssetVersions.Describe(version)} version's: " +
                            "game objects, their instances and behaviours are only used by their own version.");
        }
    }

    // What links to what moves keeps its links once the package keeping them depends on the target's: the project's own keeps what its
    // overrides of the game's assets link to. Root packages depend on nothing. A move within its package changes no package's links: what
    // linked to it from a package that doesn't depend on it did before (the global package's scripts naming a game object by its URI)
    private static void AddDependencies(MovePlan plan)
    {
        if (plan.Units.All(unit => unit.OldPackage == unit.NewPackage))
        {
            return;
        }

        var target = Assets.GetAsset<Package>(plan.Package);
        var project = OpenedProject;
        foreach (var group in plan.Linking.All.GroupBy(asset => PackageAccess.KeepingPackage(asset, project)))
        {
            if (Assets.IsOwnOrDependency(group.Key, plan.Package))
            {
                continue;
            }

            var linking = Names(group.Select(asset => asset.Alias).ToList(), 3);
            if (!Assets.DoesAssetExist(group.Key) || Assets.GetAsset(group.Key) is not Package package)
            {
                plan.Errors.Add($"{linking} link to what moves, and their package isn't in the project.");
                continue;
            }

            if (package.Dependencies.Count == 0)
            {
                plan.Errors.Add($"{linking} of {package.Name} link to what moves, and {package.Name} is a root package that depends on no other.");
                continue;
            }

            plan.NewDependencies.Add((package, target));
        }
    }

    // What has to be closed: editors of what moves or gets its links changed
    private static HashSet<LabURI> Affected(MovePlan plan)
    {
        var affected = plan.Map.Keys.ToHashSet();
        affected.UnionWith(plan.Linking.Everything.Select(asset => asset.URI));
        affected.UnionWith(plan.Scripts.Select(script => script.Holder.URI));
        return affected;
    }

    /// <summary>
    /// Told what's about to be written, before each asset whose metadata the move gives new links (its URI) and each data file, project's
    /// override, script, prefab's or build profile's file (its path) is: tests make it fail
    /// </summary>
    internal static Action<string>? BeforeRewrite { get; set; }

    // The files move and what links to what moves gets the new URIs through one journal: anything failing on the way puts every file back and
    // what the move changed in memory with them
    private static void ExecuteMove(MovePlan plan)
    {
        var timer = Stopwatch.StartNew();
        var rewritten = plan.Moved.Keys.Concat(plan.Linking.Everything).Concat(plan.Scripts.Select(script => script.Holder)).Distinct().ToList();
        Release(rewritten);
        var before = new MovedState(plan, rewritten.Concat(plan.NewDependencies.Select(added => (IAsset)added.Package)));
        var journal = new FileJournal();
        try
        {
            foreach (var (package, dependency) in plan.NewDependencies)
            {
                journal.KeepSaveOf(package, false);
                PackageDependencies.Add(package, dependency);
                Log.WriteLine($"{package.Name} depends on {dependency.Name} now");
            }

            foreach (var unit in plan.Units)
            {
                MoveFiles(plan, unit, journal);
            }

            Rebind(plan);
            before.Rebound = true;
            Rewrite(plan, rewritten, journal);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            journal.Rollback();
            before.Restore(journal);
            throw new IOException($"{plan.Item.Alias} couldn't be moved, its files and what links to it are as they were: {exception.Message}", exception);
        }

        MoveFolders(plan);
        foreach (var folder in Assets.GetAllAssetsOf<Folder>())
        {
            AssetLinks.RemapMetadata(folder, plan.Map);
        }

        foreach (var (chunk, oldPath) in plan.Chunks)
        {
            try
            {
                LevelSelect.MoveChunk(chunk, oldPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ReadOnlyPackageException)
            {
                Log.WriteLine($"The level select keeps {chunk.Alias} at {oldPath}, it couldn't be written: {exception.Message}", Log.LogType.Warning);
            }
        }

        ProjectFolders.TellMoved(plan.Units.Select(unit => (unit.Item, unit.Target!)).ToList());
        EditorHost.Current?.FollowMovedAssets(plan.Map);
        Relocated?.Invoke();
        Log.WriteLine($"{(plan.IsRename ? $"Renamed {LastSegment(plan.Units[0].OldDirectory)} to {plan.Item.Alias}" : $"Moved {plan.Item.Alias} into {plan.Target.Alias}")} in {timer.Elapsed}: {Counted(plan.Moved.Count, "asset")} moved{(plan.Brought.Count > 0 ? $" ({plan.Brought.Count} came along)" : string.Empty)}, "
                      + $"links given to {Counted(plan.Linking.Everything.Count + plan.Scripts.Select(script => script.Holder).Distinct().Count(holder => !plan.Linking.Scripts.Contains(holder) && !plan.Moved.ContainsKey(holder)), "asset")} and {Counted(plan.LinkingFiles.Count, "file")}");
    }

    // The moved assets under their new URIs, a command sequence's pack aliases too
    private static void Rebind(MovePlan plan)
    {
        foreach (var (asset, _) in plan.Moved)
        {
            foreach (var (packLink, _) in PackLinks(asset, asset.Package, asset.ID))
            {
                Assets.RemoveUri(packLink);
            }

            Assets.RemoveAsset(asset);
        }

        foreach (var (asset, (_, place, newUri)) in plan.Moved)
        {
            Apply(asset, place, newUri);
            Assets.AddAsset(asset.URI, asset);
            if (asset is BehaviourCommandsSequence sequence)
            {
                foreach (var key in sequence.BehaviourGraphLinks.Keys.ToList())
                {
                    sequence.BehaviourGraphLinks[key] = PackLink(asset.Package, key, asset.ID);
                    Assets.TryAddAsset(sequence.BehaviourGraphLinks[key], asset);
                }
            }
        }
    }

    // What links to what moved gets the new URIs where it keeps them, every file through the journal: the assets' metadata (what moved is
    // written where it went), their data files, scripts, prefabs and build profiles
    private static void Rewrite(MovePlan plan, IReadOnlyList<IAsset> rewritten, FileJournal journal)
    {
        // What's saved of a chunk's assets goes into its files once, and before their links are rewritten as text
        using (Chunks.ChunkWriteBatch.Begin())
        {
            foreach (var asset in rewritten)
            {
                if (asset is Folder or DiscFile || !AssetLinks.RemapMetadata(asset, plan.Map) && !plan.Moved.ContainsKey(asset))
                {
                    continue;
                }

                BeforeRewrite?.Invoke(asset.URI.ToString());
                journal.KeepSaveOf(asset, false);
                asset.Serialize();
            }
        }

        var map = plan.Map.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value.ToString());
        var remapped = new HashSet<string>(AssetFileStamps.PathComparer);
        foreach (var asset in plan.Moved.Keys.Concat(plan.Linking.Metadata).Concat(plan.Linking.ModelFiles).Distinct())
        {
            RemapDataFile(asset, map, journal, remapped);
        }

        RewriteScripts(plan.Scripts, plan.Map, script => script, asset => asset, journal);
        foreach (var file in plan.LinkingFiles)
        {
            BeforeRewrite?.Invoke(file);
            AssetLinks.RemapFile(file, map, journal);
        }

        // Once they're all rewritten: a chunk's override is many assets', what rewrote it first left the others nothing to change
        OpenedProject!.Overrides.ReadRewritten(journal.OverrideFiles);
    }

    // What moving changes of the project in memory before what links to what moves is written, put back when that fails once the journal put
    // the files back: the moved assets' places and URIs, their pack aliases, the metadata of everything given new links and the packages
    // given dependencies (an editor showing one takes it again)
    private sealed class MovedState
    {
        private readonly MovePlan _plan;
        private readonly List<(IAsset Asset, string Metadata, string? GlobalPath)> _assets = [];

        public MovedState(MovePlan plan, IEnumerable<IAsset> changing)
        {
            _plan = plan;
            foreach (var asset in changing.Distinct())
            {
                _assets.Add((asset, Newtonsoft.Json.JsonConvert.SerializeObject(asset), (asset as GlobalAsset)?.GlobalPath));
            }
        }

        // The moved assets have their new URIs in the asset manager
        public bool Rebound { get; set; }

        public void Restore(FileJournal journal)
        {
            if (Rebound)
            {
                foreach (var asset in _plan.Moved.Keys)
                {
                    foreach (var alias in (asset as BehaviourCommandsSequence)?.BehaviourGraphLinks.Values.ToList() ?? [])
                    {
                        Assets.RemoveUri(alias);
                    }

                    Assets.RemoveAsset(asset);
                }
            }

            foreach (var (asset, metadata, globalPath) in _assets)
            {
                var saved = (IAsset)Activator.CreateInstance(asset.GetType())!;
                saved.Deserialize(metadata);
                AssetFiles.CopySerialized(saved, asset);
                if (asset is GlobalAsset global)
                {
                    global.GlobalPath = globalPath!;
                }
            }

            if (Rebound)
            {
                foreach (var asset in _plan.Moved.Keys)
                {
                    Assets.AddAsset(asset.URI, asset);
                    foreach (var alias in (asset as BehaviourCommandsSequence)?.BehaviourGraphLinks.Values.ToList() ?? [])
                    {
                        Assets.TryAddAsset(alias, asset);
                    }
                }
            }

            OpenedProject!.Overrides.ReadRewritten(journal.OverrideFiles);
            foreach (var (asset, _, _) in _assets)
            {
                if (asset.IsLoaded)
                {
                    asset.UnloadData();
                }

                LinkIndex.Saved(asset);
            }

            var packages = _plan.NewDependencies.Select(added => (IAsset)added.Package).Distinct().ToList();
            if (packages.Count > 0 && EditorHost.Current is { } editors)
            {
                MainThread.Current.Post(() => _ = editors.ShowChangedAssets(packages));
            }
        }
    }

    private static void MoveFiles(MovePlan plan, Unit unit, FileJournal journal)
    {
        var from = AbsoluteDirectory(unit.OldPackage.GetPackageName(), unit.OldDirectory);
        var to = AbsoluteDirectory(unit.NewPackage.GetPackageName(), unit.NewDirectory);
        if (unit.Item is Folder)
        {
            journal.MoveDirectory(from, to);
            return;
        }

        var asset = unit.Item;
        journal.MoveFile(Path.Combine(from, $"{asset.Name}.json"), Path.Combine(to, $"{asset.Name}.json"));
        foreach (var file in asset.SidecarExtensions.Select(extension => $"{asset.Name}{extension}").Prepend(asset.Data))
        {
            if (File.Exists(Path.Combine(from, file)))
            {
                journal.MoveFile(Path.Combine(from, file), Path.Combine(to, file));
            }
        }
    }

    // A moved folder and the folders in it under their new URIs, listed in the folder they went into. What the generic pass over the
    // links doesn't know: an asset or folder leaves the folder it was in
    private static void MoveFolders(MovePlan plan)
    {
        foreach (var unit in plan.Units)
        {
            var target = unit.Target ??= EnsureFolder(unit.NewPackage, unit.Item is Folder ? ParentPath(unit.NewDirectory) : unit.NewDirectory);
            if (unit.Item is not Folder folder)
            {
                var oldUri = plan.Moved[unit.Item].OldUri;
                foreach (var listing in Assets.GetAllAssetsOf<Folder>().Where(listing => listing.Children.Contains(oldUri)))
                {
                    listing.Children.Remove(oldUri);
                }

                if (!target.Children.Contains(unit.Item.URI))
                {
                    target.Children.Add(unit.Item.URI);
                }

                continue;
            }

            if (Assets.DoesAssetExist(folder.Parent) && Assets.GetAsset(folder.Parent) is Folder parent)
            {
                parent.Children.Remove(folder.URI);
            }

            foreach (var moved in unit.Folders)
            {
                Assets.RemoveAsset(moved);
            }

            foreach (var moved in unit.Folders)
            {
                moved.Package = unit.NewPackage;
                moved.URI = plan.Map[moved.URI];
                Assets.AddAsset(moved.URI, moved);
            }

            folder.Alias = LastSegment(unit.NewDirectory);
            folder.InvariantName = folder.Alias;
            folder.Parent = target.URI;
            target.Children.Add(folder.URI);
        }
    }

    private static string ParentPath(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }

    private static string LastSegment(string path) => path[(path.LastIndexOf('/') + 1)..];

    // A file is remapped once, a chunk's assets share theirs: its links are text wherever they are in it
    private static void RemapDataFile(IAsset asset, IReadOnlyDictionary<string, string> map, FileJournal journal, HashSet<string> remapped)
    {
        if (asset is Folder or Package or DiscFile)
        {
            return;
        }

        if (asset is LevelChunk chunk)
        {
            if (chunk.KeepsElements && !OverrideWriter.Takes(chunk) && File.Exists(chunk.MetadataFile) && remapped.Add(Path.GetFullPath(chunk.MetadataFile)))
            {
                BeforeRewrite?.Invoke(chunk.MetadataFile);
                AssetLinks.RemapJsonFile(chunk.MetadataFile, map, journal: journal);
            }

            return;
        }

        // The game's asset keeps its links to what the project made in the project's override of it and the data file next to it
        if (OverrideWriter.Takes(asset))
        {
            RemapOverride(asset, map, journal, remapped);
            return;
        }

        var path = asset.FullDataPath;
        if (!File.Exists(path) || asset is SerializableAsset { IsEmbedded: true } && !remapped.Add(Path.GetFullPath(path)))
        {
            return;
        }

        if (IsModelFile(asset))
        {
            BeforeRewrite?.Invoke(path);
            AssetLinks.RemapModelFile(path, map, journal: journal);
        }
        else if (HasJsonData(asset))
        {
            BeforeRewrite?.Invoke(path);
            AssetLinks.RemapJsonFile(path, map, journal: journal);
        }

        // A plugin's format, its files written by its extractor's rewriter; a plugin without one keeps the links, which is said
        var holder = LinkHolder.Of(asset, OpenedProject!.ProjectPath, OpenedProject.Overrides);
        foreach (var left in PluginLinks.Remap(holder, uri => map.GetValueOrDefault(uri), (file, content) =>
                 {
                     BeforeRewrite?.Invoke(file);
                     journal.WriteBytes(file, content);
                 }))
        {
            Log.WriteLine(left, Log.LogType.Warning);
        }
    }

    // The project's override of the game's asset as text, what its values link to, and the data file of the override: the game's files are
    // read-only and have no links to what the project made. A chunk's override is rewritten once for all it holds, the store reads every
    // override once they're all rewritten and what shows them follows
    private static void RemapOverride(IAsset asset, IReadOnlyDictionary<string, string> map, FileJournal journal, HashSet<string> remapped)
    {
        var store = OpenedProject!.Overrides;
        lock (store.WriteLockOf(asset))
        {
            if (store.ProjectOverrideOf(asset) is not { } own)
            {
                WarnOfLinksInTheGamesFile(asset, map);
                return;
            }

            if (remapped.Add(Path.GetFullPath(own.FilePath)))
            {
                BeforeRewrite?.Invoke(own.FilePath);
                AssetLinks.RemapJsonFile(own.FilePath, map, journal: journal);
            }

            if (own.ReplacementPath is { } replacement && File.Exists(replacement))
            {
                _ = IsModelFile(asset) ? AssetLinks.RemapModelFile(replacement, map, journal: journal)
                    : HasJsonData(asset) && AssetLinks.RemapJsonFile(replacement, map, journal: journal);
            }
        }
    }

    // The game's file links to what moves only when legacy mode changed it in place, read-only it keeps the old links
    private static void WarnOfLinksInTheGamesFile(IAsset asset, IReadOnlyDictionary<string, string> map)
    {
        var path = asset.FullDataPath;
        if (!File.Exists(path))
        {
            return;
        }

        var links = IsModelFile(asset) ? AssetLinks.UrisInModelFile(path) : HasJsonData(asset) ? AssetLinks.UrisIn(AssetFiles.DataTextOf(asset) ?? string.Empty).ToList() : [];
        if (links.Any(map.ContainsKey))
        {
            Log.WriteLine($"{asset.Alias}'s file in the game's package {asset.Package.GetPackageName()} links to what moved and keeps the old links, it's read-only " +
                          "(changed in legacy mode, which switching it off turns into an override)", Log.LogType.Warning);
        }
    }

    // The scripts' references to what moved or got copied: a URI string gets the new URI, a name that finds something else from where its
    // script is now names what it found before (by its URI when its name can't), of every kind a script names (a behaviour, an object). Copies
    // name the copies of what's copied with them, a copy's script is written with the copy (a graph's file made). Written through the journal
    // a script that can't be written fails what writes it, else it's told and the others written
    private static void RewriteScripts(IEnumerable<Script> scripts, IReadOnlyDictionary<LabURI, LabURI> map, Func<ScriptText, ScriptText> scriptOf,
        Func<IAsset, IAsset> targetOf, FileJournal? journal = null)
    {
        foreach (var script in scripts)
        {
            var text = scriptOf(script.Text);
            // A chunk's own value of an object that moves is kept under its new URI by then
            if (text.Object is { } valueOf && map.TryGetValue(valueOf, out var movedObject))
            {
                text = text with { Object = movedObject };
            }

            var requester = text.Requester;
            var replacements = new List<(BehaviourScriptLinks.Reference, string)>();
            foreach (var (reference, before) in script.References)
            {
                if (reference.IsUri)
                {
                    if (map.TryGetValue(new LabURI(reference.Text), out var uri))
                    {
                        replacements.Add((reference, BehaviourScriptLinks.Quote(uri)));
                    }

                    continue;
                }

                if (before == null || reference.Kind is not { } kind)
                {
                    continue;
                }

                var target = targetOf(before);
                if (ScriptReferences.Lookup(requester, kind, reference.Text, true).Target?.Asset != target)
                {
                    replacements.Add((reference, ScriptReferences.Write(requester, new ScriptTarget(kind, target, null, target.ExportTwinID))));
                }
            }

            // A copy's script file is written with the copy, whatever it gets
            if (replacements.Count == 0 && (text.Place != ScriptPlace.File || File.Exists(text.Holder.FullDataPath)))
            {
                continue;
            }

            try
            {
                BeforeRewrite?.Invoke(text.Place == ScriptPlace.ChunkPack ? text.Holder.URI.ToString() : text.Holder.FullDataPath);
                ScriptHolders.Write(text, BehaviourScriptLinks.Replace(text.Text, replacements), journal);
            }
            catch (Exception exception) when (journal == null && exception is IOException or UnauthorizedAccessException or ReadOnlyPackageException)
            {
                Log.WriteLine($"Couldn't give {ScriptHolders.Describe(requester)} the new links: {exception.Message}", Log.LogType.Error);
            }
        }
    }

    /// <summary>
    /// Renames the folder of the tree: its directory and everything in it get the new name, what links to them the new URIs, after asking.
    /// Whether it got renamed
    /// </summary>
    public static async Task<bool> RenameAsync(Folder folder, string name)
    {
        if (name == folder.Alias)
        {
            return true;
        }

        var why = WhyNotName(name) ?? (Assets.DoesAssetExist(folder.Parent) ? null : "it's in no folder");
        if (why != null)
        {
            await Ask("Can't rename", $"{folder.Alias} can't be renamed {name}: {why}.", []);
            return false;
        }

        return await MoveAsync(folder, Assets.GetAsset<Folder>(folder.Parent), name);
    }

    private static string WhatMoves(MovePlan plan) => plan.Item is Folder { Mark: var mark } && mark.HasFlag(FolderMark.IsChunk) ? $"the chunk {plan.Item.Alias}" : plan.Item.Alias;

    /// <summary>
    /// Moves the tree's item into the folder (a folder under a new name when one's given) after saying what it takes, with everything in
    /// it, and gives what links to it the new URIs. Whether it moved
    /// </summary>
    public static async Task<bool> MoveAsync(IAsset item, Folder target, string? newName = null)
    {
        item = RowItem(item);
        if (TT_Lab.Project.ProjectContext.Manager is { WorkableProject: false })
        {
            await Ask("Can't move", "The project is busy, a build or something else is working on it. Try again once it's done.", []);
            return false;
        }

        if (await PlanOrTellAsync(item, target, newName) is not { } plan || !await Confirm(plan))
        {
            return false;
        }

        // There are no editors to close without the UI
        var editors = EditorHost.Current;
        if (editors != null && !await editors.CloseEditorsReferencing(Affected(plan)))
        {
            Log.WriteLine($"Moving {item.Alias} was cancelled");
            return false;
        }

        // What closing the editors saved or let go of is part of it now
        if (await PlanOrTellAsync(item, target, newName) is not { } again)
        {
            return false;
        }

        if (again.Errors.Count > 0 || again.Brought.Any(asset => !plan.Brought.Contains(asset))
                                   || again.NewDependencies.Any(added => !plan.NewDependencies.Any(asked => asked.Package == added.Package)))
        {
            await Ask("Can't move", again.Errors.Count > 0 ? string.Join("\n", again.Errors.Take(10)) : "Closing the editors changed what has to come along, move it again.", []);
            return false;
        }

        try
        {
            ExecuteMove(again);
        }
        catch (IOException exception)
        {
            Log.WriteLine(exception.Message, Log.LogType.Error);
            await Ask("Can't move", exception.Message, []);
            return false;
        }

        return true;
    }

    // What moving takes, none once it's said why: what links to what moves couldn't be found (the link index failed)
    private static async Task<MovePlan?> PlanOrTellAsync(IAsset item, Folder target, string? newName)
    {
        try
        {
            return await PlanMoveAsync(item, target, newName);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            await Ask("Can't move", $"What links to {item.Alias} couldn't be found: {exception.Message}", []);
            return null;
        }
    }

    // Says what can't be, what has to come along and the packages that need another dependency, then what moving takes
    private static async Task<bool> Confirm(MovePlan plan)
    {
        if (plan.Errors.Count > 0)
        {
            var errors = plan.Errors.Distinct().ToList();
            await Ask("Can't move", string.Join("\n", errors.Take(10)) + (errors.Count > 10 ? $"\nand {errors.Count - 10} more" : string.Empty), []);
            return false;
        }

        var target = PackageName(plan.Package);
        if (plan.Brought.Count > 0)
        {
            var message = $"{WhatMoves(plan)} links to {Counted(plan.Brought.Count, "asset")} that {target} can't link to: {Names(plan.Brought.Select(asset => $"{asset.Alias} ({asset.Type.Name})").ToList())}. "
                          + $"They move to {target} with it, each to the same place in the package, and keep their links.";
            if (await Ask("Move along", message, ["Move them along"]) != 0)
            {
                return false;
            }
        }

        if (plan.NewDependencies.Count > 0)
        {
            var packages = plan.NewDependencies.Select(dependency => dependency.Package.Name).ToList();
            var one = packages.Count == 1;
            var message = $"{Names(packages)} {(one ? "has" : "have")} assets linking to what moves into {target}. They keep their links once {Names(packages)} "
                          + $"{(one ? "depends" : "depend")} on {target}: add {target} to {(one ? "its" : "their")} dependencies? {(one ? "It's" : "They're")} saved right away.";
            if (await Ask("Package dependencies", message, ["Add the dependencies"]) != 0)
            {
                return false;
            }
        }

        var linking = plan.Linking.All.Count + plan.Scripts.Select(script => script.Holder).Distinct().Count(holder => !plan.Linking.All.Contains(holder) && !plan.Moved.ContainsKey(holder));
        var files = plan.LinkingFiles.Count > 0 ? $" and {Counted(plan.LinkingFiles.Count, "prefab or build profile")}" : string.Empty;
        if (plan.IsRename)
        {
            var renaming = $"Renaming {plan.Item.Alias} to {LastSegment(plan.Units[0].NewDirectory)} moves the {Counted(plan.Moved.Count, "asset")} in it and updates {Counted(linking, "asset")}{files} "
                           + "linking to them. It can't be undone. It can take a long time with a lot of assets.";
            return await Ask("Rename", renaming, ["Rename"]) == 0;
        }

        var confirm = $"Moving {WhatMoves(plan)} into {plan.Target.Alias} moves {Counted(plan.Moved.Count, "asset")} and updates {Counted(linking, "asset")}{files} linking to "
                      + $"{(plan.Moved.Count == 1 ? "it" : "them")}. It can't be undone." + (plan.Item is Folder ? " It can take a long time with a lot of assets." : string.Empty);
        return await Ask("Move", confirm, ["Move"]) == 0;
    }

    /// <summary>
    /// Asks which folder the tree's item goes into and moves it there
    /// </summary>
    public static async Task<bool> MoveToAsync(IAsset item)
    {
        item = RowItem(item);
        if (WhyNotMovable(item) is { } why)
        {
            await Ask("Can't move", $"{item.Alias} can't move: {why}.", []);
            return false;
        }

        var target = await AskFolder(item);
        return target != null && await MoveAsync(item, target);
    }
}
