using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace TT_Lab.Plugins;

// A plugin's assemblies, both of its parts in one context that's never unloaded. TT Lab's assemblies come first: Load gives nothing, so the
// default context answers, and only a name TT Lab doesn't have is looked for in the plugin's folders (Resolving), core/ then editor/, by its
// file name. No deps.json: the single file host keeps its dependency resolution to itself
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    // In the order a part's private assemblies are looked for, which PluginChecks checks them in
    internal static readonly string[] PartFolders = [PluginManifest.CoreFolder, PluginManifest.EditorFolder];

    public PluginLoadContext(PluginInfo plugin) : base($"Plugin {plugin.Id}", isCollectible: false)
    {
        Plugin = plugin;
        Resolving += (_, name) => Probe(name);
    }

    public PluginInfo Plugin { get; }

    protected override Assembly? Load(AssemblyName assemblyName) => null;

    private Assembly? Probe(AssemblyName name)
    {
        if (string.IsNullOrEmpty(name.Name))
        {
            return null;
        }

        foreach (var part in PartFolders)
        {
            var file = Path.Combine(Plugin.Folder, part, name.Name + ".dll");
            if (File.Exists(file))
            {
                return LoadFromAssemblyPath(Path.GetFullPath(file));
            }
        }

        return null;
    }

    // A part's native libraries, the runtime identifier's first (runtimes/<rid>/native/), then next to its assemblies
    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        foreach (var part in PartFolders)
        {
            var folder = Path.Combine(Plugin.Folder, part);
            foreach (var candidate in NativeCandidates(folder, unmanagedDllName))
            {
                if (File.Exists(candidate))
                {
                    return LoadUnmanagedDllFromPath(Path.GetFullPath(candidate));
                }
            }
        }

        return IntPtr.Zero;
    }

    private static IEnumerable<string> NativeCandidates(string folder, string name)
    {
        var rid = RuntimeInformation.RuntimeIdentifier;
        string[] folders = [Path.Combine(folder, "runtimes", rid, "native"), Path.Combine(folder, "runtimes", GenericRid(), "native"), folder];
        foreach (var candidateFolder in folders)
        {
            foreach (var file in FileNames(name))
            {
                yield return Path.Combine(candidateFolder, file);
            }
        }
    }

    private static IEnumerable<string> FileNames(string name)
    {
        yield return name;
        if (OperatingSystem.IsWindows())
        {
            yield return name + ".dll";
            yield break;
        }

        var library = name.StartsWith("lib", StringComparison.Ordinal) ? name : "lib" + name;
        var extension = OperatingSystem.IsMacOS() ? ".dylib" : ".so";
        yield return name + extension;
        yield return library + extension;
    }

    // linux-x64, win-x64 and the like, what a package's runtimes folders are named after
    private static string GenericRid()
    {
        var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        return $"{os}-{architecture}";
    }
}
