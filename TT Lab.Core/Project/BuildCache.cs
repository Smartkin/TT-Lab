using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Overrides;

namespace TT_Lab.Project;

// Remembers which assets every build output was made from, so outputs whose assets didn't change are reused by the next build.
// An asset's fingerprint is its metadata plus its data file's contents and its overrides' files (a game's asset's values and data the
// project's package has, OverrideStore), an override file without its sidecars' changes (one of nothing else not at all) and no sidecar at
// all: a blueprint's layout never changes what's built (OverrideFile.GameHash). Assets whose data is loaded when the build starts can have
// unsaved changes so they count as changed, but for what open editors show of their files (LoadedData), which counts as changed again once
// it's edited or let go of while the build runs. The tool's own
// fingerprint covers TT Lab's code and definition files and the plugins the project needs (their IDs, versions and core parts' module
// version IDs), so updating TT Lab or one of them invalidates every output. Values an output depends on besides assets are
// recorded by their keys (a build step's step:<id> <chunk>, TrackValues) and compared with what they are now. An asset a build gives another ID
// than its own (Mods.IdRemap) has it in its fingerprint, one whose ID is made of its data the names of the project's mod it's made with
// (Mods.Export.ModNames)
internal sealed class BuildCache
{
    private const int CacheVersion = 1;
    private const string VolatileFingerprint = "VOLATILE";

    private readonly string _projectPath;
    private readonly string _manifestPath;
    private readonly AssetManager _assetManager;
    private readonly Assets.Overrides.OverrideStore? _overrides;
    private readonly Manifest _manifest;
    private readonly HashSet<LabURI> _volatileAssets;
    // Loaded data counted as its files, with the edits it had then (LoadedData)
    private readonly Dictionary<LabURI, (AbstractAssetData Data, long Edits)> _asFiles;
    private readonly Dictionary<LabURI, string> _fingerprints = new();
    private readonly Dictionary<string, Func<string, string?>> _values = new(StringComparer.Ordinal);
    // Chunks build in parallel and record what they read when they're done
    private readonly object _lock = new();

    private sealed class Manifest
    {
        public int Version { get; set; } = CacheVersion;
        public string ToolFingerprint { get; set; } = string.Empty;
        public Dictionary<string, Entry> Entries { get; set; } = new();
        public Dictionary<string, FileHash> FileHashes { get; set; } = new();
    }

    private sealed class Entry
    {
        public Dictionary<string, string> Dependencies { get; set; } = new();
        public Dictionary<string, string> Outputs { get; set; } = new();
    }

    private sealed class FileHash
    {
        public long Length { get; set; }
        public long LastWriteTicks { get; set; }
        public string Hash { get; set; } = string.Empty;

        // Of a file that could still be written again with the same time (AssetFileStamps): this build's only, the next one hashes it again
        [JsonIgnore]
        public bool IsRecent { get; init; }
    }

    private BuildCache(string projectPath, AssetManager assetManager, Manifest manifest, Assets.Overrides.OverrideStore? overrides)
    {
        _projectPath = projectPath;
        _manifestPath = Path.Combine(projectPath, "build", "cache", "manifest.ttcache");
        _assetManager = assetManager;
        _overrides = overrides;
        _manifest = manifest;
        (_volatileAssets, _asFiles) = LoadedData(assetManager);

        var toolFingerprint = ComputeToolFingerprint(assetManager);
        if (_manifest.Version == CacheVersion && _manifest.ToolFingerprint == toolFingerprint)
        {
            return;
        }

        IsReset = true;
        _manifest.Version = CacheVersion;
        _manifest.ToolFingerprint = toolFingerprint;
        _manifest.Entries.Clear();
        // What a build reads of an override file is TT Lab's code's to say, another TT Lab hashes them again
        foreach (var key in _manifest.FileHashes.Keys.Where(key => key.StartsWith(GameHashPrefix, StringComparison.Ordinal)).ToList())
        {
            _manifest.FileHashes.Remove(key);
        }
    }

