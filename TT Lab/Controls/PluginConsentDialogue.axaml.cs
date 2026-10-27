using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TT_Lab.Mods;
using TT_Lab.Util;

namespace TT_Lab.Controls;

/// <summary>
/// Asks whether the core part of a plugin mods carry may run on this computer: the plugin, the mods carrying it and the SHA-256 of its part,
/// which an answer allowing it is remembered for. Closing it doesn't allow it
/// </summary>
internal partial class PluginConsentDialogue : Window
{
    private bool _allowed;

    public PluginConsentDialogue()
    {
        InitializeComponent();
    }

    internal PluginConsentDialogue(PluginConsent consent) : this()
    {
        Message.Text = MessageOf(consent);
        Hash.Text = $"Its core part's SHA-256: {consent.CorePartSha256}";
    }

    internal static string MessageOf(PluginConsent consent)
    {
        var mods = consent.CarriedBy.Count == 0 ? "A mod" : string.Join(" and ", consent.CarriedBy);
        return $"{mods} {(consent.CarriedBy.Count > 1 ? "carry" : "carries")} the plugin {consent.Id} {consent.Version}, whose core part runs code on this computer with TT Lab's " +
               "rights. Allow it only if you trust who made the mod.\n\nAllowed, it isn't asked about again for this part. Not allowed, nothing of it runs: the project " +
               "doesn't open with it, the mod isn't added.";
    }

    public static Task<bool> Ask(PluginConsent consent) => Ask(consent, UiUtils.GetMainWindow());

    internal static async Task<bool> Ask(PluginConsent consent, Window owner)
    {
        var dialogue = new PluginConsentDialogue(consent);
        await dialogue.ShowDialog(owner);
        return dialogue._allowed;
    }

    private void Allow_OnClick(object? sender, RoutedEventArgs e)
    {
        _allowed = true;
        Close();
    }

    private void DontAllow_OnClick(object? sender, RoutedEventArgs e) => Close();
}
