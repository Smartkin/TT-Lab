using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using TT_Lab.AssetData;
using TT_Lab.Assets.Chunks;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;

namespace TT_Lab.Assets;

/// <summary>
/// An asset's files as TT Lab reads them: its metadata file into an asset, a game's asset with the values of its layers' overrides
/// (<see cref="OverrideStore"/>) merged in
/// </summary>
internal static class AssetFiles
{
    private static readonly JsonSerializer ContractSerializer = JsonSerializer.CreateDefault();
    private static readonly ConcurrentDictionary<Type, Type?> DataTypes = new();
    private static readonly Lazy<IReadOnlyDictionary<string, Type>> DataClasses = new(() => typeof(AbstractAssetData).Assembly.GetTypes()
        .Where(type => !type.IsAbstract && type.IsAssignableTo(typeof(AbstractAssetData)))
        .GroupBy(type => type.Name).ToDictionary(group => group.Key, group => group.First()));

    /// <summary>
    /// The asset of the metadata file, read with its layers' values merged in before it's read: what reading it does
    /// (<see cref="IAsset.Deserialize"/>) and what's done once the project's assets are read (<see cref="IAsset.PostDeserialize"/>) see
    /// them. The references of an asset with layers are what its file has and every link its layers' values and additions have. A value the
    /// asset can't take fails it naming its override's file (<see cref="OverrideValuesException"/>)
    /// </summary>
    /// <param name="type">The asset's type when the caller knows it, else the one the file names</param>
    public static IAsset ReadMetadata(string path, OverrideStore? store, Type? type = null)
    {
        var json = File.ReadAllText(path);
        var header = JsonConvert.DeserializeObject<Header>(json);
        type ??= TypeOf(header);
        RefuseOwnFile(path, type, header);
        var layers = store is { IsEmpty: false } && header?.URI is { } uri ? store.LayersOf(uri, type) : [];
        return Read(type == typeof(LevelChunk) ? ChunkMetadata(path) : json, type, store, layers);
    }

    /// <summary>
    /// The assets of an asset's file: its own, and for a chunk's file the assets it keeps, each with its layers' values (the way
    /// <see cref="ReadMetadata(string, OverrideStore?, Type?)"/> reads one). A chunk's file is the project's as it is, unless it's read
    /// to see what another program wrote: the editors look at that file next
    /// </summary>
    public static IReadOnlyList<IAsset> ReadFile(string path, OverrideStore? store, bool isOtherProgramsWrite = false)
    {
        var json = File.ReadAllText(path);
        var header = JsonConvert.DeserializeObject<Header>(json);
        var type = TypeOf(header);
        RefuseOwnFile(path, type, header);
        var layersOf = (LabURI uri, Type assetType) => store is { IsEmpty: false } ? store.LayersOf(uri, assetType) : [];
        if (type != typeof(LevelChunk))
        {
            return [Read(json, type, store, header?.URI is { } own ? layersOf(own, type) : [])];
        }

        var file = ProjectContext.Current!.ChunkFiles.At(path);
        var metadata = ChunkMetadata(file, out var elements);
        if (!isOtherProgramsWrite)
        {
            AssetFileStamps.Record(path);
        }

        var chunk = Read(metadata.ToString(Formatting.None), type, store, header?.URI is { } uri ? layersOf(uri, type) : []);
        var assets = new List<IAsset>(elements.Count + 1) { chunk };
        var folder = ChunkElements.FolderOf(chunk.URI);
        foreach (var element in elements)
        {
            var elementType = ChunkElements.TypeOf(element.Kind)!;
            var elementUri = new LabURI($"{folder}/{element.Place}");
            var elementJson = EmbeddedAssets.Metadata(element, elementType, elementUri, chunk.Package, chunk.AdditionalPath!).ToString(Formatting.None);
            assets.Add(Read(elementJson, elementType, store, layersOf(elementUri, elementType)));
        }

        return assets;
    }

