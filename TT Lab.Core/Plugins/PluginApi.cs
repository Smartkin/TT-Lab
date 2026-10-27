namespace TT_Lab.Plugins;

/// <summary>
/// The plugin API this TT Lab offers: a plugin's core part loads while the API it was built against (its <c>plugin.json</c>'s
/// <c>PluginApi</c>, which the SDK writes) is from <see cref="OldestCore"/> to <see cref="Version"/>, its editor part from
/// <see cref="OldestEditor"/> to <see cref="Version"/>. An editor part out of range leaves its core part loaded
/// </summary>
/// <remarks>
/// Every release that changes the public surface moves <see cref="Version"/> up by one. What breaks the plugins built before (a public
/// member removed or changed, an abstract member added to a type plugins derive from or to one it inherits from, one only TT Lab sees too,
/// a member without a body added to an interface) moves both oldest ones to the new version when it's TT Lab.Core's or TwinTech's,
/// <see cref="OldestEditor"/> alone when it's TT Lab's; an update of Avalonia, Dock, ReactiveUI or Caliburn that isn't binary compatible
/// moves <see cref="Version"/> and <see cref="OldestEditor"/> though no line of the surface changes. TT Lab's tests check the numbers
/// against the last release's surface, each at least what the changes demand. Assembly versions stay 2.0.0.0 in every 2.x release: the
/// plugin API decides what loads, never a binding.
/// </remarks>
public static class PluginApi
{
    /// <summary>
    /// The plugin API this TT Lab has, what plugins built against it are built for
    /// </summary>
    public const int Version = 1;

    /// <summary>
    /// The oldest plugin API whose core parts this TT Lab loads
    /// </summary>
    public const int OldestCore = 1;

    /// <summary>
    /// The oldest plugin API whose editor parts this TT Lab loads
    /// </summary>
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
