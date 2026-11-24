using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Disposables;
using System.Threading;
using TT_Lab.AssetData;
using TT_Lab.Project;

namespace TT_Lab.Assets;

/// <summary>
/// The open project's assets by their URIs, types and game IDs (<see cref="Get"/>, or <see cref="Project.IProject.AssetManager"/>)
/// </summary>
/// <remarks>
/// <para>
/// Every member can be called from any thread: the assets are kept under a lock. The lookups give the assets themselves, not copies, and
/// an asset's data is loaded by asking the asset for it (<see cref="IAsset.GetData{T}"/>). Assets come and go only through TT Lab (opening,
/// creating, deleting and moving them); a plugin never adds or removes any here.
/// </para>
/// <para>
/// What a build looks up here while it writes a chunk or a global file (in an asset's <see cref="SerializableAsset.ResolveChunkResources"/>
/// or <see cref="AbstractAssetData.Export"/>, a build step's <see cref="Project.Build.BuildStep.ChunkResolved"/>) is what the build cache
/// keeps that file's output depending on, and changing it builds the file again. Look up what an output is made of through the lookups
/// that say so, never through a list kept on the side.
/// </para>
/// </remarks>
public class AssetManager
{
    private readonly AssetStorage _assets = [];
    private readonly AssetStorage _importAssets = [];

    // TODO: Check if locks are required to access assets for thread-safety
    private readonly object _assetAccessLock = new();

    // Builds record every asset they look up to know what their outputs depend on, it flows into tasks started while recording
    private readonly AsyncLocal<ConcurrentDictionary<IAsset, byte>?> _accessedAssets = new();

    // Creating a project imports internal assets when a write first looks them up (CreationWriter), it flows the same way
    private readonly AsyncLocal<Action<IAsset>?> _lookupHook = new();

    // Lookups a build output depends on by a value of what they find, not by the asset (Unrecorded)
    private readonly AsyncLocal<bool> _unrecorded = new();

    internal IDisposable RecordAccessedAssets(ConcurrentDictionary<IAsset, byte> accessedAssets)
    {
        var previous = _accessedAssets.Value;
        _accessedAssets.Value = accessedAssets;
        Interlocked.Increment(ref _recordings);
        return Disposable.Create(() =>
        {
            _accessedAssets.Value = previous;
            Interlocked.Decrement(ref _recordings);
        });
    }

    private int _recordings;

    // Whether any build is writing a file, on any flow
    internal bool AnyBuilding => Volatile.Read(ref _recordings) > 0;

    /// <summary>
    /// What's looked up on this flow until it's disposed isn't recorded as what a build's output depends on: the output keeps a value of
    /// what it found instead (a script's collision surface by its ID, a default particle system by its index: the build cache's value
    /// keys), so changing anything else of the asset doesn't build the output again
    /// </summary>
    internal IDisposable Unrecorded()
    {
        var previous = _unrecorded.Value;
        _unrecorded.Value = true;
        return Disposable.Create(() => _unrecorded.Value = previous);
    }

    internal IDisposable HookLookups(Action<IAsset> hook)
    {
        var previous = _lookupHook.Value;
        _lookupHook.Value = hook;
        return Disposable.Create(() => _lookupHook.Value = previous);
    }

    // A project being created writes its assets in parallel, what one write reads of another asset's data can be half written or
    // let go of right then
    internal bool IsCreating => _lookupHook.Value != null;

    // A build writing a file records what it reads on the flow it writes on
    internal bool IsBuilding => _accessedAssets.Value != null;

    private T RecordAccess<T>(T asset) where T : IAsset
    {
        RecordDependency(asset);
        _lookupHook.Value?.Invoke(asset);
        return asset;
    }

    // What the build writing a file on this flow depends on
    private void RecordDependency(IAsset asset)
    {
        if (!_unrecorded.Value)
        {
            _accessedAssets.Value?.TryAdd(asset, 0);
        }
    }

    private ImmutableList<T> RecordAccess<T>(ImmutableList<T> assets) where T : IAsset
    {
        var accessedAssets = _accessedAssets.Value;
        if (accessedAssets == null || _unrecorded.Value)
        {
            return assets;
        }

        foreach (var asset in assets)
        {
            accessedAssets.TryAdd(asset, 0);
        }

        return assets;
    }

    /// <summary>
    /// An asset, or another URI an asset is known by (a command sequence's pack aliases), got added, on the thread adding it: the project's
    /// link index follows what the project gets and loses
    /// </summary>
    internal event Action<LabURI, IAsset>? Added;

