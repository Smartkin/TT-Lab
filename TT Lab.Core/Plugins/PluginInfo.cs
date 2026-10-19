namespace TT_Lab.Plugins;

// Where a plugin comes from: the user's plugins folder, a development folder TT_LAB_PLUGIN_DEV names, or a mod a project depends on
public enum PluginSource
{
    Installed,
    Development,
    Mod,
}

// A plugin as its manifest names it and where it's loaded from. What a plugin registers is owned by it (ExtensionLedger)
public sealed record PluginInfo(string Id, string Name, string Version, int PluginApi, string Folder, PluginSource Source)
{
    public override string ToString() => $"{Name} ({Id} {Version})";
}
