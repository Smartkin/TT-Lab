using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Project.Links;

namespace TT_Lab.Plugins;

// What the project's files TT Lab keeps of what it worked out were made with of the plugins: the link index's file is made again whole once a
// plugin owning one of its extractors is another version or build
internal static class PluginFingerprints
{
    // Every plugin owning a link extractor: its ID, its version and the module version IDs of its extractors' assemblies
    public static string OfExtractors()
    {
        var plugins = new Dictionary<string, (string Version, SortedSet<string> Modules)>(StringComparer.Ordinal);
        foreach (var (kind, extractor) in LinkExtractors.All)
        {
            if (ExtensionLedger.OwnerOfKey(nameof(LinkExtractors), kind) is not { } owner)
            {
                continue;
            }

            if (!plugins.TryGetValue(owner.Id, out var plugin))
            {
                plugin = (owner.Version, new SortedSet<string>(StringComparer.Ordinal));
                plugins[owner.Id] = plugin;
            }

            plugin.Modules.Add(extractor.GetType().Assembly.ManifestModule.ModuleVersionId.ToString("N"));
        }

        return Of(plugins.Select(plugin => (plugin.Key, plugin.Value.Version, string.Join("+", plugin.Value.Modules))));
    }

    // The plugins by their IDs, each as id@version@modules
    internal static string Of(IEnumerable<(string Id, string Version, string Modules)> plugins)
    {
        return string.Join(";", plugins.OrderBy(plugin => plugin.Id, StringComparer.Ordinal).Select(plugin => $"{plugin.Id}@{plugin.Version}@{plugin.Modules}"));
    }
}
