using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// JSON paths the way Newtonsoft writes <see cref="JToken.Path"/>: names as ".Name", or "['Name']" with its escapes when they have
/// characters a path uses, and indexes as "[0]"
/// </summary>
/// <remarks>
/// Paths are walked a segment at a time instead of with <see cref="JToken.SelectToken(string)"/>: its query language takes "*" or "$"
/// in a name for a wildcard or the root and can't read the "\u" escapes Newtonsoft writes into names
/// </remarks>
internal static class JsonPaths
{
    // Newtonsoft's JsonPosition.SpecialCharacters
    private static readonly char[] SpecialCharacters = ['.', ' ', '\'', '/', '"', '[', ']', '(', ')', '\t', '\n', '\r', '\f', '\b', '\\', '\u0085', '\u2028', '\u2029'];

    public static string Property(string parent, string name)
    {
        // An empty name is quoted, Newtonsoft's "a." reads as nothing
        if (name.Length > 0 && name.IndexOfAny(SpecialCharacters) < 0)
        {
            return parent.Length == 0 ? name : $"{parent}.{name}";
        }

        var builder = new StringBuilder(parent, parent.Length + name.Length + 4).Append("['");
        foreach (var character in name)
        {
            switch (character)
            {
                case '\'':
                    builder.Append("\\'");
                    break;
                case '\\':
                    builder.Append(@"\\");
                    break;
                case '\t':
                    builder.Append(@"\t");
                    break;
                case '\n':
                    builder.Append(@"\n");
                    break;
                case '\r':
                    builder.Append(@"\r");
                    break;
                case '\f':
                    builder.Append(@"\f");
                    break;
                case '\b':
                    builder.Append(@"\b");
                    break;
                case < ' ' or '\u0085' or '\u2028' or '\u2029':
                    builder.Append($"\\u{(int)character:x4}");
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.Append("']").ToString();
    }

    public static string Index(string parent, int index) => $"{parent}[{index}]";

    /// <summary>
    /// The path of a segment of <see cref="AssetOverrides.Segments"/> under the parent's
    /// </summary>
    public static string Append(string parent, string segment) => segment.StartsWith('[') ? parent + segment : Property(parent, segment[1..]);

    public static string Join(string parent, string relative)
    {
        var path = parent;
        foreach (var segment in AssetOverrides.Segments(relative))
        {
            path = Append(path, segment);
        }

        return path;
    }

    public static bool IsIndex(string segment, out int index)
    {
        index = -1;
        return segment.Length > 2 && segment.StartsWith('[') && int.TryParse(segment.AsSpan(1, segment.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    /// <summary>
    /// The token at the path, none when the document doesn't have it
    /// </summary>
    public static JToken? Find(JToken root, string path) => Find(root, AssetOverrides.Segments(path));

    public static JToken? Find(JToken root, IEnumerable<string> segments)
    {
        JToken? token = root;
        foreach (var segment in segments)
        {
            token = Child(token, segment);
            if (token == null)
            {
                return null;
            }
        }

        return token;
    }

    public static JToken? Child(JToken? token, string segment)
    {
        if (segment.StartsWith('['))
        {
            return IsIndex(segment, out var index) && token is JArray array && index < array.Count ? array[index] : null;
        }

        return token is JObject container && container.TryGetValue(segment[1..], StringComparison.Ordinal, out var value) ? value : null;
    }

    /// <summary>
    /// Whether the path is the other or within it, or the other within the path
    /// </summary>
    public static bool Overlap(string path, string other)
    {
        return path == other || IsUnder(path, other) || IsUnder(other, path);
    }

    public static bool IsUnder(string path, string ancestor)
    {
        if (ancestor.Length == 0)
        {
            return path.Length > 0;
        }

        return path.Length > ancestor.Length && path.StartsWith(ancestor, StringComparison.Ordinal) && path[ancestor.Length] is '.' or '[';
    }
}

/// <summary>
/// Values compared the way an override file has them
/// </summary>
internal static class JsonValues
{
    // The same JSON: objects with the same properties in any order, lists of the same elements, plain values of the same text. A float the
    // serializer made and the double its text reads back as are the same, Newtonsoft's DeepEquals compares them as doubles
    public static bool Same(JToken? first, JToken? second)
    {
        switch (first, second)
        {
            case (null, null):
                return true;
            case (JObject firstObject, JObject secondObject):
            {
                if (firstObject.Count != secondObject.Count)
                {
                    return false;
                }

                foreach (var (name, value) in firstObject)
                {
                    if (!secondObject.TryGetValue(name, out var other) || !Same(value, other))
                    {
                        return false;
                    }
                }

                return true;
            }
            case (JArray firstArray, JArray secondArray):
            {
                if (firstArray.Count != secondArray.Count)
                {
                    return false;
                }

                for (var i = 0; i < firstArray.Count; i++)
                {
                    if (!Same(firstArray[i], secondArray[i]))
                    {
                        return false;
                    }
                }

                return true;
            }
            case (JValue { Type: JTokenType.String } firstText, JValue { Type: JTokenType.String } secondText):
                return string.Equals((string?)firstText, (string?)secondText, StringComparison.Ordinal);
            case (JValue firstValue, JValue secondValue) when firstValue.Type == secondValue.Type && firstValue.Type is JTokenType.Integer or JTokenType.Boolean or JTokenType.Null:
                return JToken.DeepEquals(firstValue, secondValue);
            case (JValue firstValue, JValue secondValue):
                return firstValue.ToString(Newtonsoft.Json.Formatting.None) == secondValue.ToString(Newtonsoft.Json.Formatting.None);
            default:
                return false;
        }
    }
}
