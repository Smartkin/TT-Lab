using System.Collections.Generic;
using System.Linq;
using TT_Lab.Mods.Install;
using TT_Lab.Plugins;

namespace TT_Lab.Pc.Mods;

// What the PC port takes nothing of in an install's mods, a line each for the player: engine changes (every mod's of a chain, though the last one's include the
// others'), what plugins do to the PS2 game's files (the ones whose steps a build runs), the assets only a plugin knows and what Blender made in a model that
// TT Lab hasn't read
internal static class LeftOut
{
    public static IReadOnlyList<string> Of(InstallPlan plan, IEnumerable<PluginInfo> buildPlugins, IEnumerable<(string Mod, string Type, PluginInfo? Plugin)> assets,
        IEnumerable<(string Mod, string Model)> untaken)
    {
        var lines = plan.Engine.Chain.Select(mod => $"{mod.Name}'s engine changes: the PC port has its own code").ToList();
        foreach (var plugin in buildPlugins)
        {
            var mods = (plan.Plugins.FirstOrDefault(planned => planned.Id == plugin.Id)?.CarriedBy ?? []).Select(id => plan.Find(id)?.Manifest.Name ?? id).ToList();
            lines.Add($"What the plugin {plugin.Id} {plugin.Version} that {string.Join(" and ", mods)} {(mods.Count > 1 ? "carry" : "carries")} does to the PS2 game's files: " +
                      "the PC port has files of its own");
        }

        lines.AddRange(assets.Distinct().Select(asset => $"{asset.Mod}'s {asset.Type} assets: the PC port doesn't know them" +
                                                        (asset.Plugin == null ? string.Empty : $", only the plugin {asset.Plugin.Id} {asset.Plugin.Version} does")));
        lines.AddRange(untaken.Distinct().Select(model => $"What Blender made of {model.Mod}'s {model.Model}: its project wasn't opened in TT Lab since"));
        return lines;
    }
}
