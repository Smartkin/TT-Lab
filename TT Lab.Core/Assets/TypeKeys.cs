using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using TT_Lab.Plugins;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets;

/// <summary>
/// The names TT Lab writes types by (an asset file's <see cref="IAsset.Type"/>, a prefab's types, copied values): a type's full name, without
/// its assembly so files don't depend on the assembly a type is in, found again only among the types of the registered assemblies (TT Lab's,
/// TwinTech's and the plugins' that register theirs). <see cref="Type.GetType(string)"/> on a file's text loads any assembly the text names,
/// and mods are anyone's files
/// </summary>
/// <remarks>
/// TT Lab registers a plugin's core assembly as it loads it, before the plugin's entry point runs: a plugin's asset and data types are
/// written by their full names from then on. A name TT Lab's types (or a plugin registered earlier) have stays theirs, and names in
/// TT Lab's namespaces (<c>TT_Lab.</c>, <c>Twinsanity.</c>) are TT Lab's alone. Renaming a type of a plugin breaks the files written with
/// its old name unless the type keeps it as an alias (<see cref="TypeKeyAliasAttribute"/>).
/// </remarks>
public static class TypeKeys
{
    private const string Registry = nameof(TypeKeys);

    private static readonly object RegisterLock = new();
    // In the order they were registered: what an assembly registered first keeps its names, also once one registered before it is revoked
    private static readonly List<Assembly> RegisteredAssemblies = [];
    private static readonly Assembly[] Builtin = [typeof(TypeKeys).Assembly, typeof(ITwinItem).Assembly];
    // The types' keys and aliases. Replaced whole and never changed after: assets are read in parallel while a plugin may register its
    // assembly
    private static volatile Dictionary<string, Type> _names = new(StringComparer.Ordinal);

    static TypeKeys()
    {
        ExtensionLedger.AddRegistry(Registry, key => Revoke((Assembly)key));
        foreach (var assembly in Builtin)
        {
            Register(assembly);
        }
    }

    /// <summary>
    /// An assembly's types were registered (a plugin's): what goes by the types TT Lab knows, the data files' kinds, looks again
    /// </summary>
    internal static event Action<Assembly>? Registered;

    /// <summary>
    /// An assembly's types were taken back (a plugin that failed or was unloaded): what goes by the types TT Lab knows looks again
    /// </summary>
    internal static event Action<Assembly>? Revoked;

    // A name a type of an assembly registered before has, its key or an alias, stays that type's: a plugin can't take the place of TT
    // Lab's types, nor of the names they had before they got renamed. Within an assembly a type's key comes before another type's alias.
    // Names in TT Lab's namespaces (TT_Lab., Twinsanity.) are TT Lab's alone, another assembly's are left out: a plugin's type taking a name
    // TT Lab hasn't used yet would take the files of the type a later TT Lab gives it
    internal static void Register(Assembly assembly)
    {
        var owner = Builtin.Contains(assembly) ? null : ExtensionLedger.OwnerOf(assembly);
        lock (RegisterLock)
        {
            if (RegisteredAssemblies.Contains(assembly) || !ExtensionLedger.Claim(Registry, assembly, owner, assembly.GetName().Name))
            {
                return;
            }

            RegisteredAssemblies.Add(assembly);
            var names = new Dictionary<string, Type>(_names, StringComparer.Ordinal);
            AddNames(names, assembly, true);
            _names = names;
        }

        Registered?.Invoke(assembly);
    }

    /// <summary>
    /// The registered types TT Lab makes assets of (<see cref="ResolveAsset"/>)
    /// </summary>
    internal static IEnumerable<Type> AssetTypes => _names.Values.Distinct().Where(IsAssetType);

    private static bool IsAssetType(Type type) => type is { IsAbstract: false, IsInterface: false, ContainsGenericParameters: false } && typeof(IAsset).IsAssignableFrom(type);

    // Takes an assembly's names back (a plugin whose entry point failed), the names its types had taken from others' given back to them
    internal static void Revoke(Assembly assembly)
    {
        lock (RegisterLock)
        {
            if (!RegisteredAssemblies.Remove(assembly))
            {
                return;
            }

            var names = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (var registered in RegisteredAssemblies)
            {
                AddNames(names, registered, false);
            }

            _names = names;
        }

        ExtensionLedger.Release(Registry, assembly);
        Revoked?.Invoke(assembly);
    }

