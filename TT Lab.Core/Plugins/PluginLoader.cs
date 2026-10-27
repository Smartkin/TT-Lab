using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using TT_Lab.Assets;

namespace TT_Lab.Plugins;

// Thrown for what keeps a plugin from loading once its code is involved: its entry type isn't one, its part doesn't load
internal sealed class PluginLoadException(string message, Exception? inner = null) : Exception(message, inner);

// The plugins loaded in this process, one copy of an ID each: a load context can't be unloaded, so another version of a loaded plugin only
// loads after a restart. Loading a core part registers its assembly's types (TypeKeys) and runs its entry point with the plugin as the owner
// of what it registers; a failure takes back everything it registered
internal static class PluginLoader
{
    private static readonly object Lock = new();
    private static readonly Dictionary<string, PluginEntry> Loaded = new(StringComparer.Ordinal);

    public static IReadOnlyList<PluginEntry> All
    {
        get
        {
            lock (Lock)
            {
                return Loaded.Values.OrderBy(entry => entry.Id, StringComparer.Ordinal).ToList();
            }
        }
    }

    public static PluginEntry? Find(string id)
    {
        lock (Lock)
        {
            return Loaded.GetValueOrDefault(id);
        }
    }

    // The loaded plugin a type belongs to, none for TT Lab's and the system's
    public static PluginEntry? OwnerOf(Type type)
    {
        return AssemblyLoadContext.GetLoadContext(type.Assembly) is PluginLoadContext context ? Find(context.Plugin.Id) : null;
    }

    // Takes the entry's ID for this process, false when another copy has it
    internal static bool Claim(PluginEntry entry, out PluginEntry? other)
    {
        lock (Lock)
        {
            if (Loaded.TryGetValue(entry.Id, out other))
            {
                return ReferenceEquals(other, entry);
            }

            Loaded[entry.Id] = entry;
            other = null;
            return true;
        }
    }

    // Lets the entry's ID go (tests, once they took back what it registered): its context stays, it can't be unloaded
    internal static void Forget(PluginEntry entry)
    {
        lock (Lock)
        {
            if (Loaded.TryGetValue(entry.Id, out var claimed) && ReferenceEquals(claimed, entry))
            {
                Loaded.Remove(entry.Id);
            }
        }
    }

    // Loads the entry's core part and runs its entry point, its data in <dataRoot>/<id>. False when it failed (State Failed, Reason why)
    internal static bool LoadCore(PluginEntry entry, string dataRoot)
    {
        var manifest = entry.Manifest!;
        var info = entry.Info!;
        var watch = Stopwatch.StartNew();
        entry.Context ??= new PluginLoadContext(info);
        try
        {
            var assembly = LoadAssembly(entry, manifest.Core!);
            entry.CoreAssembly = assembly;
            var context = new CorePluginContext(info, Path.Combine(dataRoot, info.Id));
            using (ExtensionLedger.EnterScope(info))
            {
                TypeKeys.Register(assembly);
                var plugin = MakeEntry<ICorePlugin>(assembly, manifest.Core!.Entry, "core");
                plugin.Register(context);
            }

            entry.CoreContext = context;
            entry.State = PluginState.Loaded;
            return true;
        }
        catch (Exception exception)
        {
            Fail(entry, exception);
            return false;
        }
        finally
        {
            entry.LoadTime += watch.Elapsed;
            Log.WriteLine($"{info}: its core part took {watch.ElapsedMilliseconds} ms to load", Log.LogType.Debug);
        }
    }

    // The entry's editor part's assembly in its context, for the host to run its entry point
    internal static Assembly LoadEditorAssembly(PluginEntry entry)
    {
        entry.Context ??= new PluginLoadContext(entry.Info!);
        var assembly = LoadAssembly(entry, entry.Manifest!.Editor!);
        entry.EditorAssembly = assembly;
        return assembly;
    }

    // The entry type, public, not abstract, made with its constructor without parameters
    internal static T MakeEntry<T>(Assembly assembly, string typeName, string part) where T : class
    {
        var type = EntryType<T>(assembly, typeName, part);
        try
        {
            return (T)Activator.CreateInstance(type)!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            throw new PluginLoadException($"its {part} entry {typeName}'s constructor threw: {exception.InnerException.Message}", exception.InnerException);
        }
    }

    internal static Type EntryType<T>(Assembly assembly, string typeName, string part) where T : class
    {
        var type = assembly.GetType(typeName, throwOnError: false);
        if (type == null)
        {
            throw new PluginLoadException($"its {part} part has no type {typeName}, the entry plugin.json names");
        }

        if (!type.IsPublic || type.IsAbstract || !typeof(T).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) == null)
        {
            throw new PluginLoadException($"its {part} entry {typeName} isn't a public {typeof(T).Name} class made without arguments");
        }

        return type;
    }

    // What failed is the reason, and everything the plugin registered is taken back: its type keys, its registries' entries. Its ID is let
    // go of, the copy that failed isn't loaded
    internal static void Fail(PluginEntry entry, Exception exception)
    {
        var cause = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
        Forget(entry);
        entry.State = PluginState.Failed;
        entry.Reason = cause is PluginLoadException ? cause.Message : $"its entry point failed: {cause.GetType().Name}: {cause.Message}";
        Log.WriteLine($"{entry} didn't load, {entry.Reason}", Log.LogType.Error);
        Log.WriteLine(cause.ToString(), Log.LogType.Debug);
        if (entry.Info != null)
        {
            ExtensionLedger.Revoke(entry.Info);
        }
    }

    private static Assembly LoadAssembly(PluginEntry entry, PluginPart part)
    {
        var path = Path.GetFullPath(Path.Combine(entry.Folder, part.Assembly.Replace('/', Path.DirectorySeparatorChar)));
        try
        {
            return entry.Context!.LoadFromAssemblyPath(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            throw new PluginLoadException($"its part {part.Assembly} didn't load: {exception.Message}", exception);
        }
    }
}