    /// <summary>
    /// An asset, or another URI it's known by, got taken out, on the thread taking it out
    /// </summary>
    internal event Action<LabURI, IAsset>? Removed;

    internal AssetManager() { }

    internal AssetManager(Dictionary<LabURI, IAsset> assets)
    {
        AddAllAssets(assets);
    }

    internal void AddAllAssets(Dictionary<LabURI, IAsset> assets)
    {
        foreach (var ass in assets)
        {
            _assets.Add(ass.Key, ass.Value);
            ForgetChunkPlaces(ass.Value);
            Added?.Invoke(ass.Key, ass.Value);
        }
    }

    // A chunk's assets are asked for their chunk at every look at their files, the chunks by their home packages and paths are made once
    private volatile Dictionary<(string Package, string Path), LevelChunk>? _chunkPlaces;
    private int _chunksChanged;

    private void ForgetChunkPlaces(IAsset asset)
    {
        if (asset is LevelChunk)
        {
            Interlocked.Increment(ref _chunksChanged);
            _chunkPlaces = null;
        }
    }

    /// <summary>
    /// The chunk of the path in the (home) package, the first one's when two have it
    /// </summary>
    internal LevelChunk? ChunkAt(LabURI package, string path)
    {
        var places = _chunkPlaces;
        if (places == null)
        {
            var version = Volatile.Read(ref _chunksChanged);
            places = new Dictionary<(string, string), LevelChunk>();
            foreach (var chunk in _assets.GetValuesByType(typeof(LevelChunk)).OfType<LevelChunk>().Where(chunk => chunk.AdditionalPath != null))
            {
                places.TryAdd((chunk.HomePackage().ToString(), chunk.AdditionalPath!), chunk);
            }

            if (version == Volatile.Read(ref _chunksChanged))
            {
                _chunkPlaces = places;
            }
        }

        return places.GetValueOrDefault((package.ToString(), path));
    }

    /// <summary>
    /// Attempts to add the asset with the specified URI and if it already exists then it doesn't get added
    /// </summary>
    /// <param name="uri">Asset's unique resource identifier</param>
    /// <param name="asset">Asset to add</param>
    /// <remarks>
    /// THIS METHOD SHOULD ONLY BE USED WHEN YOU ARE SURE THAT DUPLICATES ARE SKIPPED INTENTIONALLY.
    /// AS THIS SKIPS LOGGING A WARNING INTO A LOG CONSOLE OF TT Lab
    /// </remarks>
    internal void TryAddAsset(LabURI uri, IAsset asset)
    {
        if (KeepInScope(asset))
        {
            return;
        }

        if (_assets.ContainsKey(uri))
        {
            return;
        }

        _assets.Add(uri, asset);
        ForgetChunkPlaces(asset);
        Added?.Invoke(uri, asset);
    }

    /// <summary>
    /// Adds the asset to the manager with a specified URI
    /// </summary>
    /// <param name="uri">Asset's unique resource identifier</param>
    /// <param name="asset">Asset to add</param>
    internal void AddAsset(LabURI uri, IAsset asset)
    {
        if (KeepInScope(asset))
        {
            return;
        }

        if (_assets.ContainsKey(uri))
        {
            Log.WriteLine($"Attempted to add already existing asset {asset.Name} at {uri}! The asset was not added.", Log.LogType.Warning);
            return;
        }

        _assets.Add(uri, asset);
        ForgetChunkPlaces(asset);
        Added?.Invoke(uri, asset);
    }
    
    // Internal assets the data loaded by a build makes belong to its scope, the chunks building in parallel make their own
    private static bool KeepInScope(IAsset asset)
    {
        if (!asset.IsInternal || AssetDataScope.Current is not { } scope)
        {
            return false;
        }

        scope.AddInternalAsset(asset);
        return true;
    }

    /// <summary>
    /// Adds the asset to the manager under its URI
    /// </summary>
    /// <param name="asset">Asset to add</param>
    /// <remarks>
    /// THIS METHOD SHOULD ONLY BE USED WHEN YOU ARE SURE THAT DUPLICATES ARE SKIPPED INTENTIONALLY.
    /// AS THIS SKIPS LOGGING A WARNING INTO A LOG CONSOLE OF TT Lab
    /// </remarks>
    internal void TryAddAsset(IAsset asset)
    {
        asset.RegenerateLinks();
        TryAddAsset(asset.URI, asset);
    }

