using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets.Chunks;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Util;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// A layer of overrides of the game's assets: the folder its override files are in, each where its asset is in its package, the package
/// the layer is of and whether TT Lab writes it (the project's own package) or only reads it (a mod's, <see cref="Mods.ModLayers"/>)
/// </summary>
internal sealed record OverrideLayer(string Name, LabURI Package, string Root, bool IsWritable)
{
    /// <summary>
    /// The mods' packages whose assets the layer overrides past the game's: a mod's layer the ones of the mods it depends on, none for the
    /// project's own, which overrides every mod's
    /// </summary>
    public IReadOnlySet<string>? ModPackages { get; init; }
}

/// <summary>
/// A layer's override of one asset: its file, what it changes in the asset's metadata and in its data, and the data file next to it that
/// takes the place of the data below
/// </summary>
internal sealed class LayerOverride
{
    internal LayerOverride(OverrideLayer layer, string filePath, OverrideFile @override, OverrideDelta applicable, string? replacementPath,
        string? replacementLoadPath, IReadOnlyDictionary<string, OverrideDelta>? sidecars = null, LabURI? chunk = null)
    {
        Chunk = chunk;
        Layer = layer;
        FilePath = filePath;
        Override = @override;
        (Metadata, Data) = applicable.SplitData();
        ReplacementPath = replacementPath;
        ReplacementLoadPath = replacementLoadPath;
        Sidecars = sidecars ?? new Dictionary<string, OverrideDelta>();
    }

    public OverrideLayer Layer { get; }

    public string FilePath { get; }

    /// <summary>
    /// The chunk whose override file it's in, for what a chunk's file keeps: it has no file of its own, several share a file
    /// </summary>
    public LabURI? Chunk { get; }

    /// <summary>
    /// The file as it was read, its entry of an asset a chunk's file keeps
    /// </summary>
    public OverrideFile Override { get; }

    /// <summary>
    /// What it changes in the asset's metadata, without what no override changes (<see cref="OverrideStore"/>)
    /// </summary>
    public OverrideDelta Metadata { get; }

    /// <summary>
    /// What it changes in the asset's data, under <see cref="AssetOverrides.DataProperty"/>
    /// </summary>
    public OverrideDelta Data { get; }

    /// <summary>
    /// The data file that takes the place of the data below, none when the layer has none of its own
    /// </summary>
    public string? ReplacementPath { get; }

    /// <summary>
    /// What it changes in the asset's sidecars by their extensions, the ones the asset's type keeps (<see cref="IAsset.SidecarExtensions"/>)
    /// </summary>
    public IReadOnlyDictionary<string, OverrideDelta> Sidecars { get; }

    // Relative to the project's folder, like an asset's own data file
    internal string? ReplacementLoadPath { get; }
}

/// <summary>
/// What a layer added to a chunk: where it's kept and its element
/// </summary>
internal sealed record AddedResource(OverrideLayer Layer, string FilePath, LabURI Chunk, AddedElement Element);

/// <summary>
/// An asset, or its data, that its own file reads into but the values of a layer's override don't: names the override's file
/// </summary>
internal sealed class OverrideValuesException(string overrideFile, string message, Exception inner) : ProjectException(message, inner)
{
    // Newtonsoft ends its messages with where in the text it was, which is in neither file once the layers' values are in it
    private static readonly Regex Position = new(@", line \d+, position \d+\.$", RegexOptions.Compiled);

    public string OverrideFile { get; } = overrideFile;

    internal static OverrideValuesException Of(LayerOverride layer, Exception exception)
    {
        var reason = Position.Replace(exception.Message, ".");
        return new OverrideValuesException(layer.FilePath, $"{layer.FilePath} has values {layer.Override.Asset} can't be read with: {reason}", exception);
    }
}

/// <summary>
/// The overrides of the game's assets and of its mods' the project has by the assets they override: the mods' layers, read-only, then its
/// own package's override files, the project layer (<see cref="Mods.ModLayers"/>)
/// </summary>
/// <remarks>
/// Opening the project reads every override file before the assets (<see cref="Scan"/>), and the assets' metadata
/// (<see cref="AssetFiles.ReadMetadata(string, OverrideStore?, Type?)"/>) and data (<see cref="AbstractAssetData.Load"/>) are read with their
/// layers' values put in: the assets the project has and their loaded data are the effective ones, and a replacement data file takes the
/// place of the asset's own (<see cref="SerializableAsset.FullDataPath"/>). An override applies to the project's asset of its URI and type: a
/// file of an asset the project doesn't have, of another type than its asset or of an asset its layer doesn't override (the project's
/// layer the game's and every mod's assets, a mod's the game's and the ones of the mods it depends on) is an orphan, kept,
/// told and applied to nothing (an asset of its URI and type the project reads later takes its values, as opening the project again would
/// give them). What a file has that no override changes (what makes the asset an asset of its package, links to no asset) is told and left
/// out. Thread-safe: the index is replaced whole and read without a lock, the baselines are kept under a lock of their own
/// </remarks>
internal sealed class OverrideStore
{
    private const int BaselinesKept = 32;

    private readonly IProject _project;
    private readonly object _indexLock = new();
    private readonly ConcurrentDictionary<LabURI, object> _writeLocks = new();
    // What was told about a file once: a data file's values are applied whenever its data is loaded
    private readonly ConcurrentDictionary<string, byte> _told = new(StringComparer.Ordinal);
    private readonly Baselines _baselines = new(BaselinesKept);
    private volatile Dictionary<LabURI, LayerOverride[]> _index = new();
    private volatile IReadOnlyList<OverrideLayer>? _layers;
    private volatile IReadOnlyList<string> _unlayered = [];
    private volatile Dictionary<LabURI, AddedResource> _added = new();
    // What override files that went held: the place of a chunk's says only the chunk
    private readonly ConcurrentDictionary<string, LabURI[]> _heldByGoneFiles = new(AssetFileStamps.PathComparer);
    // The project's assets are read, the overrides of what it doesn't have are orphans
    private volatile bool _assetsRead;

    public OverrideStore(IProject project)
    {
        _project = project;
    }

    /// <summary>
    /// The layers in the order they apply in, the project's own last
    /// </summary>
    public IReadOnlyList<OverrideLayer> Layers => _layers ??= MakeLayers();

    /// <summary>
    /// The layers have no overrides
    /// </summary>
    public bool IsEmpty => _index.Count == 0;

    /// <summary>
    /// The assets the layers have overrides of, whether the project has them or not
    /// </summary>
    internal IReadOnlyCollection<LabURI> LayeredAssets => _index.Keys.ToList();