    /// <summary>
    /// The asset of what a layer added to a chunk, read like a chunk's file's with what later layers change of it
    /// </summary>
    internal static IAsset ReadAdded(AddedResource added, OverrideStore store)
    {
        var type = ChunkElements.TypeOf(added.Element.Kind)!;
        return Read(EmbeddedAssets.Metadata(added.Element), type, store, store.IsEmpty ? [] : store.LayersOf(added.Element.Uri, type));
    }

    private static Type TypeOf(Header? header)
    {
        return TypeKeys.ResolveAsset(header?.Type) ?? throw (header?.Type == null ? new ProjectException("it names no asset type") : new UnknownAssetTypeException(header.Type));
    }

    // A chunk's assets are in its file: a file of one's own is a project of an earlier build of 2.0.0, which isn't read at all rather than read
    // without what's in its chunks' files
    private static void RefuseOwnFile(string path, Type type, Header? header)
    {
        if (ChunkElements.IsElement(type) && !string.IsNullOrEmpty(header?.Chunk) && !LevelChunk.IsDefaultChunk(header.Extends ?? header.Package ?? LabURI.Empty, header.Chunk))
        {
            throw new ProjectException($"The project was made by an earlier build of TT Lab, which kept what's in a chunk in files of their own ({path}). " +
                                       "Create the project again from the game's files to use it with this version.");
        }
    }

