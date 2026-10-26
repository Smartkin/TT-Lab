using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;

namespace TT_Lab.Plugins;

// An entry of a registry and who registered it: a plugin, or TT Lab when Owner is null. Display is what the Plugins window lists it as
internal sealed record Extension(string Registry, object Key, string Display, PluginInfo? Owner);

// Who registered what in every registry, so a plugin's entries can be told apart and taken back. A registration's owner is the plugin whose
// load context holds the registered type or delegate (a delegate's by its method's declaring type), else the plugin whose entry point is
// running (Scope), else TT Lab. A plugin can't take a key TT Lab has, and between plugins the first to register a key keeps it (plugins
// load in the order of their IDs); TT Lab registering its own key again replaces it. Registries tell the ledger how to take a key back
// (AddRegistry), which Revoke does to every key a plugin has when its entry point fails
internal static class ExtensionLedger
{
    private static readonly object Lock = new();
    private static readonly Dictionary<(string Registry, object Key), Extension> Entries = new();
    private static readonly Dictionary<string, Action<object>> Removers = new(StringComparer.Ordinal);
    private static readonly AsyncLocal<PluginInfo?> Running = new();

    // The plugin whose entry point runs on this flow
    public static PluginInfo? Scope => Running.Value;

    public static IDisposable EnterScope(PluginInfo? plugin)
    {
        var previous = Running.Value;
        Running.Value = plugin;
        return new ScopeExit(previous);
    }

    // What TT Lab registers itself: a registry's own entries, filled when it's first used, can be filled while a plugin's entry point runs
    public static IDisposable AsTtLab() => EnterScope(null);

    // A registry takes a key back with remove, which the ledger calls for every key of a plugin that's revoked
    public static void AddRegistry(string registry, Action<object> remove)
    {
        ArgumentException.ThrowIfNullOrEmpty(registry);
        ArgumentNullException.ThrowIfNull(remove);
        lock (Lock)
        {
            Removers[registry] = remove;
        }
    }

    // The plugin of the first of the registered types, delegates and objects held by a plugin's load context, else the plugin whose entry
    // point runs, else none: TT Lab
    public static PluginInfo? OwnerOf(params object?[] registered)
    {
        foreach (var thing in registered)
        {
            if (PluginOf(thing) is { } plugin)
            {
                return plugin;
            }
        }

        return Running.Value;
    }

    // The plugin whose load context holds the type, delegate or object's type, none for TT Lab's and every other assembly's whatever entry
    // point runs: whose code it is (a read rule or a linked field's change a plugin's data names)
    public static PluginInfo? PluginHolding(object? thing) => PluginOf(thing);

    // Whether the owner may register the key: a plugin can't take a key TT Lab or another plugin has, which is logged naming both. A plugin's
    // ID-like keys (editor keys, commands, steps, importers) should start with its ID and a '/', a warning says so when they don't
    public static bool Claim(string registry, object key, PluginInfo? owner, string? display = null, bool idKey = false)
    {
        ArgumentNullException.ThrowIfNull(key);
        var shown = display ?? key.ToString() ?? string.Empty;
        string? refusal = null;
        string? warning = null;
        lock (Lock)
        {
            if (Entries.TryGetValue((registry, key), out var current) && current.Owner != owner)
            {
                if (owner != null)
                {
                    refusal = current.Owner == null
                        ? $"{owner} can't register {shown} in {registry}: it's TT Lab's"
                        : $"{owner} can't register {shown} in {registry}: {current.Owner} registered it first";
                }
                else
                {
                    warning = $"TT Lab's {shown} takes the place of {current.Owner}'s in {registry}";
                }
            }

            if (refusal == null)
            {
                Entries[(registry, key)] = new Extension(registry, key, shown, owner);
            }
        }

        if (refusal != null)
        {
            Log.WriteLine(refusal, Log.LogType.Warning);
            return false;
        }

        if (warning != null)
        {
            Log.WriteLine(warning, Log.LogType.Warning);
        }

        if (idKey && owner != null && key is string id && !id.StartsWith(owner.Id + "/", StringComparison.Ordinal))
        {
            Log.WriteLine($"{owner} registered {id} in {registry}, which should start with {owner.Id}/ to stay apart from other plugins' and TT Lab's", Log.LogType.Warning);
        }

        return true;
    }

    // A registry's entry taken out by its registry (tests taking out what they registered)
    public static void Release(string registry, object key)
    {
        lock (Lock)
        {
            Entries.Remove((registry, key));
        }
    }

    public static PluginInfo? OwnerOfKey(string registry, object key)
    {
        lock (Lock)
        {
            return Entries.TryGetValue((registry, key), out var entry) ? entry.Owner : null;
        }
    }

    // What the plugin registered, by registry and then as it was registered
    public static IReadOnlyList<Extension> Of(PluginInfo plugin)
    {
        lock (Lock)
        {
            return Entries.Values.Where(entry => entry.Owner == plugin).OrderBy(entry => entry.Registry, StringComparer.Ordinal)
                .ThenBy(entry => entry.Display, StringComparer.Ordinal).ToList();
        }
    }

    public static IReadOnlyList<object> KeysOf(string registry, PluginInfo plugin)
    {
        lock (Lock)
        {
            return Entries.Values.Where(entry => entry.Registry == registry && entry.Owner == plugin).Select(entry => entry.Key).ToList();
        }
    }

    // Takes back everything the plugin registered, its registries told key by key. A registry failing to take one back is logged and the
    // rest taken back
    public static void Revoke(PluginInfo plugin)
    {
        List<Extension> revoked;
        Dictionary<string, Action<object>> removers;
        lock (Lock)
        {
            revoked = Entries.Values.Where(entry => entry.Owner == plugin).ToList();
            foreach (var entry in revoked)
            {
                Entries.Remove((entry.Registry, entry.Key));
            }

            removers = new Dictionary<string, Action<object>>(Removers, StringComparer.Ordinal);
        }

        foreach (var entry in revoked)
        {
            if (!removers.TryGetValue(entry.Registry, out var remove))
            {
                Log.WriteLine($"{entry.Registry} can't take {plugin}'s {entry.Display} back, it never said how", Log.LogType.Warning);
                continue;
            }

            try
            {
                remove(entry.Key);
            }
            catch (Exception exception)
            {
                Log.WriteLine($"{entry.Registry} couldn't take {plugin}'s {entry.Display} back: {exception.Message}", Log.LogType.Warning);
            }
        }
    }

    // The plugin whose load context holds the type, a delegate's method or an object's type, one of a type's generic arguments counting
    private static PluginInfo? PluginOf(object? thing)
    {
        return thing switch
        {
            null => null,
            Type type => PluginOf(type),
            Assembly assembly => PluginOf(assembly),
            Delegate @delegate => PluginOf(@delegate.Method.DeclaringType) ?? PluginOf(@delegate.Target?.GetType()),
            _ => PluginOf(thing.GetType()),
        };
    }

    private static PluginInfo? PluginOf(Type? type)
    {
        if (type == null)
        {
            return null;
        }

        if (PluginOf(type.Assembly) is { } plugin)
        {
            return plugin;
        }

        return type.IsGenericType ? type.GetGenericArguments().Select(PluginOf).FirstOrDefault(found => found != null) : null;
    }

    private static PluginInfo? PluginOf(Assembly assembly) => (AssemblyLoadContext.GetLoadContext(assembly) as PluginLoadContext)?.Plugin;

    private sealed class ScopeExit(PluginInfo? previous) : IDisposable
    {
        public void Dispose() => Running.Value = previous;
    }
}
