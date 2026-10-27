using System.Collections.Generic;
using System.Threading.Tasks;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.Mods;

namespace TT_Lab.ModManager.Services;

// What the ModManager asks the player, the window's dialogues (AvaloniaDialogs); tests answer them themselves
internal interface IDialogs
{
    // A disc image's file, none when cancelled
    Task<string?> PickDiscImageAsync();

    // A folder, none when cancelled
    Task<string?> PickFolderAsync(string title, string? start = null);

    // The image to write, none when cancelled
    Task<string?> PickOutputImageAsync(string? suggested);

    // Mod packages (.ttmod) to add to the library
    Task<IReadOnlyList<string>> PickModsAsync();

    // PCSX2's executable, none when cancelled
    Task<string?> PickPcsx2Async();

    Task<bool> ConfirmAsync(string title, string message, string yes, string no);

    // Whether the core part of a plugin the mods carry may run on the player's computer: true allows it
    Task<bool> AskPluginConsentAsync(PluginConsent consent);

    // The settings edited, whether they were taken
    Task<bool> EditSettingsAsync(SettingsViewModel settings);

    void OpenFolder(string folder);
}
