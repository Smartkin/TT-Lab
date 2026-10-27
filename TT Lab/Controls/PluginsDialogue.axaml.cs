using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using TT_Lab.Util;
using TT_Lab.ViewModels.Plugins;

namespace TT_Lab.Controls;

// Tools > Plugins...: the plugins TT Lab loaded or didn't and why, what each adds, installing, enabling, disabling and uninstalling them
internal partial class PluginsDialogue : Window
{
    public PluginsDialogue()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not PluginsViewModel viewModel)
            {
                return;
            }

            viewModel.CloseRequested += Close;
            viewModel.PickFile = PickZipAsync;
            viewModel.PickFolder = PickFolderAsync;
        };
    }

    internal static Task Show(PluginsViewModel viewModel)
    {
        return new PluginsDialogue { DataContext = viewModel }.ShowDialog(UiUtils.GetMainWindow());
    }

    private async Task<string?> PickZipAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Install a plugin", AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("Plugin zips") { Patterns = ["*.zip"] }]
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Install a plugin's folder", AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
