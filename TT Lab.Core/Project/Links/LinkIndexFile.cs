using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;

namespace TT_Lab.Project.Links;

// The link index kept between sessions, build/cache/links.ttindex: gzipped JSON of what TT Lab's code and the extractors were (an index of
// others is made again), then every holder with its flags (failed, partial), the files it was read from (their lengths and write times) and
// its links and names as written. URIs, names and kinds are in tables the holders refer to by their places
internal static class LinkIndexFile
{
    public const int FormatVersion = 2;

    // A holder's flags: its extraction failed, its links are only some of them
    private const int FailedFlag = 0x1;
    private const int PartialFlag = 0x2;

    public static string PathOf(string projectPath) => Path.Combine(projectPath, "build", "cache", "links.ttindex");

    /// <summary>
    /// TT Lab's code the links were read by: the core's and TwinTech's (the scripts' lexer) versions, and the mods the project depends on,
    /// which names in scripts are found among (another mod or another order of them is another index)
    /// </summary>
    public static string CoreFingerprint(IReadOnlyList<ProjectMod>? mods = null)
    {
        var code = $"{typeof(LinkIndexFile).Assembly.ManifestModule.ModuleVersionId:N}+{typeof(Twinsanity.AgentLab.AgentLabLexer).Assembly.ManifestModule.ModuleVersionId:N}";
        return mods is not { Count: > 0 } ? code : $"{code}|{string.Join("|", mods.Select(mod => $"{mod.Id}@{mod.Version}@{mod.Sha256}"))}";
    }

    /// <summary>
    /// The holders the file has, none when there's no file, it doesn't read or it was made by other code or other extractors
    /// </summary>
    public static Dictionary<string, Extraction>? Read(string path, string core, string extractors)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            // Another TT Lab with the project open may put its file in this one's place meanwhile
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new JsonTextReader(new StreamReader(gzip)) { DateParseHandling = DateParseHandling.None };
            Expect(reader, JsonToken.StartObject);
            if (ReadInteger(reader, "Version") != FormatVersion || ReadString(reader, "Core") != core || ReadString(reader, "Extractors") != extractors)
            {
                return null;
            }

            var kinds = ReadStrings(reader, "Kinds");
            var strings = ReadStrings(reader, "Strings");
            ExpectProperty(reader, "Holders");
            Expect(reader, JsonToken.StartArray);
            var holders = new Dictionary<string, Extraction>(StringComparer.Ordinal);
            while (Next(reader) != JsonToken.EndArray)
            {
                Expect(reader, JsonToken.StartArray, false);
                var key = strings[ReadInteger(reader)];
                var flags = ReadInteger(reader);
                var failed = (flags & FailedFlag) != 0;
                var partial = (flags & PartialFlag) != 0;
                var stamps = new List<LinkStamp>();
                foreach (var item in Triples(reader))
                {
                    // Every holder has its own files' keys, kept once
                    var stampKey = (string)item[0]! switch
                    {
                        LinkStamp.Primary => LinkStamp.Primary,
                        LinkStamp.Data => LinkStamp.Data,
                        LinkStamp.Override => LinkStamp.Override,
                        var relative => relative
                    };
                    stamps.Add(new LinkStamp(stampKey, Convert.ToInt64(item[1]), Convert.ToInt64(item[2])));
                }

                var links = Pairs(reader).Select(pair => (strings[pair.First], kinds[pair.Second])).ToList();
                var names = Pairs(reader).Select(pair => (strings[pair.First], kinds[pair.Second])).ToList();
                Expect(reader, JsonToken.EndArray);
                holders[key] = new Extraction(key, stamps.ToArray(), links, names, failed, partial);
            }

