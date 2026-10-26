using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using TT_Lab.AssetData;
using TT_Lab.Attributes;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// The <see cref="OverrideListAttribute"/>s of a document's lists, found by walking Newtonsoft's contracts along their paths from the
/// document's type. A document of an asset has its data's type under <see cref="AssetOverrides.DataProperty"/>
/// </summary>
internal sealed class ListRules
{
    private static readonly JsonSerializer ContractSerializer = JsonSerializer.CreateDefault();
    private static readonly ConcurrentDictionary<(Type Root, Type? Data), ListRules> Cache = new();
    // By the object contract's type and the property's JSON name
    private static readonly ConcurrentDictionary<(Type Owner, string Property), ListRule?> PropertyRules = new();

    /// <summary>
    /// No list has a rule, every list is kept by position
    /// </summary>
    public static readonly ListRules None = new(null, null);

    private readonly Type? _root;
    private readonly Type? _data;

    private ListRules(Type? root, Type? data)
    {
        _root = root;
        _data = data;
    }

    public static ListRules For(Type root, Type? data = null) => Cache.GetOrAdd((root, data), key => new ListRules(key.Root, key.Data));

    /// <summary>
    /// The rules of the asset's document, with the data's when its data is in the document
    /// </summary>
    public static ListRules For(IAsset asset, AbstractAssetData? data)
    {
        return For(asset.GetType(), data != null && AssetOverrides.CanOverrideData(data.GetType()) ? data.GetType() : null);
    }

    /// <summary>
    /// The rule of the list at the path, none for a list kept by position or one the document's types don't tell. A "$type" in the document
    /// picks the type of what it's in
    /// </summary>
    public ListRule? RuleOf(JToken? document, string path)
    {
        if (Walk(document, AssetOverrides.Segments(path), out _) is not { } found)
        {
            return null;
        }

        var (owner, member) = found;
        return PropertyRules.GetOrAdd((owner, member.PropertyName!), _ => RuleOfMember(owner, member));
    }

    /// <summary>
    /// The rules within an element of the list at the path, for paths starting at the element
    /// </summary>
    public ListRules Within(JToken? document, string listPath, JToken? element)
    {
        Walk(document, AssetOverrides.Segments(listPath), out var listType);
        var elementType = listType != null && Resolve(listType) is JsonArrayContract array ? array.CollectionItemType : null;
        elementType = elementType == null ? null : RuntimeTypeOf(elementType, element);
        return elementType == null ? None : For(elementType);
    }

    /// <summary>
    /// The type of the value at the path as the document's types declare it, none where they don't tell
    /// </summary>
    internal Type? TypeAt(string path)
    {
        Walk(null, AssetOverrides.Segments(path), out var type);
        return type;
    }

    /// <summary>
    /// The type of the elements of a list of the type, none for what isn't a list
    /// </summary>
    internal static Type? ElementTypeOf(Type? listType) => listType != null && Resolve(listType) is JsonArrayContract array ? array.CollectionItemType : null;

    /// <summary>
    /// Whether the value has what can't be read where its type has links: anything but a link (<c>{"_uri": "res://..."}</c>) or null where the
    /// type has a <see cref="LabURI"/>, which a plain string would be made into (LabURI asserts its prefix, which ends a Debug build), and a
    /// link to no asset anywhere. Where the type doesn't tell, only the links found are looked at. An override file is anyone's text
    /// </summary>
    internal static bool HasBadLink(JToken value, Type? type)
    {
        if (type == null)
        {
            return (value is JContainer container ? container.DescendantsAndSelf() : [value]).OfType<JObject>().Any(link => link.ContainsKey("_uri") && !IsLink(link));
        }

        if (typeof(LabURI).IsAssignableFrom(type))
        {
            return value.Type != JTokenType.Null && !IsLink(value);
        }

        if (value is JObject candidate && candidate.ContainsKey("_uri"))
        {
            return !IsLink(candidate);
        }

        switch (Resolve(RuntimeTypeOf(type, value)))
        {
            case JsonObjectContract contract when value is JObject container:
                return container.Properties().Any(property => HasBadLink(property.Value,
                    contract.Properties.GetClosestMatchProperty(property.Name) is { Ignored: false } member ? member.PropertyType : null));
            case JsonDictionaryContract dictionary when value is JObject container:
                return container.Properties().Any(property => HasBadLink(property.Value, dictionary.DictionaryValueType));
            case JsonArrayContract array when value is JArray list:
                return list.Any(element => HasBadLink(element, array.CollectionItemType));
            default:
                return HasBadLink(value, null);
        }
    }

