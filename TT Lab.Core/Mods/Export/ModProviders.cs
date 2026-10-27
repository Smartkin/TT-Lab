using TT_Lab.Tools.Engine.Mods;

namespace TT_Lab.Mods.Export;

// What the plugins and the engine give exporting and installing mods: none until the plugins' catalog and the engine's changes give theirs,
// in a static constructor of this class, so the core sets them before anything reads them
internal static class ModProviders
{
    static ModProviders()
    {
        EngineChanges = new EngineExport();
        PluginParts = new Plugins.PluginParts();
    }

    public static IModPluginParts? PluginParts { get; internal set; }

    public static IEngineChanges? EngineChanges { get; internal set; }
}
