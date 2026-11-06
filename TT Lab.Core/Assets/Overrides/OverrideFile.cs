using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Util;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// A layer's override of one asset, <c>&lt;Name&gt;.override</c>: its <see cref="OverrideDelta"/>, the data file next to it that takes
/// the place of data that isn't JSON, and the deltas of the asset's sidecars by their extensions (<see cref="IAsset.SidecarExtensions"/>),
/// which never count for the build (<see cref="GameHash"/>). A chunk's also holds what the layer changes of the assets the chunk's file keeps
/// (<see cref="Resources"/>) and what it added to the chunk (<see cref="Added"/>): a chunk has one override file
/// </summary>
/// <remarks>
/// Written indented with a line feed after every line, the delta's maps in the ordinal order of their keys and values in the order the
/// serializer gave them, as UTF-8 without a byte order mark, so the same override is the same bytes and reading and writing one again
/// changes none. Reading text that isn't JSON is a <see cref="JsonException"/> and JSON TT Lab doesn't write as an override file an
/// <see cref="InvalidDataException"/> (a section, path or key of another kind, a newer format, an asset that isn't a URI), so applying
/// what was read never throws: what it can't do goes to the conflicts (<see cref="LayerApply"/>)
/// </remarks>
internal sealed class OverrideFile
{
    // Format 2 keeps a chunk's assets in the chunk's override, and files of format 1 are of projects whose chunks' assets are in files of their own
    public const int CurrentFormat = 2;
    public const string Extension = ".override";

    private const string SidecarsSection = "Sidecars";
    private const string ResourcesSection = "Resources";
    private const string AddedSection = "Added";
    private static readonly UTF8Encoding Utf8 = new(false);

    public int Format { get; init; } = CurrentFormat;

    /// <summary>
    /// The asset it overrides, what it's found by wherever the file is
    /// </summary>
    public required LabURI Asset { get; init; }

    /// <summary>
    /// The asset's type, as its key (<see cref="TypeKeys"/>)
    /// </summary>
    public required string Type { get; init; }

    public OverrideDelta Delta { get; init; } = new();

    public OverrideReplacement? Data { get; set; }

