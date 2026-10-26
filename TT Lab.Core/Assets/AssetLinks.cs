using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Project;

namespace TT_Lab.Assets;

/// <summary>
/// Links are the URIs of what they link to, wherever TT Lab keeps them: assets' JSON (LabURI is {"_uri": ...}), the materials and
/// collision surfaces of model files, prefabs and build profiles. Moving assets gives every file linking to them their new URIs and
/// copying assets gives the copies' files the URIs of the copies, as text: what's around a link stays as it was written
/// </summary>
internal static class AssetLinks
{
    public const string UriPrefix = "res://";
    private static readonly Byte[] TlmMagic = "TLM\0"u8.ToArray();
    private const Int32 TlmHeaderSize = 12;

    // Newtonsoft's escaping for the files it writes, System.Text.Json's for model files
    public static string QuoteNewtonsoft(string value) => JsonConvert.ToString(value);

    public static string QuoteSystemText(string value) => System.Text.Json.JsonSerializer.Serialize(value);

    /// <summary>
    /// Every string of the JSON that's a URI, a string is read whole so a URI inside a longer one isn't a link
    /// </summary>
    public static IEnumerable<string> UrisIn(string json)
    {
        foreach (var (_, _, value) in UriStrings(json))
        {
            yield return value;
        }
    }

    /// <summary>
    /// The JSON with the strings that are URIs the map has replaced, null when it has none
    /// </summary>
    public static string? Remap(string json, IReadOnlyDictionary<string, string> map, Func<string, string> quote)
    {
        return Remap(json, value => map.TryGetValue(value, out var replacement) ? replacement : null, quote);
    }

    /// <summary>
    /// The JSON with the strings that are URIs the mapper gives another URI for replaced (values and property names alike), null when it
    /// gives none: a mod's export names a package's URIs after the mod
    /// </summary>
    public static string? Remap(string json, Func<string, string?> map, Func<string, string> quote)
    {
        StringBuilder? result = null;
        var copied = 0;
        foreach (var (start, end, value) in UriStrings(json))
        {
            if (map(value) is not { } replacement)
            {
                continue;
            }

            result ??= new StringBuilder(json.Length);
            result.Append(json, copied, start - copied).Append(quote(replacement));
            copied = end;
        }

        if (result == null)
        {
            return null;
        }

        result.Append(json, copied, json.Length - copied);
        return result.ToString();
    }

    // The strings starting with the URI prefix: where their opening quote is, past their closing one, and their text
    internal static IEnumerable<(int Start, int End, string Value)> UriStrings(string json)
    {
        var position = 0;
        while (position < json.Length)
        {
            if (json[position] != '"')
            {
                position++;
                continue;
            }

            var start = position++;
            var escaped = false;
            while (position < json.Length && json[position] != '"')
            {
                if (json[position] == '\\')
                {
                    escaped = true;
                    position++;
                }

                position++;
            }

            if (position >= json.Length)
            {
                yield break;
            }

            var end = ++position;
            var length = end - start - 2;
            if (length < UriPrefix.Length || string.CompareOrdinal(json, start + 1, UriPrefix, 0, UriPrefix.Length) != 0)
            {
                continue;
            }

            var value = escaped ? Unescape(json.Substring(start, end - start)) : json.Substring(start + 1, length);
            if (value != null)
            {
                yield return (start, end, value);
            }
        }
    }

    // Every string literal of the JSON, property names included, in the order they're written: where its opening quote is, past its closing
    // one, and its text (none for one whose escapes don't read)
    internal static IEnumerable<(int Start, int End, string? Value)> StringLiterals(string json)
    {
        var position = 0;
        while (position < json.Length)
        {
            if (json[position] != '"')
            {
                position++;
                continue;
            }

            var start = position++;
            var escaped = false;
            while (position < json.Length && json[position] != '"')
            {
                if (json[position] == '\\')
                {
                    escaped = true;
                    position++;
                }

                position++;
            }

            if (position >= json.Length)
            {
                yield break;
            }

            var end = ++position;
            yield return (start, end, escaped ? Unescape(json.Substring(start, end - start)) : json.Substring(start + 1, end - start - 2));
        }
    }

    private static string? Unescape(string quoted)
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<string>(quoted);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// How what only looks at files in the background (the link index) opens them: others may write, replace or delete them meanwhile. On
    /// Windows a file open for reading alone can't be written or replaced, TT Lab's saves and Blender's exports over it failed. What changed
    /// under such a read is read again by the file's length and write time
    /// </summary>
    public const FileShare SharedReading = FileShare.ReadWrite | FileShare.Delete;

