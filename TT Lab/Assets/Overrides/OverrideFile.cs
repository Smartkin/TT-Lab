using System;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// A layer's override of one asset, <c>&lt;Name&gt;.override</c>: its <see cref="OverrideDelta"/>, and the data file next to it that takes
/// the place of data that isn't JSON
/// </summary>
/// <remarks>
/// Written indented with a line feed after every line, the delta's maps in the ordinal order of their keys and values in the order the
/// serializer gave them, as UTF-8 without a byte order mark, so the same override is the same bytes and reading and writing one again
/// changes none. Reading text that isn't JSON is a <see cref="JsonException"/> and JSON TT Lab doesn't write as an override file an
/// <see cref="InvalidDataException"/> (a section, path or key of another kind, a newer format, an asset that isn't a URI), so applying
/// what was read never throws: what it can't do goes to the conflicts (<see cref="LayerApply"/>)
/// </remarks>
public sealed class OverrideFile
{
    public const int CurrentFormat = 1;
    public const string Extension = ".override";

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

    public bool IsEmpty => Delta.IsEmpty && Data == null;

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

        return new OverrideFile
        {
            Format = (int)number,
            Asset = new LabURI(asset),
            Type = (string)type!,
            Delta = OverrideDelta.FromJson(json),
            Data = data
        };
    }

    public static OverrideFile Read(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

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
public sealed record OverrideReplacement(string File, string BaseSha256);
