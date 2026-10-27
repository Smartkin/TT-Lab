using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using TT_Lab.Attributes;
using TT_Lab.Plugins;
using TT_Lab.Util;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

// A property of the owner following another field of the owner (its path from the owner, like [EditorLinkedField]'s) through the change
internal sealed record FieldLink(string Property, string LinkedField, IFieldChange Change);

// The linked fields of a type of owner, which the data can't name itself: what its changes do is the editor's
internal interface ILinkedFieldSet
{
    Type OwnerType { get; }

    IReadOnlyList<FieldLink> Links { get; }
}

// A set's constructor, without parameters, links the fields
public abstract class LinkedFieldSet<TOwner> : ILinkedFieldSet where TOwner : class
{
    private readonly List<FieldLink> _links = [];

    internal Type OwnerType => typeof(TOwner);

    internal IReadOnlyList<FieldLink> Links => _links;

    Type ILinkedFieldSet.OwnerType => OwnerType;

    IReadOnlyList<FieldLink> ILinkedFieldSet.Links => Links;

    protected void Link(string property, string linkedField, IFieldChange change)
    {
        Debug.Assert(typeof(TOwner).GetProperties().Any(info => info.Name == property), $"{typeof(TOwner).Name} has no property {property} to link");
        _links.Add(new FieldLink(property, linkedField, change));
    }
}

// The fields each property follows by the linked field sets: TT Lab's are found in its assembly, a plugin registers its own. A property gets
// the links of the class it's shown for, else of its nearest base class with any (like ForeignPropertyAttributes)
internal static class LinkedFields
{
    private static readonly object RegistrationLock = new();
    private static readonly RegistryEntries<ILinkedFieldSet> Entries = new();
    // Made again whenever a set is registered: documents build their metadata on the task pool
    private static volatile ILinkedFieldSet[] _sets = [];

    static LinkedFields()
    {
        ExtensionLedger.AddRegistry(nameof(LinkedFields), key => Remove((Type)key));
        using var ttLab = ExtensionLedger.AsTtLab();
        foreach (var set in Entries.Search(typeof(LinkedFields).Assembly))
        {
            Add(set);
        }
    }

    internal static IReadOnlyList<ILinkedFieldSet> Registered => _sets;

    // The last set registered of a type is the one. Metadata keeps the links it was made with, so it's made again after a set is registered
    // (a plugin's, once documents were opened)
    public static void Register(ILinkedFieldSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        Add(set);
        DocumentMetadataCache.Clear();
    }

    public static void RegisterFrom(Assembly assembly)
    {
        foreach (var set in Entries.Search(assembly))
        {
            Add(set);
        }

        DocumentMetadataCache.Clear();
    }

    public static IReadOnlyList<FieldLink> Of(PropertyInfo property)
    {
        var sets = _sets;
        if (sets.Length == 0)
        {
            return [];
        }

        for (var type = property.ReflectedType ?? property.DeclaringType; type != null; type = type.BaseType)
        {
            var links = sets.Where(set => set.OwnerType == type).SelectMany(LinksOf).Where(link => link.Property == property.Name).ToList();
            if (links.Count > 0)
            {
                return links;
            }
        }

        return [];
    }

    // A plugin's set's changes go through PluginFieldChange: what they throw costs their own change
    private static IEnumerable<FieldLink> LinksOf(ILinkedFieldSet set)
    {
        return ExtensionLedger.OwnerOfKey(nameof(LinkedFields), set.GetType()) is { } owner
            ? set.Links.Select(link => link with { Change = PluginFieldChange.Of(link.Change, owner) })
            : set.Links;
    }

    private static void Remove(Type setType)
    {
        lock (RegistrationLock)
        {
            _sets = _sets.Where(set => set.GetType() != setType).ToArray();
        }

        DocumentMetadataCache.Clear();
    }

    // Every set an assembly has, by name so the sets of an owner always link in the same order
    internal static IReadOnlyList<Type> SetTypesIn(Assembly assembly)
    {
        return RegistryEntries<ILinkedFieldSet>.TypesIn(assembly);
    }

    // A plugin's set is its own (by its type)
    private static void Add(ILinkedFieldSet set)
    {
        if (!ExtensionLedger.Claim(nameof(LinkedFields), set.GetType(), ExtensionLedger.OwnerOf(set), $"{set.GetType().Name} of {set.OwnerType.Name}"))
        {
            return;
        }

        lock (RegistrationLock)
        {
            var sets = _sets.ToList();
            var index = sets.FindIndex(registered => registered.GetType() == set.GetType());
            Debug.Assert(index < 0, $"The linked fields {set.GetType().Name} are registered twice, the last ones are linked");
            if (index >= 0)
            {
                sets[index] = set;
            }
            else
            {
                sets.Add(set);
            }

            _sets = sets.ToArray();
        }
    }
}
