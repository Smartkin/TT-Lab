using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// A layer's override of one asset, <c>&lt;Name&gt;.override</c>: its <see cref="OverrideDelta"/>, the data file next to it that takes
/// the place of data that isn't JSON, and the deltas of the asset's sidecars by their extensions (<see cref="IAsset.SidecarExtensions"/>),
/// which never count for the build (<see cref="GameHash"/>)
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
    public const int CurrentFormat = 1;
    public const string Extension = ".override";

    private const string SidecarsSection = "Sidecars";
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

    public bool IsEmpty => Delta.IsEmpty && Data == null && Sidecars.Values.All(sidecar => sidecar.IsEmpty);

    /// <summary>
    /// Whether the build reads anything of it: values of the asset or a data file in place of its data. One of nothing but sidecars' changes
    /// is no layer of the asset for the build (<see cref="GameHash"/>)
    /// </summary>
    public bool ChangesWhatsBuilt => !Delta.IsEmpty || Data != null;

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
            Sidecars = sidecars
        };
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
                bytes = Utf8.GetBytes(new OverrideFile { Format = file.Format, Asset = file.Asset, Type = file.Type, Delta = file.Delta, Data = file.Data }.ToText());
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
    public void Write(string path)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, ToText(), Utf8);
        try
        {
            File.Move(temporary, path, true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}

/// <summary>
/// The data file of an override that takes the place of the data below it, and the SHA-256 of the file it took the place of, which tells
/// whether it's still the same
/// </summary>
internal sealed record OverrideReplacement(string File, string BaseSha256);
