using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Mods;

// A JSON object of a mod package's files read strictly: every key one the reader takes (End), every value of its type, a key given twice
// refused, text that looks like a date kept as text, and errors (InvalidDataException) naming where they are. Written indented with a line
// feed after every line, UTF-8 without a byte order mark, so what's read and written again is the same bytes
internal sealed class StrictJson
{
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly JObject _object;
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);

    private StrictJson(JObject json, string where)
    {
        _object = json;
        Where = where;
    }

    public string Where { get; }

    public static StrictJson Parse(string text, string where)
    {
        JObject json;
        try
        {
            using var reader = new JsonTextReader(new StringReader(text));
            reader.DateParseHandling = DateParseHandling.None;
            reader.FloatParseHandling = FloatParseHandling.Double;
            json = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.Comment)
                {
                    throw new InvalidDataException($"{where} has more after its object, at line {reader.LineNumber}");
                }
            }
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{where} isn't a JSON object: {exception.Message}", exception);
        }

        return new StrictJson(json, where);
    }

    public static string Text(JObject json)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        text.NewLine = "\n";
        using (var writer = new JsonTextWriter(text))
        {
            writer.Formatting = Formatting.Indented;
            writer.CloseOutput = false;
            json.WriteTo(writer);
        }

        text.Write('\n');
        return text.ToString();
    }

    public static byte[] Bytes(JObject json) => Utf8.GetBytes(Text(json));

    public bool Has(string key) => _object.TryGetValue(key, out var value) && value.Type != JTokenType.Null;

    public string String(string key)
    {
        return OptionalString(key) ?? throw Missing(key, "text");
    }

    public string? OptionalString(string key)
    {
        var value = Take(key);
        if (value == null)
        {
            return null;
        }

        return value.Type == JTokenType.String ? (string)value! : throw WrongType(key, "text");
    }

    public long Integer(string key)
    {
        var value = Take(key) ?? throw Missing(key, "a whole number");
        if (value is not JValue { Type: JTokenType.Integer, Value: long number })
        {
            throw WrongType(key, "a whole number");
        }

        return number;
    }

    public int Int32(string key)
    {
        var number = Integer(key);
        return number is >= int.MinValue and <= int.MaxValue ? (int)number : throw WrongType(key, "a whole number of 32 bits");
    }

    public DateTimeOffset Time(string key)
    {
        var text = String(key);
        return DateTimeOffset.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            ? time
            : throw new InvalidDataException($"{Where}'s {key} isn't a UTC time like 2026-10-19T12:00:00Z");
    }

    public static string TimeText(DateTimeOffset time) => time.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);

    public IReadOnlyList<string> Strings(string key)
    {
        var value = Take(key);
        if (value == null)
        {
            return [];
        }

        if (value is not JArray array)
        {
            throw WrongType(key, "a list of text");
        }

        return array.Select((item, index) => item.Type == JTokenType.String ? (string)item! : throw new InvalidDataException($"{Where}'s {key}[{index}] isn't text")).ToList();
    }

    public StrictJson Object(string key)
    {
        return OptionalObject(key) ?? throw Missing(key, "an object");
    }

    public StrictJson? OptionalObject(string key)
    {
        var value = Take(key);
        if (value == null)
        {
            return null;
        }

        return value is JObject json ? new StrictJson(json, $"{Where}'s {key}") : throw WrongType(key, "an object");
    }

    public IReadOnlyList<StrictJson> Objects(string key)
    {
        var value = Take(key);
        if (value == null)
        {
            return [];
        }

        if (value is not JArray array)
        {
            throw WrongType(key, "a list of objects");
        }

        return array.Select((item, index) => item is JObject json
            ? new StrictJson(json, $"{Where}'s {key}[{index}]")
            : throw new InvalidDataException($"{Where}'s {key}[{index}] isn't an object")).ToList();
    }

    // An object of objects by their keys, in the order they're written
    public IReadOnlyList<(string Key, StrictJson Value)> Map(string key)
    {
        var value = Take(key);
        if (value == null)
        {
            return [];
        }

        if (value is not JObject json)
        {
            throw WrongType(key, "an object");
        }

        return json.Properties().Select(property => property.Value is JObject entry
            ? (property.Name, new StrictJson(entry, $"{Where}'s {key}.{property.Name}"))
            : throw new InvalidDataException($"{Where}'s {key}.{property.Name} isn't an object")).ToList();
    }

    // What's left isn't a key this TT Lab reads: written by a newer one
    public void End()
    {
        var unknown = _object.Properties().Select(property => property.Name).FirstOrDefault(name => !_read.Contains(name));
        if (unknown != null)
        {
            throw new InvalidDataException($"{Where} has {unknown}, which this TT Lab doesn't know: made by a newer one?");
        }
    }

    private const string TimeFormat = "yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'";

    private JToken? Take(string key)
    {
        _read.Add(key);
        return _object.TryGetValue(key, out var value) && value.Type != JTokenType.Null ? value : null;
    }

    private InvalidDataException Missing(string key, string what) => new($"{Where} has no {key}, {what}");

    private InvalidDataException WrongType(string key, string what) => new($"{Where}'s {key} isn't {what}");
}
