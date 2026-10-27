using TT_Lab.Mods;
using TT_Lab.Plugins;

namespace TT_Lab.Tests.Support;

// Plugins mods carry, as the tests make them: a plugin's folder (a staged test plugin) put into a mod the way an export writes its core part
// (plugins/<id>/ of the core part's plugin.json and core/), the plugin in the mod's manifest with the part's SHA-256
public static class CarriedPlugins
{
    // The plugin's core part as the mod's entries and the plugin in its manifest's, given back
    internal static ModPlugin Carry(TestMod mod, string pluginFolder)
    {
        var plugin = PartOf(pluginFolder, out var entries);
        foreach (var (entry, content) in entries)
        {
            mod.Entries[entry] = content;
        }

        mod.Plugins = [..mod.Plugins, plugin];
        return plugin;
    }

    // The plugin a mod carries of the folder's core part, and the part's entries in a mod's package
    internal static ModPlugin PartOf(string pluginFolder, out IReadOnlyList<(string Entry, byte[] Content)> entries)
    {
        var manifest = PluginManifest.Read(pluginFolder);
        var folder = ModPlugin.FolderOf(manifest.Id);
        var parts = new List<(string, byte[])> { ($"{folder}/{PluginManifest.FileName}", manifest.CorePartBytes()) };
        var core = Path.Combine(pluginFolder, PluginManifest.CoreFolder);
        foreach (var file in Directory.EnumerateFiles(core, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            parts.Add(($"{folder}/{PluginManifest.CoreFolder}/{Path.GetRelativePath(core, file).Replace('\\', '/')}", File.ReadAllBytes(file)));
        }

        entries = parts;
        return new ModPlugin(manifest.Id, manifest.Version, manifest.PluginApi, folder, PluginPackage.CorePartSha256Of(pluginFolder, manifest));
    }
}
