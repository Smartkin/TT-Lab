using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Attributes;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// Puts a layer's changes into the document of the layers below it
/// </summary>
/// <remarks>
/// First what it unsets, then its lists' changes (the elements taken out, the elements changed and the ones appended that the list doesn't
/// have yet, a list whose order doesn't matter put in the order of its keys), then the values it sets, adding a missing last property to
/// the object it goes into. What isn't there (a path, an object a value goes into, an element) is passed over, and told to the
/// <see cref="OverrideConflicts"/> with what an earlier layer set to another value
/// </remarks>
internal static class LayerApply
{
    public static void Apply(JObject document, OverrideDelta delta, ListRules rules, OverrideConflicts? conflicts = null, string layerName = "")
    {
        Apply(document, delta, rules, new Layer(conflicts, layerName, OverrideConflictCategory.Values), string.Empty);
    }

    /// <summary>
    /// Puts a layer's changes of an asset's sidecar (<see cref="IAsset.SidecarExtensions"/>) into the sidecar's JSON as the layers below make
    /// it, the way <see cref="Apply(JObject, OverrideDelta, ListRules, OverrideConflicts, string)"/> does: what it can't do, or sets over
    /// another layer's value, is a conflict of the layout (<see cref="OverrideConflictCategory.Layout"/>), which never counts for the build.
    /// The ModManager doesn't apply sidecars, its conflict list has none of them
    /// </summary>
    public static void ApplySidecar(JObject sidecar, OverrideDelta delta, ListRules rules, OverrideConflicts? conflicts = null, string layerName = "")
    {
        Apply(sidecar, delta, rules, new Layer(conflicts, layerName, OverrideConflictCategory.Layout), string.Empty);
    }

    private sealed record Layer(OverrideConflicts? Conflicts, string Name, OverrideConflictCategory Category)
    {
        public void Report(OverrideConflictKind kind, string path) => Conflicts?.Report(kind, Name, path, category: Category);
    }

    // The scope names the element of a keyed list the delta's paths start at, for what's told to the conflicts
    private static void Apply(JObject document, OverrideDelta delta, ListRules rules, Layer layer, string scope)
    {
        foreach (var path in delta.Unset)
        {
            Unset(document, path, layer, scope);
        }

        foreach (var (path, list) in delta.Lists)
        {
            ApplyList(document, path, list, rules, layer, scope);
        }

        foreach (var (path, value) in delta.Set)
        {
            Put(document, path, value, layer, scope);
        }
    }

    private static void Unset(JObject document, string path, Layer layer, string scope)
    {
        if (!TryReadPath(path, out var segments) || segments.Count == 0)
        {
            layer.Report(OverrideConflictKind.BadPath, FullPath(scope, path));
            return;
        }

        var name = segments[^1];
        if (name.StartsWith('[') || JsonPaths.Find(document, segments.Take(segments.Count - 1)) is not JObject container || !container.Remove(name[1..]))
        {
            layer.Report(OverrideConflictKind.MissingPath, FullPath(scope, path));
        }
    }

    private static void ApplyList(JObject document, string path, ListDelta changes, ListRules rules, Layer layer, string scope)
    {
        var listPath = FullPath(scope, path);
        if (!TryReadPath(path, out var segments))
        {
            layer.Report(OverrideConflictKind.BadPath, listPath);
            return;
        }

        if (JsonPaths.Find(document, segments) is not JArray list)
        {
            layer.Report(OverrideConflictKind.MissingPath, listPath);
            return;
        }

        if (rules.RuleOf(document, path) is not { } rule || (changes.Change.Count > 0 && rule.Kind != ListOverride.ByKey))
        {
            layer.Report(OverrideConflictKind.NotKeyed, listPath);
            return;
        }

        // The changes of a key go to its first element
        var elements = new Dictionary<string, JToken>(StringComparer.Ordinal);
        foreach (var element in list)
        {
            if (rule.KeyOf(element) is { } key)
            {
                elements.TryAdd(key, element);
            }
        }

        foreach (var key in changes.Remove)
        {
            if (elements.Remove(key, out var element))
            {
                element.Remove();
            }
            else
            {
                layer.Report(OverrideConflictKind.MissingKey, KeyedPath(listPath, rule, key));
            }
        }

        foreach (var (key, change) in changes.Change)
        {
            if (elements.GetValueOrDefault(key) is JObject element)
            {
                Apply(element, change, rules.Within(document, path, element), layer, KeyedPath(listPath, rule, key));
            }
            else
            {
                layer.Report(OverrideConflictKind.MissingKey, KeyedPath(listPath, rule, key));
            }
        }

        foreach (var element in changes.Add)
        {
            if (rule.KeyOf(element) is not { } key)
            {
                list.Add(element.DeepClone());
                continue;
            }

            if (elements.TryGetValue(key, out var present))
            {
                // Two layers adding the same element both have it
                if (!JsonValues.Same(present, element))
                {
                    layer.Report(OverrideConflictKind.KeyAlreadyPresent, KeyedPath(listPath, rule, key));
                }

                continue;
            }

            var added = element.DeepClone();
            list.Add(added);
            elements[key] = added;
        }

        if (!rule.Ordered)
        {
            var sorted = list.OrderBy(element => rule.KeyOf(element) == null).ThenBy(rule.KeyOf, StringComparer.Ordinal).ToList();
            list.Clear();
            foreach (var element in sorted)
            {
                list.Add(element);
            }
        }
    }