    internal static bool IsRegistered(Assembly assembly)
    {
        lock (RegisterLock)
        {
            return RegisteredAssemblies.Contains(assembly);
        }
    }

    private static void AddNames(Dictionary<string, Type> names, Assembly assembly, bool warn)
    {
        var builtin = Builtin.Contains(assembly);
        var types = KeyedTypesOf(assembly).ToList();
        foreach (var type in types)
        {
            AddName(names, KeyOf(type), type, builtin, warn);
        }

        foreach (var type in types.Where(type => type.IsDefined(typeof(TypeKeyAliasAttribute), false)))
        {
            foreach (var alias in type.GetCustomAttributes<TypeKeyAliasAttribute>(false))
            {
                AddName(names, alias.Key, type, builtin, warn);
            }
        }

        if (!builtin && warn)
        {
            WarnAboutSharedFolders(names, types);
        }
    }

    private static void AddName(Dictionary<string, Type> names, string name, Type type, bool builtin, bool warn)
    {
        if (!builtin && PluginChecks.IsReserved(name))
        {
            if (warn)
            {
                Log.WriteLine($"{Describe(type)} is named {name}, in TT Lab's namespaces, which TT Lab keeps to itself: files naming it aren't read as it", Log.LogType.Warning);
            }

            return;
        }

        if (!names.TryGetValue(name, out var taken))
        {
            names.Add(name, type);
            return;
        }

        // An alias given twice, or that's the type's own key, names nothing new
        if (taken == type || !warn)
        {
            return;
        }

        var role = KeyOf(type) == name ? "key" : "alias";
        var takenRole = KeyOf(taken) == name ? "the key" : "an alias";
        Log.WriteLine($"{Describe(type)} has the {role} {name}, which is {takenRole} of {Describe(taken)}, files naming it get that one", Log.LogType.Warning);
    }

    // Assets are kept in folders named after their type's name (their section's), an asset type of another assembly of a name TT Lab's
    // types have shares their folders
    private static void WarnAboutSharedFolders(Dictionary<string, Type> names, List<Type> types)
    {
        foreach (var type in types.Where(type => typeof(IAsset).IsAssignableFrom(type) && !type.IsAbstract))
        {
            var ttLabs = names.Values.FirstOrDefault(other => other != type && other.Assembly == typeof(TypeKeys).Assembly && other.Name == type.Name &&
                                                              typeof(IAsset).IsAssignableFrom(other));
            if (ttLabs != null)
            {
                Log.WriteLine($"{Describe(type)} has the name of TT Lab's asset type {KeyOf(ttLabs)}, their assets would share folders", Log.LogType.Warning);
            }
        }
    }

    private static string Describe(Type type) => $"{KeyOf(type)} of {type.Assembly.GetName().Name}";

    /// <summary>
    /// The key a type is written as, its full name
    /// </summary>
    /// <exception cref="ArgumentException">The type has no full name (a generic parameter)</exception>
    public static string KeyOf(Type type)
    {
        return type.FullName ?? throw new ArgumentException($"{type} has no full name to be written as", nameof(type));
    }

    /// <summary>
    /// The registered type a key names: a type's key or an alias of a renamed type, then the type's part of an assembly-qualified name
    /// whatever its assembly (files written before the keys name types as "X, TT Lab, Version=1.1.0.0, ...")
    /// </summary>
    /// <param name="key">The key as a file has it</param>
    /// <returns>The type, null when no registered assembly has one of the name</returns>
    public static Type? Resolve(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        var names = _names;
        return names.GetValueOrDefault(key) ?? (WithoutAssembly(key) is { } name ? names.GetValueOrDefault(name) : null);
    }

    // What an asset file can name: a type TT Lab makes assets of
    internal static Type? ResolveAsset(string? key)
    {
        return Resolve(key) is { } type && IsAssetType(type) ? type : null;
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
/// A key the type was written as before it got renamed (its old full name), files written before still name it so. A type can have several
/// </summary>
/// <example>
/// <code>
/// [TypeKeyAlias("SmartkinNotes.Note")]
/// public sealed class Note : SerializableAsset { ... }
/// </code>
/// </example>
/// <param name="key">The old key, a full name of the type before</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class TypeKeyAliasAttribute(string key) : Attribute
{
    /// <summary>
    /// The old key
    /// </summary>
    public string Key => key;
}
