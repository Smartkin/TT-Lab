using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;

namespace TT_Lab.Plugins;

// The loaded plugins a project needs: the ones of its assets' types. What the project file records and the plugins marked or its mods need
// come with them once projects record their plugins (P4)
internal static class PluginNeeds
{
    public static IReadOnlyList<PluginEntry> Of(AssetManager assets)
    {
        return assets.GetAssets().Select(asset => asset.GetType()).Distinct().Select(PluginLoader.OwnerOf).OfType<PluginEntry>().Distinct()
            .OrderBy(entry => entry.Id, StringComparer.Ordinal).ToList();
    }

    // What the build cache's files were built with of the plugins: each needed plugin's ID, version and core part's module version ID
    public static string Fingerprint(IEnumerable<PluginEntry> plugins)
    {
        return string.Join(";", plugins.Select(entry => $"{entry.Id}@{entry.Manifest?.Version}@{entry.CoreAssembly?.ManifestModule.ModuleVersionId:N}"));
    }
}
