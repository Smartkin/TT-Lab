using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace TT_Lab.Converter.Services;

// The dialogues of a window: its storage provider's pickers
internal sealed class AvaloniaDialogs(Window owner) : IDialogs
{
    private static readonly FilePickerFileType DiscImages = new("Disc images") { Patterns = ["*.iso", "*.ISO"] };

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

    public void OpenFolder(string folder)
    {
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }
}
