using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// What one layer changes in an asset's document (<see cref="OverrideDocuments"/>), by the JSON paths of the values. See
/// <see cref="LayerDiff"/> and <see cref="LayerApply"/>
/// </summary>
internal sealed class OverrideDelta
{
    /// <summary>
    /// Values by their path, a missing last property is added to the object it's in
    /// </summary>
    public SortedDictionary<string, JToken> Set { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Properties and dictionary keys the layer below has and this one doesn't
    /// </summary>
    public SortedSet<string> Unset { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// What the layer took out of and added to the keyed lists (<see cref="Attributes.OverrideListAttribute"/>), by the lists' paths
    /// </summary>
    public SortedDictionary<string, ListDelta> Lists { get; } = new(StringComparer.Ordinal);

    public bool IsEmpty => Set.Count == 0 && Unset.Count == 0 && Lists.Count == 0;

    /// <summary>
    /// What it changes in the asset's metadata and what it changes in the data, under <see cref="AssetOverrides.DataProperty"/>
    /// </summary>
    public (OverrideDelta Metadata, OverrideDelta Data) SplitData()
    {
        return (Where(path => !AssetOverrides.IsDataPath(path)), Where(AssetOverrides.IsDataPath));
    }

    private OverrideDelta Where(Func<string, bool> isTaken)
    {
        var delta = new OverrideDelta();
        foreach (var (path, value) in Set.Where(value => isTaken(value.Key)))
        {
            delta.Set[path] = value;
        }

        delta.Unset.UnionWith(Unset.Where(isTaken));
        foreach (var (path, list) in Lists.Where(list => isTaken(list.Key)))
        {
            delta.Lists[path] = list;
        }

        return delta;
    }

    /// <summary>
    /// The delta as an override file has it, the sections it has nothing in left out
    /// </summary>
    public JObject ToJson()
    {
        var json = new JObject();
        WriteTo(json);
        return json;
    }

    internal void WriteTo(JObject json)
    {
        if (Set.Count > 0)
        {
            json["Set"] = new JObject(Set.Select(value => new JProperty(value.Key, value.Value.DeepClone())));
        }

        if (Unset.Count > 0)
        {
            json["Unset"] = new JArray(Unset);
        }

        if (Lists.Count > 0)
        {
            json["Lists"] = new JObject(Lists.Select(list => new JProperty(list.Key, list.Value.ToJson())));
        }
    }

    public static OverrideDelta FromJson(JObject json)
    {
        var delta = new OverrideDelta();
        if (DeltaJson.Section<JObject>(json, "Set") is { } set)
        {
            foreach (var (path, value) in set)
            {
                delta.Set[path] = value!.DeepClone();
            }
        }

        if (DeltaJson.Section<JArray>(json, "Unset") is { } unset)
        {
            delta.Unset.UnionWith(unset.Select(path => DeltaJson.Text(path, "a path")));
        }

        if (DeltaJson.Section<JObject>(json, "Lists") is { } lists)
        {
            foreach (var (path, list) in lists)
            {
                delta.Lists[path] = ListDelta.FromJson(DeltaJson.Of<JObject>(list!));
            }
        }

        return delta;
    }

    /// <summary>
    /// Whether the other delta changes the same, by the text an override file has of it
    /// </summary>
    public bool IsSameAs(OverrideDelta other) => ToJson().ToString(Formatting.None) == other.ToJson().ToString(Formatting.None);

    public override string ToString() => ToJson().ToString(Formatting.None);
}

/// <summary>
/// What a layer took out of a keyed list (by the elements' keys), what it appended and, for lists of objects with a key property, what it
/// changed in the elements both layers have (by their key, paths relative to the element)
/// </summary>
internal sealed class ListDelta
{
    public SortedSet<string> Remove { get; } = new(StringComparer.Ordinal);

    public List<JToken> Add { get; } = [];

    public SortedDictionary<string, OverrideDelta> Change { get; } = new(StringComparer.Ordinal);

    public bool IsEmpty => Remove.Count == 0 && Add.Count == 0 && Change.Count == 0;

    public JObject ToJson()
    {
        var json = new JObject();
        if (Remove.Count > 0)
        {
            json["Remove"] = new JArray(Remove);
        }

        if (Add.Count > 0)
        {
            json["Add"] = new JArray(Add.Select(element => element.DeepClone()));
        }

        if (Change.Count > 0)
        {
            json["Change"] = new JObject(Change.Select(change => new JProperty(change.Key, change.Value.ToJson())));
        }

        return json;
    }

    public static ListDelta FromJson(JObject json)
    {
        var list = new ListDelta();
        if (DeltaJson.Section<JArray>(json, "Remove") is { } remove)
        {
            list.Remove.UnionWith(remove.Select(key => DeltaJson.Text(key, "a key")));
        }

        if (DeltaJson.Section<JArray>(json, "Add") is { } add)
        {
            list.Add.AddRange(add.Select(element => element.DeepClone()));
        }

        if (DeltaJson.Section<JObject>(json, "Change") is { } change)
        {
            foreach (var (key, delta) in change)
            {
                list.Change[key] = OverrideDelta.FromJson(DeltaJson.Of<JObject>(delta!));
            }
        }

        return list;
    }
}

// An override file is anyone's text: what TT Lab doesn't write in a delta's sections is refused as it's read, naming where it is in the
// file, so applying what was read never throws (a null path threw when it was applied)
file static class DeltaJson
{
    public static T? Section<T>(JObject json, string name) where T : JContainer => json[name] is { } section ? Of<T>(section) : null;

    public static T Of<T>(JToken token) where T : JContainer
    {
        return token as T ?? throw new InvalidDataException($"An override file's {token.Path} isn't {(typeof(T) == typeof(JArray) ? "an array" : "an object")}");
    }

    public static string Text(JToken token, string what)
    {
        return token is JValue { Type: JTokenType.String, Value: string text } ? text : throw new InvalidDataException($"An override file's {token.Path} isn't {what}");
    }
}
