using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;

namespace TT_Lab.Project.Links;

// The links an asset keeps in itself, read from the asset in memory: a chunk's resources, item versions, sky and own values (the assets
// they override and the links in their values), and the parameters that are URIs (a Blender material's model). Never the references, which
// are worked out of the rest, nor a folder's children or a package's dependencies, which are the project's structure
internal sealed class MetadataLinkExtractor : ILinkExtractor
{
    // Read while editors may change the asset on the UI thread: a list changed under a read is read again
    private const int Attempts = 3;

    public bool Reads(LinkHolder holder) => holder.Asset != null;

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        sink.File(holder.PrimaryFile);
        foreach (var (_, uri) in Walk(holder.Asset!))
        {
            sink.Link(uri);
        }
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        var file = holder.RelativePathOf(holder.PrimaryFile);
        return Walk(holder.Asset!).Select(link => new LinkLocation(LinkExtractors.Metadata, file, link.Path, null, link.Uri));
    }

    internal static List<(string Path, string Uri)> Walk(IAsset asset)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var links = new List<(string Path, string Uri)>();
                if (asset is LevelChunk chunk)
                {
                    AddList(links, nameof(LevelChunk.ChunkResources), chunk.ChunkResources.ToArray());
                    AddList(links, nameof(LevelChunk.ItemVersions), chunk.ItemVersions.ToArray());
                    Add(links, nameof(LevelChunk.Skydome), chunk.Skydome);
                    var overrides = chunk.Overrides.ToArray();
                    for (var i = 0; i < overrides.Length; i++)
                    {
                        var path = JsonPaths.Index(nameof(LevelChunk.Overrides), i);
                        Add(links, JsonPaths.Property(path, nameof(AssetOverride.Asset)), overrides[i]?.Asset);
                        foreach (var (key, value) in overrides[i]?.Values.ToArray() ?? [])
                        {
                            AddToken(links, JsonPaths.Property(JsonPaths.Property(path, nameof(AssetOverride.Values)), key), value);
                        }
                    }
                }

                foreach (var (key, value) in asset.Parameters.ToArray())
                {
                    var path = JsonPaths.Property(nameof(IAsset.Parameters), key);
                    switch (value)
                    {
                        case string text when text.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal):
                            links.Add((path, text));
                            break;
                        case LabURI uri:
                            Add(links, path, uri);
                            break;
                        case JToken token:
                            AddToken(links, path, token);
                            break;
                    }
                }

                return links;
            }
            catch (Exception exception) when (attempt < Attempts && exception is InvalidOperationException or ArgumentException or IndexOutOfRangeException or NullReferenceException)
            {
            }
        }
    }

    private static void AddList(List<(string Path, string Uri)> links, string property, LabURI?[] uris)
    {
        for (var i = 0; i < uris.Length; i++)
        {
            Add(links, JsonPaths.Index(property, i), uris[i]);
        }
    }

    private static void Add(List<(string Path, string Uri)> links, string path, LabURI? uri)
    {
        if (uri?.ToString() is { } text)
        {
            links.Add((path, text));
        }
    }

    // The strings of a value that are URIs, a link object at its own path
    private static void AddToken(List<(string Path, string Uri)> links, string path, JToken? token)
    {
        switch (token)
        {
            case JValue { Type: JTokenType.String, Value: string text } when text.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal):
                links.Add((path, text));
                break;
            case JObject link when link.Count == 1 && link["_uri"] is JValue { Type: JTokenType.String, Value: string uri }:
                links.Add((path, uri));
                break;
            case JObject value:
                foreach (var property in value.Properties().ToArray())
                {
                    var propertyPath = JsonPaths.Property(path, property.Name);
                    if (property.Name.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal))
                    {
                        links.Add((propertyPath, property.Name));
                    }

                    AddToken(links, propertyPath, property.Value);
                }

                break;
            case JArray array:
                var items = array.ToArray();
                for (var i = 0; i < items.Length; i++)
                {
                    AddToken(links, JsonPaths.Index(path, i), items[i]);
                }

                break;
        }
    }
}
