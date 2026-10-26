using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Project.Links;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TestPlugin.Core;

// Asset types of a format of the plugin's own: a list of links, a line "link <URI>" each, the other lines kept as they are. A list's links
// are read and rewritten by its extractor (ILinkRewriter), a frozen list's by an extractor that can't rewrite them
public class TestLinkList : SerializableAsset
{
    public override UInt32 Section => 0;

    protected override String DataExt => ".links";

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData!.Disposed)
        {
            AssetData = new TestLinkListData(this);
            AssetData.Load(DataLoadPath);
        }

        return AssetData;
    }
}

public sealed class TestFrozenList : TestLinkList
{
    protected override String DataExt => ".frozen";
}

[ReferencesAssets]
public sealed class TestLinkListData : AbstractAssetData
{
    [JsonConstructor]
    public TestLinkListData() : base(null!)
    {
    }

    public TestLinkListData(IAsset owner) : base(owner)
    {
    }

    public List<LabURI> Links { get; set; } = [];

    protected override void SaveInternal(String dataPath, JsonSerializerSettings? settings = null)
    {
        File.WriteAllText(dataPath, string.Concat(Links.Select(link => $"link {link}\n")));
    }

    protected override void LoadInternal(String dataPath, JsonSerializerSettings? settings = null)
    {
        Links = LinkListFormat.Links(File.ReadAllText(dataPath)).Select(link => new LabURI(link.Uri)).ToList();
    }

    protected override void Dispose(bool disposing)
    {
    }

    public override void Import(LabURI package, string? variant, Int32? layoutId)
    {
    }

    public override ITwinItem Export(ITwinItemFactory factory) => throw new NotSupportedException();
}

// Where a list's lines have their links
internal static class LinkListFormat
{
    private const string Prefix = "link ";

    public static IEnumerable<(int Start, int End, string Uri)> Links(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var end = text.IndexOf('\n', start);
            var line = end < 0 ? text.Length : end;
            if (text.AsSpan(start, line - start).StartsWith(Prefix, StringComparison.Ordinal))
            {
                var uri = text[(start + Prefix.Length)..line].TrimEnd('\r');
                yield return (start + Prefix.Length, start + Prefix.Length + uri.Length, uri);
            }

            start = line + 1;
        }
    }

    // The text with the links at the spans written over
    public static string Replace(string text, IEnumerable<(int Start, int End, string Uri)> links)
    {
        var builder = new StringBuilder(text);
        foreach (var (start, end, uri) in links.OrderByDescending(link => link.Start))
        {
            builder.Remove(start, end - start).Insert(start, uri);
        }

        return builder.ToString();
    }
}

// A list's links read off its file and found where they are, of the extractor's kind
internal static class LinkListReader
{
    public static void Extract(LinkHolder holder, LinkSink sink)
    {
        var path = holder.DataFile!;
        sink.File(path);
        if (File.Exists(path))
        {
            foreach (var (_, _, uri) in LinkListFormat.Links(File.ReadAllText(path)))
            {
                sink.Link(uri);
            }
        }
    }

    public static IEnumerable<LinkLocation> Locate(LinkHolder holder, string kind)
    {
        var path = holder.DataFile!;
        if (!File.Exists(path))
        {
            return [];
        }

        return LinkListFormat.Links(File.ReadAllText(path)).Select(link => new LinkLocation(kind, holder.RelativePathOf(path), null, TextSpan.FromBounds(link.Start, link.End), link.Uri))
            .ToList();
    }
}

// A list's links, written anew where they are, of the kind it's registered as
public sealed class LinkListExtractor(string kind) : ILinkExtractor, ILinkRewriter
{
    public bool Reads(LinkHolder holder) => holder.Asset is TestLinkList and not TestFrozenList;

    public void Extract(LinkHolder holder, LinkSink sink) => LinkListReader.Extract(holder, sink);

    public IEnumerable<LinkLocation> Locate(LinkHolder holder) => LinkListReader.Locate(holder, kind);

    public byte[] Rewrite(LinkHolder holder, string file, byte[] content, IReadOnlyList<LinkRewrite> links)
    {
        var text = Encoding.UTF8.GetString(content);
        var found = LinkListFormat.Links(text).ToDictionary(link => link.Start);
        foreach (var link in links)
        {
            if (link.Location.Span is not { } span || !found.TryGetValue(span.Start, out var there) || there.Uri != link.Location.Text)
            {
                throw new IOException($"{file} has no link {link.Location.Text} where it had");
            }
        }

        return Encoding.UTF8.GetBytes(LinkListFormat.Replace(text, links.Select(link => (link.Location.Span!.Value.Start, link.Location.Span.Value.End, link.Written))));
    }

    public byte[]? Remap(LinkHolder holder, string file, byte[] content, Func<string, string?> map)
    {
        var text = Encoding.UTF8.GetString(content);
        var renamed = LinkListFormat.Links(text).Select(link => (link.Start, link.End, Uri: map(link.Uri))).Where(link => link.Uri != null).ToList();
        return renamed.Count == 0 ? null : Encoding.UTF8.GetBytes(LinkListFormat.Replace(text, renamed.Select(link => (link.Start, link.End, link.Uri!))));
    }
}

// A frozen list's links, read alone: nothing rewrites them
public sealed class FrozenListExtractor(string kind) : ILinkExtractor
{
    public bool Reads(LinkHolder holder) => holder.Asset is TestFrozenList;

    public void Extract(LinkHolder holder, LinkSink sink) => LinkListReader.Extract(holder, sink);

    public IEnumerable<LinkLocation> Locate(LinkHolder holder) => LinkListReader.Locate(holder, kind);
}
