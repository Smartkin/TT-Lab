using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;

namespace TT_Lab.Project.Links;

// The links an asset keeps in itself, read from the asset in memory: a chunk's resources, item versions, sky and own values (the assets
// they override and the links in their values, AssetLinks.ChunkLinks, what moving finds in a chunk too), and the parameters that are URIs
// (a Blender material's model). Never the references, which are worked out of the rest, nor a folder's children or a package's
// dependencies, which are the project's structure. Moving leaves the parameters out (AssetLinks.MetadataLinks): a Blender material's model
// isn't what the material needs in its package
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
                var links = asset is LevelChunk chunk ? AssetLinks.ChunkLinks(chunk) : [];
                foreach (var (key, value) in asset.Parameters.ToArray())
                {
                    var path = JsonPaths.Property(nameof(IAsset.Parameters), key);
                    switch (value)
                    {
                        case string text when text.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal):
                            links.Add((path, text));
                            break;
                        case LabURI uri when uri.ToString() is { } written:
                            links.Add((path, written));
                            break;
                        case JToken token:
                            AssetLinks.AddLinks(links, path, token);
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
}
