using Newtonsoft.Json.Linq;
using TT_Lab.Attributes;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// What a layer changes in a document compared to the layer below it
/// </summary>
/// <remarks>
/// Objects are compared property by property, a property only the layer below has is unset. Links are one value, so is an object of another
/// "$type". A keyed list (<see cref="OverrideListAttribute"/>) is what it took out and appended, and for lists of objects with a key what
/// changed in the elements both have, while the list is the one below with some of its elements taken out and others appended (in any
/// order for a list whose order doesn't matter), every element with a key of its own. Other lists, and keyed lists that aren't, are
/// compared element by element while their length is the same and are one value otherwise
/// </remarks>
internal static class LayerDiff
{
    public static OverrideDelta Of(JObject below, JObject current, ListRules rules)
    {
        var delta = new OverrideDelta();
        Compare(below, current, string.Empty, new Context(current, rules, delta));
        return delta;
    }

    private sealed record Context(JToken Root, ListRules Rules, OverrideDelta Delta);

    private static void Compare(JToken below, JToken current, string path, Context context)
    {
        if (below is JObject belowObject && current is JObject currentObject && !AreValues(belowObject, currentObject))
        {
            foreach (var (name, value) in currentObject)
            {
                var valuePath = JsonPaths.Property(path, name);
                if (belowObject.TryGetValue(name, out var belowValue))
                {
                    Compare(belowValue, value!, valuePath, context);
                }
                else
                {
                    context.Delta.Set[valuePath] = value!.DeepClone();
                }
            }

            foreach (var (name, _) in belowObject)
            {
                if (!currentObject.ContainsKey(name))
                {
                    context.Delta.Unset.Add(JsonPaths.Property(path, name));
                }
            }

            return;
        }

        if (below is JArray belowList && current is JArray currentList)
        {
            CompareLists(belowList, currentList, path, context);
            return;
        }

        if (!JsonValues.Same(below, current))
        {
            context.Delta.Set[path] = current.DeepClone();
        }
    }

    private static void CompareLists(JArray below, JArray current, string path, Context context)
    {
        if (context.Rules.RuleOf(context.Root, path) is { } rule && ListAlignment.Of(rule, below, current) is { } alignment)
        {
            var list = new ListDelta();
            foreach (var index in alignment.Removed)
            {
                list.Remove.Add(rule.KeyOf(below[index])!);
            }

            for (var i = 0; i < current.Count; i++)
            {
                var belowIndex = alignment.BelowIndexes[i];
                if (belowIndex < 0)
                {
                    list.Add.Add(current[i].DeepClone());
                    continue;
                }

                if (rule.Kind == ListOverride.ByKey && below[belowIndex] is JObject belowElement && current[i] is JObject element)
                {
                    var change = Of(belowElement, element, context.Rules.Within(context.Root, path, element));
                    if (!change.IsEmpty)
                    {
                        list.Change[alignment.Keys[i]] = change;
                    }
                }
            }

            if (!list.IsEmpty)
            {
                context.Delta.Lists[path] = list;
            }

            return;
        }

        if (below.Count != current.Count)
        {
            context.Delta.Set[path] = current.DeepClone();
            return;
        }

        for (var i = 0; i < current.Count; i++)
        {
            Compare(below[i], current[i], JsonPaths.Index(path, i), context);
        }
    }

    // Links are a value, their URI isn't a property of its own, and so is an object of another type
    internal static bool AreValues(JObject below, JObject current)
    {
        return ListRule.IsLink(below) || ListRule.IsLink(current) || TypeNameOf(below) != TypeNameOf(current);
    }

    private static string? TypeNameOf(JObject token) => token["$type"] is JValue { Type: JTokenType.String } name ? (string?)name : null;
}
