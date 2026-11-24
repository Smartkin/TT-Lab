using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Pc.Packaging;

// A package that's already there and what another is made over: what its index says, which entry every asset has in it and what each holds
internal sealed class PackageBase : IBasePaths
{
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

    // What the package has of the game's executable, none without it: its languages are what spoken sounds are named by
    public JObject? Tables { get; init; }

    // A package's file. An InvalidDataException when it isn't one of this format
    public static PackageBase Read(string file) => Read(file, zip =>
    {
        var index = BytesOf(zip, PcFormat.IndexEntry) ?? throw NoIndex();
        var tables = BytesOf(zip, PcFormat.TablesEntry);
        return new PackageBase(PackageIndex.Parse(ParseJson(index)), ContentStore.ContentOf(index).Hash) { Tables = tables == null ? null : ParseJson(tables) };
    });

    // The SHA-256 of a package's index alone, nothing of what it says read
    public static string HashOfIndex(string file) => Read(file, zip => ContentStore.ContentOf(BytesOf(zip, PcFormat.IndexEntry) ?? throw NoIndex()).Hash);

    private static T Read<T>(string file, Func<ZipArchive, T> read)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            return read(zip);
        }
        catch (Exception exception) when (exception is JsonException or InvalidCastException or ArgumentException or FormatException or InvalidDataException or NullReferenceException)
        {
            throw new InvalidDataException($"{Path.GetFileName(file)} isn't a package of this converter: {exception.Message}", exception);
        }
    }

    private static InvalidDataException NoIndex() => new($"it has no {PcFormat.IndexEntry}");

    private static byte[]? BytesOf(ZipArchive zip, string path)
    {
        if (zip.GetEntry(path) is not { } entry)
        {
            return null;
        }

        using var stream = entry.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static JObject ParseJson(byte[] bytes) => JObject.Parse(Encoding.UTF8.GetString(bytes));

    public string? PathOf(string uri, string? level)
    {
        return level != null && _paths.TryGetValue((uri, level), out var version) ? version : _paths.GetValueOrDefault((uri, null));
    }

    public string? HashOf(string path) => _entries.GetValueOrDefault(path)?.Content.Hash;

    public string? PathOfContent(string kind, string hash) => _contents.GetValueOrDefault((kind, hash));

    public bool HasPath(string path) => _names.Contains(path);

    public string? HashOfLevel(string level) => Index.Levels.FirstOrDefault(entry => entry.Path == level)?.Content.Hash;
}
