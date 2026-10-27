namespace TT_Lab.Plugins;

// The plugin API this TT Lab offers: a plugin's core part loads while the API it was built against is from OldestCore to Version, its editor
// part from OldestEditor to Version. A changed or removed public member of the core or TwinTech moves Version up and both oldest ones to it,
// one of TT Lab's alone moves Version and OldestEditor
public static class PluginApi
{
    public const int Version = 1;
    public const int OldestCore = 1;
    public const int OldestEditor = 1;

    internal static bool LoadsCore(int pluginApi) => pluginApi is >= OldestCore and <= Version;

    internal static bool LoadsEditor(int pluginApi) => pluginApi is >= OldestEditor and <= Version;
}

// The API a TT Lab loads plugins of: PluginApi's, which tests stand other ranges in for (an old core part, an old editor part)
internal readonly record struct PluginApiRange(int Version, int OldestCore, int OldestEditor)
{
    public static PluginApiRange Current => new(PluginApi.Version, PluginApi.OldestCore, PluginApi.OldestEditor);

    public bool LoadsCore(int pluginApi) => pluginApi >= OldestCore && pluginApi <= Version;

    public bool LoadsEditor(int pluginApi) => pluginApi >= OldestEditor && pluginApi <= Version;

    // Why a part built against the API isn't loaded, none when it is
    public string? WhyNotCore(int pluginApi) => pluginApi > Version ? Newer(pluginApi)
        : pluginApi < OldestCore ? $"its core part was built for plugin API {pluginApi}, older than this TT Lab loads ({OldestCore} to {Version}): update the plugin" : null;

    public string? WhyNotEditor(int pluginApi, bool hasCore) => pluginApi > Version ? Newer(pluginApi)
        : pluginApi < OldestEditor
            ? $"its editor part was built for plugin API {pluginApi}, older than this TT Lab loads ({OldestEditor} to {Version}): update the plugin" +
              (hasCore ? ", its core part is loaded" : string.Empty)
            : null;

    private string Newer(int pluginApi) => $"it was built for plugin API {pluginApi} and this TT Lab has {Version}: update TT Lab";
}