    /// <summary>
    /// Adds the asset to the manager
    /// </summary>
    /// <param name="asset">Asset to add</param>
    internal void AddAsset(IAsset asset)
    {
        asset.RegenerateLinks();
        AddAsset(asset.URI, asset);
    }

    /// <summary>
    /// Only use during the project's creation stage to delay import of embedded assets in other assets.
    /// <para>Adds an asset to delayed import stage</para>
    /// </summary>
    /// <param name="asset">Asset to add</param>
    internal void AddAssetToImport(IAsset asset)
    {
        lock (_assetAccessLock)
        {
            _importAssets.Add(asset.URI, asset);
        }
    }

    /// <summary>
    /// Removes internal assets whose owner's data is no longer loaded, the owner recreates them when its data gets loaded again
    /// </summary>
    /// <param name="keep">Assets that must stay even if their owner isn't loaded</param>
    /// <returns>Amount of removed assets</returns>
    internal int RemoveOrphanedInternalAssets(IReadOnlySet<LabURI> keep)
    {
        var removedAssets = 0;
        bool removedAny;
        // Internal assets can own other internal assets so removing an owner can orphan more of them
        do
        {
            removedAny = false;
            foreach (var asset in GetAssets())
            {
                if (!asset.IsInternal || asset.InternalOwner == null || keep.Contains(asset.URI))
                {
                    continue;
                }

                var owner = asset.InternalOwner;
                if (owner.URI != null && DoesAssetExist(owner.URI) && owner.IsLoaded)
                {
                    continue;
                }

                RemoveAsset(asset);
                removedAssets++;
                removedAny = true;
            }
        } while (removedAny);

        return removedAssets;
    }

    /// <summary>
    /// Removes the asset from the manager
    /// </summary>
    /// <param name="asset">Asset to remove</param>
    internal void RemoveAsset(IAsset asset)
    {
        // The internal assets a build's data makes are its scope's
        if (asset.IsInternal && AssetDataScope.Current is { } scope && scope.RemoveInternalAsset(asset))
        {
            return;
        }

        if (!_assets.ContainsKey(asset.URI))
        {
            Log.WriteLine($"Unable to remove unexisting asset {asset.Name} at {asset.URI}!", Log.LogType.Warning);
            return;
        }

        _assets.Remove(asset.URI);
        ForgetChunkPlaces(asset);
        Removed?.Invoke(asset.URI, asset);
    }

    /// <summary>
    /// Takes a URI the asset is also known by out, like a command sequence's behaviour packs
    /// </summary>
    internal void RemoveUri(LabURI uri)
    {
        if (_assets.TryGetValue(uri, out var asset) && _assets.Remove(uri))
        {
            Removed?.Invoke(uri, asset);
        }
    }

    /// <summary>
    /// The open project's asset manager, <see cref="ProjectContext.Current"/>'s. Throws while no project is open: check the context first
    /// where that can be
    /// </summary>
    public static AssetManager Get()
    {
        return ProjectContext.Current!.AssetManager;
    }

