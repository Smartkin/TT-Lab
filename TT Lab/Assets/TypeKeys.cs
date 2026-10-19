using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets;

/// <summary>
/// The names TT Lab writes types by (an asset file's <see cref="IAsset.Type"/>, a prefab's types, copied values): a type's full name, without
/// its assembly so files don't depend on the assembly a type is in, found again only among the types of the registered assemblies (TT Lab's,
/// TwinTech's and the plugins' that register theirs). <see cref="Type.GetType(string)"/> on a file's text loads any assembly the text names,
/// and mods are anyone's files
/// </summary>
public static class TypeKeys
{
    private sealed record Keys(Dictionary<string, Type> Types, Dictionary<string, Type> Aliases);

    private static readonly object RegisterLock = new();
    private static readonly HashSet<Assembly> Registered = [];
    // Replaced whole and never changed after: assets are read in parallel while a plugin may register its assembly
    private static volatile Keys _keys = new(new Dictionary<string, Type>(StringComparer.Ordinal), new Dictionary<string, Type>(StringComparer.Ordinal));

    static TypeKeys()
    {
        Register(typeof(TypeKeys).Assembly);
        Register(typeof(ITwinItem).Assembly);
    }

    // A key or alias a type of an assembly registered before has stays that type's: a plugin can't take the place of TT Lab's types
    public static void Register(Assembly assembly)
    {
        lock (RegisterLock)
        {
            if (!Registered.Add(assembly))
            {
                return;
            }

            var keys = _keys;
            var types = new Dictionary<string, Type>(keys.Types, StringComparer.Ordinal);
            var aliases = new Dictionary<string, Type>(keys.Aliases, StringComparer.Ordinal);
            foreach (var type in KeyedTypesOf(assembly))
            {
                var key = KeyOf(type);
                if (!types.TryAdd(key, type))
                {
                    Log.WriteLine($"{key} of {assembly.GetName().Name} has the key of a type of {types[key].Assembly.GetName().Name}, files naming it get that one", Log.LogType.Warning);
                }

                if (!type.IsDefined(typeof(TypeKeyAliasAttribute), false))
                {
                    continue;
                }

                foreach (var alias in type.GetCustomAttributes<TypeKeyAliasAttribute>(false))
                {
                    if (!aliases.TryAdd(alias.Key, type))
                    {
                        Log.WriteLine($"{key} of {assembly.GetName().Name} has the alias {alias.Key} of {aliases[alias.Key].FullName}, files naming it get that one", Log.LogType.Warning);
                    }
                }
            }

            _keys = new Keys(types, aliases);
        }
    }

    public static string KeyOf(Type type)
    {
        return type.FullName ?? throw new ArgumentException($"{type} has no full name to be written as", nameof(type));
    }

    // A type's key, then an alias of a renamed type, then an assembly-qualified name whatever its assembly: files written before the keys
    // name types as "X, TT Lab, Version=1.1.0.0, ...", and the types go to TT Lab.Core
    public static Type? Resolve(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        var keys = _keys;
        return Find(keys, key) ?? (WithoutAssembly(key) is { } name ? Find(keys, name) : null);
    }

    // What an asset file can name: a type TT Lab makes assets of
    internal static Type? ResolveAsset(string? key)
    {
        return Resolve(key) is { IsAbstract: false, IsInterface: false, ContainsGenericParameters: false } type && typeof(IAsset).IsAssignableFrom(type) ? type : null;
    }

    private static Type? Find(Keys keys, string name)
    {
        return keys.Types.GetValueOrDefault(name) ?? keys.Aliases.GetValueOrDefault(name);
    }

    // The type's part of an assembly-qualified name, before the first comma outside of the brackets of generic arguments
    private static string? WithoutAssembly(string key)
    {
        var depth = 0;
        for (var index = 0; index < key.Length; index++)
        {
            switch (key[index])
            {
                case '[':
                    depth++;
                    break;
                case ']':
                    depth--;
                    break;
                case ',' when depth == 0:
                    return key[..index].Trim();
            }
        }

        return null;
    }

    internal static IEnumerable<Type> KeyedTypesOf(Assembly assembly)
    {
        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = exception.Types;
        }

        // The compiler's types (closures, state machines, the attributes it puts into every assembly) have the same names in every
        // assembly, and nothing writes them
        return types.OfType<Type>().Where(type => type.FullName is { } name && !name.Contains('<') && !type.IsDefined(typeof(CompilerGeneratedAttribute), false));
    }
}

/// <summary>
/// A key the type was written as before it got renamed, files written before still name it so
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class TypeKeyAliasAttribute(string key) : Attribute
{
    public string Key => key;
}
