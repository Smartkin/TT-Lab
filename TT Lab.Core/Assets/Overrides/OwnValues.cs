using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Attributes;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// What a layer has of its own in a document, by the paths of the current document the inspector shows them at, and what the layer below
/// has at a path. Keyed lists line their elements up by key the way <see cref="LayerDiff"/> does
/// </summary>
internal static class OwnValues
{
    public static OwnValueSet Of(JObject below, JObject current, ListRules rules, bool dataReplaced = false)
    {
        var values = new OwnValueSet();
        Walk(below, current, string.Empty, new Context(current, rules, values));
        if (dataReplaced)
        {
            values.Exact.Add(AssetOverrides.DataProperty);
        }

        return values;
    }

    private sealed record Context(JObject Root, ListRules Rules, OwnValueSet Values);

    private static void Walk(JToken below, JToken current, string path, Context context)
    {
        if (below is JObject belowObject && current is JObject currentObject && !LayerDiff.AreValues(belowObject, currentObject))
        {
            foreach (var (name, value) in currentObject)
            {
                var valuePath = JsonPaths.Property(path, name);
                if (belowObject.TryGetValue(name, out var belowValue))
                {
                    Walk(belowValue, value!, valuePath, context);
                }
                else
                {
                    context.Values.Values.Add(valuePath);
                }
            }

            // A property only the layer below has: the object shows the value that isn't written (a link's wall) or a dictionary lost a key
            foreach (var (name, _) in belowObject)
            {
                if (!currentObject.ContainsKey(name))
                {
                    context.Values.Values.Add(JsonPaths.Property(path, name));
                }
            }

            return;
        }

        if (below is JArray belowList && current is JArray currentList)
        {
            WalkList(belowList, currentList, path, context);
            return;
        }

        if (!JsonValues.Same(below, current))
        {
            context.Values.Values.Add(path);
        }
    }

    private static void WalkList(JArray below, JArray current, string path, Context context)
    {
        if (context.Rules.RuleOf(context.Root, path) is { } rule && ListAlignment.Of(rule, below, current) is { } alignment)
        {
            // What it took out isn't there to show, the list is
            if (alignment.Removed.Count > 0)
            {
                context.Values.Exact.Add(path);
            }

            for (var i = 0; i < current.Count; i++)
            {
                var belowIndex = alignment.BelowIndexes[i];
                if (belowIndex < 0)
                {
                    context.Values.Values.Add(JsonPaths.Index(path, i));
                }
                else if (rule.Kind == ListOverride.ByKey)
                {
                    Walk(below[belowIndex], current[i], JsonPaths.Index(path, i), context);
                }
            }

            return;
        }

        if (below.Count != current.Count)
        {
            context.Values.Values.Add(path);
            return;
        }

        for (var i = 0; i < current.Count; i++)
        {
            Walk(below[i], current[i], JsonPaths.Index(path, i), context);
        }
    }

    /// <summary>
    /// The layer below's value at the path of the current document, through keyed lists by key: none where it has none (an element or a
    /// property the layer added)
    /// </summary>
    public static JToken? BaselineValueAt(JObject below, JObject current, string indexPath, ListRules rules)
    {
        return BaselinePathAt(below, current, indexPath, rules) is { } path ? JsonPaths.Find(below, path)?.DeepClone() : null;
    }

    /// <summary>
    /// Where the value at the path of the current document is in the layer below's, its keyed lists' elements at their indexes there: none
    /// where it has none
    /// </summary>
    public static string? BaselinePathAt(JObject below, JObject current, string indexPath, ListRules rules)
    {
        JToken? belowToken = below;
        JToken? currentToken = current;
        var path = string.Empty;
        var belowPath = string.Empty;
        foreach (var segment in AssetOverrides.Segments(indexPath))
        {
            if (JsonPaths.IsIndex(segment, out var index) && belowToken is JArray belowList && currentToken is JArray currentList &&
                rules.RuleOf(current, path) is { } rule && ListAlignment.Of(rule, belowList, currentList) is { } alignment)
            {
                if (index >= currentList.Count || alignment.BelowIndexes[index] < 0)
                {
                    return null;
                }

                belowToken = belowList[alignment.BelowIndexes[index]];
                currentToken = currentList[index];
                belowPath = JsonPaths.Index(belowPath, alignment.BelowIndexes[index]);
            }
            else
            {
                belowToken = JsonPaths.Child(belowToken, segment);
                currentToken = JsonPaths.Child(currentToken, segment);
                belowPath = JsonPaths.Append(belowPath, segment);
            }

            if (belowToken == null)
            {
                return null;
            }

            path = JsonPaths.Append(path, segment);
        }

        return belowPath;
    }
}

/// <summary>
/// A layer's own values by their paths in the current document (<see cref="OwnValues"/>)
/// </summary>
internal sealed class OwnValueSet
{
    /// <summary>
    /// The values that differ from the layer below, what's under them too and the objects and lists they're in
    /// </summary>
    public SortedSet<string> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Nodes of the layer's own without what's under them: a keyed list it took elements out of, data it replaced whole
    /// </summary>
    public SortedSet<string> Exact { get; } = new(StringComparer.Ordinal);

    public bool IsEmpty => Values.Count == 0 && Exact.Count == 0;

    /// <summary>
    /// Whether the node at the path shows a value of the layer's own
    /// </summary>
    public bool Marks(string path) => Exact.Contains(path) || Values.Any(value => JsonPaths.Overlap(value, path));
}
