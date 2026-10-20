using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Overrides;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Assets.Replace;

// Links written over where they are: in a JSON document by their paths, in a file's text by their spans
internal static class LinkEdits
{
    /// <summary>
    /// The URI at the path of the document written over: a link object's (<c>{"_uri": ...}</c>), a string, or a key, whose property is
    /// renamed where it is. False when the path doesn't lead to the old URI (or the key's object has the new one already)
    /// </summary>
    public static bool ReplaceAt(JToken document, string? path, string old, string replacement)
    {
        if (path == null)
        {
            return false;
        }

        List<string> segments;
        try
        {
            segments = AssetOverrides.Segments(path);
        }
        catch (FormatException)
        {
            return false;
        }

        if (segments is [.., var last] && !last.StartsWith('[') && last[1..] == old
                                       && JsonPaths.Find(document, segments.Take(segments.Count - 1)) is JObject keyed && keyed.Property(old, StringComparison.Ordinal) is { } property)
        {
            if (keyed.ContainsKey(replacement))
            {
                return false;
            }

            property.Replace(new JProperty(replacement, property.Value));
            return true;
        }

        switch (JsonPaths.Find(document, segments))
        {
            case JObject link when link.Count == 1 && link["_uri"] is JValue { Type: JTokenType.String } uri && (string?)uri == old:
                uri.Value = replacement;
                return true;
            case JValue { Type: JTokenType.String } text when (string?)text == old:
                text.Value = replacement;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The text with the links at the spans written over, each checked to be the link it was where the text has its links now (the links
    /// found by where they start, where they end and what they are): none when one isn't
    /// </summary>
    public static string? ReplaceSpans(string text, IEnumerable<(TextSpan Span, string Old, string Written)> edits, IReadOnlyDictionary<int, (int End, string Value)> links)
    {
        var builder = new StringBuilder(text);
        foreach (var (span, old, written) in edits.OrderByDescending(edit => edit.Span.Start))
        {
            if (!links.TryGetValue(span.Start, out var link) || link.End != span.End || link.Value != old)
            {
                return null;
            }

            builder.Remove(span.Start, span.Length).Insert(span.Start, written);
        }

        return builder.ToString();
    }
}
