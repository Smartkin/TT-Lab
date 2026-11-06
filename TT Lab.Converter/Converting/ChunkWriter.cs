using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;

namespace TT_Lab.Converter.Converting;

// A chunk's JSON: what it is, its layouts' instances, its links and its particles in the file itself, what has files of its own by its link, and
// the full copies of what it has values of its own of. Made of the assets (their layers' values, what's listed now), whatever a project keeps
// of them where. A default chunk's resources are files of their own, every chunk finds them
internal static class ChunkWriter
{
    // What a level chunk's JSON has of each layout, in this order
    private static readonly Type[] LayoutKinds = [typeof(Trigger), typeof(Position), typeof(Path), typeof(ObjectInstance), typeof(Camera), typeof(AiPosition), typeof(AiPath)];

    public const string OwnFolder = "Own";

    // Whether the asset is in a level chunk's JSON rather than a file of its own
    public static bool IsElement(IAsset asset) => IsLayoutKind(asset) || asset is ChunkLinks or Particles && asset is not DefaultParticles;

    private static bool IsLayoutKind(IAsset asset) => LayoutKinds.Contains(asset.GetType());

    public static string Write(ConversionContext context, IAsset asset, string stem)
    {
        var chunk = (LevelChunk)asset;
        var assets = AssetManager.Get();
        var resources = chunk.ChunkResources.Where(uri => Exists(context, chunk, uri)).Select(assets.GetAsset).ToList();
        // The elements' IDs are their places in the chunk, what the game finds them by
        using var indexes = new LayoutIndexes(chunk.Alias, resources).Use();
        var json = new JObject { ["ID"] = chunk.ExportTwinID, ["Name"] = chunk.Name, ["Skydome"] = AssetWriters.Link(chunk.Skydome) };
        if (chunk.IsGlobalDefaultChunk)
        {
            json["Resources"] = Links(resources);
        }
        else
        {
            WriteElements(json, resources);
        }

        json["ItemVersions"] = Links(chunk.ItemVersions.Where(assets.DoesAssetExist).Select(assets.GetAsset));
        json["Own"] = WriteOwn(context, chunk, stem);
        var file = stem + ".json";
        context.Output.WriteJson(file, json);
        return file;
    }

    private static void WriteElements(JObject json, IReadOnlyList<IAsset> resources)
    {
        json["Scenery"] = resources.OfType<Scenery>().Select(scenery => AssetWriters.Link(scenery.URI)).FirstOrDefault() ?? JValue.CreateNull();
        foreach (var (name, resource) in new[] { ("ChunkLinks", resources.FirstOrDefault(resource => resource is ChunkLinks)), ("Particles", resources.FirstOrDefault(resource => resource.GetType() == typeof(Particles))) })
        {
            json[name] = resource == null ? JValue.CreateNull() : AssetWriters.Document(resource);
        }

        var layouts = new JArray();
        foreach (var layout in resources.Where(IsLayoutKind).GroupBy(resource => resource.LayoutID ?? 0).OrderBy(group => group.Key))
        {
            var entry = new JObject { ["Layout"] = layout.Key };
            foreach (var kind in LayoutKinds)
            {
                var elements = layout.Where(resource => resource.GetType() == kind).ToList();
                if (elements.Count > 0)
                {
                    entry[kind.Name] = new JArray(elements.Select(AssetWriters.Document));
                }
            }

            layouts.Add(entry);
        }

        json["Layouts"] = layouts;
        // A raw item, a plugin's resource: files of their own
        json["Resources"] = Links(resources.Where(resource => !IsElement(resource) && resource is not Scenery));
    }

    // Every shared asset the chunk has values of its own of, as a full copy: a port doesn't apply JSON patches, inside the chunk a link looks here first
    private static JObject WriteOwn(ConversionContext context, LevelChunk chunk, string stem)
    {
        var assets = AssetManager.Get();
        var own = new JObject();
        var chunkFolder = stem[..stem.LastIndexOf('/')];
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var @override in chunk.Overrides.Where(@override => @override.Values.Count > 0))
        {
            if (!Exists(context, chunk, @override.Asset))
            {
                continue;
            }

            var asset = assets.GetAsset(@override.Asset);
            var view = AssetOverrides.CreateView(asset, @override.Values);
            var path = OutputFolder.FolderPath(asset.URI);
            var inPackage = path[(path.IndexOf('/') + 1)..];
            var copy = $"{chunkFolder}/{OwnFolder}/{inPackage}";
            // The same path in two packages the chunk both has values of
            if (!taken.Add(copy))
            {
                copy = $"{chunkFolder}/{OwnFolder}/{path}";
            }

            own[asset.URI.ToString()] = AssetWriters.Write(context, view, copy);
        }

        return own;
    }

    private static bool Exists(ConversionContext context, LevelChunk chunk, LabURI uri)
    {
        if (uri == LabURI.Empty)
        {
            return false;
        }

        if (AssetManager.Get().DoesAssetExist(uri))
        {
            return true;
        }

        context.Warn($"{chunk.Alias} names {uri}, which isn't in the project: it's left out");
        return false;
    }

    private static JArray Links(IEnumerable<IAsset> assets) => new(assets.Select(asset => AssetWriters.Link(asset.URI)));
}