    private LabURI GetUriByTwinId(LabURI package, Type type, IAsset requester, UInt32 id, int? layoutId = null, bool findsVariants = true)
    {
        // Items that differ between chunks become a variant for each chunk after the first one. A requester finds the variants of its
        // chunk and the items without a variant, instances belong to their chunk without being variants
        var newAssets = NewAssetVariation?.Invoke();
        var variation = findsVariants ? VariationOf(requester, newAssets) : string.Empty;
        var candidates = _assets.GetValuesByTypeAndId(type, id).Where(f => (HasNoVariation(f, newAssets) || f.Variation == variation)
                                                                          && (layoutId != null || f.LayoutID == layoutId)).ToList();
        // The PS2 and Xbox versions' assets share IDs, only the ones of packages the requester's (home) package depends on count. Packages
        // depending on the requester's are the last resort, then for what's kept in the project's package (what the project added to the
        // game's chunks, its overrides of the game's assets) that package's and its dependencies' of its version, not the game's packages
        var matchedAssets = candidates.Where(f => IsOwnOrDependency(package, f.HomePackage())).ToList();
        if (matchedAssets.Count == 0)
        {
            matchedAssets = candidates.Where(f => DependsOn(f.HomePackage(), package)).ToList();
        }

        if (matchedAssets.Count == 0 && ExtendedPackagesOf(requester) is { Count: > 0 } extended)
        {
            matchedAssets = candidates.Where(f => extended.Contains(f.HomePackage()) && IsSameVersion(package, f.HomePackage())).ToList();
        }

        if (matchedAssets.Count == 0)
        {
            return LabURI.Empty;
        }

        // The game reuses IDs for other pictures in other chunks (a hub's 64x32 texture is a 128x64 one of a Totem scenery), so a
        // requester finds what's in its own folder first (a scenery's material its scenery's texture, a PSM's its own), then what
        // the package shares, and another chunk's folder only when nothing else has the ID. The order the assets were added in
        // decided before, which gave the hub's materials the Totem's textures. A package depending on both versions' packages finds
        // its own version's. What the project made ranks like what has no variation unless it takes the place of others for the
        // requester (an addition of the requester's chunk comes before another chunk's instance of the ID)
        var requesterFolder = requester.AdditionalPath ?? string.Empty;
        var savePathFolders = requester.SavePath.Replace('/', '\\').Split('\\');
        return matchedAssets
            .OrderByDescending(f => IsSameVersion(package, f.HomePackage()))
            .ThenByDescending(f => TakesPlaceFor(requester, f, variation, newAssets))
            .ThenByDescending(f => (f.AdditionalPath ?? string.Empty) == requesterFolder)
            .ThenByDescending(f => string.IsNullOrEmpty(f.AdditionalPath))
            .ThenByDescending(SavePathMatches)
            .ThenBy(f => (string)f.URI, StringComparer.Ordinal)
            .First().URI;

        Int32 SavePathMatches(IAsset asset)
        {
            var folders = asset.SavePath.Replace('/', '\\').Split('\\');
            return folders.Zip(savePathFolders).Count(pair => pair.First == pair.Second);
        }
    }

    private static String ChunkVariation(String? chunk)
    {
        return string.IsNullOrEmpty(chunk) ? string.Empty : chunk.Replace('\\', '_').Replace('/', '_');
    }

    // What the project makes has its own package's ID as its variation (NewAssetVariation), what a mod made the variation its manifest
    // records (the ID of the package of the project it was made in): lookups take them for none, the game's assets find them like any other
    private Boolean HasNoVariation(IAsset asset, String? newAssets) => string.IsNullOrEmpty(asset.Variation) || IsMade(asset, newAssets);

    // Made by the project, or by the mod whose package it's in
    private Boolean IsMade(IAsset asset, String? newAssets)
    {
        return !string.IsNullOrEmpty(asset.Variation) && (asset.Variation == newAssets || asset.Variation == ModVariationOf?.Invoke(asset.Package));
    }

    private String VariationOf(IAsset requester, String? newAssets)
    {
        return !HasNoVariation(requester, newAssets) ? requester.Variation : ChunkVariation(requester.Chunk);
    }

    // What takes the place of the other assets of its name or ID for the requester: the requester's chunk's variant of an asset, and for what
    // the project or a mod made what the same one made, as it did while its variation made it a variant (a mod's graph of a game graph's name
    // is the one its own scripts name). The game's assets don't take what the project or a mod made over their own
    private Boolean TakesPlaceFor(IAsset requester, IAsset asset, String variation, String? newAssets)
    {
        return !string.IsNullOrEmpty(asset.Variation)
               && (asset.Variation == variation || (IsMade(asset, newAssets) && IsMade(requester, newAssets) && asset.Variation == requester.Variation));
    }

    /// <summary>
    /// Whether lookups take the asset for one of no variation: the game's, or what the project or a mod made
    /// </summary>
    internal Boolean HasNoVariation(IAsset asset) => HasNoVariation(asset, NewAssetVariation?.Invoke());

