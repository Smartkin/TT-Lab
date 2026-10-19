using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Blueprints;

// A behaviour graph's .blab file, its blueprint's layout next to its .lab. Written like the override files: indented with a line feed
// after every line, the states in the natural order of their names, UTF-8 without a byte order mark, through a temporary file moved into
// place, so a layout is always the same bytes. Reading text that isn't JSON is a JsonException, JSON that isn't a layout an
// InvalidDataException saying where; what a layout doesn't have (another key) is passed over
public static class BlueprintLayoutFile
{
    public const string Extension = ".blab";
    public const int CurrentFormat = 1;

    private static readonly UTF8Encoding Utf8 = new(false);

    public static JObject ToJson(BlueprintLayout layout)
    {
        var states = new JObject();
        foreach (var (name, position) in layout.States)
        {
            states[name] = new JObject { ["X"] = position.X, ["Y"] = position.Y };
        }

        var groups = new JArray();
        foreach (var group in layout.Groups)
        {
            groups.Add(new JObject
            {
                ["Id"] = group.Id,
                ["Title"] = group.Title,
                ["X"] = group.X,
                ["Y"] = group.Y,
                ["Width"] = group.Width,
                ["Height"] = group.Height
            });
        }

        var comments = new JArray();
        foreach (var comment in layout.Comments)
        {
            comments.Add(new JObject
            {
                ["Id"] = comment.Id,
                ["Text"] = comment.Text,
                ["X"] = comment.X,
                ["Y"] = comment.Y,
                ["Width"] = comment.Width
            });
        }

        return new JObject
        {
            ["Format"] = CurrentFormat,
            ["States"] = states,
            ["Groups"] = groups,
            ["Comments"] = comments
        };
    }

    public static BlueprintLayout FromJson(JObject json)
    {
        if (json["Format"] is not JValue { Type: JTokenType.Integer } format)
        {
            throw new InvalidDataException("A blueprint layout has no format");
        }

        // A number past a long's is no format this one reads either
        if (format.Value is not long number || number < 1 || number > CurrentFormat)
        {
            throw new InvalidDataException(format.Value is long and > CurrentFormat
                ? $"A blueprint layout is of format {format}, made by a newer TT Lab (this one reads {CurrentFormat})"
                : $"A blueprint layout is of format {format}, which no TT Lab writes");
        }

        var states = new Dictionary<string, BlueprintPoint>(StringComparer.Ordinal);
        if (json["States"] is { } stateSection)
        {
            if (stateSection is not JObject stateObject)
            {
                throw new InvalidDataException("A blueprint layout's States isn't an object of the states' places");
            }

            foreach (var (name, place) in stateObject)
            {
                var where = $"state {name}";
                states[name] = new BlueprintPoint(Integer(place, "X", where), Integer(place, "Y", where));
            }
        }

        var groupIds = new HashSet<string>(StringComparer.Ordinal);
        var groups = new List<BlueprintGroup>();
        foreach (var group in Elements(json, "Groups"))
        {
            var id = Id(group, "frame", groupIds);
            var where = $"frame {id}";
            groups.Add(new BlueprintGroup(id, Text(group, "Title", where), Integer(group, "X", where), Integer(group, "Y", where),
                Size(group, "Width", where), Size(group, "Height", where)));
        }

        var commentIds = new HashSet<string>(StringComparer.Ordinal);
        var comments = new List<BlueprintComment>();
        foreach (var comment in Elements(json, "Comments"))
        {
            var id = Id(comment, "note", commentIds);
            var where = $"note {id}";
            comments.Add(new BlueprintComment(id, Text(comment, "Text", where), Integer(comment, "X", where), Integer(comment, "Y", where),
                Size(comment, "Width", where)));
        }

        return new BlueprintLayout { States = states, Groups = groups, Comments = comments };
    }

    public static string ToText(BlueprintLayout layout)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        text.NewLine = "\n";
        using (var writer = new JsonTextWriter(text))
        {
            writer.Formatting = Formatting.Indented;
            writer.CloseOutput = false;
            ToJson(layout).WriteTo(writer);
        }

        text.Write('\n');
        return text.ToString();
    }

    public static BlueprintLayout Parse(string text)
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
                throw new InvalidDataException($"A blueprint layout has more after its object, at line {reader.LineNumber}");
            }
        }

        return FromJson(json);
    }

    public static BlueprintLayout Read(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    // The folder has to be there
    public static void Write(string path, BlueprintLayout layout)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, ToText(layout), Utf8);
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

    private static IEnumerable<JObject> Elements(JObject json, string section)
    {
        if (json[section] is not { } list)
        {
            yield break;
        }

        if (list is not JArray array)
        {
            throw new InvalidDataException($"A blueprint layout's {section} isn't a list");
        }

        foreach (var element in array)
        {
            yield return element as JObject ?? throw new InvalidDataException($"A blueprint layout's {section} has an element that isn't an object");
        }
    }

    private static string Id(JObject element, string kind, HashSet<string> ids)
    {
        if (element["Id"] is not JValue { Type: JTokenType.String, Value: string id } || id.Length == 0)
        {
            throw new InvalidDataException($"A {kind} of a blueprint layout has no ID");
        }

        // Layers tell a list's elements apart by their IDs
        if (!ids.Add(id))
        {
            throw new InvalidDataException($"A blueprint layout has two {kind}s of the ID {id}");
        }

        return id;
    }

    private static string Text(JObject element, string key, string where)
    {
        return element[key] is JValue { Type: JTokenType.String, Value: string text }
            ? text
            : throw new InvalidDataException($"The {where} of a blueprint layout has no {key}");
    }

    private static int Integer(JToken? element, string key, string where)
    {
        if (element is not JObject owner || owner[key] is not JValue { Type: JTokenType.Integer, Value: long value } || value is < int.MinValue or > int.MaxValue)
        {
            throw new InvalidDataException($"The {where} of a blueprint layout has no {key} that's a whole number");
        }

        return (int)value;
    }

    private static int Size(JObject element, string key, string where)
    {
        var size = Integer(element, key, where);
        return size >= 0 ? size : throw new InvalidDataException($"The {where} of a blueprint layout has a {key} below 0");
    }
}