    // Loaded data can have edits its files don't have, which the build reads: it counts as changed (volatile). What the open editors show has
    // what its files have while it has no edit since it was read or saved, an undone one included (another editor sharing the data can have
    // saved the edit before), and its data file is the one TT Lab read or wrote (another program's write isn't read yet): a chunk's scene open
    // for Play loads every resource of the chunk, and the start chunk was built again on every Play and Reload. Data no editor shows (whatever
    // loaded it can have changed it) and an asset never saved count as changed whatever the editors say. The edits are taken first, one made
    // later is made while the build runs (GetFingerprint)
    private static (HashSet<LabURI> Volatile, Dictionary<LabURI, (AbstractAssetData Data, long Edits)> AsFiles) LoadedData(AssetManager assetManager)
    {
        var loaded = assetManager.GetAssets().Where(asset => asset.IsLoaded && !asset.IsInternal).ToList();
        var asFiles = new Dictionary<LabURI, (AbstractAssetData Data, long Edits)>();
        if (loaded.Count > 0 && Hosting.EditorHost.Current is { } editors)
        {
            var files = new AssetFileStamps.Pass();
            foreach (var asset in loaded)
            {
                if (asset is SerializableAsset { IsUnsaved: false, LoadedData: { Disposed: false } data } && data.Edits is var edits && !data.HasUnsavedEdits
                    && files.IsAsRecorded(asset.FullDataPath))
                {
                    asFiles[asset.URI] = (data, edits);
                }
            }

            var shown = asFiles.Count == 0 ? new HashSet<LabURI>() : Hosting.MainThread.Current.Invoke(() => editors.Showing(asFiles.Keys.ToHashSet()));
            foreach (var uri in asFiles.Keys.Where(uri => !shown.Contains(uri)).ToList())
            {
                asFiles.Remove(uri);
            }
        }

        return (loaded.Select(asset => asset.URI).Where(uri => !asFiles.ContainsKey(uri)).ToHashSet(), asFiles);
    }

    // Data counted as its files is still the asset's and has no edit made since the build started: what the build read of it is what they have
    private bool IsStillAsFiles(IAsset asset)
    {
        return !_asFiles.TryGetValue(asset.URI, out var loaded)
               || asset is SerializableAsset { LoadedData: { } data } && ReferenceEquals(data, loaded.Data) && data.Edits == loaded.Edits;
    }

    // The overrides are the open project's unless others are given
    public static BuildCache Load(string projectPath, AssetManager assetManager, Assets.Overrides.OverrideStore? overrides = null)
    {
        var manifestPath = Path.Combine(projectPath, "build", "cache", "manifest.ttcache");
        Manifest? manifest = null;
        if (File.Exists(manifestPath))
        {
            try
            {
                manifest = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(manifestPath));
            }
            catch (JsonException ex)
            {
                Log.WriteLine($"Build cache is corrupted and will be rebuilt: {ex.Message}", Log.LogType.Warning);
            }
        }

