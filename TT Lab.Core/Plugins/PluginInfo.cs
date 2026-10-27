namespace TT_Lab.Plugins;

/// <summary>
/// Where a plugin is loaded from
/// </summary>
public enum PluginSource
{
    /// <summary>
    /// The user's plugins folder, where Tools > Plugins... installs plugins
    /// </summary>
    Installed,
    /// <summary>
    /// A development folder <c>TT_LAB_PLUGIN_DEV</c> names, which wins over an installed copy of the plugin
    /// </summary>
    Development,
    /// <summary>
    /// A mod a project depends on carries its core part, loaded after the user allowed it
    /// </summary>
    Mod,
}

/// <summary>
/// A plugin as its manifest names it and where it's loaded from. What a plugin registers is its own: TT Lab knows it by the plugin whose
/// load context holds the type or function registered, and takes it back with the plugin
/// </summary>
/// <param name="Id">The plugin's ID, its author's name and its own with a dot between them (<c>smartkin.notes</c>)</param>
/// <param name="Name">Its name in the Plugins window</param>
/// <param name="Version">Its version, semver</param>
/// <param name="PluginApi">The plugin API it was built against</param>
/// <param name="Folder">The folder it's loaded from, its <c>plugin.json</c>'s</param>
/// <param name="Source">Where it's loaded from</param>
public sealed record PluginInfo(string Id, string Name, string Version, int PluginApi, string Folder, PluginSource Source)
{
    /// <summary>
    /// The plugin as messages name it, <c>Notes (smartkin.notes 1.0.0)</c>
    /// </summary>
    public override string ToString() => $"{Name} ({Id} {Version})";
}