    /// <summary>
    /// What the layers added to chunks, read with the project's assets
    /// </summary>
    internal IReadOnlyCollection<AddedResource> Added => _added.Values.ToList();

    /// <summary>
    /// What a layer added to a chunk of the URI, none when no layer did
    /// </summary>
    internal AddedResource? AddedOf(LabURI uri) => _added.GetValueOrDefault(uri);

    /// <summary>
    /// The override files applied to nothing: of assets the project doesn't have, of another type than their asset, or of assets that
    /// aren't the game's, as the project's assets are now
    /// </summary>
    public IReadOnlyList<string> Orphans
    {
        get
        {
            var orphans = new List<string>(_unlayered);
            foreach (var (uri, overrides) in _index)
            {
                var type = AssetTypeOf(uri);
                orphans.AddRange(overrides.Where(@override => type == null || TypeOf(@override) != type).Select(@override => @override.FilePath));
            }

            return orphans.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    /// The layers' overrides of the assets changed, raised by what changes them once the assets have their values
    /// </summary>
    public event Action<IReadOnlyCollection<IAsset>>? LayerChanged;

    /// <summary>
    /// Any project's <see cref="LayerChanged"/>, on the thread changing them: what shows the open project's assets follows it whichever
    /// project that is (TT Lab's editors, connected once per process)
    /// </summary>
    public static event Action<OverrideStore, IReadOnlyCollection<IAsset>>? AnyLayerChanged;

    internal void TellLayerChanged(IReadOnlyCollection<IAsset> assets)
    {
        LayerChanged?.Invoke(assets);
        AnyLayerChanged?.Invoke(this, assets);
    }

    // The mods' layers in the project's order, then the project's own package's folder (a package named after the project), which a composed
    // project doesn't have
    private IReadOnlyList<OverrideLayer> MakeLayers() => Mods.ModLayers.Of(_project);

    /// <summary>
    /// The place of a layer's override file of the asset: where the asset's files are in its package, under the layer's folder
    /// </summary>
    public static string PathOf(OverrideLayer layer, LabURI asset)
    {
        var uri = asset.ToString();
        var name = uri[(uri.LastIndexOf('/') + 1)..];
        var folder = asset.GetFilePathInPackage().Replace('/', Path.DirectorySeparatorChar);
        return Path.Combine(layer.Root, asset.GetPackageName(), folder, $"{name}{OverrideFile.Extension}");
    }

    /// <summary>
    /// The place of a layer's override file of the asset's changes: its own, or its chunk's for an asset a chunk's file keeps
    /// </summary>
    public static string PathOf(OverrideLayer layer, IAsset asset) => PathOf(layer, UriOfFile(asset));

    /// <summary>
    /// The asset the override file holding the asset's changes is of: a chunk has one file of them
    /// </summary>
    internal static LabURI UriOfFile(IAsset asset)
    {
        if (asset is not SerializableAsset { IsEmbedded: true } embedded)
        {
            return asset.URI;
        }

        if (embedded.OwnerChunk is { } chunk)
        {
            return chunk.URI;
        }

        var path = embedded.Chunk.Replace('\\', '/');
        return new LabURI($"{embedded.HomePackage()}/{path}/{path[(path.LastIndexOf('/') + 1)..]}");
    }

    // The game's packages and the mods' are layered: an override of an asset of the project's own packages has nothing below it. A mod's layer
    // only overrides the assets of the mods it depends on, which come before it
    private bool CanOverride(OverrideLayer layer, LabURI asset)
    {
        if (RetailPackages.IsRetail(asset))
        {
            return true;
        }

        return _project.ModOf(asset) != null && (layer.ModPackages == null || layer.ModPackages.Contains(asset.GetPackageName()));
    }

    /// <summary>
    /// Reads every layer's override files into the index, before the project's assets are read. A file that isn't an override file fails
    /// the opening, naming it, like an asset's file that can't be read
    /// </summary>
    internal void Scan()
    {
        var layers = MakeLayers();
        var read = new ConcurrentBag<(int Layer, LayerOverride Override)>();
        var unlayered = new ConcurrentBag<string>();
        var added = new ConcurrentBag<AddedResource>();
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (!Directory.Exists(layer.Root))
            {
                continue;
            }

            var layerIndex = i;
            var files = Directory.GetFiles(layer.Root, $"*{OverrideFile.Extension}", SearchOption.AllDirectories);
            Parallel.ForEach(files, file =>
            {
                OverrideFile @override;
                try
                {
                    @override = OverrideFile.Read(file);
                }
                catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    throw new ProjectException($"{file} couldn't be read: {ex.Message}", ex);
                }

                var (entries, additions, leftOut) = Read(layer, file, @override);
                foreach (var entry in entries)
                {
                    read.Add((layerIndex, entry));
                }

                foreach (var addition in additions)
                {
                    added.Add(addition);
                }

                if (leftOut)
                {
                    unlayered.Add(file);
                }
            });
        }

        var index = new Dictionary<LabURI, LayerOverride[]>();
        foreach (var asset in read.GroupBy(pair => pair.Override.Override.Asset))
        {
            index[asset.Key] = asset.GroupBy(pair => pair.Layer).OrderBy(layer => layer.Key).Select(layer => Choose(layer.Select(pair => pair.Override).ToList())).ToArray();
        }

        lock (_indexLock)
        {
            _layers = layers;
            _index = index;
            _unlayered = unlayered.Order(StringComparer.Ordinal).ToList();
            _added = added.OrderBy(addition => addition.FilePath, StringComparer.Ordinal).GroupBy(addition => addition.Element.Uri).ToDictionary(group => group.Key, group => group.First());
            _assetsRead = false;
        }

        _baselines.Clear();
    }

    // What an override file has: its asset's override, what it changes of what the chunk's file keeps each by itself, what it added to the
    // chunk, and whether it has anything that isn't applied (it's told as an orphan)
    private (List<LayerOverride> Entries, List<AddedResource> Added, bool LeftOut) Read(OverrideLayer layer, string file, OverrideFile @override)
    {
        var entries = new List<LayerOverride>();
        var added = new List<AddedResource>();
        var leftOut = false;
        var isOnlyChunks = !@override.ChangesItsAsset && (@override.Resources.Count > 0 || @override.Added.Count > 0);
        if (!isOnlyChunks || !CanOverride(layer, @override.Asset))
        {
            if (Entry(layer, file, @override) is { } own)
            {
                entries.Add(own);
            }
            else
            {
                leftOut = true;
            }
        }

        foreach (var resource in @override.Resources.Values)
        {
            if (!IsOfChunk(@override.Asset, resource.Asset))
            {
                Tell($"outside|{file}|{resource.Asset}", $"{file} changes {resource.Asset}, which isn't of the chunk {@override.Asset}: it's kept and not applied");
                leftOut = true;
            }
            else if (Entry(layer, file, resource, @override.Asset) is { } entry)
            {
                entries.Add(entry);
            }
            else
            {
                leftOut = true;
            }
        }

        foreach (var element in @override.Added)
        {
            if (element.Package != layer.Package || !IsOfChunk(@override.Asset, element.Uri))
            {
                Tell($"outside|{file}|{element.Uri}", $"{file} adds {element.Uri}, which isn't {layer.Name}'s or isn't of the chunk {@override.Asset}: it's kept and not read");
                leftOut = true;
                continue;
            }

            added.Add(new AddedResource(layer, file, @override.Asset, element));
        }

        return (entries, added, leftOut);
    }

