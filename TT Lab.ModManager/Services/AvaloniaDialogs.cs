using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.ModManager.Views;
using TT_Lab.Mods;

namespace TT_Lab.ModManager.Services;

// The dialogues of a window: its storage provider's pickers and windows of the ModManager's own
internal sealed class AvaloniaDialogs(Window owner) : IDialogs
{
    private static readonly FilePickerFileType DiscImages = new("Disc images") { Patterns = ["*.iso", "*.ISO"] };
    private static readonly FilePickerFileType Mods = new("TT Lab mods") { Patterns = ["*.ttmod", "*.TTMOD"] };
    private static readonly FilePickerFileType Programs = new("Programs") { Patterns = ["*.exe"] };

    public async Task<string?> PickDiscImageAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "The game's disc image", AllowMultiple = false, FileTypeFilter = [DiscImages, FilePickerFileTypes.All]
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFolderAsync(string title, string? start = null)
    {
        var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start))
        {
            options.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(start);
        }

        var folders = await owner.StorageProvider.OpenFolderPickerAsync(options);
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickOutputImageAsync(string? suggested)
    {
        var options = new FilePickerSaveOptions
        {
            Title = "The image to write", DefaultExtension = "iso", FileTypeChoices = [DiscImages], ShowOverwritePrompt = true,
            SuggestedFileName = string.IsNullOrEmpty(suggested) ? "Crash Twinsanity (modded).iso" : Path.GetFileName(suggested)
        };
        var folder = string.IsNullOrEmpty(suggested) ? null : Path.GetDirectoryName(suggested);
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
        {
            options.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(folder);
        }

        var file = await owner.StorageProvider.SaveFilePickerAsync(options);
        return file?.TryGetLocalPath();
    }

    public async Task<IReadOnlyList<string>> PickModsAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Mods to add", AllowMultiple = true, FileTypeFilter = [Mods] });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
    }

    // Linux's executables have no extension of their own (pcsx2-qt, an AppImage)
    public async Task<string?> PickPcsx2Async()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "PCSX2's executable", AllowMultiple = false, FileTypeFilter = OperatingSystem.IsWindows() ? [Programs, FilePickerFileTypes.All] : [FilePickerFileTypes.All]
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public Task<bool> ConfirmAsync(string title, string message, string yes, string no) => MessageWindow.AskAsync(owner, title, message, yes, no);

    public Task<bool> AskPluginConsentAsync(PluginConsent consent) => PluginConsentWindow.AskAsync(owner, consent);

    public async Task<bool> EditSettingsAsync(SettingsViewModel settings)
    {
        var window = new SettingsWindow { DataContext = settings };
        return await window.ShowDialog<bool>(owner);
    }

    public void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.WriteLine($"{folder} couldn't be opened: {exception.Message}", Log.LogType.Warning);
        }
    }
}