    /// <summary>
    /// A text file's text and whether it starts with a byte order mark, which writing it back keeps
    /// </summary>
    public static (string Text, bool Bom) ReadText(string path, FileShare share = FileShare.Read)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, share, 1, FileOptions.SequentialScan);
        // A file written meanwhile may be shorter by now than it was when it was opened
        var bytes = new Byte[stream.Length];
        var length = stream.ReadAtLeast(bytes, bytes.Length, false);
        var bom = length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return (Encoding.UTF8.GetString(bytes, bom ? 3 : 0, length - (bom ? 3 : 0)), bom);
    }

    /// <param name="journal">What keeps the file as it was first, to be taken back (<see cref="FileJournal"/>)</param>
    public static void WriteText(string path, string text, bool bom, FileJournal? journal = null)
    {
        if (journal != null)
        {
            journal.WriteText(path, text, bom);
            return;
        }

        using (WriteGuard.Check(path))
        {
            File.WriteAllText(path, text, new UTF8Encoding(bom));
        }

        AssetFileStamps.Record(path);
        Project.Links.LinkIndex.Written(path);
    }

    /// <param name="journal">What keeps the file as it was first, to be taken back (<see cref="FileJournal"/>)</param>
    public static void WriteBytes(string path, Byte[] bytes, FileJournal? journal = null)
    {
        if (journal != null)
        {
            journal.WriteBytes(path, bytes);
            return;
        }

        using (WriteGuard.Check(path))
        {
            File.WriteAllBytes(path, bytes);
        }

        AssetFileStamps.Record(path);
        Project.Links.LinkIndex.Written(path);
    }

    /// <summary>
    /// Gives a JSON file the URIs the map has, written to the destination (its own place when there's none) through the journal when there's
    /// one. Whether anything changed
    /// </summary>
    public static bool RemapJsonFile(string path, IReadOnlyDictionary<string, string> map, string? destination = null, FileJournal? journal = null)
    {
        var (text, bom) = ReadText(path);
        var remapped = Remap(text, map, QuoteNewtonsoft);
        if (remapped == null)
        {
            if (destination != null)
            {
                Copy(path, destination, journal);
            }

            return false;
        }

        WriteText(destination ?? path, remapped, bom, journal);
        return true;
    }

    /// <summary>
    /// Gives a model file's JSON or a JSON file the URIs the map has, in place: whether anything changed
    /// </summary>
    public static bool RemapFile(string path, IReadOnlyDictionary<string, string> map, FileJournal? journal = null)
    {
        return IsModelFile(path) ? RemapModelFile(path, map, journal: journal) : RemapJsonFile(path, map, journal: journal);
    }

    /// <summary>
    /// The URIs a TT Lab model file's JSON has, read without its binary data
    /// </summary>
    public static List<string> UrisInModelFile(string path, FileShare share = FileShare.Read)
    {
        return ReadModelJson(path, share) is { } json ? UrisIn(json).ToList() : [];
    }

    /// <summary>
    /// The URIs a model file's bytes name, none of what isn't a model file (a picture)
    /// </summary>
    public static List<string> UrisInModelBytes(Byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        return ReadModelJson(stream) is { } json ? UrisIn(json).ToList() : [];
    }

    /// <summary>
    /// The URIs a data file's bytes name: a model file's JSON, or the JSON data itself (a material's), none of a picture
    /// </summary>
    public static List<string> UrisInDataBytes(Byte[] bytes)
    {
        if (UrisInModelBytes(bytes) is { Count: > 0 } models)
        {
            return models;
        }

        var start = bytes.AsSpan().IndexOfAnyExcept(" \t\r\n\uFEFF"u8);
        return start >= 0 && bytes[start] is (Byte)'{' or (Byte)'[' ? UrisIn(Encoding.UTF8.GetString(bytes)).ToList() : [];
    }

    /// <summary>
    /// The assets a value links, walking what holds links (TT Lab's types marked to reference assets, lists, links themselves) like the
    /// references of an asset's data are found
    /// </summary>
    public static HashSet<string> UrisInValue(object? value)
    {
        var found = new HashSet<string>();
        AddUris(value, found, new HashSet<object>(ReferenceEqualityComparer.Instance));
        return found;
    }

    private static void AddUris(object? value, HashSet<string> found, HashSet<object> visited)
    {
        switch (value)
        {
            case null or string:
                return;
            case LabURI uri:
                if (uri != LabURI.Empty)
                {
                    found.Add(uri.ToString());
                }

                return;
        }

        if (value.GetType().IsValueType || !visited.Add(value))
        {
            return;
        }

        if (value is System.Collections.IEnumerable list)
        {
            foreach (var item in list)
            {
                AddUris(item, found, visited);
            }

            return;
        }

        if (value.GetType().GetCustomAttributes(typeof(ReferencesAssetsAttribute), true).Length == 0)
        {
            return;
        }

        foreach (var property in value.GetType().GetProperties())
        {
            if (property.PropertyType == typeof(string) || property.GetIndexParameters().Length > 0 || !property.CanRead
                || property.GetCustomAttributes(typeof(JsonIgnoreAttribute), true).Length > 0)
            {
                continue;
            }

            object? held;
            try
            {
                held = property.GetValue(value);
            }
            catch (System.Reflection.TargetInvocationException)
            {
                continue;
            }

            AddUris(held, found, visited);
        }
    }

    internal static string? ReadModelJson(string path, FileShare share = FileShare.Read)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, share);
        return ReadModelJson(stream);
    }

    private static string? ReadModelJson(Stream stream)
    {
        var header = new Byte[TlmHeaderSize];
        if (stream.ReadAtLeast(header, TlmHeaderSize, false) != TlmHeaderSize || !header.AsSpan(0, 4).SequenceEqual(TlmMagic))
        {
            return null;
        }

        // A length past the file's end is no model file's (one written meanwhile, a broken one), nothing is made that big for it
        var length = BitConverter.ToInt32(header, 8);
        if (length < 0 || length > stream.Length - stream.Position)
        {
            return null;
        }

        var json = new Byte[length];
        return stream.ReadAtLeast(json, length, false) == length ? Encoding.UTF8.GetString(json) : null;
    }

    /// <summary>
    /// Gives a TT Lab model file's JSON the URIs the map has, its binary data stays as it is. Written to the destination (its own place
    /// when there's none) through the journal when there's one, whether anything changed
    /// </summary>
    public static bool RemapModelFile(string path, IReadOnlyDictionary<string, string> map, string? destination = null, FileJournal? journal = null)
    {
        var remapped = EditModelJson(File.ReadAllBytes(path), json => Remap(json, map, QuoteSystemText));
        if (remapped == null)
        {
            if (destination != null)
            {
                Copy(path, destination, journal);
            }

            return false;
        }

        WriteBytes(destination ?? path, remapped, journal);
        return true;
    }

    /// <summary>
    /// A TT Lab model file's bytes with the URIs of its JSON the mapper gives another URI for replaced (System.Text.Json's quoting, which
    /// model files are written with), its binary data as it was: none when it names none of them or the bytes aren't a model file's
    /// </summary>
    public static Byte[]? RemapModelBytes(Byte[] bytes, Func<string, string?> map) => EditModelJson(bytes, json => Remap(json, map, QuoteSystemText));

    /// <summary>
    /// A TT Lab model file's bytes with its JSON made over by the edit, its binary data as it was: none when the edit gives none back (it
    /// changed nothing) or the bytes aren't a model file's
    /// </summary>
    public static Byte[]? EditModelJson(Byte[] bytes, Func<string, string?> edit)
    {
        var length = bytes.Length >= TlmHeaderSize && bytes.AsSpan(0, 4).SequenceEqual(TlmMagic) ? BitConverter.ToInt32(bytes, 8) : -1;
        if (length < 0 || TlmHeaderSize + length > bytes.Length || edit(Encoding.UTF8.GetString(bytes, TlmHeaderSize, length)) is not { } edited)
        {
            return null;
        }

        // The JSON is padded to 4 bytes with spaces, the binary data after it is written as it was
        var json = Encoding.UTF8.GetBytes(edited.TrimEnd(' '));
        var padding = -json.Length & 3;
        using var stream = new MemoryStream(bytes.Length - length + json.Length + padding);
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(bytes, 0, 8);
            writer.Write(json.Length + padding);
            writer.Write(json);
            for (var i = 0; i < padding; i++)
            {
                writer.Write((Byte)' ');
            }

            writer.Write(bytes, TlmHeaderSize + length, bytes.Length - TlmHeaderSize - length);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// A TT Lab model file's bytes with the materials the map has (by their URIs) named in their place as plain project materials, the name the
    /// file gave them kept: what Blender made of them (their Blender IDs, settings and pictures) goes with them, or Blender's changes would go
    /// into what's put in their place. None when it names none of them or isn't a model file
    /// </summary>
    public static Byte[]? ReplaceModelMaterials(Byte[] bytes, IReadOnlyDictionary<string, string> map)
    {
        return EditModelJson(bytes, json =>
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject root
                || root["materials"] is not System.Text.Json.Nodes.JsonArray materials)
            {
                return null;
            }

            var changed = false;
            for (var i = 0; i < materials.Count; i++)
            {
                if (materials[i] is System.Text.Json.Nodes.JsonObject material && material["uri"] is System.Text.Json.Nodes.JsonValue value
                                                                              && value.TryGetValue<string>(out var uri) && map.TryGetValue(uri, out var replacement))
                {
                    materials[i] = new System.Text.Json.Nodes.JsonObject { ["uri"] = replacement, ["name"] = material["name"]?.DeepClone() };
                    changed = true;
                }
            }

            return changed ? root.ToJsonString() : null;
        });
    }

    // A copy's file as it is, nothing of it to give other URIs
    private static void Copy(string path, string destination, FileJournal? journal)
    {
        if (journal != null)
        {
            journal.WriteBytes(destination, File.ReadAllBytes(path));
            return;
        }

        using (WriteGuard.Check(destination))
        {
            File.Copy(path, destination);
        }

        Project.Links.LinkIndex.Written(destination);
    }

    public static bool IsModelFile(string path) => path.EndsWith(".tlm", StringComparison.OrdinalIgnoreCase);

    public static bool IsJsonFile(string path) => path.EndsWith(".data", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The links an asset keeps in itself rather than its data: what it references, a chunk's resources, versions, sky and own values, a
    /// folder's children, a package's dependencies
    /// </summary>
    public static IEnumerable<LabURI> MetadataLinks(IAsset asset)
    {
        foreach (var reference in asset.References)
        {
            yield return reference;
        }

        switch (asset)
        {
            case LevelChunk chunk:
                foreach (var (_, uri) in ChunkLinks(chunk))
                {
                    yield return new LabURI(uri);
                }

                break;
            case Folder folder:
                foreach (var uri in folder.Children.Append(folder.Parent))
                {
                    yield return uri;
                }

                break;
            case Package package:
                foreach (var uri in package.Dependencies)
                {
                    yield return uri;
                }

                break;
        }
    }

    /// <summary>
    /// The links a chunk keeps in itself with their JSON paths in its metadata: its resources, item versions, sky and own values (the assets
    /// they're of and the URIs in their values). What moving (<see cref="MetadataLinks"/>) and the link index find in a chunk
    /// </summary>
    internal static List<(string Path, string Uri)> ChunkLinks(LevelChunk chunk)
    {
        var links = new List<(string Path, string Uri)>();
        AddLinks(links, nameof(LevelChunk.ChunkResources), chunk.ChunkResources.ToArray());
        AddLinks(links, nameof(LevelChunk.ItemVersions), chunk.ItemVersions.ToArray());
        AddLink(links, nameof(LevelChunk.Skydome), chunk.Skydome);
        var overrides = chunk.Overrides.ToArray();
        for (var i = 0; i < overrides.Length; i++)
        {
            var path = JsonPaths.Index(nameof(LevelChunk.Overrides), i);
            AddLink(links, JsonPaths.Property(path, nameof(AssetOverride.Asset)), overrides[i]?.Asset);
            foreach (var (key, value) in overrides[i]?.Values.ToArray() ?? [])
            {
                AddLinks(links, JsonPaths.Property(JsonPaths.Property(path, nameof(AssetOverride.Values)), key), value);
            }
        }

        return links;
    }

    private static void AddLinks(List<(string Path, string Uri)> links, string property, LabURI?[] uris)
    {
        for (var i = 0; i < uris.Length; i++)
        {
            AddLink(links, JsonPaths.Index(property, i), uris[i]);
        }
    }

    private static void AddLink(List<(string Path, string Uri)> links, string path, LabURI? uri)
    {
        if (uri?.ToString() is { } text)
        {
            links.Add((path, text));
        }
    }

    /// <summary>
    /// The strings of a JSON value that are URIs with their paths, property names too, a link object's ({"_uri": ...}) at the object's
    /// </summary>
    internal static void AddLinks(List<(string Path, string Uri)> links, string path, JToken? token)
    {
        switch (token)
        {
            case JValue { Type: JTokenType.String, Value: string text } when text.StartsWith(UriPrefix, StringComparison.Ordinal):
                links.Add((path, text));
                break;
            case JObject link when link.Count == 1 && link["_uri"] is JValue { Type: JTokenType.String, Value: string uri }:
                links.Add((path, uri));
                break;
            case JObject value:
                foreach (var property in value.Properties().ToArray())
                {
                    var propertyPath = JsonPaths.Property(path, property.Name);
                    if (property.Name.StartsWith(UriPrefix, StringComparison.Ordinal))
                    {
                        links.Add((propertyPath, property.Name));
                    }

                    AddLinks(links, propertyPath, property.Value);
                }

                break;
            case JArray array:
                var items = array.ToArray();
                for (var i = 0; i < items.Length; i++)
                {
                    AddLinks(links, JsonPaths.Index(path, i), items[i]);
                }

                break;
        }
    }

    /// <summary>
    /// Gives the links the asset keeps in itself the URIs the map has, whether any changed: what it references, its parameters that are URIs
    /// (a Blender material's model), a chunk's resources, versions, sky and own values (the assets they're of and the URIs in their values,
    /// keys included), a folder's children and parent, a package's dependencies
    /// </summary>
    public static bool RemapMetadata(IAsset asset, IReadOnlyDictionary<LabURI, LabURI> map)
    {
        var changed = RemapList(asset.References, map);
        changed |= RemapParameters(asset.Parameters, map);
        switch (asset)
        {
            case LevelChunk chunk:
                changed |= RemapList(chunk.ChunkResources, map);
                changed |= RemapList(chunk.ItemVersions, map);
                if (map.TryGetValue(chunk.Skydome, out var skydome))
                {
                    chunk.Skydome = skydome;
                    changed = true;
                }

                foreach (var @override in chunk.Overrides)
                {
                    if (map.TryGetValue(@override.Asset, out var overridden))
                    {
                        @override.Asset = overridden;
                        changed = true;
                    }

                    foreach (var value in @override.Values.Values)
                    {
                        changed |= RemapToken(value, map);
                    }
                }

                break;
            case Folder folder:
                changed |= RemapList(folder.Children, map);
                if (map.TryGetValue(folder.Parent, out var parent))
                {
                    folder.Parent = parent;
                    changed = true;
                }

                break;
            case Package package:
                changed |= RemapList(package.Dependencies, map);
                break;
        }

        return changed;
    }

    private static IEnumerable<JValue> StringsIn(JToken token)
    {
        var tokens = token is JContainer container ? container.DescendantsAndSelf() : [token];
        return tokens.OfType<JValue>().Where(value => value.Type == JTokenType.String);
    }

    private static bool RemapList(List<LabURI> uris, IReadOnlyDictionary<LabURI, LabURI> map)
    {
        var changed = false;
        for (var i = 0; i < uris.Count; i++)
        {
            if (map.TryGetValue(uris[i], out var replacement))
            {
                uris[i] = replacement;
                changed = true;
            }
        }

        return changed;
    }

    // The parameters that are URIs, the way the link index finds them
    private static bool RemapParameters(Dictionary<string, object?> parameters, IReadOnlyDictionary<LabURI, LabURI> map)
    {
        var changed = false;
        foreach (var (key, value) in parameters.ToList())
        {
            switch (value)
            {
                case string text when text.StartsWith(UriPrefix, StringComparison.Ordinal) && map.TryGetValue(new LabURI(text), out var replacement):
                    parameters[key] = replacement.ToString();
                    changed = true;
                    break;
                case LabURI uri when map.TryGetValue(uri, out var replacement):
                    parameters[key] = replacement;
                    changed = true;
                    break;
                case JToken token:
                    changed |= RemapToken(token, map);
                    break;
            }
        }

        return changed;
    }

    private static bool RemapToken(JToken token, IReadOnlyDictionary<LabURI, LabURI> map)
    {
        var changed = false;
        foreach (var value in StringsIn(token).ToList())
        {
            var text = (string)value!;
            if (text.StartsWith(UriPrefix, StringComparison.Ordinal) && map.TryGetValue(new LabURI(text), out var replacement))
            {
                value.Value = replacement.ToString();
                changed = true;
            }
        }

        // Keys that are URIs (a dictionary keyed by what it links to) are renamed where they are, unless their object has the new one too. The
        // deepest first: a property takes a copy of its value
        var properties = token is JContainer container ? container.DescendantsAndSelf().OfType<JProperty>().Reverse().ToList() : [];
        foreach (var property in properties)
        {
            if (!property.Name.StartsWith(UriPrefix, StringComparison.Ordinal) || !map.TryGetValue(new LabURI(property.Name), out var replacement)
                || property.Parent is not JObject keyed || keyed.ContainsKey(replacement.ToString()))
            {
                continue;
            }

            property.Replace(new JProperty(replacement.ToString(), property.Value));
            changed = true;
        }

        return changed;
    }
}
