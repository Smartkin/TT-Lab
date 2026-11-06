using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Mods.Install;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Install;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Export;

// Export Mod (the mods design's 2): the project's own package (its overrides of the game's and the mods' assets, what it added to their chunks,
// what TT Lab made for them, their blueprints' layouts) and the user packages not left out, every file of their assets (AssetFiles.OwnFiles:
// metadata, data, sidecars) and the project's override files with their data files, named after the mod (PackageRenamer) into a mod package
// (.ttmod) with its manifest, its preview, the engine's changes (ModProviders.EngineChanges writes them) and the core parts of the plugins it
// needs. Left out: the game's packages, the mods it depends on (named by ID and range), data files of overrides that are what they replace
// (an override with nothing else isn't written), the overrides of packages themselves (whether they're enabled), files of no asset or override
// (told at Debug), prefabs, profiles, blend files and everything outside the packages' folders. Plan lists it and runs the gate (ExportGate),
// WriteAsync writes <output>.part and moves it over the output once it's whole
internal static class ModExporter
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly UTF8Encoding Utf8 = new(false);

    // Where an export goes unless it's told: <project>/build/mods/<id>-<version>.ttmod
    public static string DefaultOutput(IProject project, ModInfo info) => Path.Combine(project.ProjectPath, "build", "mods", $"{info.Id}-{info.Version}{ModPackage.Extension}");

    // The plan of the export and its problems; an earlier plan's check of the game's packages is taken as it is when it's given
    public static async Task<ExportPlan> PlanAsync(IProject project, ModInfo info, IProgress<ExportProgress>? progress = null, CancellationToken cancel = default,
        RetailCheck? retail = null)
    {
        progress?.Report(new ExportProgress("Listing what the mod is made of"));
        var plan = await Task.Run(() => List(project, info, cancel), cancel).ConfigureAwait(false);
        plan.Retail = retail;
        var checking = progress == null ? null : new InlineProgress<double>(fraction => progress.Report(new ExportProgress("Checking the game's packages", fraction)));
        plan.Problems = await ExportGate.CheckAsync(plan, checking, cancel).ConfigureAwait(false);
        return plan;
    }

    public static async Task<ExportResult> WriteAsync(ExportPlan plan, string output, IProgress<ExportProgress>? progress = null, CancellationToken cancel = default)
    {
        if (!plan.CanExport)
        {
            var errors = plan.Errors.Select(problem => problem.Message).ToList();
            throw new ModExportException($"The mod can't be exported: {string.Join("; ", errors)}", errors);
        }

        var watch = Stopwatch.StartNew();
        var project = plan.Project;
        output = Path.GetFullPath(output);
        var part = output + ".part";
        var staging = Path.Combine(project.ProjectPath, "build", "mods", ".export");
        try
        {
            if (Directory.Exists(staging))
            {
                ToolFolders.DeleteTree(staging);
            }

            Directory.CreateDirectory(staging);
            EngineManifest? engine = null;
            if (EngineFolder.OfProject(project) != null && ModProviders.EngineChanges is { } changes)
            {
                progress?.Report(new ExportProgress("Making the engine's changes"));
                var steps = progress == null ? null : new InlineProgress<string>(step => progress.Report(new ExportProgress(step)));
                engine = await changes.CreateAsync(project, staging, steps, cancel).ConfigureAwait(false);
            }

            var parts = CorePartsOf(project);
            var plugins = parts.Select(core => new ModPlugin(core.Id, core.Version, core.PluginApi, ModPlugin.FolderOf(core.Id), core.Sha256)).ToList();
            var now = DateTimeOffset.UtcNow;
            var manifest = plan.ManifestAt(new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero), engine, plugins);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var files = await Task.Run(() => WritePackage(plan, manifest, part, staging, parts, progress, cancel), cancel).ConfigureAwait(false);
            File.Move(part, output, true);
            var overrides = plan.Files.Count(file => file.Kind == ExportFileKind.Override);
            Log.WriteLine($"Exported {manifest.Name} {manifest.Version} ({manifest.Id}) into {output} in {watch.Elapsed.TotalSeconds:F1} s: {files} files, " +
                          $"{overrides} overrides, {plan.ExportedAssets.Count} assets of {manifest.Packages.Count} packages" +
                          (engine != null ? ", engine changes" : string.Empty));
            return new ExportResult(output, manifest, files, watch.Elapsed);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                {
                    ToolFolders.DeleteTree(staging);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"{staging} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
            }
        }
    }

    // The project's packages and files the export takes, as they're named in the mod, and what it leaves out
    internal static ExportPlan List(IProject project, ModInfo info, CancellationToken cancel = default)
    {
        var assets = project.AssetManager;
        var basePackage = project.BasePackage;
        var userPackages = PackageRenamer.UserPackagesOf(project);
        var renamer = PackageRenamer.Of(project, info, userPackages);
        var exported = userPackages.Where(package => !renamer.LeftOut.Contains(package.Name)).ToList();
        var leftOut = userPackages.Where(package => renamer.LeftOut.Contains(package.Name)).Select(package => package.Name).ToList();
        var plan = new ExportPlan(project, info, renamer)
        {
            Packages = [info.Id, ..exported.Select(package => $"{info.Id}.{package.Name}")],
            LeftOutPackages = leftOut,
            NewAssetVariation = basePackage.ID.ToString(),
            Dependencies = project.LoadedMods.Select(mod => new ModDependency(mod.Id, info.Dependencies.GetValueOrDefault(mod.Id) ?? ModInfo.DefaultRange(mod.Manifest.Version)))
                .ToList()
        };

        var files = new List<ExportFile>();
        var taken = new HashSet<string>(PathComparer);
        var contents = new Dictionary<GamePlatform, Contents>();
        var exportedAssets = new List<LabURI>();
        var empty = new List<string>();
        var folders = new Dictionary<string, string>(StringComparer.Ordinal);
        var byPackage = assets.GetAssets().Where(asset => asset is not (Package or Folder) && !asset.IsInternal).ToLookup(asset => asset.Package);
        foreach (var package in exported.Prepend(basePackage))
        {
            cancel.ThrowIfCancellationRequested();
            var folder = FolderOf(project, package);
            folders[package.Name] = folder;
            var packageFile = Path.Combine(folder, $"{package.Name}.json");
            if (File.Exists(packageFile))
            {
                files.Add(new ExportFile(renamer.EntryOf(package.Name, $"{package.Name}.json"), packageFile, ExportFileKind.PackageFile, null, package)
                {
                    PackageAlias = package == basePackage ? info.Name : $"{info.Name}: {package.Alias}"
                });
                taken.Add(packageFile);
            }

            var count = 0;
            foreach (var asset in byPackage[package.URI].OrderBy(asset => asset.URI.ToString(), StringComparer.Ordinal))
            {
                var own = AssetFiles.OwnFiles(asset);
                if (own.Count == 0)
                {
                    continue;
                }

                count++;
                exportedAssets.Add(asset.URI);
                var platform = VersionOf(project, asset);
                Count(contents, platform).NewAssets++;
                NoteChunk(contents, platform, asset);
                var metadata = asset.MetadataFile;
                // The file of a chunk comes with the chunk, what's added to a chunk with the file of its override, one for all of them
                if (asset is SerializableAsset { IsEmbedded: true })
                {
                    if (asset.Extends != null && RelativeTo(folder, metadata) is { } container && taken.Add(Path.GetFullPath(metadata)))
                    {
                        files.Add(new ExportFile(renamer.EntryOf(package.Name, container), Path.GetFullPath(metadata), ExportFileKind.Override, platform, asset));
                    }

                    continue;
                }

                foreach (var path in own)
                {
                    if (RelativeTo(folder, path) is not { } relative)
                    {
                        Log.WriteLine($"{path} of {asset.Alias} isn't in its package's folder {folder}, the mod goes without it", Log.LogType.Warning);
                        continue;
                    }

                    var isMetadata = PathComparer.Equals(Path.GetFullPath(path), Path.GetFullPath(metadata));
                    files.Add(new ExportFile(renamer.EntryOf(package.Name, relative), Path.GetFullPath(path), isMetadata ? ExportFileKind.Metadata : KindOf(project, asset, path), platform,
                        asset));
                    taken.Add(Path.GetFullPath(path));
                }
            }

            if (package != basePackage && count == 0)
            {
                empty.Add(package.Name);
            }
        }

        var overridden = new List<LabURI>();
        var skipped = new HashSet<string>(PathComparer);
        var store = project.Overrides;
        var baseFolder = folders[basePackage.Name];
        foreach (var uri in store.LayeredAssets.OrderBy(uri => uri.ToString(), StringComparer.Ordinal))
        {
            cancel.ThrowIfCancellationRequested();
            // An orphan override is the gate's to refuse
            if (!assets.DoesAssetExist(uri) || store.ProjectOverrideOf(assets.GetAsset(uri)) is not { } own)
            {
                continue;
            }

            var asset = assets.GetAsset(uri);
            if (asset is Package)
            {
                plan.PackageOverrides++;
                skipped.Add(own.FilePath);
                if (own.ReplacementPath != null)
                {
                    skipped.Add(own.ReplacementPath);
                }

                continue;
            }

            var dropsData = own.ReplacementPath != null && IsWhatItReplaces(project, store, asset, own);
            if (dropsData)
            {
                plan.IdenticalReplacements++;
                skipped.Add(own.ReplacementPath!);
                if (own.Override.Delta.IsEmpty && own.Override.Sidecars.Values.All(sidecar => sidecar.IsEmpty))
                {
                    skipped.Add(own.FilePath);
                    continue;
                }
            }

            if (RelativeTo(baseFolder, own.FilePath) is not { } relative)
            {
                Log.WriteLine($"{own.FilePath} isn't in the project's package's folder {baseFolder}, the mod goes without it", Log.LogType.Warning);
                continue;
            }

            overridden.Add(uri);
            var platform = VersionOf(project, asset);
            Count(contents, platform).Overrides++;
            NoteChunk(contents, platform, asset);
            // A chunk's override file has all of the chunk's
            if (taken.Add(Path.GetFullPath(own.FilePath)))
            {
                files.Add(new ExportFile(renamer.EntryOf(basePackage.Name, relative), Path.GetFullPath(own.FilePath), ExportFileKind.Override, platform, asset) { DropsData = dropsData });
            }

            if (!dropsData && own.ReplacementPath != null && RelativeTo(baseFolder, own.ReplacementPath) is { } replacement)
            {
                files.Add(new ExportFile(renamer.EntryOf(basePackage.Name, replacement), Path.GetFullPath(own.ReplacementPath), KindOf(own.ReplacementPath), platform, asset)
                {
                    LayeredOwner = asset
                });
                taken.Add(Path.GetFullPath(own.ReplacementPath));
            }
        }

        var unowned = new List<string>();
        foreach (var folder in folders.Values.Where(Directory.Exists))
        {
            unowned.AddRange(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Where(file => !taken.Contains(Path.GetFullPath(file)) && !skipped.Contains(Path.GetFullPath(file))).Order(StringComparer.Ordinal));
        }

        foreach (var file in unowned)
        {
            Log.WriteLine($"{file} is no asset's or override's file, the mod goes without it", Log.LogType.Debug);
        }

        var contentPlatforms = contents.Keys.Order().ToList();
        var platforms = info.Platforms?.Distinct().Order().ToList() ?? (contentPlatforms.Count > 0 ? contentPlatforms : ReleasedPlatforms(project));
        plan.Files = files;
        plan.EmptyPackages = empty;
        plan.Unowned = unowned;
        plan.ExportedAssets = exportedAssets;
        plan.OverriddenAssets = overridden;
        plan.ContentPlatforms = contentPlatforms;
        plan.Platforms = platforms;
        plan.Releases = platforms.Select(platform => ReleaseOf(project, platform)).OfType<ReleaseRecord>().ToList();
        plan.Contents = contents.OrderBy(pair => pair.Key)
            .Select(pair => (pair.Key.ToString(), new ModContents(pair.Value.Overrides, pair.Value.NewAssets, pair.Value.Chunks.Values.Order(StringComparer.Ordinal).ToList())))
            .ToList();
        return plan;
    }

    private sealed class Contents
    {
        public int Overrides { get; set; }

        public int NewAssets { get; set; }

        // By the chunk's path compared the way the game's file system compares them, the game's path of it
        public Dictionary<string, string> Chunks { get; } = new(StringComparer.Ordinal);
    }

    private static Contents Count(Dictionary<GamePlatform, Contents> contents, GamePlatform platform)
    {
        if (!contents.TryGetValue(platform, out var counted))
        {
            contents[platform] = counted = new Contents();
        }

        return counted;
    }

    // A chunk made or changed, or the chunk of what was added to one or changed in it
    private static void NoteChunk(Dictionary<GamePlatform, Contents> contents, GamePlatform platform, IAsset asset)
    {
        var path = asset is LevelChunk chunk ? chunk.AdditionalPath : asset.Chunk;
        if (string.IsNullOrEmpty(path) || path == "default")
        {
            return;
        }

        var gamePath = path.Replace('/', '\\');
        Count(contents, platform).Chunks.TryAdd(gamePath.ToLowerInvariant(), gamePath);
    }

    // Whether an override's data file is the data it takes the place of, as the layers below it have it now: the top lower layer's data file,
    // else the asset's own
    private static bool IsWhatItReplaces(IProject project, OverrideStore store, IAsset asset, LayerOverride own)
    {
        var below = store.DeltasOf(asset.URI).Where(layer => !layer.Layer.IsWritable).LastOrDefault(layer => layer.ReplacementPath != null)?.ReplacementPath;
        if (below == null && asset is SerializableAsset serializable)
        {
            below = Path.Combine(project.ProjectPath, serializable.RetailDataLoadPath);
        }

        return below != null && SameBytes(own.ReplacementPath!, below);
    }

    private static bool SameBytes(string first, string second)
    {
        try
        {
            var firstInfo = new FileInfo(first);
            var secondInfo = new FileInfo(second);
            if (!firstInfo.Exists || !secondInfo.Exists || firstInfo.Length != secondInfo.Length)
            {
                return false;
            }

            using var a = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var b = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bufferA = new byte[1 << 16];
            var bufferB = new byte[1 << 16];
            while (true)
            {
                var read = a.ReadAtLeast(bufferA, bufferA.Length, false);
                if (read == 0)
                {
                    return true;
                }

                if (b.ReadAtLeast(bufferB, read, false) != read || !bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read)))
                {
                    return false;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The package's folder as the file system names it
    private static string FolderOf(IProject project, Package package)
    {
        var root = project.PackageRoot(package.URI);
        return DirectoryCase.Resolve(Path.GetFullPath(Path.IsPathRooted(root) ? root : Path.Combine(project.ProjectPath, root)));
    }

    // A file's place in a folder with '/', none for a file outside it
    private static string? RelativeTo(string folder, string path)
    {
        var relative = Path.GetRelativePath(folder, Path.GetFullPath(path));
        return relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative.Replace('\\', '/');
    }

    // An asset's file: a file of a plugin's format with links (read by a plugin's extractor) renamed by its rewriter
    private static ExportFileKind KindOf(IProject project, IAsset asset, string path)
    {
        var kind = KindOf(path);
        return kind == ExportFileKind.Copy && PluginLinks.FilesOf(LinkHolder.Of(asset, project.ProjectPath, project.Overrides)).Contains(Path.GetFullPath(path)) ? ExportFileKind.PluginFormat : kind;
    }

    private static ExportFileKind KindOf(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".tlm" => ExportFileKind.Model,
            ".lab" => ExportFileKind.Script,
            ".data" or ".json" or ".blab" => ExportFileKind.Json,
            ".override" => ExportFileKind.Override,
            _ => ExportFileKind.Copy
        };
    }

    private static GamePlatform VersionOf(IProject project, IAsset asset)
    {
        return project is TT_Lab.Project.Project own ? own.VersionOf(asset) : GamePlatform.PS2;
    }

    private static ReleaseRecord? ReleaseOf(IProject project, GamePlatform platform) => (project as TT_Lab.Project.Project)?.ReleaseOf(platform);

    // The versions the project has a release of, for a mod of nothing
    private static List<GamePlatform> ReleasedPlatforms(IProject project)
    {
        return project is TT_Lab.Project.Project own
            ? own.Releases.Select(release => Enum.TryParse<GamePlatform>(release.Platform, out var platform) ? platform : (GamePlatform?)null).OfType<GamePlatform>().Distinct()
                .Order().ToList()
            : [];
    }

    // The core parts of the plugins the project needs, from the plugins' catalog
    private static List<CorePart> CorePartsOf(IProject project)
    {
        if (ModProviders.PluginParts is not { } provider)
        {
            return [];
        }

        var parts = new List<CorePart>();
        foreach (var (id, version) in provider.Required(project))
        {
            parts.Add(provider.Find(id, version) ?? throw new ModExportException($"TT Lab has no core part of the plugin {id} {version} to put into the mod"));
        }

        return parts;
    }

    // The package written: the preview, every file renamed, the engine's files the engine's changes staged, the plugins' core parts. A name
    // of a package the export renames left in what's written refuses it
    private static int WritePackage(ExportPlan plan, ModManifest manifest, string part, string staging, IReadOnlyList<CorePart> parts, IProgress<ExportProgress>? progress,
        CancellationToken cancel)
    {
        var count = 0;
        var left = new List<string>();
        using (var stream = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new ModPackageWriter(stream, manifest))
        {
            if (plan.Info.Preview is { } preview)
            {
                writer.Add(ModPackageLayout.PreviewEntry, preview);
                count++;
            }

            for (var index = 0; index < plan.Files.Count; index++)
            {
                cancel.ThrowIfCancellationRequested();
                var file = plan.Files[index];
                progress?.Report(new ExportProgress("Writing the mod", (double)index / plan.Files.Count));
                if (file.Kind == ExportFileKind.Copy)
                {
                    writer.AddFile(file.Entry, file.Source);
                }
                else
                {
                    writer.Add(file.Entry, Render(plan, file, left));
                }

                count++;
            }

            if (left.Count > 0)
            {
                throw new ModExportException($"Names of the project's packages are left in what the mod would have: {string.Join("; ", left.Take(6))}" +
                                             (left.Count > 6 ? $" and {left.Count - 6} more" : string.Empty), left);
            }

            foreach (var entry in manifest.Engine?.Files ?? [])
            {
                writer.AddFile(entry, Path.Combine(staging, entry.Replace('/', Path.DirectorySeparatorChar)));
                count++;
            }

            foreach (var core in parts)
            {
                var folder = ModPlugin.FolderOf(core.Id);
                writer.Add($"{folder}/{ModPackageLayout.PluginFile}", Utf8.GetBytes(core.PluginJson));
                foreach (var file in core.Files)
                {
                    writer.AddFile($"{folder}/{file.Path}", file.Source);
                }

                count += 1 + core.Files.Count;
            }

            progress?.Report(new ExportProgress("Writing the mod", 1));
            writer.Finish();
        }

        return count;
    }

    // A file as the mod has it, the URIs of the packages the export renames that are left in it noted
    private static byte[] Render(ExportPlan plan, ExportFile file, List<string> left)
    {
        var renamer = plan.Renamer;
        switch (file.Kind)
        {
            case ExportFileKind.PackageFile:
            case ExportFileKind.Metadata:
            {
                var (text, bom) = AssetLinks.ReadText(file.Source);
                var renamed = renamer.RenameMetadata(text, file.PackageAlias);
                Note(left, file, AssetLinks.UrisIn(renamed).Concat(PackageRenamer.UrisInPacks(renamed)), renamer);
                return Encode(renamed, bom);
            }
            case ExportFileKind.Override:
            {
                var renamed = renamer.RenameOverride(OverrideFile.Read(file.Source), file.DropsData).ToText();
                Note(left, file, AssetLinks.UrisIn(renamed).Concat(PackageRenamer.UrisInPacks(renamed)), renamer);
                return Utf8.GetBytes(renamed);
            }
            default:
            {
                var renamed = Renamed(renamer, plan.Project, file.Kind, file.Source, file.Asset, file.LayeredOwner);
                Note(left, file, UrisOf(file.Kind, renamed), renamer);
                return renamed;
            }
        }
    }

    // An asset's own file as the mod has it (its data, a sidecar, the project's override's data file in place of another's asset's): JSON and
    // model files with their URIs renamed, a script with its references (a layered owner's names of what isn't the game's written as URIs), a
    // file of a plugin's format by the plugin's rewriters, the rest as it is
    private static byte[] Renamed(PackageRenamer renamer, IProject project, ExportFileKind kind, string path, IAsset? asset, IAsset? layeredOwner)
    {
        switch (kind)
        {
            case ExportFileKind.Json:
            {
                var bytes = File.ReadAllBytes(path);
                return IsJsonText(bytes, out var text, out var bom) ? Encode(renamer.RenameJson(text, asset), bom) : bytes;
            }
            case ExportFileKind.Model:
                return renamer.RenameModel(File.ReadAllBytes(path));
            case ExportFileKind.Script:
            {
                var (text, bom) = AssetLinks.ReadText(path);
                return Encode(renamer.RenameScript(text, asset, layeredOwner) ?? text, bom);
            }
            case ExportFileKind.PluginFormat:
                return renamer.RenamePluginFile(LinkHolder.Of(asset!, project.ProjectPath, project.Overrides), path);
            default:
                return File.ReadAllBytes(path);
        }
    }

    // The URIs of a file as the mod has it, which the export checks it renamed: a JSON file's strings and the command packs it keeps, a model
    // file's JSON's, a script's strings
    private static IEnumerable<string> UrisOf(ExportFileKind kind, byte[] renamed)
    {
        switch (kind)
        {
            case ExportFileKind.Json:
                return IsJsonText(renamed, out var json, out _) ? AssetLinks.UrisIn(json).Concat(PackageRenamer.UrisInPacks(json)) : [];
            case ExportFileKind.Model:
                return AssetLinks.UrisInModelBytes(renamed);
            case ExportFileKind.Script:
            {
                var bom = renamed is [0xEF, 0xBB, 0xBF, ..];
                var script = Utf8.GetString(renamed, bom ? 3 : 0, renamed.Length - (bom ? 3 : 0));
                return BehaviourScriptLinks.FindLexically(script).Where(reference => reference.IsUri).Select(reference => reference.Text);
            }
            default:
                return [];
        }
    }

    // The asset's data file as its mod has it, what the IDs of graphics made of their data are worked out of (ModNames): the asset's own data
    // file the way the export writes it, or the project's override's data file in place of another's asset's
    internal static byte[] DataAsExported(PackageRenamer renamer, IProject project, IAsset asset, string path)
    {
        var replaces = project.Overrides.ProjectOverrideOf(asset)?.ReplacementPath != null;
        return Renamed(renamer, project, replaces ? KindOf(path) : KindOf(project, asset, path), path, asset, replaces ? asset : null);
    }

    private static void Note(List<string> left, ExportFile file, IEnumerable<string> uris, PackageRenamer renamer)
    {
        foreach (var uri in uris.Where(uri => renamer.Rename(uri) is { } renamed && renamed != uri).Distinct())
        {
            left.Add($"{file.Entry} has {uri}");
        }
    }

    // JSON text (UTF-8, its byte order mark kept), not a data file of another format kept as .data
    private static bool IsJsonText(byte[] bytes, out string text, out bool bom)
    {
        bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        text = string.Empty;
        var start = bytes.AsSpan(bom ? 3 : 0).IndexOfAnyExcept(" \t\r\n"u8);
        if (start < 0 || bytes[(bom ? 3 : 0) + start] is not ((byte)'{' or (byte)'['))
        {
            return false;
        }

        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static byte[] Encode(string text, bool bom) => bom ? [0xEF, 0xBB, 0xBF, ..Utf8.GetBytes(text)] : Utf8.GetBytes(text);

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{file} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
        }
    }
}