    // Whether the URI is in the folder of the chunk: its package's, or what a layer added to it under the name of the package the chunk is of
    internal static bool IsOfChunk(LabURI chunk, LabURI uri)
    {
        var folder = chunk.GetFilePathInPackage();
        var path = uri.GetFilePathInPackage();
        return folder.Length > 0 && (path.StartsWith($"{folder}/", StringComparison.Ordinal) || path.StartsWith($"{chunk.GetPackageName()}/{folder}/", StringComparison.Ordinal));
    }

    // The file of a layer's override of one of the game's assets, none for another asset
    private LayerOverride? Entry(OverrideLayer layer, string file, OverrideFile @override, LabURI? chunk = null)
    {
        if (!CanOverride(layer, @override.Asset))
        {
            Tell($"unlayered|{file}", layer.IsWritable
                ? $"{file} overrides {@override.Asset}, which isn't an asset of the game's packages or of a mod's: it's kept and not applied"
                : $"{file} overrides {@override.Asset}, which isn't an asset of the game's packages or of a mod {layer.Name} depends on: it's not applied");
            return null;
        }

        string? replacement = null;
        if (@override.Data is { } data)
        {
            // A file next to the override, the text could name any
            if (data.File.Length == 0 || data.File is "." or ".." || data.File.IndexOfAny(['/', '\\']) >= 0 || Path.GetFileName(data.File) != data.File)
            {
                Tell($"replacement|{file}", $"{file} names its data file {data.File}, which isn't a file next to it: the data below it is read");
            }
            else
            {
                replacement = Path.Combine(Path.GetDirectoryName(file)!, data.File);
                // The asset's data is what the user made of it, the data below isn't read in its place: reading it fails until it's there
                if (!File.Exists(replacement))
                {
                    Tell($"missing|{replacement}", $"{file} names its data file {data.File}, which isn't there: {@override.Asset}'s data can't be read until it is");
                }
            }
        }

        return new LayerOverride(layer, file, @override, Applicable(file, @override), replacement,
            replacement == null ? null : Path.GetRelativePath(_project.ProjectPath, replacement), ApplicableSidecars(file, @override), chunk);
    }

    // The sidecars' changes of the extensions the asset's type keeps, the others told and left out. Their paths are the sidecar's own JSON's,
    // which has no links
    private IReadOnlyDictionary<string, OverrideDelta> ApplicableSidecars(string file, OverrideFile @override)
    {
        if (@override.Sidecars.Count == 0)
        {
            return new Dictionary<string, OverrideDelta>();
        }

        var kept = TypeKeys.ResolveAsset(@override.Type) is { } assetType ? AssetFileKinds.SidecarExtensionsOf(assetType) : [];
        var applicable = new Dictionary<string, OverrideDelta>(StringComparer.Ordinal);
        foreach (var (extension, delta) in @override.Sidecars)
        {
            if (kept.Contains(extension))
            {
                applicable[extension] = delta;
            }
            else
            {
                Tell($"sidecar|{file}|{extension}", $"{file} changes {@override.Asset}'s {extension} file, which an asset of its type doesn't have: it's left out");
            }
        }

        return applicable;
    }

    // What no override changes is left out of what's applied and told: what makes the asset an asset of its package, which the package's
    // document doesn't have (OverrideDocuments.IsValue: an asset of another URI, references the project's assets keep themselves), and values
    // that aren't what the asset's types read as links where they have them (ListRules.HasBadLink: LabURI makes one of a plain string and
    // asserts its prefix, which ends a Debug build). An override file is anyone's text, mods' layers too
    private OverrideDelta Applicable(string file, OverrideFile @override)
    {
        var assetType = TypeKeys.ResolveAsset(@override.Type);
        var rules = assetType == null ? ListRules.None : ListRules.For(assetType, AssetFiles.DataTypeOf(assetType));
        var leftOut = new List<string>();
        var applicable = Applicable(@override.Delta, path => FirstMember(path) is not { } member || OverrideDocuments.IsValue(assetType, member), rules, leftOut, null);
        if (leftOut.Count > 0)
        {
            Tell($"left out|{file}|{@override.Asset}", $"{file} changes what no override of {@override.Asset} changes, or has what isn't a link to an asset where it has links, " +
                                     $"which is left out: {string.Join(", ", leftOut)}");
        }

        return applicable;
    }

    // The scope names the element of a keyed list the delta's paths start at, the rules are of what the paths start at
    private static OverrideDelta Applicable(OverrideDelta delta, Func<string, bool> isValue, ListRules rules, List<string> leftOut, string? scope)
    {
        string Named(string path) => scope == null ? path : $"{path} of {scope}";

        var applicable = new OverrideDelta();
        foreach (var (path, value) in delta.Set)
        {
            if (!isValue(path))
            {
                leftOut.Add(Named(path));
            }
            else if (ListRules.HasBadLink(value, rules.TypeAt(path)))
            {
                leftOut.Add(Named(path));
            }
            else
            {
                applicable.Set[path] = value;
            }
        }

        foreach (var path in delta.Unset)
        {
            if (isValue(path))
            {
                applicable.Unset.Add(path);
            }
            else
            {
                leftOut.Add(Named(path));
            }
        }

        foreach (var (path, list) in delta.Lists)
        {
            if (!isValue(path))
            {
                leftOut.Add(Named(path));
                continue;
            }

            var kept = new ListDelta();
            kept.Remove.UnionWith(list.Remove);
            var elementType = ListRules.ElementTypeOf(rules.TypeAt(path));
            foreach (var element in list.Add)
            {
                if (ListRules.HasBadLink(element, elementType))
                {
                    leftOut.Add($"an element added to {Named(path)}");
                }
                else
                {
                    kept.Add.Add(element);
                }
            }

            var elementRules = list.Change.Count > 0 ? rules.Within(null, path, null) : ListRules.None;
            foreach (var (key, change) in list.Change)
            {
                if (Applicable(change, _ => true, elementRules, leftOut, $"{key} in {Named(path)}") is { IsEmpty: false } applicableChange)
                {
                    kept.Change[key] = applicableChange;
                }
            }

            if (!kept.IsEmpty)
            {
                applicable.Lists[path] = kept;
            }
        }

        return applicable;
    }

