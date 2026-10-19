using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using TT_Lab.Attributes;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

// A property of the owner following another field of the owner (its path from the owner, like [EditorLinkedField]'s) through the change
public sealed record FieldLink(string Property, string LinkedField, IFieldChange Change);

// The linked fields of a type of owner, which the data can't name itself: what its changes do is the editor's
public interface ILinkedFieldSet
{
    Type OwnerType { get; }

    IReadOnlyList<FieldLink> Links { get; }
}

// A set's constructor, without parameters, links the fields
public abstract class LinkedFieldSet<TOwner> : ILinkedFieldSet where TOwner : class
{
    private readonly List<FieldLink> _links = [];

    public Type OwnerType => typeof(TOwner);

    public IReadOnlyList<FieldLink> Links => _links;

    protected void Link(string property, string linkedField, IFieldChange change)
    {
        Debug.Assert(typeof(TOwner).GetProperties().Any(info => info.Name == property), $"{typeof(TOwner).Name} has no property {property} to link");
        _links.Add(new FieldLink(property, linkedField, change));
    }
}

// The fields each property follows by the linked field sets: TT Lab's are found in its assembly, a plugin registers its own. A property gets
// the links of the class it's shown for, else of its nearest base class with any (like ForeignPropertyAttributes)
public static class LinkedFields
{
    private static readonly object RegistrationLock = new();
    // Made again whenever a set is registered: documents build their metadata on the task pool
    private static volatile ILinkedFieldSet[] _sets = [];

    static LinkedFields()
    {
        foreach (var set in Make(SetTypesIn(typeof(LinkedFields).Assembly)))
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
        ArgumentNullException.ThrowIfNull(assembly);
        foreach (var set in Make(SetTypesIn(assembly)))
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
            var links = sets.Where(set => set.OwnerType == type).SelectMany(set => set.Links).Where(link => link.Property == property.Name).ToList();
            if (links.Count > 0)
            {
                return links;
            }
        }

        return [];
    }

    // Every set an assembly has, by name so the sets of an owner always link in the same order
    internal static IReadOnlyList<Type> SetTypesIn(Assembly assembly)
    {
        return assembly.GetTypes()
            .Where(type => typeof(ILinkedFieldSet).IsAssignableFrom(type) && type is { IsAbstract: false, IsInterface: false, ContainsGenericParameters: false })
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();
    }

    private static IEnumerable<ILinkedFieldSet> Make(IEnumerable<Type> types)
    {
        foreach (var type in types)
        {
            if (type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes) == null)
            {
                Log.WriteLine($"The linked fields {type.FullName} have no constructor without parameters, the fields they link aren't linked", Log.LogType.Error);
                continue;
            }

            yield return (ILinkedFieldSet)Activator.CreateInstance(type, nonPublic: true)!;
        }
    }

    private static void Add(ILinkedFieldSet set)
    {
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
