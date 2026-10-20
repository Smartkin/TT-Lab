using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;

namespace TT_Lab.Project.Links;

// What a game's asset links to is what its overrides make of it: the asset in memory has its layers' metadata values (the metadata
// extractor reads it), its data is read with their data values (EffectiveData, the data extractor's), and an override's data file takes
// the place of the asset's own (LinkHolder.DataFile). What's left is the files: an override made, changed or taken away reads the holder
// again, here (the store's Refresh tells the index) or while TT Lab was closed (a project pulled from a repository), by the stamp of where
// the project's override goes, there or not, and of every override file the asset has
internal sealed class OverrideLinkExtractor : ILinkExtractor
{
    public bool Reads(LinkHolder holder) => holder.OverrideFile != null;

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        sink.File(holder.OverrideFile!);
        foreach (var file in holder.Overrides!.FilesOf(holder.Asset!))
        {
            sink.File(file);
        }
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder) => [];

    /// <summary>
    /// A game's asset's data as JSON with its layers' values in it, the data as loading it reads it: none for what has no values in its data
    /// (its data file is read as it is), what isn't a game's asset or has no data file
    /// </summary>
    internal static JToken? EffectiveData(LinkHolder holder)
    {
        return holder is { Overrides: { } overrides, Asset: { } asset } && overrides.DataValuesOf(asset).Count > 0 ? overrides.EffectiveDataDocument(asset) : null;
    }

    /// <summary>
    /// The URIs of a JSON value with their paths in it, a link object's ({"_uri": ...}) at the object's, property names that are URIs too
    /// </summary>
    internal static List<(string Path, string Uri)> LinksIn(JToken json)
    {
        var links = new List<(string Path, string Uri)>();
        AssetLinks.AddLinks(links, string.Empty, json);
        return links;
    }

    internal static IEnumerable<LinkLocation> Locate(string kind, string? file, JToken json)
    {
        return LinksIn(json).Select(link => new LinkLocation(kind, file, link.Path, null, link.Uri)).ToList();
    }
}