    private static bool IsLink(JToken token)
    {
        return token is JObject link && link["_uri"] is JValue { Type: JTokenType.String, Value: string text } && text.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal);
    }

    // The object contract's type and member of the property the path ends at, and the type at the end of the path
    private (Type Owner, JsonProperty Member)? Walk(JToken? document, IReadOnlyList<string> segments, out Type? type)
    {
        type = _root;
        var token = document;
        (Type, JsonProperty)? property = null;
        for (var i = 0; i < segments.Count; i++)
        {
            property = null;
            if (type == null)
            {
                return null;
            }

            type = RuntimeTypeOf(type, token);
            var segment = segments[i];
            if (i == 0 && _data != null && segment == $".{AssetOverrides.DataProperty}")
            {
                type = _data;
            }
            else if (segment.StartsWith('['))
            {
                type = Resolve(type) is JsonArrayContract array ? array.CollectionItemType : null;
            }
            else
            {
                switch (Resolve(type))
                {
                    case JsonObjectContract contract when contract.Properties.GetClosestMatchProperty(segment[1..]) is { Ignored: false } member:
                        property = (contract.UnderlyingType, member);
                        type = member.PropertyType;
                        break;
                    case JsonDictionaryContract dictionary:
                        type = dictionary.DictionaryValueType;
                        break;
                    default:
                        type = null;
                        break;
                }
            }

            token = JsonPaths.Child(token, segment);
        }

        return property;
    }

    private static JsonContract? Resolve(Type type) => ContractSerializer.ContractResolver.ResolveContract(type);

    // The type a "$type" names where it's one the declared type takes, from the types TT Lab knows (TypeKeys): an override file is
    // anyone's text
    private static Type RuntimeTypeOf(Type declared, JToken? token)
    {
        return token is JObject container && container["$type"] is JValue { Type: JTokenType.String } name && TypeKeys.Resolve((string?)name) is { } named &&
               declared.IsAssignableFrom(named)
            ? named
            : declared;
    }

    private static ListRule? RuleOfMember(Type owner, JsonProperty member)
    {
        if (member.AttributeProvider?.GetAttributes(typeof(OverrideListAttribute), true).FirstOrDefault() is not OverrideListAttribute attribute)
        {
            return null;
        }

        if (attribute.Kind == ListOverride.ByUri)
        {
            return new ListRule(ListOverride.ByUri, null, attribute.Ordered);
        }

        if (attribute.Key == null)
        {
            throw new InvalidOperationException($"{owner.Name}.{member.UnderlyingName} is a list kept by key without a key");
        }

        // The key's name in the elements' JSON
        var elementType = member.PropertyType != null && Resolve(member.PropertyType) is JsonArrayContract array ? array.CollectionItemType : null;
        var keyName = elementType != null && Resolve(elementType) is JsonObjectContract element
            ? element.Properties.FirstOrDefault(property => property.UnderlyingName == attribute.Key)?.PropertyName ?? attribute.Key
            : attribute.Key;
        return new ListRule(ListOverride.ByKey, keyName, attribute.Ordered);
    }
}

/// <summary>
/// How a list's elements are told apart, see <see cref="OverrideListAttribute"/>
/// </summary>
internal sealed class ListRule(ListOverride kind, string? keyProperty, bool ordered)
{
    public ListOverride Kind => kind;