    /// <summary>
    /// Why the file of a project's package is of a project made by an earlier build of TT Lab, none when it isn't: what opening the project
    /// would refuse it for, said before the game's packages are unpacked for it. What doesn't read is left to the opening
    /// </summary>
    internal static string? WhyOfAnEarlierBuild(string path)
    {
        try
        {
            if (path.EndsWith(OverrideFile.Extension, StringComparison.OrdinalIgnoreCase))
            {
                return OverrideFile.WhyOfAnEarlierFormat(File.ReadAllText(path));
            }

            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(ChunkElements.Keys.Contains))
            {
                return null;
            }

            var header = JsonConvert.DeserializeObject<Header>(File.ReadAllText(path));
            if (TypeKeys.ResolveAsset(header?.Type) is { } type)
            {
                RefuseOwnFile(path, type, header);
            }

            return null;
        }
        catch (ProjectException exception)
        {
            return exception.Message;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A chunk's metadata the way the rest of TT Lab knows it: every resource it has in its list, the file's own ones first, then what the
    // file keeps in the order it keeps it but what's taken out of the chunk
    private static JObject ChunkMetadata(ChunkJsonFile file, out IReadOnlyList<ChunkElement> elements)
    {
        var (head, kept) = file.Contents() ?? throw new FileNotFoundException($"{file.Path} isn't there", file.Path);
        var metadata = ParseObject(head);
        elements = kept;
        if (kept.Count == 0)
        {
            return metadata;
        }

        if (metadata[nameof(LevelChunk.ChunkResources)] is not JArray listed || metadata["URI"]?["_uri"] is not JValue { Value: string uri })
        {
            throw new InvalidDataException($"{file.Path} keeps assets of a chunk, its metadata doesn't say which");
        }

        var known = listed.OfType<JObject>().Select(link => (string?)link["_uri"]).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var folder = ChunkElements.FolderOf(uri);
        foreach (var element in kept.Where(element => !element.IsTakenOut))
        {
            var resource = $"{folder}/{element.Place}";
            if (known.Add(resource))
            {
                listed.Add(new JObject { ["_uri"] = resource });
            }
        }

        return metadata;
    }

    private static string ChunkMetadata(string path) => ChunkMetadata(ProjectContext.Current!.ChunkFiles.At(path), out _).ToString(Formatting.None);

    /// <summary>
    /// The asset's metadata as JSON the way its file has it: its own file, a chunk's full list of resources in it, an element of a chunk's file
    /// made into what a file of its own would have
    /// </summary>
    internal static string MetadataTextOf(IAsset asset)
    {
        if (asset is SerializableAsset { IsEmbedded: true } embedded)
        {
            return EmbeddedAssets.MetadataOf(embedded);
        }

        return asset is LevelChunk { KeepsElements: true } ? ChunkMetadata(asset.MetadataFile) : File.ReadAllText(asset.MetadataFile);
    }

    /// <summary>
    /// The asset read again from its file with its layers' values, the asset's own type's
    /// </summary>
    internal static IAsset ReadMetadata(IAsset asset, OverrideStore? store)
    {
        var type = asset.GetType();
        return Read(MetadataTextOf(asset), type, store, store is { IsEmpty: false } ? store.LayersOf(asset.URI, type) : []);
    }

    /// <summary>
    /// The asset read again from its file with the layers given put in, the ones below the project's for its baseline
    /// </summary>
    internal static IAsset ReadMetadata(IAsset asset, OverrideStore store, IReadOnlyList<LayerOverride> layers)
    {
        return Read(MetadataTextOf(asset), asset.GetType(), store, layers);
    }

    /// <summary>
    /// Whether the asset's metadata is in its file: its own file is there, or the file of its chunk has it
    /// </summary>
    internal static bool HasMetadata(IAsset asset)
    {
        return asset is SerializableAsset { IsEmbedded: true } embedded ? EmbeddedAssets.Has(embedded) : File.Exists(asset.MetadataFile);
    }

    /// <summary>
    /// The asset's data's JSON as text the way its own data file has it, without its layers' values: none of an asset without any
    /// </summary>
    internal static string? DataTextOf(IAsset asset)
    {
        if (asset is SerializableAsset { IsEmbedded: true } embedded)
        {
            return EmbeddedAssets.DataOf(embedded);
        }

        return File.Exists(asset.FullDataPath) ? AssetLinks.ReadText(asset.FullDataPath, AssetLinks.SharedReading).Text : null;
    }

    /// <summary>
    /// The metadata file's text with its layers' values merged in, the file's own text when it has none: what a copy of a game's asset is
    /// made of
    /// </summary>
    internal static string EffectiveMetadataText(IAsset asset, OverrideStore? store)
    {
        var json = MetadataTextOf(asset);
        var type = asset.GetType();
        var layers = store is { IsEmpty: false } ? store.LayersOf(asset.URI, type) : [];
        return layers.Count == 0 ? json : Merged(json, type, store!, layers);
    }

    /// <summary>
    /// The asset of the metadata file of a package elsewhere (a fresh unpack's of the game's packages) without any layers: a chunk's with
    /// its full list of resources, one of the assets a chunk's file keeps out of that file
    /// </summary>
    internal static IAsset ReadMetadataIn(string path, IAsset asset, OverrideStore store)
    {
        var type = asset.GetType();
        if (asset is SerializableAsset { IsEmbedded: true } embedded)
        {
            var element = EmbeddedAssets.MetadataIn(embedded, ChunkFiles.Elsewhere(path)) ?? throw new FileNotFoundException($"{asset.URI} isn't in {path}", path);
            return Read(element, type, store, []);
        }

        return Read(asset is LevelChunk { KeepsElements: true } ? ChunkMetadata(ChunkFiles.Elsewhere(path), out _).ToString(Formatting.None) : File.ReadAllText(path), type, store, []);
    }

    /// <summary>
    /// Whether a package's file elsewhere has the asset: its metadata's own file, an asset a chunk's file keeps in that file
    /// </summary>
    internal static bool HasMetadataIn(string path, IAsset asset)
    {
        return File.Exists(path) && (asset is not SerializableAsset { IsEmbedded: true } embedded || ChunkFiles.Elsewhere(path).Find(EmbeddedAssets.PlaceOf(embedded)) != null);
    }

    private static IAsset Read(string json, Type type, OverrideStore? store, IReadOnlyList<LayerOverride> layers)
    {
        if (store == null || layers.Count == 0)
        {
            return Deserialized(json, type);
        }

        try
        {
            return Deserialized(Merged(json, type, store, layers), type);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw FaultOf(layers, exception, count => Deserialized(count == 0 ? json : Merged(json, type, store, layers.Take(count).ToList()), type));
        }
    }

    private static IAsset Deserialized(string json, Type type)
    {
        var asset = (IAsset)Activator.CreateInstance(type)!;
        asset.Deserialize(json);
        return asset;
    }

    // The metadata file's text with the layers' values of the asset in it
    private static string Merged(string json, Type type, OverrideStore store, IReadOnlyList<LayerOverride> layers)
    {
        var metadata = ParseObject(json);
        store.ApplyMetadata(metadata, layers[0].Override.Asset, type, layers);
        AddReferences(metadata, layers);
        return metadata.ToString(Formatting.None);
    }

    /// <summary>
    /// Why the file couldn't be read with its layers' values, worked out by reading it with one layer more at a time from none: the file's
    /// own error when it can't be read on its own, else an <see cref="OverrideValuesException"/> naming the first layer it can't be read with
    /// </summary>
    internal static Exception FaultOf(IReadOnlyList<LayerOverride> layers, Exception exception, Action<int> readWith)
    {
        for (var count = 0; count < layers.Count; count++)
        {
            try
            {
                readWith(count);
            }
            catch (Exception failed) when (failed is not OutOfMemoryException)
            {
                return count == 0 ? failed : OverrideValuesException.Of(layers[count - 1], failed);
            }
        }

        return OverrideValuesException.Of(layers[^1], exception);
    }

    // The game's assets' references aren't kept in their overrides: what the layers link to is added to the file's, a superset for what reads
    // an asset's references (the link index, which deleting and moving go by, has the links exactly)
    private static void AddReferences(JObject metadata, IReadOnlyList<LayerOverride> layers)
    {
        if (metadata[nameof(IAsset.References)] is not JArray references)
        {
            return;
        }

        var empty = LabURI.Empty.ToString();
        var known = references.OfType<JObject>().Select(link => (string?)link["_uri"]).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var link in layers.SelectMany(OverrideStore.LinksIn))
        {
            if (link != empty && known.Add(link))
            {
                references.Add(new JObject { ["_uri"] = link });
            }
        }
    }

