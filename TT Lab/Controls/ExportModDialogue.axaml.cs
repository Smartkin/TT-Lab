using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using TT_Lab.Mods;
using TT_Lab.Util;
using TT_Lab.ViewModels.Mods;

namespace TT_Lab.Controls;

// Build > Export Mod...: what the project exports itself as and the checks of it; Export closes it with the plan to write
internal partial class ExportModDialogue : Window
{
    private static readonly FilePickerFileType Pictures = new("Pictures") { Patterns = ["*.png", "*.PNG", "*.jpg", "*.JPG", "*.jpeg", "*.JPEG"] };
    private static readonly FilePickerFileType ModPackages = new("TT Lab mods") { Patterns = ["*" + ModPackage.Extension] };

    public ExportModDialogue()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not ExportModViewModel viewModel)
            {
                return;
            }

            viewModel.CloseRequested += Close;
            viewModel.PickPicture = PickPictureAsync;
            viewModel.PickOutput = PickOutputAsync;
        };
        Closed += (_, _) => (DataContext as ExportModViewModel)?.Closed();
    }

    internal static Task Show(ExportModViewModel viewModel)
    {
        return new ExportModDialogue { DataContext = viewModel }.ShowDialog(UiUtils.GetMainWindow());
    }

    private async Task<string?> PickPictureAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "The mod's preview", AllowMultiple = false, FileTypeFilter = [Pictures] });
        return files.Select(file => file.TryGetLocalPath()).FirstOrDefault(path => path != null);
    }

    private async Task<string?> PickOutputAsync(string suggested)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Where the mod package goes",
            SuggestedFileName = suggested,
            DefaultExtension = ModPackage.Extension.TrimStart('.'),
            FileTypeChoices = [ModPackages],
            ShowOverwritePrompt = true
        });
        return file?.TryGetLocalPath();
    }
}
