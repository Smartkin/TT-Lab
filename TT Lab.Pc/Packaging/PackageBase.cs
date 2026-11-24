using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Pc.Packaging;

// A package that's already there and what another is made over: what its index says, which entry every asset has in it and what each holds
internal sealed class PackageBase
{
    // Where what a mod changes in some levels of an asset the levels share goes
    public const string SplitFolder = "Mods";

    private readonly Dictionary<string, PackageIndex.Entry> _entries;
    private readonly Dictionary<(string Uri, string? Level), string> _paths = new();
    private readonly Dictionary<(string Kind, string Hash), string> _contents = new();
    private readonly HashSet<string> _names;

    public PackageBase(PackageIndex index, string indexHash)
    {
        Index = index;
        IndexHash = indexHash;
        _entries = index.Entries.ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        _names = new HashSet<string>(_entries.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in index.Entries)
        {
            _contents.TryAdd((entry.Kind, entry.Content.Hash), entry.Path);
            foreach (var (uri, levels) in entry.Uris)
            {
                if (levels.Count == 0)
                {
                    _paths.TryAdd((uri, null), entry.Path);
                }

                foreach (var level in levels)
                {
                    _paths.TryAdd((uri, level), entry.Path);
                }
            }
        }
    }

    public PackageIndex Index { get; }

    // The SHA-256 of the index's bytes, what a mod package says it's made over
    public string IndexHash { get; }

    // A package's file. An InvalidDataException when it isn't one of this format
    public static PackageBase Read(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var entry = zip.GetEntry(PcFormat.IndexEntry) ?? throw new InvalidDataException($"it has no {PcFormat.IndexEntry}");
            using var stream = entry.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            var index = PackageIndex.Parse(JObject.Parse(System.Text.Encoding.UTF8.GetString(bytes.ToArray())));
            return new PackageBase(index, ContentStore.ContentOf(bytes.ToArray()).Hash);
        }
        catch (Exception exception) when (exception is JsonException or InvalidCastException or ArgumentException or FormatException or InvalidDataException or NullReferenceException)
        {
            throw new InvalidDataException($"{Path.GetFileName(file)} isn't a package of this converter: {exception.Message}", exception);
        }
    }

    public string? PathOf(string uri, string? level)
    {
        return level != null && _paths.TryGetValue((uri, level), out var version) ? version : _paths.GetValueOrDefault((uri, null));
    }

    public string? HashOf(string path) => _entries.GetValueOrDefault(path)?.Content.Hash;

    public string? PathOfContent(string kind, string hash) => _contents.GetValueOrDefault((kind, hash));

    public bool HasPath(string path) => _names.Contains(path);

    public string? HashOfLevel(string level) => Index.Levels.FirstOrDefault(entry => entry.Path == level)?.Content.Hash;
}