    private static void Put(JObject document, string path, JToken value, Layer layer, string scope)
    {
        var fullPath = FullPath(scope, path);
        if (!TryReadPath(path, out var segments) || segments.Count == 0)
        {
            layer.Report(OverrideConflictKind.BadPath, fullPath);
            return;
        }

        var parent = JsonPaths.Find(document, segments.Take(segments.Count - 1));
        var last = segments[^1];
        if (JsonPaths.IsIndex(last, out var index) && parent is JArray list && index < list.Count)
        {
            list[index] = value.DeepClone();
        }
        else if (!last.StartsWith('[') && parent is JObject container)
        {
            container[last[1..]] = value.DeepClone();
        }
        else
        {
            layer.Report(OverrideConflictKind.MissingPath, fullPath);
            return;
        }

        layer.Conflicts?.RecordSet(layer.Name, fullPath, value, layer.Category);
    }

    // The path within the element of the scope, for what's told to the conflicts
    private static string FullPath(string scope, string path)
    {
        return TryReadPath(path, out _) ? JsonPaths.Join(scope, path) : scope + path;
    }

    private static bool TryReadPath(string path, out List<string> segments)
    {
        try
        {
            segments = AssetOverrides.Segments(path);
            return true;
        }
        catch (FormatException)
        {
            segments = [];
            return false;
        }
    }

    // The element of the key in the list, written the way a path names it to tell it apart from the others
    private static string KeyedPath(string listPath, ListRule rule, string key)
    {
        return $"{listPath}[{rule.KeyProperty ?? "_uri"}='{key.Replace(@"\", @"\\").Replace("'", @"\'")}']";
    }
}

internal enum OverrideConflictKind
{
    /// <summary>
    /// What a change goes to (a value, a list, the object a value goes into) isn't in the document
    /// </summary>
    MissingPath,
    /// <summary>
    /// An element the layer takes out of a list or changes isn't in it
    /// </summary>
    MissingKey,
    /// <summary>
    /// An element the layer appends is in the list already, as another value. The one in the list stays
    /// </summary>
    KeyAlreadyPresent,
    /// <summary>
    /// The layer sets a value an earlier layer set to another one
    /// </summary>
    Overwritten,
    /// <summary>
    /// The layer changes a list by key that isn't kept by key
    /// </summary>
    NotKeyed,
    /// <summary>
    /// A path that can't be read
    /// </summary>
    BadPath
}

/// <summary>
/// What a conflict is in: the asset's values and data, what the build reads, or one of its sidecars, a layout the build never reads
/// </summary>
internal enum OverrideConflictCategory
{
    Values,
    Layout
}

internal sealed record OverrideConflict(OverrideConflictKind Kind, string Layer, string Path, string? EarlierLayer = null,
    OverrideConflictCategory Category = OverrideConflictCategory.Values)
{
    public override string ToString() => Kind switch
    {
        OverrideConflictKind.MissingPath => $"{Layer} changes {Path}, which isn't there",
        OverrideConflictKind.MissingKey => $"{Layer} takes out or changes {Path}, which isn't in the list",
        OverrideConflictKind.KeyAlreadyPresent => $"{Layer} adds {Path}, which the list has already as another value",
        OverrideConflictKind.Overwritten => $"{Layer} sets {Path}, which {EarlierLayer} set to another value",
        OverrideConflictKind.NotKeyed => $"{Layer} changes {Path} by its elements' keys, it isn't kept by key",
        _ => $"{Layer} has the path {Path}, which can't be read"
    };
}

/// <summary>
/// What the layers put into one document couldn't do or did over another layer's value, see <see cref="LayerApply"/>
/// </summary>
internal sealed class OverrideConflicts
{
    private readonly List<OverrideConflict> _found = [];
    private readonly List<(string Layer, string Path, JToken Value, OverrideConflictCategory Category)> _set = [];

    public IReadOnlyList<OverrideConflict> Found => _found;

    internal void Report(OverrideConflictKind kind, string layer, string path, string? earlierLayer = null,
        OverrideConflictCategory category = OverrideConflictCategory.Values)
    {
        _found.Add(new OverrideConflict(kind, layer, path, earlierLayer, category));
    }

    // A value set at the path, or within or around it, by an earlier layer that isn't what this layer sets there. A sidecar's paths are its
    // own JSON's, never the asset document's
    internal void RecordSet(string layer, string path, JToken value, OverrideConflictCategory category = OverrideConflictCategory.Values)
    {
        foreach (var (earlierLayer, earlierPath, earlierValue, earlierCategory) in _set)
        {
            if (earlierLayer == layer || earlierCategory != category || !JsonPaths.Overlap(path, earlierPath))
            {
                continue;
            }

            var isSame = path.Length >= earlierPath.Length
                ? JsonValues.Same(ValueWithin(earlierValue, path[earlierPath.Length..]), value)
                : JsonValues.Same(ValueWithin(value, earlierPath[path.Length..]), earlierValue);
            if (!isSame)
            {
                Report(OverrideConflictKind.Overwritten, layer, path, earlierLayer, category);
            }
        }

        _set.Add((layer, path, value.DeepClone(), category));
    }

    // The value at the relative path, a keyed element's isn't found in a whole list
    private static JToken? ValueWithin(JToken value, string relativePath)
    {
        try
        {
            return relativePath.Length == 0 ? value : JsonPaths.Find(value, relativePath);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