    /// <summary>
    /// The name of the elements' key in their JSON
    /// </summary>
    public string? KeyProperty => keyProperty;

    public bool Ordered => ordered;

    /// <summary>
    /// The element's key as text, a link's URI. None when it has none
    /// </summary>
    public string? KeyOf(JToken? element)
    {
        var key = kind == ListOverride.ByUri ? element : (element as JObject)?[keyProperty!];
        return key switch
        {
            JObject link when IsLink(link) => (string?)link["_uri"],
            JValue { Type: JTokenType.String } text => (string?)text,
            JValue { Type: JTokenType.Integer or JTokenType.Float or JTokenType.Boolean } value => value.ToString(Formatting.None),
            _ => null
        };
    }

    internal static bool IsLink(JObject token) => token.Count == 1 && token["_uri"] is JValue { Type: JTokenType.String };
}

/// <summary>
/// The elements of a keyed list two layers have in common, by their key: what the list below has of each of the current list's elements
/// and what the current list took out
/// </summary>
internal sealed class ListAlignment
{
    private ListAlignment(int[] belowIndexes, List<int> removed, string[] keys)
    {
        BelowIndexes = belowIndexes;
        Removed = removed;
        Keys = keys;
    }

    /// <summary>
    /// For each element of the current list the index of the element of its key below, -1 for one the layer added
    /// </summary>
    public int[] BelowIndexes { get; }

    /// <summary>
    /// The indexes of the elements below whose keys the current list doesn't have, in their order
    /// </summary>
    public List<int> Removed { get; }

    /// <summary>
    /// The current list's elements' keys
    /// </summary>
    public string[] Keys { get; }

    /// <summary>
    /// How the current list is the list below with some of its elements taken out and others appended, by key: none when an element has
    /// no key or one another element has, or (in a list whose order matters) the elements kept changed their order or one was put in
    /// before one that was kept. Lists of links whose elements of a key differ aren't either, nor lists of objects whose element of a key
    /// is another kind of value
    /// </summary>
    public static ListAlignment? Of(ListRule rule, JArray below, JArray current)
    {
        var belowKeys = KeysOf(rule, below);
        var keys = KeysOf(rule, current);
        if (belowKeys == null || keys == null)
        {
            return null;
        }

        var belowIndexOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < belowKeys.Length; i++)
        {
            belowIndexOf[belowKeys[i]] = i;
        }

        var belowIndexes = new int[keys.Length];
        var lastKept = -1;
        var added = false;
        for (var i = 0; i < keys.Length; i++)
        {
            belowIndexes[i] = belowIndexOf.GetValueOrDefault(keys[i], -1);
            if (belowIndexes[i] < 0)
            {
                added = true;
                continue;
            }

            if (rule.Ordered && (added || belowIndexes[i] < lastKept))
            {
                return null;
            }

            // An element of a key is the same link, or an object of the same type whose values can differ
            var isChanged = rule.Kind == ListOverride.ByUri
                ? !JsonValues.Same(below[belowIndexes[i]], current[i])
                : below[belowIndexes[i]] is not JObject belowElement || current[i] is not JObject element || LayerDiff.AreValues(belowElement, element);
            if (isChanged)
            {
                return null;
            }

            lastKept = belowIndexes[i];
        }

        var kept = new HashSet<string>(keys, StringComparer.Ordinal);
        var removed = Enumerable.Range(0, belowKeys.Length).Where(i => !kept.Contains(belowKeys[i])).ToList();
        return new ListAlignment(belowIndexes, removed, keys);
    }

    // Every element's key, none when one has none or two have the same
    private static string[]? KeysOf(ListRule rule, JArray list)
    {
        var keys = new string[list.Count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            if (rule.KeyOf(list[i]) is not { } key || !seen.Add(key))
            {
                return null;
            }

            keys[i] = key;
        }

        return keys;
    }
}