            return holders;
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or InvalidCastException or FormatException
                                              or ArgumentOutOfRangeException or OverflowException)
        {
            Log.WriteLine($"The link index of the project couldn't be read, it's made again: {exception.Message}", Log.LogType.Debug);
            return null;
        }
    }

    public static void Write(string path, string core, string extractors, IReadOnlyCollection<Extraction> holders)
    {
        var strings = new List<string>();
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var kinds = new List<string>();
        int Id(string text)
        {
            if (!ids.TryGetValue(text, out var id))
            {
                id = strings.Count;
                strings.Add(text);
                ids.Add(text, id);
            }

            return id;
        }

        int Kind(string kind)
        {
            var index = kinds.IndexOf(kind);
            if (index < 0)
            {
                kinds.Add(kind);
                index = kinds.Count - 1;
            }

            return index;
        }

        var ordered = holders.OrderBy(holder => holder.Key, StringComparer.Ordinal)
            .Select(holder => (Key: Id(holder.Key), Flags: (holder.Failed ? FailedFlag : 0) | (holder.Partial ? PartialFlag : 0), holder.Stamps,
                Links: holder.Links.Select(link => (Id(link.Raw), Kind(link.Kind))).ToList(),
                Names: holder.Names.Select(name => (Id(name.Name), Kind(name.Kind))).ToList()))
            .ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // A file half written isn't the index, the one before it stays until this one is whole. The temporary file has one name, like the
        // build cache's, so the next write replaces what a TT Lab closing while it wrote left there; another TT Lab with the project open
        // writing it now keeps this one from writing
        var temporary = path + ".tmp";
        var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
            using (var writer = new JsonTextWriter(new StreamWriter(gzip)))
            {
                writer.WriteStartObject();
                writer.WritePropertyName("Version");
                writer.WriteValue(FormatVersion);
                writer.WritePropertyName("Core");
                writer.WriteValue(core);
                writer.WritePropertyName("Extractors");
                writer.WriteValue(extractors);
                WriteStrings(writer, "Kinds", kinds);
                WriteStrings(writer, "Strings", strings);
                writer.WritePropertyName("Holders");
                writer.WriteStartArray();
                foreach (var holder in ordered)
                {
                    writer.WriteStartArray();
                    writer.WriteValue(holder.Key);
                    writer.WriteValue(holder.Flags);
                    writer.WriteStartArray();
                    foreach (var stamp in holder.Stamps)
                    {
                        writer.WriteValue(stamp.Key);
                        writer.WriteValue(stamp.Length);
                        writer.WriteValue(stamp.Ticks);
                    }

                    writer.WriteEndArray();
                    WritePairs(writer, holder.Links);
                    WritePairs(writer, holder.Names);
                    writer.WriteEndArray();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            File.Move(temporary, path, true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }

    private static void WriteStrings(JsonWriter writer, string name, IEnumerable<string> values)
    {
        writer.WritePropertyName(name);
        writer.WriteStartArray();
        foreach (var value in values)
        {
            writer.WriteValue(value);
        }

        writer.WriteEndArray();
    }

    private static void WritePairs(JsonWriter writer, IEnumerable<(int First, int Second)> pairs)
    {
        writer.WriteStartArray();
        foreach (var (first, second) in pairs)
        {
            writer.WriteValue(first);
            writer.WriteValue(second);
        }

        writer.WriteEndArray();
    }

    private static JsonToken Next(JsonReader reader)
    {
        if (!reader.Read())
        {
            throw new InvalidDataException("The file ends too soon");
        }

        return reader.TokenType;
    }

    private static void Expect(JsonReader reader, JsonToken token, bool read = true)
    {
        if ((read ? Next(reader) : reader.TokenType) != token)
        {
            throw new InvalidDataException($"{token} expected at {reader.Path}, {reader.TokenType} found");
        }
    }

    private static void ExpectProperty(JsonReader reader, string name)
    {
        Expect(reader, JsonToken.PropertyName);
        if ((string?)reader.Value != name)
        {
            throw new InvalidDataException($"{name} expected, {reader.Value} found");
        }
    }

    private static int ReadInteger(JsonReader reader, string name)
    {
        ExpectProperty(reader, name);
        return ReadInteger(reader);
    }

    private static int ReadInteger(JsonReader reader)
    {
        Expect(reader, JsonToken.Integer);
        return Convert.ToInt32(reader.Value);
    }

    private static string ReadString(JsonReader reader, string name)
    {
        ExpectProperty(reader, name);
        Expect(reader, JsonToken.String);
        return (string)reader.Value!;
    }

    private static List<string> ReadStrings(JsonReader reader, string name)
    {
        ExpectProperty(reader, name);
        Expect(reader, JsonToken.StartArray);
        var values = new List<string>();
        while (Next(reader) != JsonToken.EndArray)
        {
            if (reader.TokenType != JsonToken.String)
            {
                throw new InvalidDataException($"A string expected at {reader.Path}");
            }

            values.Add((string)reader.Value!);
        }

        return values;
    }

    private static List<(int First, int Second)> Pairs(JsonReader reader)
    {
        Expect(reader, JsonToken.StartArray);
        var pairs = new List<(int, int)>();
        while (Next(reader) != JsonToken.EndArray)
        {
            Expect(reader, JsonToken.Integer, false);
            var first = Convert.ToInt32(reader.Value);
            Expect(reader, JsonToken.Integer);
            pairs.Add((first, Convert.ToInt32(reader.Value)));
        }

        return pairs;
    }

    private static IEnumerable<object?[]> Triples(JsonReader reader)
    {
        Expect(reader, JsonToken.StartArray);
        var triples = new List<object?[]>();
        while (Next(reader) != JsonToken.EndArray)
        {
            Expect(reader, JsonToken.String, false);
            var key = reader.Value;
            Expect(reader, JsonToken.Integer);
            var length = reader.Value;
            Expect(reader, JsonToken.Integer);
            triples.Add([key, length, reader.Value]);
        }

        return triples;
    }
}