    private Boolean DependsOn(LabURI? package, LabURI? dependency)
    {
        // Assets being created during a project's creation don't have their package yet
        if (package == null || dependency == null)
        {
            return false;
        }

        var visited = new HashSet<LabURI>();
        var pending = new Stack<LabURI>();
        pending.Push(package);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current) || !_assets.ContainsKey(current) || _assets[current] is not Package packageAsset)
            {
                continue;
            }

            foreach (var next in packageAsset.Dependencies)
            {
                if (next == dependency)
                {
                    return true;
                }

                pending.Push(next);
            }
        }

        return false;
    }

    /// <summary>
    /// The URI of the asset of the type with the game ID (<see cref="IAsset.ID"/>) the requester refers to by it, the way the game finds an
    /// item by its ID: among the assets of the requester's package and the packages it depends on (its own version's first, its chunk's own
    /// version of an item first, then the requester's folder's), else of the packages depending on it. The asset found is recorded like
    /// <see cref="GetAsset(LabURI)"/>'s, as what the build writing a file on this flow depends on
    /// </summary>
    /// <remarks>
    /// IDs aren't unique: the PS2 and Xbox versions' assets share them, and the game reuses some for other things in other chunks. Links keep
    /// URIs; this is for what only has a game ID, like the game's items being read.
    /// </remarks>
    /// <typeparam name="T">The asset type, exactly (not a type it derives from)</typeparam>
    /// <param name="requester">The asset referring to it, whose package, version and chunk decide</param>
    /// <param name="id">The game ID</param>
    /// <param name="layoutId">Null for assets that aren't a layout's instances; a layout takes layouts' instances too</param>
    /// <returns>The URI, <see cref="LabURI.Empty"/> when the requester finds none</returns>
    public LabURI GetUriByTwinId<T>(IAsset requester, UInt32 id, int? layoutId = null) where T : IAsset
    {
        // What's unpacked is made of its chunk's parts, the game reuses their IDs for others in other chunks
        if (requester is SerializableAsset { UnpackedParts: { } parts } && parts.TryGetValue((typeof(T), id), out var part))
        {
            return part;
        }

        var uri = GetUriByTwinId(requester.HomePackage(), typeof(T), requester, id, layoutId);
        // A build's output depends on the asset found whatever it does with the URI. Creation's lookup hook isn't told: unpacking finds assets
        // by their IDs for their URIs alone, and imports the internal ones a write reads as it gets them
        if (IsBuilding && uri != LabURI.Empty && _assets.TryGetValue(uri, out var asset))
        {
            RecordDependency(asset);
        }

        return uri;
    }

    /// <summary>
    /// The URI of the asset of the type with the game ID the requester refers to by it that has no variation: what links every chunk's version
    /// of an item by the one the chunks share, a chunk getting its own in its place as it's built (<see cref="LevelChunk.ItemVersions"/>)
    /// </summary>
    internal LabURI GetSharedUriByTwinId<T>(IAsset requester, UInt32 id) where T : IAsset
    {
        return GetUriByTwinId(requester.HomePackage(), typeof(T), requester, id, findsVariants: false);
    }

    // Disallow obtaining URIs by pure strings publicly
    // ReSharper disable once UnusedMember.Local
    private LabURI GetUri(string uri)
    {
        return _assets.ContainsKey((LabURI)uri) ? _assets[(LabURI)uri].URI : LabURI.Empty;
    }

    /// <summary>
    /// Whether the project has an asset of the URI (or a URI it's known by besides its own, a command sequence's packs' aliases)
    /// </summary>
    public bool DoesAssetExist(LabURI uri)
    {
        return (AssetDataScope.Current?.TryGetInternalAsset(uri, out _) ?? false) || _assets.ContainsKey(uri);
    }

    /// <summary>
    /// Get asset by its package, folder, variant(if needed) and id
    /// </summary>
    /// <param name="package"></param>
    /// <param name="type"></param>
    /// <param name="requester"></param>
    /// <param name="id"></param>
    /// <returns>Any asset</returns>
    private IAsset GetAsset(LabURI package, Type type, IAsset requester, uint id)
    {
        return RecordAccess(_assets[GetUriByTwinId(package, type, requester, id)]);
    }

    /// <summary>
    /// The asset of the URI, recorded as what the build writing a file on this flow depends on (see the class's remarks)
    /// </summary>
    /// <param name="labURI">The asset's URI, or a URI it's known by besides its own</param>
    /// <exception cref="Exception">The project has no asset of the URI (<see cref="DoesAssetExist"/>)</exception>
    public IAsset GetAsset(LabURI labURI)
    {
        if (AssetDataScope.Current is { } scope && scope.TryGetInternalAsset(labURI, out var internalAsset))
        {
            return RecordAccess(internalAsset);
        }

        return RecordAccess(_assets[labURI]);
    }

    /// <summary>
    /// The asset of the type with the game ID the requester finds from the package (<see cref="GetUriByTwinId{T}"/>'s rules with the
    /// package given in place of the requester's own), recorded like <see cref="GetAsset(LabURI)"/>
    /// </summary>
    /// <typeparam name="T">The asset type, exactly</typeparam>
    /// <param name="package">The package whose scope it's looked up in</param>
    /// <param name="requester">The asset referring to it</param>
    /// <param name="id">The game ID</param>
    /// <exception cref="Exception">Nothing has the ID there</exception>
    public T GetAsset<T>(LabURI package, IAsset requester, uint id) where T : IAsset
    {
        return (T)GetAsset(package, typeof(T), requester, id);
    }

    /// <summary>
    /// The asset of the URI as the type, <see cref="GetAsset(LabURI)"/> cast
    /// </summary>
    /// <typeparam name="T">The asset's type or one it derives from</typeparam>
    /// <param name="labURI">The asset's URI</param>
    /// <exception cref="Exception">The project has no asset of the URI</exception>
    /// <exception cref="InvalidCastException">The asset isn't a <typeparamref name="T"/></exception>
    public T GetAsset<T>(LabURI labURI) where T : IAsset
    {
        return (T)GetAsset(labURI);
    }

    /// <summary>
    /// The data of the asset of the URI, loaded when it isn't (<see cref="GetAsset(LabURI)"/>, then <see cref="IAsset.GetData{T}"/>)
    /// </summary>
    /// <typeparam name="T">The data's type</typeparam>
    /// <param name="labURI">The asset's URI</param>
    /// <exception cref="Exception">The project has no asset of the URI</exception>
    public T GetAssetData<T>(LabURI labURI) where T : AbstractAssetData
    {
        return GetAsset(labURI).GetData<T>();
    }

    /// <summary>
    /// The data of the asset of the URI, loaded when it isn't
    /// </summary>
    /// <param name="labUri">The asset's URI</param>
    /// <exception cref="Exception">The project has no asset of the URI</exception>
    public AbstractAssetData GetAssetData(LabURI labUri)
    {
        return GetAsset(labUri).GetData<AbstractAssetData>();
    }

    /// <summary>
    /// Every asset of the type in the project, of every package and both versions of the game, each once, recorded like
    /// <see cref="GetAsset(LabURI)"/>
    /// </summary>
    /// <typeparam name="T">The asset type, exactly: assets of types deriving from it aren't among them</typeparam>
    public ImmutableList<T> GetAllAssetsOf<T>() where T : IAsset
    {
        return RecordAccess(_assets.GetValuesByType(typeof(T)).Cast<T>().ToImmutableList());
    }

    /// <summary>
    /// The assets of the type related to the package (<see cref="IsRelated"/>): of the package, the packages it depends on and the ones
    /// depending on it, of its version of the game. Recorded like <see cref="GetAsset(LabURI)"/>
    /// </summary>
    /// <typeparam name="T">The asset type, exactly</typeparam>
    /// <param name="package">The package's URI</param>
    public ImmutableList<T> GetRelatedAssetsOf<T>(LabURI package) where T : IAsset
    {
        return RecordAccess(_assets.GetValuesByType(typeof(T)).Where(asset => IsRelated(package, asset.HomePackage())).Cast<T>().ToImmutableList());
    }

    /// <summary>
    /// Whether the packages are related: the same one, or one depends on the other (directly or through others), and both are of the same
    /// version of the game. A PS2 package and an Xbox one are never related
    /// </summary>
    public Boolean IsRelated(LabURI? package, LabURI? other)
    {
        return (package == other || DependsOn(package, other) || DependsOn(other, package)) && IsSameVersion(package, other);
    }

    /// <summary>
    /// The version of the game a package is of, which its project works out (<see cref="TT_Lab.Project.Project.GetPlatform"/>)
    /// </summary>
    internal Func<LabURI?, TT_Lab.Project.Project.GamePlatform>? VersionOf { get; set; }

    // A package can depend on the other version's packages to use their assets, what's related to it stays its own version's
    internal Boolean IsSameVersion(LabURI? package, LabURI? other)
    {
        return VersionOf == null || package == other || VersionOf(package) == VersionOf(other);
    }

    /// <summary>
    /// The variation of the assets the project makes, its own package's ID, which lookups take for none
    /// </summary>
    internal Func<String?>? NewAssetVariation { get; set; }

    /// <summary>
    /// The variation of what a mod made, by a package of the mod: the one its manifest records, which lookups take for none like the
    /// project's own. None for the game's and the project's packages
    /// </summary>
    internal Func<LabURI?, String?>? ModVariationOf { get; set; }

    /// <summary>
    /// The package whose assets a requester refers to past its home package's scope, of its version: the project's own for what the
    /// project added to the game's chunks and the game's assets it keeps overrides of, so its overrides of the game's scripts name graphs of
    /// the packages it depends on. The game's packages it depends on are only reached through the requester's own scope
    /// </summary>
    internal Func<IAsset, LabURI?>? ExtendedScopeOf { get; set; }

    /// <summary>
    /// The package's first dependency, the one it was made on, without recording the access like <see cref="GetAsset(LabURI)"/> does
    /// </summary>
    internal LabURI? FirstDependencyOf(LabURI package)
    {
        return _assets.TryGetValue(package, out var asset) && asset is Package { Dependencies.Count: > 0 } dependent ? dependent.Dependencies[0] : null;
    }

    /// <summary>
    /// Whether the package's assets can refer to the other package's: it's the same one or one it depends on, directly or through others.
    /// The global packages depend on nothing, so their assets only refer to their own
    /// </summary>
    public Boolean IsOwnOrDependency(LabURI? package, LabURI? other)
    {
        return package == other || DependsOn(package, other);
    }

    /// <summary>
    /// The assets of the type the requester can refer to, what a script's names find: the ones of its package and the packages it depends
    /// on, of its version, its chunk's own version of an asset in place of the asset. Recorded like <see cref="GetAsset(LabURI)"/>
    /// </summary>
    /// <typeparam name="T">The asset type, exactly</typeparam>
    /// <param name="requester">The asset referring to them</param>
    public ImmutableList<T> GetAssetsInScopeOf<T>(IAsset requester) where T : IAsset
    {
        return RecordAccess(AssetsInScopeOf<T>(requester).ToImmutableList());
    }

    /// <summary>
    /// The asset of the type the requester can refer to by the name (<see cref="IAsset.InvariantName"/>, among
    /// <see cref="GetAssetsInScopeOf{T}"/>), its own package's when a package it depends on has one of the name as well. Recorded like
    /// <see cref="GetAsset(LabURI)"/>
    /// </summary>
    /// <typeparam name="T">The asset type, exactly</typeparam>
    /// <param name="requester">The asset referring to it</param>
    /// <param name="name">The name, compared as it's written</param>
    /// <returns>The asset, null when there's none or several are left</returns>
    public T? FindByName<T>(IAsset requester, string name) where T : class, IAsset
    {
        var matches = AssetsInScopeOf<T>(requester).Where(asset => asset.InvariantName == name).ToList();
        if (matches.Count > 1)
        {
            matches = matches.Where(asset => asset.HomePackage() == requester.HomePackage()).ToList();
        }

        return matches.Count == 1 ? RecordAccess(matches[0]) : null;
    }

    private IEnumerable<T> AssetsInScopeOf<T>(IAsset requester) where T : IAsset
    {
        var home = requester.HomePackage();
        var own = PackagesInScopeOf(home);
        var extended = ExtendedPackagesOf(requester);
        var newAssets = NewAssetVariation?.Invoke();
        var variation = VariationOf(requester, newAssets);
        var candidates = _assets.GetValuesByType(typeof(T))
            .Where(asset => (own.Contains(asset.HomePackage()) || extended.Contains(asset.HomePackage())) && IsSameVersion(home, asset.HomePackage())
                            && (HasNoVariation(asset, newAssets) || asset.Variation == variation))
            .Select(asset => (Asset: (T)asset, Rank: RankOf(asset)))
            .ToList();
        // Of the assets of a name the requester finds the best ranked: its own scope's before what the project's package adds to it, then
        // what takes the place of others for it, then what has no variation, then what the project made. A game's script names the game's
        // graph of a name a mod has too, a mod's dependents the mod's
        var best = new Dictionary<string, int>();
        foreach (var (asset, rank) in candidates)
        {
            best[asset.InvariantName] = Math.Max(rank, best.GetValueOrDefault(asset.InvariantName, rank));
        }

        return candidates.Where(candidate => candidate.Rank == best[candidate.Asset.InvariantName]).Select(candidate => candidate.Asset);

        int RankOf(IAsset asset)
        {
            var tier = TakesPlaceFor(requester, asset, variation, newAssets) ? 2 : string.IsNullOrEmpty(asset.Variation) ? 1 : 0;
            return (own.Contains(asset.HomePackage()) ? 3 : 0) + tier;
        }
    }

    // The packages a requester sees past its own scope (ExtendedScopeOf): the project's package and what it depends on but the game's
    // packages, which only its own scope reaches, the global packages' scripts name their own
    private HashSet<LabURI> ExtendedPackagesOf(IAsset requester)
    {
        if (ExtendedScopeOf?.Invoke(requester) is not { } extended)
        {
            return [];
        }

        var packages = PackagesInScopeOf(extended);
        packages.RemoveWhere(package => RetailPackages.IsRetail(package));
        return packages;
    }

    /// <summary>
    /// What the requester's scope (<see cref="GetAssetsInScopeOf{T}"/>) is made of, the same for requesters of the same scope
    /// </summary>
    internal object ScopeKeyOf(IAsset requester)
    {
        var newAssets = NewAssetVariation?.Invoke();
        return (requester.HomePackage(), ExtendedScopeOf?.Invoke(requester), VariationOf(requester, newAssets), IsMade(requester, newAssets) ? requester.Variation : null);
    }

    /// <summary>
    /// What the requester's scope is made of and what it reaches, for what's kept by scope while assets come and go: its
    /// <see cref="ScopeKeyOf"/>, its version and the packages it sees, which change with their dependencies
    /// </summary>
    internal object ScopeContentKeyOf(IAsset requester)
    {
        var home = requester.HomePackage();
        var packages = PackagesInScopeOf(home);
        packages.UnionWith(ExtendedPackagesOf(requester));
        return (ScopeKeyOf(requester), VersionOf?.Invoke(home), string.Join('|', packages.Select(package => package.ToString()).Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// Whether the requester's scope (<see cref="GetAssetsInScopeOf{T}"/>) reaches the asset's package: its own package, one it depends on
    /// or what it sees past them, of its version
    /// </summary>
    internal bool IsInScopeOf(IAsset requester, IAsset asset)
    {
        var home = requester.HomePackage();
        var assetHome = asset.HomePackage();
        return (PackagesInScopeOf(home).Contains(assetHome) || ExtendedPackagesOf(requester).Contains(assetHome)) && IsSameVersion(home, assetHome);
    }

    // The package and every package it depends on. Assets being created during a project's creation don't have their package yet
    private HashSet<LabURI> PackagesInScopeOf(LabURI? package)
    {
        var packages = new HashSet<LabURI>();
        if (package == null)
        {
            return packages;
        }

        var pending = new Stack<LabURI>();
        pending.Push(package);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!packages.Add(current) || !_assets.TryGetValue(current, out var asset) || asset is not Package dependent)
            {
                continue;
            }

            foreach (var next in dependent.Dependencies)
            {
                pending.Push(next);
            }
        }

        return packages;
    }

    /// <summary>
    /// Every asset of the type in the project, each once, recorded like <see cref="GetAsset(LabURI)"/>
    /// </summary>
    /// <param name="type">The asset type, exactly: assets of types deriving from it aren't among them</param>
    public ImmutableList<IAsset> GetAllAssetsOf(Type type)
    {
        Debug.Assert(type.IsAssignableTo(typeof(IAsset)), $"Given type {type.Name} must implement IAsset");
        return RecordAccess(_assets.GetValuesByType(type).ToImmutableList());
    }

    /// <summary>
    /// The URIs of every asset of the type, not recorded as what a build depends on
    /// </summary>
    /// <typeparam name="T">The asset type, exactly</typeparam>
    public ImmutableList<LabURI> GetAllAssetUrisOf<T>() where T : IAsset
    {
        return _assets.GetValuesByType(typeof(T)).Select(asset => asset.URI).ToImmutableList();
    }
        
    /// <summary>
    /// The URI of every asset of the project, each asset's own once, not recorded as what a build depends on
    /// </summary>
    public ImmutableList<LabURI> GetAllAssetUris()
    {
        // An asset is kept under every URI it's known by (a command sequence's packs' aliases), its own once
        return _assets.Values.Distinct().Select(asset => asset.URI).ToImmutableList();
    }

    /// <summary>
    /// The URIs of every asset of the type, not recorded as what a build depends on
    /// </summary>
    /// <param name="type">The asset type, exactly</param>
    public ImmutableList<LabURI> GetAllAssetUrisOf(Type type)
    {
        Debug.Assert(type.IsAssignableTo(typeof(IAsset)), $"Given type {type.Name} must implement IAsset");
        return _assets.GetValuesByType(type).Select(asset => asset.URI).ToImmutableList();
    }

    /// <summary>
    /// Every asset of the project, each once, not recorded as what a build depends on
    /// </summary>
    public ImmutableList<IAsset> GetAssets() { return _assets.Values.Distinct().ToImmutableList(); }

    /// <summary>
    /// 
    /// </summary>
    /// <returns>All assets queued for delayed import stage</returns>
    internal ImmutableList<IAsset> GetAssetsToImport()
    {
        lock (_assetAccessLock)
        {
            var immut = _importAssets.Values.Distinct().ToImmutableList();
            _importAssets.Clear();
            return immut;
        }
    }
}