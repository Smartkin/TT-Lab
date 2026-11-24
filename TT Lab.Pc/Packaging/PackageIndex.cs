using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Pc.Packaging;

// Index.json: every entry of a package with what it holds, the game's IDs of it, the TT Lab assets it stands for (in which levels, when only in some) and
// the levels having it, and every level's file
internal sealed class PackageIndex
{
    internal sealed class Entry(string path, string kind, Content content)
    {
        public string Path { get; } = path;

        public string Kind { get; } = kind;

        public Content Content { get; } = content;

        public SortedSet<uint> Ids { get; } = [];

        // The assets the entry is, by their URIs: the levels it's their version in, none where it's what they are everywhere else
        public SortedDictionary<string, SortedSet<string>> Uris { get; } = new(StringComparer.Ordinal);

        public SortedSet<string> Levels { get; } = new(StringComparer.Ordinal);
    }

    internal sealed record Level(string Path, string Uri, Content Content);

    public string? ReleaseId { get; init; }

    public List<Entry> Entries { get; } = [];

    public List<Level> Levels { get; } = [];

    public JObject ToJson()
    {
        var entries = new JObject();
        foreach (var entry in Entries.OrderBy(entry => entry.Path, StringComparer.Ordinal))
        {
            var json = new JObject { ["Kind"] = entry.Kind, ["Hash"] = entry.Content.Hash, ["Size"] = entry.Content.Size };
            if (entry.Ids.Count > 0)
            {
                json["IDs"] = new JArray(entry.Ids.Select(id => (object)id).ToArray());
            }

            if (entry.Uris.Count > 0)
            {
                json["Uris"] = new JObject(entry.Uris.Select(uri => new JProperty(uri.Key, new JArray(uri.Value.Cast<object>().ToArray()))));
            }

            if (entry.Levels.Count > 0)
            {
                json["Levels"] = new JArray(entry.Levels.Cast<object>().ToArray());
            }

            entries[entry.Path] = json;
        }

        var levels = new JObject();
        foreach (var level in Levels.OrderBy(level => level.Path, StringComparer.Ordinal))
        {
            levels[level.Path] = new JObject { ["Hash"] = level.Content.Hash, ["Size"] = level.Content.Size, ["Uri"] = level.Uri };
        }

        return new JObject { ["Format"] = PcFormat.Number, ["Release"] = ReleaseId, ["Entries"] = entries, ["Levels"] = levels };
    }

    public static PackageIndex Parse(JObject json)
    {
        if ((int?)json["Format"] != PcFormat.Number)
        {
            throw new InvalidDataException($"its format is {json["Format"]?.ToString() ?? "none"}, this converter's is {PcFormat.Number}");
        }

        var index = new PackageIndex { ReleaseId = (string?)json["Release"] };
        foreach (var property in ((JObject)json["Entries"]!).Properties())
        {
            var value = (JObject)property.Value;
            var entry = new Entry(property.Name, (string)value["Kind"]!, ContentOf(value));
            entry.Ids.UnionWith((value["IDs"] as JArray ?? []).Select(id => (uint)id));
            foreach (var uri in (value["Uris"] as JObject)?.Properties() ?? [])
            {
                entry.Uris[uri.Name] = new SortedSet<string>(((JArray)uri.Value).Select(level => (string)level!), StringComparer.Ordinal);
            }

            entry.Levels.UnionWith((value["Levels"] as JArray ?? []).Select(level => (string)level!));
            index.Entries.Add(entry);
        }

        foreach (var property in ((JObject)json["Levels"]!).Properties())
        {
            var value = (JObject)property.Value;
            index.Levels.Add(new Level(property.Name, (string)value["Uri"]!, ContentOf(value)));
        }

        return index;
    }

    private static Content ContentOf(JObject json)
    {
        return new Content((string)json["Hash"]!, long.Parse(json["Size"]!.ToString(), CultureInfo.InvariantCulture));
    }
}
