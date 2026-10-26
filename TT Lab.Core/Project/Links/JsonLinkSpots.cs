using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using TT_Lab.Assets;

namespace TT_Lab.Project.Links;

// Where a JSON text has its URIs: each string starting with the URI prefix (AssetLinks.UriStrings, property names included) with its JSON
// path, a link object's ({"_uri": ...}) the object's
internal static class JsonLinkSpots
{
    private const string LinkProperty = "_uri";

    internal readonly record struct Spot(int Start, int End, string Value, string? Path);

    public static List<Spot> Find(string json)
    {
        var strings = new List<(int Start, int End, string Value)>(AssetLinks.UriStrings(json));
        var spots = new List<Spot>(strings.Count);
        if (strings.Count == 0)
        {
            return spots;
        }

        var paths = PathsOf(json);
        // The strings come in the order the reader reads them, a string the reader didn't give (a text that isn't JSON) has no path
        var next = 0;
        foreach (var (start, end, value) in strings)
        {
            string? path = null;
            for (var i = next; i < paths.Count; i++)
            {
                if (paths[i].Value != value)
                {
                    continue;
                }

                path = paths[i].Path;
                next = i + 1;
                break;
            }

            spots.Add(new Spot(start, end, value, path));
        }

        return spots;
    }

    /// <summary>
    /// The string value at the path of a JSON text (a path as Newtonsoft writes one): where its literal is, its quotes included, and its
    /// text; none when the text isn't JSON or has no string there
    /// </summary>
    public static (int Start, int End, string Value)? StringAt(string json, string path)
    {
        // The reader and the text give the strings in the same order, property names included
        var ordinal = -1;
        var strings = 0;
        try
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Decimal };
            while (reader.Read())
            {
                if (reader.TokenType == JsonToken.String && reader.Path == path)
                {
                    ordinal = strings;
                    break;
                }

                if (reader.TokenType is JsonToken.PropertyName or JsonToken.String)
                {
                    strings++;
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        if (ordinal < 0)
        {
            return null;
        }

        var index = 0;
        foreach (var (start, end, value) in AssetLinks.StringLiterals(json))
        {
            if (index++ == ordinal)
            {
                return value == null ? null : (start, end, value);
            }
        }

        return null;
    }

    /// <summary>
    /// The JSON text with the string value at the path written over, quoted the way the file's writer quotes (the rest of the text as it
    /// was), none when it has no string there
    /// </summary>
    public static string? ReplaceStringAt(string json, string path, string value, Func<string, string> quote)
    {
        if (StringAt(json, path) is not var (start, end, _))
        {
            return null;
        }

        return string.Concat(json.AsSpan(0, start), quote(value), json.AsSpan(end));
    }

    // Every string starting with the URI prefix the reader reads, in order, with its path
    private static List<(string Value, string Path)> PathsOf(string json)
    {
        var found = new List<(string Value, string Path)>();
        try
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Decimal };
            string? property = null;
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonToken.PropertyName:
                        property = reader.Value as string;
                        if (property != null && property.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal))
                        {
                            found.Add((property, reader.Path));
                        }

                        break;
                    case JsonToken.String when reader.Value is string value && value.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal):
                        found.Add((value, LinkPath(reader.Path, property)));
                        break;
                }

                if (reader.TokenType != JsonToken.PropertyName)
                {
                    property = null;
                }
            }
        }
        catch (JsonException)
        {
            // What was read before the text stopped being JSON keeps its paths
        }

        return found;
    }

    // A link object's string is the object's value
    private static string LinkPath(string path, string? property)
    {
        if (property != LinkProperty)
        {
            return path;
        }

        if (path == LinkProperty)
        {
            return string.Empty;
        }

        return path.EndsWith($".{LinkProperty}", StringComparison.Ordinal) ? path[..^(LinkProperty.Length + 1)] : path;
    }
}
