using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Pc.Documents;

namespace TT_Lab.Pc;

// What a level's file has of its own: its layouts' elements, its links and its particles, each its ID, its name and its data. The elements' IDs are their
// places in the level, what the game finds them by
internal static class LevelDocuments
{
    // What a level has of each layout, in this order
    private static readonly Type[] LayoutKinds = [typeof(Trigger), typeof(Position), typeof(Path), typeof(ObjectInstance), typeof(Camera), typeof(AiPosition), typeof(AiPath)];

    // Whether the asset is in a level's file rather than an entry of its own
    public static bool IsElement(IAsset asset) => IsLayoutKind(asset) || asset is ChunkLinks or Particles && asset is not DefaultParticles;

    // Whether there's something of the level's own: links without any and particles without any are nothing
    public static bool HasElements(IEnumerable<IAsset> resources)
    {
        return resources.Any(resource => IsLayoutKind(resource) || resource is ChunkLinks && resource.GetData<ChunkLinksData>().Links.Count > 0 || HasParticles(resource));
    }

    private static bool HasParticles(IAsset resource)
    {
        return resource.GetType() == typeof(Particles) && resource.GetData<ParticleData>() is var particles && particles.ParticleSystems.Count + particles.ParticleInstances.Count > 0;
    }

    private static bool IsLayoutKind(IAsset asset) => LayoutKinds.Contains(asset.GetType());

    // Where the elements' links lead, by their URIs: the layout and the place in its list
    public static Dictionary<string, JObject> Places(IEnumerable<IAsset> resources)
    {
        return resources.Where(IsLayoutKind).ToDictionary(element => (string)element.URI,
            element => new JObject { ["Layout"] = element.LayoutID ?? 0, ["ID"] = element.ExportTwinID }, StringComparer.Ordinal);
    }

    public static void WriteElements(JObject json, IReadOnlyList<IAsset> resources, Func<LabURI, string, JToken> link)
    {
        json["ChunkLinks"] = resources.OfType<ChunkLinks>().FirstOrDefault() is { } links ? Document(links, link) : JValue.CreateNull();
        json["Particles"] = resources.FirstOrDefault(resource => resource.GetType() == typeof(Particles)) is { } particles ? Document(particles, link) : JValue.CreateNull();
        var layouts = new JArray();
        foreach (var layout in resources.Where(IsLayoutKind).GroupBy(resource => resource.LayoutID ?? 0).OrderBy(group => group.Key))
        {
            var entry = new JObject { ["Layout"] = layout.Key };
            foreach (var kind in LayoutKinds)
            {
                // In the order the game numbers them by
                var elements = layout.Where(resource => resource.GetType() == kind).OrderBy(element => element.ExportTwinID).ToList();
                if (elements.Count > 0)
                {
                    entry[kind.Name] = new JArray(elements.Select(element => Document(element, link)));
                }
            }

            layouts.Add(entry);
        }

        json["Layouts"] = layouts;
    }

    private static JObject Document(IAsset asset, Func<LabURI, string, JToken> link)
    {
        var data = JsonDocuments.DataOf(asset);
        JsonDocuments.ReplaceLinks(data, uri => link(uri, asset.URI));
        return new JObject { ["ID"] = asset.ExportTwinID, ["Name"] = asset.Name, ["Data"] = data };
    }
}
