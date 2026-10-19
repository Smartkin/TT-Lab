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

    public readonly record struct Spot(int Start, int End, string Value, string? Path);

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
