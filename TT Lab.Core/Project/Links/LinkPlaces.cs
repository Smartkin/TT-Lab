using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using TT_Lab.Assets;

namespace TT_Lab.Project.Links;

/// <summary>
/// A segment of a JSON path (<see cref="AssetOverrides.Segments"/>) as the types of what it's in tell it: the property of the type it's in a
/// member of, an element of a list, a dictionary's key. What the types don't tell (a value of another runtime type, JSON of no class) has no
/// property and no type
/// </summary>
/// <param name="Segment">".Name" or "[index]"</param>
/// <param name="Owner">The type of what the segment is in</param>
/// <param name="Property">The property a member is, none for an element or a key</param>
/// <param name="Type">The type of what the segment leads to</param>
internal readonly record struct LinkPathStep(string Segment, Type? Owner, PropertyInfo? Property, Type? Type, bool IsElement, bool IsKey)
{
    /// <summary>
    /// The name a member or a key is written as, an element's index
    /// </summary>
    public string Name => Segment.StartsWith('[') ? Segment[1..^1] : Segment[1..];
}

/// <summary>
/// Where a JSON path of a holder's document is in the types it's read into: what captions a link's place by the inspector's names, and finds
/// the property whose field rule says what the link takes (<see cref="FieldRule.For"/>)
/// </summary>
internal static class LinkPlaces
{
    private static readonly IContractResolver Contracts = JsonSerializer.CreateDefault().ContractResolver;

    /// <summary>
    /// The path's segments from the root's type down, as far as the types tell: past a segment they don't, the rest has no types
    /// </summary>
    public static IReadOnlyList<LinkPathStep> Walk(Type? root, string? path)
    {
        var steps = new List<LinkPathStep>();
        if (string.IsNullOrEmpty(path))
        {
            return steps;
        }

        List<string> segments;
        try
        {
            segments = AssetOverrides.Segments(path);
        }
        catch (FormatException)
        {
            return steps;
        }

        var type = root;
        foreach (var segment in segments)
        {
            var owner = type;
            var contract = type == null ? null : Contracts.ResolveContract(type);
            if (segment.StartsWith('['))
            {
                type = contract is JsonArrayContract array ? array.CollectionItemType : null;
                steps.Add(new LinkPathStep(segment, owner, null, type, true, false));
                continue;
            }

            switch (contract)
            {
                case JsonObjectContract objectContract when objectContract.Properties.GetClosestMatchProperty(segment[1..]) is { Ignored: false } member:
                    type = member.PropertyType;
                    steps.Add(new LinkPathStep(segment, owner, PropertyOf(member), type, false, false));
                    break;
                case JsonDictionaryContract dictionary:
                    type = dictionary.DictionaryValueType;
                    steps.Add(new LinkPathStep(segment, owner, null, type, false, true));
                    break;
                default:
                    type = null;
                    steps.Add(new LinkPathStep(segment, owner, null, null, false, false));
                    break;
            }
        }

        return steps;
    }

    /// <summary>
    /// The property a link at the path is kept in, with the type it's a property of: the link's own, a list's for an element of it. None when
    /// the types don't tell, or the link is a dictionary's key
    /// </summary>
    public static (Type Owner, PropertyInfo Property)? PropertyOf(Type? root, string? path)
    {
        var steps = Walk(root, path);
        for (var i = steps.Count - 1; i >= 0; i--)
        {
            var step = steps[i];
            if (step.Property != null && step.Owner != null)
            {
                return (step.Owner, step.Property);
            }

            if (!step.IsElement)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// For a path of a chunk's metadata into its own values of an asset it shares (<c>Overrides[i].Values['path']</c> and on), the asset and
    /// the path in that asset's chunk document (its metadata, its data under <see cref="AssetOverrides.DataProperty"/>); none for any other
    /// path
    /// </summary>
    public static (LabURI Asset, string Within)? ChunkValueOf(LevelChunk chunk, string path)
    {
        List<string> segments;
        try
        {
            segments = AssetOverrides.Segments(path);
        }
        catch (FormatException)
        {
            return null;
        }

        if (segments is not [$".{nameof(LevelChunk.Overrides)}", var index, $".{nameof(AssetOverride.Values)}", var key, ..]
            || !Assets.Overrides.JsonPaths.IsIndex(index, out var place) || place >= chunk.Overrides.Count)
        {
            return null;
        }

        return (chunk.Overrides[place].Asset, segments.Skip(4).Aggregate(key[1..], Assets.Overrides.JsonPaths.Append));
    }

    private static PropertyInfo? PropertyOf(JsonProperty member)
    {
        // A property declared again in a subclass has two of its name, the one declared where the member is
        return member.DeclaringType?.GetProperty(member.UnderlyingName ?? member.PropertyName ?? string.Empty,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
    }
}