    /// <summary>
    /// What the layer changes in the asset's sidecars, by their extensions with their dots: deltas of their JSON like <see cref="Delta"/> is
    /// of the asset's document. An empty one is none, never written
    /// </summary>
    public SortedDictionary<string, OverrideDelta> Sidecars { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// What the layer changes of the assets the chunk's file keeps, by their URIs, each by itself like a file of its own: a chunk's override
    /// alone has any. Their deltas are the same as any asset's, what changes is where they're kept
    /// </summary>
    public SortedDictionary<string, OverrideFile> Resources { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// What the layer added to the chunk (<see cref="IAsset.Extends"/>), a whole asset each: its own package's, kept here because it's the
    /// chunk's. In the order of their URIs
    /// </summary>
    public List<AddedElement> Added { get; init; } = [];

    /// <summary>
    /// Whether it changes anything of its own asset, whatever it holds of a chunk's
    /// </summary>
    public bool ChangesItsAsset => !Delta.IsEmpty || Data != null || Sidecars.Values.Any(sidecar => !sidecar.IsEmpty);

    public bool IsEmpty => !ChangesItsAsset && Resources.Count == 0 && Added.Count == 0;

    /// <summary>
    /// Whether the build reads anything of it: values of the asset or a data file in place of its data. One of nothing but sidecars' changes
    /// is no layer of the asset for the build (<see cref="GameHash"/>)
    /// </summary>
    public bool ChangesWhatsBuilt => !Delta.IsEmpty || Data != null || Resources.Values.Any(resource => resource.ChangesWhatsBuilt) || Added.Count > 0;

    public JObject ToJson()
    {
        var json = new JObject
        {
            ["Format"] = Format,
            ["Asset"] = new JObject { ["_uri"] = Asset.ToString() },
            ["Type"] = Type
        };
        Delta.WriteTo(json);
        if (Data != null)
        {
            json["Data"] = new JObject { ["File"] = Data.File, ["BaseSha256"] = Data.BaseSha256 };
        }

        var sidecars = Sidecars.Where(sidecar => !sidecar.Value.IsEmpty).ToList();
        if (sidecars.Count > 0)
        {
            json[SidecarsSection] = new JObject(sidecars.Select(sidecar => new JProperty(sidecar.Key, sidecar.Value.ToJson())));
        }

        if (Resources.Count > 0)
        {
            json[ResourcesSection] = new JObject(Resources.Select(resource => new JProperty(resource.Key, resource.Value.ToEntry())));
        }

        if (Added.Count > 0)
        {
            json[AddedSection] = new JArray(Added.OrderBy(element => element.Uri.ToString(), StringComparer.Ordinal).Select(element => element.ToJson()));
        }

        return json;
    }

    private JObject ToEntry()
    {
        var json = new JObject { ["Type"] = Type };
        Delta.WriteTo(json);
        return json;
    }

    public string ToText()
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        text.NewLine = "\n";
        using (var writer = new JsonTextWriter(text))
        {
            writer.Formatting = Formatting.Indented;
            writer.CloseOutput = false;
            ToJson().WriteTo(writer);
        }

        text.Write('\n');
        return text.ToString();
    }

    private static string EarlierFormat(string format)
    {
        return $"An override file is of format {format}, made by an earlier build of TT Lab. Create the project again from the game's files to use it with this version";
    }

    /// <summary>
    /// Why the text is of an override file no project of this TT Lab has, none when it isn't: what's made of a project that's refused anyway
    /// is said before anything is unpacked for it
    /// </summary>
    public static string? WhyOfAnEarlierFormat(string text)
    {
        using var reader = new JsonTextReader(new StringReader(text));
        while (reader.Read())
        {
            if (reader.TokenType == JsonToken.PropertyName && (string?)reader.Value == "Format")
            {
                return reader.Read() && reader.Value is long format && format < CurrentFormat ? EarlierFormat(format.ToString(CultureInfo.InvariantCulture)) : null;
            }

            if (reader.TokenType == JsonToken.PropertyName)
            {
                reader.Skip();
            }
        }

        return null;
    }

    public static OverrideFile Parse(string text)
    {
        // Text that looks like a date stays text, and a key given twice is a mistake rather than the second one
        using var reader = new JsonTextReader(new StringReader(text));
        reader.DateParseHandling = DateParseHandling.None;
        reader.FloatParseHandling = FloatParseHandling.Double;
        var json = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        while (reader.Read())
        {
            if (reader.TokenType != JsonToken.Comment)
            {
                throw new InvalidDataException($"An override file has more after its object, at line {reader.LineNumber}");
            }
        }

        if (json["Format"] is not JValue { Type: JTokenType.Integer } format)
        {
            throw new InvalidDataException("An override file has no format");
        }

        // A number past a long's is no format this one reads either
        if (format.Value is not long number || number > CurrentFormat)
        {
            throw new InvalidDataException($"An override file is of format {format}, made by a newer TT Lab (this one reads {CurrentFormat})");
        }

        if (number < CurrentFormat)
        {
            throw new InvalidDataException(EarlierFormat(format.ToString()));
        }

        var uri = json["Asset"] switch
        {
            JObject link => link["_uri"] as JValue,
            JValue value => value,
            _ => null
        };
        // LabURI asserts its prefix, which ends a Debug build
        if (uri is not { Type: JTokenType.String, Value: string asset } || !asset.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) ||
            json["Type"] is not JValue { Type: JTokenType.String } type)
        {
            throw new InvalidDataException("An override file doesn't name its asset and its type");
        }

        OverrideReplacement? data = null;
        if (json["Data"] is { } section)
        {
            if (section is not JObject replacement || replacement["File"] is not JValue { Type: JTokenType.String } file ||
                replacement["BaseSha256"] is not JValue { Type: JTokenType.String } hash)
            {
                throw new InvalidDataException($"The override of {asset} doesn't name its data file and the hash of what it replaces");
            }

            data = new OverrideReplacement((string)file!, (string)hash!);
        }

        var sidecars = new SortedDictionary<string, OverrideDelta>(StringComparer.Ordinal);
        if (json[SidecarsSection] is { } sidecarSection)
        {
            if (sidecarSection is not JObject sidecarObject)
            {
                throw new InvalidDataException($"The override of {asset}'s {SidecarsSection} isn't an object of its sidecars' changes by their extensions");
            }

            foreach (var (extension, sidecar) in sidecarObject)
            {
                if (!IsExtension(extension) || sidecar is not JObject sidecarDelta)
                {
                    throw new InvalidDataException($"The override of {asset} has a sidecar {extension}, which isn't a file's extension with its changes");
                }

                if (OverrideDelta.FromJson(sidecarDelta) is { IsEmpty: false } delta)
                {
                    sidecars[extension] = delta;
                }
            }
        }

        return new OverrideFile
        {
            Format = (int)number,
            Asset = new LabURI(asset),
            Type = (string)type!,
            Delta = OverrideDelta.FromJson(json),
            Data = data,
            Sidecars = sidecars,
            Resources = ResourcesOf(json, asset),
            Added = AddedOf(json, asset)
        };
    }