    // The member of the asset's document the path is in, none for a path that doesn't read (applying it tells so)
    private static string? FirstMember(string path)
    {
        try
        {
            return AssetOverrides.Segments(path) is [var first, ..] && !first.StartsWith('[') ? first[1..] : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // Of a layer's files of one asset the one where the asset's override goes, else the first by its path. The others are told and left out,
    // and so is where the one applied is when that isn't its place
    private LayerOverride Choose(List<LayerOverride> files)
    {
        var asset = files[0].Override.Asset;
        var expected = PathOf(files[0].Layer, files[0].Chunk ?? asset);
        var ordered = files.OrderBy(file => IsAt(file.FilePath, expected) ? 0 : 1).ThenBy(file => file.FilePath, StringComparer.Ordinal).ToList();
        var chosen = ordered[0];
        foreach (var other in ordered.Skip(1))
        {
            Tell($"duplicate|{other.FilePath}", $"{other.FilePath} is another override of {asset} ({chosen.FilePath}), it's left out");
        }

        if (!IsAt(chosen.FilePath, expected))
        {
            Tell($"misplaced|{chosen.FilePath}", $"{chosen.FilePath} overrides {asset}, whose override goes in {expected}: it's applied from where it is");
        }

        return chosen;
    }

    // Folders can be named in another case than the URI names them (DirectoryCase)
    private static bool IsAt(string file, string expected) => string.Equals(Path.GetFullPath(file), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Tells the override files of assets the project doesn't have or of another type than their asset, once its assets are read
    /// </summary>
    internal void CheckAssets(AssetManager assets)
    {
        _assetsRead = true;
        foreach (var (uri, overrides) in _index)
        {
            TellOrphans(uri, overrides, assets.DoesAssetExist(uri) ? assets.GetAsset(uri).GetType() : null);
        }
    }

    private void TellOrphans(LabURI uri, IEnumerable<LayerOverride> overrides, Type? assetType)
    {
        foreach (var @override in overrides)
        {
            if (assetType == null)
            {
                Tell($"orphan|{@override.FilePath}", $"{@override.FilePath} overrides {uri}, which the project doesn't have: it's kept and applied to nothing");
                continue;
            }

            IsOfType(@override, assetType);
        }
    }

    // The type of the project's asset of the URI, none when it has none
    private Type? AssetTypeOf(LabURI uri)
    {
        var assets = _project.AssetManager;
        try
        {
            return assets.DoesAssetExist(uri) ? assets.GetAsset(uri).GetType() : null;
        }
        catch (KeyNotFoundException)
        {
            // Taken out of the project meanwhile
            return null;
        }
    }

    private static Type? TypeOf(LayerOverride @override) => TypeKeys.ResolveAsset(@override.Override.Type);

    /// <summary>
    /// The layers' overrides of the project's asset of the URI, in the order they apply in: of its type, all of them when the project has no
    /// asset of the URI (they're applied to nothing)
    /// </summary>
    public IReadOnlyList<LayerOverride> DeltasOf(LabURI uri)
    {
        if (!_index.TryGetValue(uri, out var overrides))
        {
            return [];
        }

        return AssetTypeOf(uri) is { } type ? LayersOf(uri, type) : overrides;
    }

    /// <summary>
    /// The layers' overrides of an asset of the type, what's of another type left out and told
    /// </summary>
    internal IReadOnlyList<LayerOverride> LayersOf(LabURI uri, Type assetType)
    {
        if (!_index.TryGetValue(uri, out var overrides))
        {
            return [];
        }

        return overrides.All(@override => IsOfType(@override, assetType)) ? overrides : overrides.Where(@override => IsOfType(@override, assetType)).ToList();
    }

    // An internal asset has none, its owner's data makes it
    private IReadOnlyList<LayerOverride> LayersOf(IAsset asset)
    {
        return _index.Count == 0 || asset.IsInternal ? [] : LayersOf(asset.URI, asset.GetType());
    }

    private bool IsOfType(LayerOverride @override, Type assetType)
    {
        if (TypeOf(@override) == assetType)
        {
            return true;
        }

        Tell($"type|{@override.FilePath}", $"{@override.FilePath} overrides {@override.Override.Asset} as {@override.Override.Type}, the project's asset is {TypeKeys.KeyOf(assetType)}: it's kept and not applied");
        return false;
    }

    /// <summary>
    /// Whether the project's own layer overrides the asset
    /// </summary>
    public bool HasProjectOverride(IAsset asset) => ProjectOverrideOf(asset) != null;

    /// <summary>
    /// The project's own layer's override of the asset, none when it has none
    /// </summary>
    public LayerOverride? ProjectOverrideOf(IAsset asset) => LayersOf(asset).LastOrDefault(@override => @override.Layer.IsWritable);

    /// <summary>
    /// The topmost layer that has the value at the path of the asset's document (<see cref="OverrideDocuments.Package"/>): whose override
    /// changes it, a value in it or the value it's in, or for a value of the data the layer whose data file the data is. None when it's the
    /// asset's own file's
    /// </summary>
    public OverrideLayer? SetterOf(IAsset asset, string path) => SetterOf(asset, path, false);

    /// <summary>
    /// The topmost layer below the project's own that has the value (<see cref="SetterOf(IAsset, string)"/>): whose value putting the
    /// layers' value back gives, a mod's, none for the asset's own file's
    /// </summary>
    public OverrideLayer? SetterBelowProject(IAsset asset, string path) => SetterOf(asset, path, true);

    private OverrideLayer? SetterOf(IAsset asset, string path, bool belowProject)
    {
        var layers = LayersOf(asset);
        var isData = AssetOverrides.IsDataPath(path);
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            var layer = layers[i];
            if (belowProject && layer.Layer.IsWritable)
            {
                continue;
            }

            if (Changes(layer.Metadata, path) || Changes(layer.Data, path) || (isData && layer.ReplacementPath != null))
            {
                return layer.Layer;
            }
        }

        return null;

        static bool Changes(OverrideDelta delta, string path) => delta.Set.Keys.Concat(delta.Unset).Concat(delta.Lists.Keys).Any(changed => JsonPaths.Overlap(path, changed));
    }

    /// <summary>
    /// The data file that takes the place of the asset's: the replacement of the topmost layer with one, none when no layer has one
    /// </summary>
    public string? ReplacementPath(IAsset asset) => Replacement(asset)?.ReplacementPath;

    // Its path relative to the project's folder, the way an asset's own data file is
    internal string? ReplacementLoadPath(IAsset asset) => Replacement(asset)?.ReplacementLoadPath;

    private LayerOverride? Replacement(IAsset asset) => LayersOf(asset).LastOrDefault(@override => @override.ReplacementPath != null);

    /// <summary>
    /// The layers' files of the asset, their override files and the data files that take the place of its data, in the order of the layers
    /// </summary>
    public IReadOnlyList<string> FilesOf(IAsset asset)
    {
        var files = new List<string>();
        foreach (var @override in LayersOf(asset))
        {
            files.Add(@override.FilePath);
            if (@override.ReplacementPath != null)
            {
                files.Add(@override.ReplacementPath);
            }
        }

        return files;
    }

    /// <summary>
    /// The layers that change the asset's data with values: from the topmost one whose data file takes the place of the data below on (a
    /// replacement is the data of its layer, the layer's values go over it), the ones with values in its data
    /// </summary>
    internal IReadOnlyList<LayerOverride> DataValuesOf(IAsset asset) => DataLayers(LayersOf(asset));

    private static IReadOnlyList<LayerOverride> DataLayers(IReadOnlyList<LayerOverride> layers)
    {
        var from = 0;
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            if (layers[i].ReplacementPath != null)
            {
                from = i;
                break;
            }
        }

        return layers.Skip(from).Where(layer => !layer.Data.IsEmpty).ToList();
    }

    /// <summary>
    /// The asset's data as JSON the way its layers make it, its data file's with their values, without loading it: none when it has no data
    /// file. For data kept as JSON the default way, the data's type tells what its keyed lists are kept by (the loaded data's, else the
    /// data class named after the asset's type)
    /// </summary>
    public JToken? EffectiveDataDocument(IAsset asset, Type? dataType = null)
    {
        JToken data;
        if (asset is SerializableAsset { IsEmbedded: true } embedded)
        {
            if (EmbeddedAssets.DataOf(embedded) is not { } text)
            {
                return null;
            }

            data = AssetFiles.ParseToken(text);
        }
        else
        {
            var path = asset.FullDataPath;
            if (!File.Exists(path))
            {
                return null;
            }

            data = AssetFiles.ReadJson(path);
        }

        var layers = DataValuesOf(asset);
        return layers.Count == 0 ? data : WithDataValues(data, asset, dataType ?? AssetFiles.DataTypeOf(asset), layers);
    }

    /// <summary>
    /// The data's JSON with the layers' values put in, the data as loading it reads it (<see cref="AbstractAssetData.Load"/>): changed in
    /// place, where nothing else holds it
    /// </summary>
    internal JToken WithDataValues(JToken data, IAsset asset, Type? dataType, IReadOnlyList<LayerOverride> layers)
    {
        var document = new JObject { [AssetOverrides.DataProperty] = data };
        Apply(document, asset.URI, ListRules.For(asset.GetType(), dataType), layers.Select(layer => (layer.Layer, layer.Data)));
        return document[AssetOverrides.DataProperty]!;
    }

    /// <summary>
    /// The asset's sidecar of the extension (<see cref="IAsset.SidecarExtensions"/>) as its own file and the layers below the project's make
    /// it, what the project's override of it is worked out against: none when it has no file and no layer below changes it. The root is the
    /// type its JSON is of (<see cref="ISidecarData.SidecarRoot"/>), which tells what its lists are kept by, its data's when none is given.
    /// A file that isn't a JSON object is a <see cref="JsonException"/>
    /// </summary>
    public JObject? SidecarBaseline(IAsset asset, string extension, Type? root = null) => Sidecar(asset, extension, root, LayersOf(asset).Where(layer => !layer.Layer.IsWritable));

    /// <summary>
    /// The asset's sidecar of the extension as its own file and every layer make it, what its data reads (<see cref="AbstractAssetData.Load"/>):
    /// none when it has no file and no layer changes it
    /// </summary>
    public JObject? EffectiveSidecar(IAsset asset, string extension, Type? root = null) => Sidecar(asset, extension, root, LayersOf(asset));

    /// <summary>
    /// Whether the project's own layer changes the asset's sidecar of the extension, or any of its sidecars without one
    /// </summary>
    public bool HasSidecarDelta(IAsset asset, string? extension = null)
    {
        return ProjectOverrideOf(asset) is { } own && (extension == null ? own.Sidecars.Count > 0 : own.Sidecars.ContainsKey(extension));
    }

    // What a layer can't do is told once, like the asset's values (the layers below changed: an element it changes isn't there any more)
    private JObject? Sidecar(IAsset asset, string extension, Type? root, IEnumerable<LayerOverride> layers)
    {
        if (asset is not SerializableAsset own)
        {
            return null;
        }

        var sidecar = SidecarFiles.Read(own.SidecarPath(extension));
        var changes = layers.Where(layer => layer.Sidecars.ContainsKey(extension)).ToList();
        if (changes.Count == 0)
        {
            return sidecar;
        }

        sidecar ??= new JObject();
        var rules = (root ?? AssetFiles.SidecarRootOf(asset, extension)) is { } type ? ListRules.For(type) : ListRules.None;
        var conflicts = new OverrideConflicts();
        foreach (var layer in changes)
        {
            LayerApply.ApplySidecar(sidecar, layer.Sidecars[extension], rules, conflicts, layer.Layer.Name);
        }

        foreach (var conflict in conflicts.Found)
        {
            Tell($"conflict|{asset.URI}|{extension}|{conflict}", $"The override of {asset.URI}'s {extension} file: {conflict}");
        }

        return sidecar;
    }

    /// <summary>
    /// Puts the layers' metadata values into an asset's metadata JSON
    /// </summary>
    internal void ApplyMetadata(JObject metadata, LabURI uri, Type assetType, IEnumerable<LayerOverride> layers)
    {
        Apply(metadata, uri, ListRules.For(assetType), layers.Select(layer => (layer.Layer, layer.Metadata)));
    }

    // What a layer can't do (the asset below changed since: a value or element it changes isn't there any more) is told once
    private void Apply(JObject document, LabURI uri, ListRules rules, IEnumerable<(OverrideLayer Layer, OverrideDelta Delta)> changes)
    {
        var conflicts = new OverrideConflicts();
        foreach (var (layer, delta) in changes.Where(change => !change.Delta.IsEmpty))
        {
            LayerApply.Apply(document, delta, rules, conflicts, layer.Name);
        }

        foreach (var conflict in conflicts.Found)
        {
            Tell($"conflict|{uri}|{conflict}", $"The override of {uri}: {conflict}");
        }
    }

    /// <summary>
    /// What the layer's values link to: the references of the game's assets aren't kept in their overrides, an asset's references hold its
    /// file's and every link its layers set or add
    /// </summary>
    internal static IEnumerable<string> LinksIn(LayerOverride layer) => LinksIn(layer.Metadata).Concat(LinksIn(layer.Data));

    private static IEnumerable<string> LinksIn(OverrideDelta delta)
    {
        foreach (var value in delta.Set.Values)
        {
            foreach (var link in LinksIn(value))
            {
                yield return link;
            }
        }

        foreach (var list in delta.Lists.Values)
        {
            foreach (var link in list.Add.SelectMany(LinksIn))
            {
                yield return link;
            }

            foreach (var link in list.Change.Values.SelectMany(LinksIn))
            {
                yield return link;
            }
        }
    }

    private static IEnumerable<string> LinksIn(JToken value)
    {
        return (value is JContainer container ? container.DescendantsAndSelf() : [value]).OfType<JObject>().Where(ListRule.IsLink).Select(link => (string)link["_uri"]!);
    }

    /// <summary>
    /// The document (<see cref="OverrideDocuments.Package"/>) of the asset as the layers below the project's own make it, what the project's
    /// override is worked out against: its own files read again the way opening the project reads them, with its data when the data is kept
    /// as JSON the default way. Kept for the assets asked for last while the files it's made of stay as they are
    /// </summary>
    public JObject Baseline(IAsset asset, bool withData)
    {
        var type = asset.GetType();
        var below = LayersOf(asset.URI, type).Where(layer => !layer.Layer.IsWritable).ToList();
        var metadataPath = asset.MetadataFile;
        var dataType = withData ? AssetFiles.DataTypeOf(asset) : null;
        string? dataPath = null;
        if (dataType != null && AssetOverrides.CanOverrideData(dataType) && asset is SerializableAsset serializable)
        {
            dataPath = below.LastOrDefault(layer => layer.ReplacementPath != null)?.ReplacementPath ?? Path.Combine(_project.ProjectPath, serializable.RetailDataLoadPath);
        }

        var files = new List<string> { metadataPath };
        if (dataPath != null)
        {
            files.Add(dataPath);
        }

        foreach (var layer in below)
        {
            files.Add(layer.FilePath);
            if (layer.ReplacementPath != null)
            {
                files.Add(layer.ReplacementPath);
            }
        }

        var key = $"{asset.URI}|{dataPath != null}";
        var stamps = files.Select(FileStamp.Of).ToArray();
        if (_baselines.TryGet(key, stamps) is { } kept)
        {
            return (JObject)kept.DeepClone();
        }

        var detached = AssetFiles.ReadMetadata(asset, this, below);
        AbstractAssetData? data = null;
        if (dataPath != null)
        {
            data = (AbstractAssetData)Activator.CreateInstance(dataType!, detached)!;
            data.ReadLayered(dataPath, this, DataLayers(below), null);
        }

        var document = OverrideDocuments.Package(detached, data);
        data?.Dispose();
        _baselines.Keep(key, stamps, document);
        return (JObject)document.DeepClone();
    }

    /// <summary>
    /// Reads the override files again that were written, changed or deleted since the index was made, the URIs whose overrides changed. A
    /// file that can't be read keeps what was read of it before and is told, and a file left out for another one of its asset stays out
    /// until the project is opened again
    /// </summary>
    internal IReadOnlyCollection<LabURI> Refresh(IEnumerable<string> files)
    {
        var changed = new HashSet<LabURI>();
        var read = new List<LayerOverride>();
        lock (_indexLock)
        {
            var layers = Layers;
            var index = _index.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
            var unlayered = _unlayered.ToList();
            var added = new Dictionary<LabURI, AddedResource>(_added);
            foreach (var file in files.Select(Path.GetFullPath).Distinct(AssetFileStamps.PathComparer))
            {
                var layer = layers.FirstOrDefault(layer => IsUnder(file, layer.Root));
                if (layer == null)
                {
                    continue;
                }

                OverrideFile? @override = null;
                if (File.Exists(file))
                {
                    try
                    {
                        @override = OverrideFile.Read(file);
                    }
                    catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
                    {
                        Log.WriteLine($"{file} couldn't be read, what was read of it before stays: {ex.Message}", Log.LogType.Warning);
                        continue;
                    }
                }

                unlayered.RemoveAll(other => AssetFileStamps.PathComparer.Equals(other, file));
                // What the file had by its assets: a chunk's override has many, only the ones that changed count
                var before = new Dictionary<LabURI, LayerOverride>();
                foreach (var (uri, overrides) in index)
                {
                    var had = overrides.Find(other => AssetFileStamps.PathComparer.Equals(Path.GetFullPath(other.FilePath), file));
                    if (had != null)
                    {
                        before[uri] = had;
                        overrides.Remove(had);
                    }
                }

                var addedBefore = added.Values.Where(addition => AssetFileStamps.PathComparer.Equals(Path.GetFullPath(addition.FilePath), file)).ToList();
                foreach (var addition in addedBefore)
                {
                    added.Remove(addition.Element.Uri);
                }

                if (@override == null)
                {
                    changed.UnionWith(before.Keys);
                    changed.UnionWith(addedBefore.Select(addition => addition.Element.Uri));
                    _heldByGoneFiles[file] = before.Keys.Concat(addedBefore.Select(addition => addition.Element.Uri)).ToArray();
                    continue;
                }

                _heldByGoneFiles.TryRemove(file, out _);
                var (entries, additions, leftOut) = Read(layer, file, @override);
                if (leftOut)
                {
                    unlayered.Add(file);
                }

                foreach (var entry in entries)
                {
                    var uri = entry.Override.Asset;
                    if (!before.Remove(uri, out var had) || !IsSame(had, entry))
                    {
                        changed.Add(uri);
                    }

                    read.Add(entry);
                    if (!index.TryGetValue(uri, out var list))
                    {
                        list = [];
                        index[uri] = list;
                    }

                    var sameLayer = list.FindIndex(other => other.Layer == layer);
                    if (sameLayer >= 0)
                    {
                        list[sameLayer] = Choose([list[sameLayer], entry]);
                        continue;
                    }

                    list.Add(entry);
                    list.Sort((first, second) => IndexOf(layers, first.Layer).CompareTo(IndexOf(layers, second.Layer)));
                }

                changed.UnionWith(before.Keys);
                foreach (var addition in additions)
                {
                    added[addition.Element.Uri] = addition;
                    if (addedBefore.Find(other => other.Element.Uri == addition.Element.Uri) is not { } had || !IsSame(had.Element, addition.Element))
                    {
                        changed.Add(addition.Element.Uri);
                    }
                }

                changed.UnionWith(addedBefore.Select(addition => addition.Element.Uri).Where(uri => !added.ContainsKey(uri)));
            }

            _index = index.Where(pair => pair.Value.Count > 0).ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
            _unlayered = unlayered.Order(StringComparer.Ordinal).ToList();
            _added = added;
        }

        if (_assetsRead)
        {
            foreach (var entry in read)
            {
                TellOrphans(entry.Override.Asset, [entry], AssetTypeOf(entry.Override.Asset));
            }
        }

        _baselines.Forget(changed);
        // What links to what, the link index's, follows the files
        LinkIndex.AssetsChanged(changed);
        return changed;
    }

    // Whether an entry read again of a file says what it did, the file having changed for another of its assets
    private static bool IsSame(LayerOverride first, LayerOverride second)
    {
        return first.Chunk == second.Chunk && first.Override.Type == second.Override.Type && first.Override.Delta.IsSameAs(second.Override.Delta) &&
               first.Override.Data == second.Override.Data && first.Override.Sidecars.Count == 0 && second.Override.Sidecars.Count == 0;
    }

    private static bool IsSame(AddedElement first, AddedElement second) => first.ToJson().ToString(Formatting.None) == second.ToJson().ToString(Formatting.None);

    private static int IndexOf(IReadOnlyList<OverrideLayer> layers, OverrideLayer layer)
    {
        for (var i = 0; i < layers.Count; i++)
        {
            if (layers[i] == layer)
            {
                return i;
            }
        }

        return layers.Count;
    }

    private static bool IsUnder(string file, string root)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return file.StartsWith(folder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>
    /// What another program wrote, made or deleted of the layers' override files (the project's watcher): the files read again, the
    /// metadata of their assets that no editor shows read again in place with the layers below and their data let go of, and
    /// <see cref="LayerChanged"/> told. What TT Lab wrote itself (<see cref="AssetFileStamps"/>) is left alone. The editors showing an asset
    /// read it again themselves, asking about their unsaved changes first: the assets whose layers changed
    /// </summary>
    public IReadOnlyCollection<IAsset> OnFilesChanged(IEnumerable<string> paths)
    {
        var overrides = paths.Where(path => path.EndsWith(OverrideFile.Extension, StringComparison.OrdinalIgnoreCase) && !AssetFileStamps.IsAsRecorded(path)).ToList();
        // Not the files TT Lab recorded any more: those put back with their time (a backup), or deleted again, are another change
        overrides.ForEach(AssetFileStamps.Forget);
        return overrides.Count == 0 ? [] : ReadRewritten(overrides);
    }

    /// <summary>
    /// Takes override files written as text past the store (a move's links, a journal taken back, another program): the files read again,
    /// what they added and lost followed, the metadata of the assets that changed read again in place with the layers below and their data
    /// let go of unless an editor shows them, and <see cref="LayerChanged"/> told. The assets whose layers changed
    /// </summary>
    internal IReadOnlyCollection<IAsset> ReadRewritten(IReadOnlyCollection<string> files)
    {
        var assets = _project.AssetManager;
        var refreshed = Refresh(files);
        var editors = EditorHost.Current;
        FollowAdditions(refreshed, editors);
        var changed = refreshed.Where(assets.DoesAssetExist).Select(assets.GetAsset).Where(asset => !asset.IsInternal).ToList();
        foreach (var asset in changed.Where(asset => editors?.IsShown(asset.URI) != true))
        {
            lock (WriteLockOf(asset))
            {
                (asset as SerializableAsset)?.ReadSaved();
            }

            asset.UnloadData();
        }

        if (changed.Count > 0)
        {
            TellLayerChanged(changed);
        }

        return changed;
    }

    // What a chunk's override adds are assets of the project: the elements its file got are read into it, the ones it lost go but for what an
    // editor shows, which lets go of them reading the file again
    private void FollowAdditions(IEnumerable<LabURI> changed, IEditorHost? editors)
    {
        var assets = _project.AssetManager;
        foreach (var uri in changed)
        {
            var exists = assets.DoesAssetExist(uri);
            if (!exists && AddedOf(uri) is { } added)
            {
                var chunk = assets.DoesAssetExist(added.Chunk) && assets.GetAsset(added.Chunk) is LevelChunk { AdditionalPath: { } path } ? path : added.Chunk.GetFilePathInPackage();
                var asset = AssetFiles.ReadAdded(added with { Element = added.Element with { Chunk = chunk } }, this);
                assets.AddAsset(asset);
                asset.PostDeserialize();
            }
            else if (exists && AddedOf(uri) == null && assets.GetAsset(uri) is SerializableAsset { IsEmbedded: true, Extends: not null } gone && editors?.IsShown(uri) != true)
            {
                assets.RemoveAsset(gone);
            }
        }
    }

    /// <summary>
    /// The assets whose layers' files (override files and data files taking the place of theirs) the paths are, an override file that
    /// isn't there any more by its place and what it held
    /// </summary>
    public IReadOnlyCollection<IAsset> AssetsOfFiles(IEnumerable<string> paths)
    {
        var wanted = paths.Select(Path.GetFullPath).ToHashSet(AssetFileStamps.PathComparer);
        var assets = _project.AssetManager;
        var uris = _index.Where(pair => pair.Value.Any(layer => wanted.Contains(Path.GetFullPath(layer.FilePath))
                                                                 || layer.ReplacementPath != null && wanted.Contains(Path.GetFullPath(layer.ReplacementPath))))
            .Select(pair => pair.Key).ToHashSet();
        uris.UnionWith(_added.Values.Where(addition => wanted.Contains(Path.GetFullPath(addition.FilePath))).Select(addition => addition.Element.Uri));
        foreach (var path in wanted.Where(path => path.EndsWith(OverrideFile.Extension, StringComparison.OrdinalIgnoreCase)))
        {
            if (UriAt(path) is { } uri)
            {
                uris.Add(uri);
            }

            if (_heldByGoneFiles.TryGetValue(path, out var held))
            {
                uris.UnionWith(held);
            }
        }

        return uris.Where(assets.DoesAssetExist).Select(assets.GetAsset).Where(asset => !asset.IsInternal).ToList();
    }

    // The asset a layer's override file at its place overrides (PathOf the other way): its path in the layer's folder without the extension
    private LabURI? UriAt(string path)
    {
        foreach (var layer in Layers.Where(layer => IsUnder(path, layer.Root)))
        {
            var relative = Path.GetRelativePath(layer.Root, path).Replace('\\', '/');
            return new LabURI($"{AssetLinks.UriPrefix}{relative[..^OverrideFile.Extension.Length]}");
        }

        return null;
    }

    /// <summary>
    /// What writes the asset's overrides holds while it does: one per chunk for what's in a chunk's override file
    /// </summary>
    internal object WriteLockOf(IAsset asset) => WriteLockOf(UriOfFile(asset));

    /// <summary>
    /// What writes the override file of the URI's asset holds while it does
    /// </summary>
    internal object WriteLockOf(LabURI uri) => _writeLocks.GetOrAdd(uri, _ => new object());

    /// <summary>
    /// Takes the project's override of the asset away: the editors showing the asset close first, asking about their unsaved changes like
    /// for deleting and moving it, then the override's file and its data file go, the asset's metadata is read again in place with the
    /// layers below, its data is let go of so what reads it next reads theirs, and the editors that drew it without showing it (a scene
    /// drawing a texture) draw it again. False when the project has no override of the asset or closing its editors was cancelled, which
    /// leaves everything as it was
    /// </summary>
    /// <remarks>
    /// The editors close before anything is read again: one keeping its unsaved changes lost what they changed of the metadata read again
    /// under it, and went on editing lists the asset no longer had (a chunk's resources). An editor opened meanwhile keeps the data until
    /// the editors showing the asset again let go of it
    /// </remarks>
    public async Task<bool> RevertAsync(IAsset asset)
    {
        if (!HasProjectOverride(asset))
        {
            return false;
        }

        // A chunk's file holds what the chunk's override changes of the assets the chunk's file keeps, they go with it
        var reverted = ResourcesOverridden(asset).Prepend(asset).ToList();
        var editors = EditorHost.Current;
        if (editors != null && !await editors.CloseEditorsReferencing(reverted.Select(each => each.URI).ToHashSet()))
        {
            Log.WriteLine($"Reverting {asset.Alias} was cancelled.");
            return false;
        }

        lock (WriteLockOf(asset))
        {
            if (!OverrideWriter.DeleteOwn(this, asset))
            {
                return false;
            }

            foreach (var serializable in reverted.OfType<SerializableAsset>())
            {
                serializable.ReadSaved();
            }
        }

        foreach (var each in reverted.Where(each => editors?.IsShown(each.URI) != true))
        {
            each.UnloadData();
        }

        TellLayerChanged(reverted);
        if (editors != null)
        {
            MainThread.Current.Post(() => _ = editors.ShowChangedAssets(reverted));
        }

        return true;
    }

    // What the project's override file of the chunk changes of the assets the chunk's file keeps, none of any other asset
    private List<IAsset> ResourcesOverridden(IAsset asset)
    {
        if (asset is not LevelChunk chunk)
        {
            return [];
        }

        var assets = _project.AssetManager;
        return _index.Values.SelectMany(overrides => overrides).Where(entry => entry.Layer.IsWritable && entry.Chunk == chunk.URI).Select(entry => entry.Override.Asset)
            .Where(assets.DoesAssetExist).Select(assets.GetAsset).ToList();
    }

    /// <summary>
    /// Takes the project's changes of the asset's sidecar of the extension out of its override, which goes once it changes nothing else: the
    /// editors showing the asset close first, asking about their unsaved changes like for taking the whole override away
    /// (<see cref="RevertAsync"/>), then its data is let go of so what reads it next reads the sidecar the layers below make. False when the
    /// project's override doesn't change the sidecar or closing the editors was cancelled, which leaves everything as it was
    /// </summary>
    public async Task<bool> RevertSidecarAsync(IAsset asset, string extension)
    {
        if (!HasSidecarDelta(asset, extension))
        {
            return false;
        }

        var editors = EditorHost.Current;
        if (editors != null && !await editors.CloseEditorsReferencing(new HashSet<LabURI> { asset.URI }))
        {
            Log.WriteLine($"Putting back {asset.Alias}'s {extension} file was cancelled.");
            return false;
        }

        lock (WriteLockOf(asset))
        {
            if (!OverrideWriter.DropSidecar(this, asset, extension))
            {
                return false;
            }
        }

        if (editors?.IsShown(asset.URI) != true)
        {
            asset.UnloadData();
        }

        TellLayerChanged([asset]);
        if (editors != null)
        {
            MainThread.Current.Post(() => _ = editors.ShowChangedAssets([asset]));
        }

        return true;
    }

    private void Tell(string key, string text)
    {
        if (_told.TryAdd(key, 0))
        {
            Log.WriteLine(text, Log.LogType.Warning);
        }
    }

    // A file's length and when it was written, none for a file that isn't there
    private readonly record struct FileStamp(string Path, long Length, long WriteTicks)
    {
        public static FileStamp Of(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? new FileStamp(path, file.Length, file.LastWriteTimeUtc.Ticks) : new FileStamp(path, -1, 0);
        }
    }

    // The baselines asked for last, while the files they were read of are as they were
    private sealed class Baselines(int capacity)
    {
        private readonly LinkedList<(string Key, FileStamp[] Stamps, JObject Document)> _kept = [];

        public JObject? TryGet(string key, FileStamp[] stamps)
        {
            lock (_kept)
            {
                for (var node = _kept.First; node != null; node = node.Next)
                {
                    if (node.Value.Key != key)
                    {
                        continue;
                    }

                    _kept.Remove(node);
                    if (!node.Value.Stamps.SequenceEqual(stamps))
                    {
                        return null;
                    }

                    _kept.AddFirst(node);
                    return node.Value.Document;
                }

                return null;
            }
        }

        public void Keep(string key, FileStamp[] stamps, JObject document)
        {
            lock (_kept)
            {
                for (var node = _kept.First; node != null; node = node.Next)
                {
                    if (node.Value.Key == key)
                    {
                        _kept.Remove(node);
                        break;
                    }
                }

                _kept.AddFirst((key, stamps, document));
                while (_kept.Count > capacity)
                {
                    _kept.RemoveLast();
                }
            }
        }

        public void Forget(IReadOnlyCollection<LabURI> uris)
        {
            var prefixes = uris.Select(uri => $"{uri}|").ToList();
            lock (_kept)
            {
                for (var node = _kept.First; node != null;)
                {
                    var next = node.Next;
                    if (prefixes.Any(prefix => node.Value.Key.StartsWith(prefix, StringComparison.Ordinal)))
                    {
                        _kept.Remove(node);
                    }

                    node = next;
                }
            }
        }

        public void Clear()
        {
            lock (_kept)
            {
                _kept.Clear();
            }
        }
    }
}