    /// <summary>
    /// JSON read keeping text that looks like a date as text, the way it's written
    /// </summary>
    internal static JObject ParseObject(string json)
    {
        using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    /// <summary>
    /// JSON of any kind read keeping text that looks like a date as text, the way it's written
    /// </summary>
    internal static JToken ParseToken(string json)
    {
        using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        return JToken.ReadFrom(reader);
    }

    /// <summary>
    /// A file's JSON read keeping text that looks like a date as text, the way it's written
    /// </summary>
    internal static JToken ReadJson(string path)
    {
        using var reader = new JsonTextReader(File.OpenText(path)) { DateParseHandling = DateParseHandling.None };
        return JToken.ReadFrom(reader);
    }

    /// <summary>
    /// The asset's data class without loading the data: the loaded data's, else the one named after the asset's type or a type it derives
    /// from (OGI's OGIData, Particles' ParticleData), none when no class is
    /// </summary>
    internal static Type? DataTypeOf(IAsset asset)
    {
        if (asset.IsLoaded && asset is SerializableAsset { AssetData: { } data })
        {
            return data.GetType();
        }

        return DataTypeOf(asset.GetType());
    }

    /// <summary>
    /// The data class named after the asset type or a type it derives from, none when no class is
    /// </summary>
    internal static Type? DataTypeOf(Type assetType)
    {
        return DataTypes.GetOrAdd(assetType, static key =>
        {
            for (var type = key; type != null && type != typeof(SerializableAsset); type = type.BaseType)
            {
                if (DataClasses.Value.TryGetValue($"{type.Name}Data", out var named) ||
                    type.Name.EndsWith('s') && DataClasses.Value.TryGetValue($"{type.Name[..^1]}Data", out named))
                {
                    return named;
                }
            }

            return null;
        });
    }

    /// <summary>
    /// The asset's own files in its package's folder that are there: its metadata file, its data file and its sidecars
    /// (<see cref="IAsset.SidecarExtensions"/>). A data file of an override taking the place of its own is the override's, not one of these
    /// </summary>
    public static IReadOnlyList<string> OwnFiles(IAsset asset)
    {
        if (asset is not SerializableAsset own || own.IsInternal || asset is Folder)
        {
            return [];
        }

        if (own.IsEmbedded)
        {
            return EmbeddedAssets.Has(own) ? [own.MetadataFile] : [];
        }

        // A composed project's packages are outside its folder, their paths rooted already
        string[] files =
        [
            own.MetadataFile,
            Path.Combine(ProjectContext.Current?.ProjectPath ?? string.Empty, own.RetailDataLoadPath),
            ..own.SidecarExtensions.Select(own.SidecarPath)
        ];
        return files.Where(File.Exists).ToList();
    }

    /// <summary>
    /// The type whose properties the asset's sidecar of the extension is of (<see cref="ISidecarData.SidecarRoot"/>), which tells layers how its
    /// lists are kept: its loaded data's, else asked of its data class made the way loading makes it, none when its data keeps no such
    /// sidecar
    /// </summary>
    internal static Type? SidecarRootOf(IAsset asset, string extension)
    {
        if (asset is SerializableAsset { IsLoaded: true, AssetData: ISidecarData loaded })
        {
            return loaded.SidecarExtensions.Contains(extension) ? loaded.SidecarRoot(extension) : null;
        }

        return DataTypeOf(asset) is { } dataType ? SidecarRoots.GetOrAdd((dataType, extension), key => RootOfClass(key.Data, key.Extension, asset)) : null;
    }

    private static readonly ConcurrentDictionary<(Type Data, string Extension), Type?> SidecarRoots = new();

    private static Type? RootOfClass(Type dataType, string extension, IAsset asset)
    {
        if (!typeof(ISidecarData).IsAssignableFrom(dataType))
        {
            return null;
        }

        try
        {
            var data = (ISidecarData)Activator.CreateInstance(dataType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [asset], null)!;
            return data.SidecarExtensions.Contains(extension) ? data.SidecarRoot(extension) : null;
        }
        catch (Exception exception) when (exception is MissingMethodException or AmbiguousMatchException or TargetInvocationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every member of an asset's file the other asset has: a list or a dictionary without a setter gets the other's elements, the rest the
    /// other's values
    /// </summary>
    internal static void CopySerialized(IAsset from, IAsset to)
    {
        if (ContractSerializer.ContractResolver.ResolveContract(to.GetType()) is not JsonObjectContract contract)
        {
            return;
        }

        foreach (var member in contract.Properties.Where(member => !member.Ignored && member.Readable && member.ValueProvider != null))
        {
            var value = member.ValueProvider!.GetValue(from);
            if (member.Writable)
            {
                member.ValueProvider.SetValue(to, value);
                continue;
            }

            switch (member.ValueProvider.GetValue(to))
            {
                case IDictionary dictionary when !dictionary.IsReadOnly && value is IDictionary values:
                    dictionary.Clear();
                    foreach (DictionaryEntry entry in values)
                    {
                        dictionary[entry.Key] = entry.Value;
                    }

                    break;
                case IList list when !list.IsReadOnly && !list.IsFixedSize && value is IList values:
                    list.Clear();
                    foreach (var element in values)
                    {
                        list.Add(element);
                    }

                    break;
            }
        }
    }

    // What an asset's file is read by first
    [JsonObject]
    private sealed class Header
    {
        public string? Type { get; set; }

        public LabURI? URI { get; set; }

        public LabURI? Package { get; set; }

        public LabURI? Extends { get; set; }

        public string? Chunk { get; set; }
    }
}