    // Checked like a file of its own: each names its asset and type, and what a chunk's override can't hold is what the store tells of as an orphan
    private static SortedDictionary<string, OverrideFile> ResourcesOf(JObject json, string chunk)
    {
        var resources = new SortedDictionary<string, OverrideFile>(StringComparer.Ordinal);
        if (json[ResourcesSection] is not { } section)
        {
            return resources;
        }

        if (section is not JObject entries)
        {
            throw new InvalidDataException($"The override of {chunk}'s {ResourcesSection} isn't an object of what it changes by the assets' URIs");
        }

        foreach (var (uri, entry) in entries)
        {
            if (!uri.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) || entry is not JObject resource || resource["Type"] is not JValue { Type: JTokenType.String } type)
            {
                throw new InvalidDataException($"The override of {chunk} has {uri} among its {ResourcesSection}, which doesn't name an asset and its type");
            }

            resources[uri] = new OverrideFile { Asset = new LabURI(uri), Type = (string)type!, Delta = OverrideDelta.FromJson(resource) };
        }

        return resources;
    }

    private static List<AddedElement> AddedOf(JObject json, string chunk)
    {
        if (json[AddedSection] is not { } section)
        {
            return [];
        }

        if (section is not JArray elements)
        {
            throw new InvalidDataException($"The override of {chunk}'s {AddedSection} isn't a list of assets");
        }

        return elements.Select(element => AddedElement.FromJson(element, chunk)).ToList();
    }

    // A dot and what a file's name can end with on every system
    private static bool IsExtension(string extension)
    {
        return extension.Length > 1 && extension[0] == '.' && extension.IndexOfAny([.. Path.GetInvalidFileNameChars(), '/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0 &&
               extension.IndexOf('.', 1) < 0;
    }

    public static OverrideFile Read(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    /// <summary>
    /// The SHA-256 of the override file without its sidecars' changes: what the build reads of it, so a layout moved changes nothing a build
    /// goes by (<see cref="Project.BuildCache"/>). Empty for an override of nothing but sidecars, which the build reads nothing of: made or
    /// taken away, it's no layer of the asset for the build. A file that isn't an override file is hashed as it is
    /// </summary>
    public static string GameHash(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try
        {
            var file = Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            if (!file.ChangesWhatsBuilt)
            {
                return string.Empty;
            }

            if (file.Sidecars.Count > 0)
            {
                bytes = Utf8.GetBytes(new OverrideFile
                {
                    Format = file.Format, Asset = file.Asset, Type = file.Type, Delta = file.Delta, Data = file.Data, Resources = file.Resources, Added = file.Added
                }.ToText());
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            // Anyone's text, hashed as it is
        }

        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>
    /// Writes it to a file of its own and moves that into place, the folder has to be there (made through <c>DirectoryCase</c>)
    /// </summary>
    public void Write(string path) => AtomicFile.WriteAllText(path, ToText(), Utf8);
}

/// <summary>
/// What a layer added to a chunk, an element of its override of the chunk: a whole asset of the layer's package (<see cref="Package"/>) that
/// extends the package the chunk is of (<see cref="Extends"/>)
/// </summary>
internal sealed record AddedElement
{
    public required string Kind { get; init; }

    public int? Layout { get; init; }

    public required string Name { get; init; }

    public required UInt32 Id { get; init; }

    public required LabURI Uri { get; init; }

    public required LabURI Package { get; init; }

    public required LabURI Extends { get; init; }

    public string? Variation { get; init; }

    public string? Alias { get; init; }

    public int? MovedToLayout { get; init; }

    public JToken? Parameters { get; init; }

    public JToken? Data { get; init; }

    /// <summary>
    /// The path of the chunk it's of when it's read: the chunk's own, which has the separators of the system the project was made on
    /// </summary>
    public string? Chunk { get; init; }

    public JObject ToJson()
    {
        var json = new JObject { ["Type"] = Kind };
        if (Layout != null)
        {
            json["Layout"] = Layout;
        }

        json["Name"] = Name;
        json["ID"] = Id;
        json["URI"] = Uri.ToString();
        json["Package"] = Package.ToString();
        json["Extends"] = Extends.ToString();
        if (Variation != null)
        {
            json["Variation"] = Variation;
        }

        if (Alias != null)
        {
            json["Alias"] = Alias;
        }

        if (MovedToLayout != null)
        {
            json["LayoutID"] = MovedToLayout;
        }

        if (Parameters != null)
        {
            json["Parameters"] = Parameters.DeepClone();
        }

        if (Data != null)
        {
            json["Data"] = Data.DeepClone();
        }

        return json;
    }

    public static AddedElement FromJson(JToken token, string chunk)
    {
        if (token is not JObject json || Text(json, "Type") is not { } kind || Assets.Chunks.ChunkElements.TypeOf(kind) == null || Text(json, "Name") is not { Length: > 0 } name ||
            json["ID"] is not JValue { Type: JTokenType.Integer } id || LinkOf(json, "URI") is not { } uri || LinkOf(json, "Package") is not { } package || LinkOf(json, "Extends") is not { } extends)
        {
            throw new InvalidDataException($"The override of {chunk} has what it added at {token.Path}, which doesn't say what asset it is");
        }

        return new AddedElement
        {
            Kind = kind,
            Layout = json["Layout"] is JValue { Type: JTokenType.Integer } layout ? (int)layout : null,
            Name = name,
            Id = (UInt32)id,
            Uri = uri,
            Package = package,
            Extends = extends,
            Variation = Text(json, "Variation"),
            Alias = Text(json, "Alias"),
            MovedToLayout = json["LayoutID"] is JValue { Type: JTokenType.Integer } moved ? (int)moved : null,
            Parameters = json["Parameters"]?.DeepClone(),
            Data = json["Data"]?.DeepClone()
        };
    }

    private static string? Text(JObject json, string name) => json[name] is JValue { Type: JTokenType.String } value ? (string)value! : null;

    private static LabURI? LinkOf(JObject json, string name)
    {
        return Text(json, name) is { } uri && uri.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) ? new LabURI(uri) : null;
    }
}

/// <summary>
/// The data file of an override that takes the place of the data below it, and the SHA-256 of the file it took the place of, which tells
/// whether it's still the same
/// </summary>
internal sealed record OverrideReplacement(string File, string BaseSha256);
