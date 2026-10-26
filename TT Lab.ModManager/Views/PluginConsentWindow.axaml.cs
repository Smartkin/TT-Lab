using System.Threading.Tasks;
using Avalonia.Controls;
using TT_Lab.Mods;

namespace TT_Lab.ModManager.Views;

// Whether the core part of a plugin the mods carry may run: the plugin, the mods carrying it and the SHA-256 of its part, which an answer
// allowing it is remembered for. Closing it doesn't allow it, the mods carrying it are turned off
internal partial class PluginConsentWindow : Window
{
    public PluginConsentWindow()
    {
        InitializeComponent();
        Allow.Click += (_, _) => Close(true);
        DontAllow.Click += (_, _) => Close(false);
    }

    internal PluginConsentWindow(PluginConsent consent) : this()
    {
        Message.Text = MessageOf(consent);
        Hash.Text = $"Its core part's SHA-256: {consent.CorePartSha256}";
    }

    internal static string MessageOf(PluginConsent consent)
    {
        var mods = consent.CarriedBy.Count == 0 ? "A mod" : string.Join(" and ", consent.CarriedBy);
        return $"{mods} {(consent.CarriedBy.Count > 1 ? "carry" : "carries")} the plugin {consent.Id} {consent.Version}, which runs code on this computer when the mods are " +
               "installed. Allow it only if you trust who made the mods.\n\nAllowed, it isn't asked about again for this part. Not allowed, the mods carrying it are " +
               "turned off: Build Image makes the image without them.";
    }

    public static async Task<bool> AskAsync(Window owner, PluginConsent consent)
    {
        return await new PluginConsentWindow(consent).ShowDialog<bool>(owner);
    }
}
