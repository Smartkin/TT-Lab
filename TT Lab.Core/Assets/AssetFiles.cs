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
        type ??= TypeKeys.ResolveAsset(header?.Type) ?? throw (header?.Type == null ? new ProjectException("it names no asset type") : new UnknownAssetTypeException(header.Type));
        var layers = store is { IsEmpty: false } && header?.URI is { } uri ? store.LayersOf(uri, type) : [];
        return Read(json, type, store, layers);
    }

    /// <summary>
    /// The metadata file's text with its layers' values merged in, the file's own text when it has none: what a copy of a game's asset is
    /// made of
    /// </summary>
    internal static string EffectiveMetadataText(string path, OverrideStore? store, Type type)
    {
        var json = File.ReadAllText(path);
        var uri = JsonConvert.DeserializeObject<Header>(json)?.URI;
        var layers = store is { IsEmpty: false } && uri != null ? store.LayersOf(uri, type) : [];
        return layers.Count == 0 ? json : Merged(json, type, store!, layers);
    }

    /// <summary>
    /// The asset of the metadata file with the layers given put in, the ones below the project's for its baseline
    /// (<see cref="OverrideStore.Baseline"/>)
    /// </summary>
    internal static IAsset ReadMetadata(string path, Type type, OverrideStore store, IReadOnlyList<LayerOverride> layers)
    {
        return Read(File.ReadAllText(path), type, store, layers);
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

        // A composed project's packages are outside its folder, their paths rooted already
        string[] files =
        [
            Path.Combine(own.FullPath, $"{own.Name}.json"),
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
    }
}