        return new BuildCache(projectPath, assetManager, manifest ?? new Manifest(), overrides ?? ProjectContext.Current?.Overrides);
    }

    // Dependencies on links: a chunk's file has the links to the chunks a build leaves out dropped
    private const string LinkPrefix = "link:";
    private const string LinkKept = "kept";
    private const string LinkDropped = "dropped";

    /// <summary>
    /// The chunks the build's profile leaves out. A chunk's file is only up to date while the same of its links are dropped
    /// </summary>
    public IReadOnlySet<LabURI> ExcludedChunks { get; set; } = new HashSet<LabURI>();

    /// <summary>
    /// The IDs the build gives animations. A chunk's file is only up to date while its animations get the IDs it has them by
    /// </summary>
    public AnimationIds? AnimationIds { get; set; }

    /// <summary>
    /// Whether the cache knows nothing of the outputs the build folder has: it's new, or TT Lab changed since they were built
    /// </summary>
    public bool IsReset { get; }

    // Values recorded under the prefix (Record's values) are up to date while current gives them for what follows the prefix, null when it
    // gives none
    public void TrackValues(string prefix, Func<string, string?> current)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        ArgumentNullException.ThrowIfNull(current);
        lock (_lock)
        {
            _values[prefix] = current;
        }
    }

    public bool IsUpToDate(string key, IReadOnlyCollection<string> outputs)
    {
        lock (_lock)
        {
            return IsUpToDateLocked(key, outputs);
        }
    }

    private bool IsUpToDateLocked(string key, IReadOnlyCollection<string> outputs)
    {
        if (!_manifest.Entries.TryGetValue(key, out var entry) || entry.Outputs.Count != outputs.Count)
        {
            return false;
        }

        foreach (var output in outputs)
        {
            if (!entry.Outputs.TryGetValue(GetRelativePath(output), out var outputHash) || !File.Exists(output) || GetOutputHash(output) != outputHash)
            {
                return false;
            }
        }

        foreach (var (uri, fingerprint) in entry.Dependencies)
        {
            if (uri.StartsWith(LinkPrefix, StringComparison.Ordinal))
            {
                if (LinkState(new LabURI(uri[LinkPrefix.Length..])) != fingerprint)
                {
                    return false;
                }

                continue;
            }

            if (AnimationIds.IsKey(uri))
            {
                if (AnimationIds?.StillGives(uri, fingerprint) != true)
                {
                    return false;
                }

                continue;
            }

            if (TrackedValue(uri) is { } current)
            {
                if (current() != fingerprint)
                {
                    return false;
                }

                continue;
            }

            // What was built from loaded data may have had changes that weren't saved then or were saved since, a chunk built while
            // its scene was open looked up to date for as long as the scene stayed open
            var labUri = new LabURI(uri);
            if (fingerprint == VolatileFingerprint || !_assetManager.DoesAssetExist(labUri) || GetFingerprint(_assetManager.GetAsset(labUri)) != fingerprint)
            {
                return false;
            }
        }

        return true;
    }

    public void Record(string key, IEnumerable<IAsset> dependencies, IReadOnlyCollection<string> outputs, IEnumerable<LabURI>? linkedChunks = null,
        IReadOnlyDictionary<string, UInt32>? animations = null, IReadOnlyDictionary<string, string>? values = null)
    {
        lock (_lock)
        {
            RecordLocked(key, dependencies, outputs, linkedChunks ?? [], animations ?? new Dictionary<string, UInt32>(), values ?? new Dictionary<string, string>());
        }
    }

    private void RecordLocked(string key, IEnumerable<IAsset> dependencies, IReadOnlyCollection<string> outputs, IEnumerable<LabURI> linkedChunks,
        IReadOnlyDictionary<string, UInt32> animations, IReadOnlyDictionary<string, string> values)
    {
        var entry = new Entry();
        foreach (var dependency in dependencies.Select(GetFingerprintedAsset).Distinct())
        {
            entry.Dependencies[dependency.URI.ToString()] = GetFingerprint(dependency);
        }

        foreach (var linkedChunk in linkedChunks.Distinct())
        {
            entry.Dependencies[$"{LinkPrefix}{linkedChunk}"] = LinkState(linkedChunk);
        }

        foreach (var (animation, id) in animations)
        {
            entry.Dependencies[animation] = id.ToString("X");
        }

        foreach (var (value, fingerprint) in values)
        {
            entry.Dependencies[value] = fingerprint;
        }

        foreach (var output in outputs)
        {
            entry.Outputs[GetRelativePath(output)] = GetOutputHash(output);
        }

        _manifest.Entries[key] = entry;
    }

    private string LinkState(LabURI chunk) => ExcludedChunks.Contains(chunk) ? LinkDropped : LinkKept;

    // The value now of a key recorded under a tracked prefix, none for a key of no tracked prefix
    private Func<string?>? TrackedValue(string key)
    {
        foreach (var (prefix, current) in _values)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return () => current(key[prefix.Length..]);
            }
        }

        return null;
    }

    /// <summary>
    /// The animations every output the cache knows has (<see cref="Assets.Factory.AnimationIds.DependencyOf"/>), or the outputs of the
    /// entries given (a build that takes out what the project no longer has: an install's chunks of other mods)
    /// </summary>
    public IReadOnlyCollection<string> RecordedAnimations(IReadOnlySet<string>? entries = null)
    {
        lock (_lock)
        {
            return _manifest.Entries.Where(entry => entries == null || entries.Contains(entry.Key)).SelectMany(entry => entry.Value.Dependencies.Keys)
                .Where(AnimationIds.IsKey).ToHashSet();
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_manifestPath)!);
            var temporaryPath = _manifestPath + ".tmp";
            foreach (var key in _manifest.FileHashes.Where(file => file.Value.IsRecent).Select(file => file.Key).ToList())
            {
                _manifest.FileHashes.Remove(key);
            }

            File.WriteAllText(temporaryPath, JsonConvert.SerializeObject(_manifest));
            File.Move(temporaryPath, _manifestPath, true);
        }
    }

    // Internal assets are recreated from their owner's data, so the owner is what they depend on
    private static IAsset GetFingerprintedAsset(IAsset asset)
    {
        while (asset is { IsInternal: true, InternalOwner: not null })
        {
            asset = asset.InternalOwner;
        }

        return asset;
    }

    private string GetFingerprint(IAsset asset)
    {
        asset = GetFingerprintedAsset(asset);
        // Edited or let go of while the build runs (an instance dragged in the open scene, the scene closed), it counts as changed from then on:
        // what the build read of it can be what no file has, and recorded by its files a chunk was kept with it once the edit was undone
        if (!IsStillAsFiles(asset))
        {
            _asFiles.Remove(asset.URI);
            _volatileAssets.Add(asset.URI);
            _fingerprints.Remove(asset.URI);
        }

        if (_fingerprints.TryGetValue(asset.URI, out var fingerprint))
        {
            return fingerprint;
        }

        if (_volatileAssets.Contains(asset.URI) || asset.IsInternal)
        {
            fingerprint = VolatileFingerprint;
        }
        else
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(asset)));
            // The ID the build gives a later layer's asset of an earlier layer's ID, which what refers to it is written with (M12)
            if (Mods.IdRemap.Current?.IdOf(asset) is { } given)
            {
                hash.AppendData(Encoding.UTF8.GetBytes($"id:{given}"));
            }

            // What an ID made of the asset's data is made of: the data as the project's mod names it (Mods.Export.ModNames)
            if (asset is SerializableAsset { IdIsDataHash: true } && ProjectContext.Current is { } project && Mods.Export.ModNames.Of(project) is { } names
                && Mods.Export.ModNames.Renames(names, project, asset))
            {
                hash.AppendData(Encoding.UTF8.GetBytes($"names:{names.Key}"));
            }

            // Of a chunk's file what's the asset's: a chunk linking the chunk isn't built again for its other assets
            if (asset is SerializableAsset { IsEmbedded: true } embedded)
            {
                hash.AppendData(Encoding.UTF8.GetBytes(Assets.Chunks.EmbeddedAssets.DataOf(embedded) ?? string.Empty));
            }
            else if ((asset is Folder or Package ? null : asset.FullDataPath) is { } dataPath && File.Exists(dataPath))
            {
                hash.AppendData(Encoding.UTF8.GetBytes(GetFileHash(dataPath)));
            }

            // What the project's overrides change of a game's asset, its values and a file in place of its data. An override of nothing but
            // sidecars has no game hash: made or taken away, it changes nothing the build reads
            foreach (var file in _overrides?.FilesOf(asset) ?? [])
            {
                var fileHash = !File.Exists(file) ? "-" : IsOverrideFile(file) ? GetFileHash(file, OverrideFile.GameHash) : GetFileHash(file);
                if (fileHash.Length > 0)
                {
                    hash.AppendData(Encoding.UTF8.GetBytes(fileHash));
                }
            }

            fingerprint = Convert.ToHexString(hash.GetHashAndReset());
        }

        _fingerprints[asset.URI] = fingerprint;
        return fingerprint;
    }

    private string GetFileHash(string path) => GetFileHash(path, null);

    // Only builds write their outputs, which they've just written: hashed again by the next build, all of them would be
    private string GetOutputHash(string path) => GetFileHash(path, null, true);

    // A hash of what a build reads of the file, all of it unless it's given how, kept by its length and write time (another kind of hash of a
    // file under another key)
    private string GetFileHash(string path, Func<string, string>? hashOf, bool isOutput = false)
    {
        var info = new FileInfo(path);
        var key = hashOf == null ? Path.GetFullPath(path) : $"{GameHashPrefix}{Path.GetFullPath(path)}";
        if (_manifest.FileHashes.TryGetValue(key, out var cached) && cached.Length == info.Length && cached.LastWriteTicks == info.LastWriteTimeUtc.Ticks)
        {
            return cached.Hash;
        }

        string hash;
        if (hashOf != null)
        {
            hash = hashOf(path);
        }
        else
        {
            using var stream = File.OpenRead(path);
            hash = Convert.ToHexString(SHA256.HashData(stream));
        }

        var fileHash = new FileHash { Length = info.Length, LastWriteTicks = info.LastWriteTimeUtc.Ticks, Hash = hash, IsRecent = !isOutput && AssetFileStamps.IsRecent(info.LastWriteTimeUtc) };
        _manifest.FileHashes[key] = fileHash;
        return fileHash.Hash;
    }

    private const string GameHashPrefix = "game:";

    private static bool IsOverrideFile(string path) => path.EndsWith(OverrideFile.Extension, StringComparison.OrdinalIgnoreCase);

    private string GetRelativePath(string path) => Path.GetRelativePath(_projectPath, path);

    // Deterministic builds derive an assembly's module version ID from its contents, the definition files embedded in it included.
    // The assemblies' files can't be hashed, a single file build has none
    private static string ComputeToolFingerprint(AssetManager assetManager)
    {
        var plugins = Plugins.PluginNeeds.Fingerprint(Plugins.PluginNeeds.Of(assetManager));
        return string.Join("-", new[] { typeof(BuildCache), typeof(Twinsanity.AgentLab.AgentLabCompiler) }
            .Select(type => type.Assembly.ManifestModule.ModuleVersionId.ToString("N"))) + (plugins.Length == 0 ? string.Empty : $"+{plugins}");
    }
}
