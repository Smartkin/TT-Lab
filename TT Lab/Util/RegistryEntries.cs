using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TT_Lab.Util;

// The entries of its kind a registry finds in an assembly (TT Lab's in its static constructor, a plugin's through its RegisterFrom): the
// assembly's classes of the kind, each made with its constructor without parameters, public or not. An assembly is searched once, its
// entries are the registry's after that. What can't be made or doesn't load is logged and the rest found: a registry filling itself in its
// static constructor would fail for the rest of the run, for every kind it has, if that threw
internal sealed class RegistryEntries<T> where T : class
{
    private readonly HashSet<Assembly> _searched = [];

    // The entries of an assembly not searched before, none of one that was
    public List<T> Search(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        lock (_searched)
        {
            return _searched.Add(assembly) ? TypesIn(assembly).Select(Make).OfType<T>().ToList() : [];
        }
    }

    // Every class of the kind the assembly has that can be made (not abstract or an open generic), by name: an assembly's entries are found
    // in the same order every time
    public static IReadOnlyList<Type> TypesIn(Assembly assembly)
    {
        return LoadedTypesOf(assembly)
            .Where(type => type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && typeof(T).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();
    }

    private static T? Make(Type type)
    {
        if (type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes) == null)
        {
            Log.WriteLine($"{type.FullName} has no constructor without parameters, it isn't registered", Log.LogType.Error);
            return null;
        }

        try
        {
            return (T)Activator.CreateInstance(type, nonPublic: true)!;
        }
        catch (TargetInvocationException ex)
        {
            Log.WriteLine($"{type.FullName} isn't registered, its constructor threw: {ex.InnerException?.Message}", Log.LogType.Error);
            return null;
        }
    }

    private static IEnumerable<Type> LoadedTypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            Log.WriteLine($"{assembly.GetName().Name} has types that don't load, the {typeof(T).Name} classes among them aren't registered: " +
                          $"{ex.LoaderExceptions.FirstOrDefault()?.Message}", Log.LogType.Warning);
            return ex.Types.OfType<Type>();
        }
    }
}
