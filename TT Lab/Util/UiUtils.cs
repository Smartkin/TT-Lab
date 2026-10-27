using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Splat;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Util;

internal static class UiUtils
{
    private static Bitmap? _boatguy;
    private static readonly Dictionary<string, Bitmap> LabIconStorage = new();

    public static Bitmap GetBoatGuy()
    {
        _boatguy ??= LabResources.LoadBitmap(MiscUtils.BoatGuyPath);
        return _boatguy;
    }

    public static Bitmap GetLabIcon(string iconName)
    {
        lock (LabIconStorage)
        {
            if (LabIconStorage.TryGetValue(iconName, out Bitmap? value))
            {
                return value;
            }

            LabIconStorage.Add(iconName, LabResources.LoadBitmap($"Media/LabIcons/{iconName}.png"));

            return LabIconStorage[iconName];
        }
    }

    public static Bitmap CloneBitmap(this Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms);
        ms.Position = 0;

        return new Bitmap(ms);
    }

    public static async Task<string> GetFileFromDialogueAsync(string title, string filterName, IReadOnlyList<string> filters, string initialDirectory = "")
    {
        Window? owner = null;
        if (Application.Current!.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            owner = desktop.MainWindow;
        }

        if (owner == null)
        {
            return string.Empty;
        }

        var storageProvider = owner.StorageProvider;
        IStorageFolder? startingLocation;
        if (string.IsNullOrEmpty(initialDirectory))
        {
            startingLocation =
                await storageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Documents);
        }
        else
        {
            startingLocation =
                await storageProvider.TryGetFolderFromPathAsync(initialDirectory);
        }
        var pickerOptions = new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(filterName) { Patterns = filters }],
            Title = title,
            SuggestedStartLocation = startingLocation
        };

        var files = await storageProvider.OpenFilePickerAsync(pickerOptions);
        if (files.Count > 0)
        {
            return files[0].TryGetLocalPath() ?? string.Empty;
        }

        return string.Empty;
    }

    public static async Task<string> GetSaveFileFromDialogueAsync(string title, string filterName, IReadOnlyList<string> filters, string suggestedFileName, string defaultExtension,
        string? startFolder = null)
    {
        if (Application.Current!.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
        {
            return string.Empty;
        }

        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = defaultExtension,
            FileTypeChoices = [new FilePickerFileType(filterName) { Patterns = filters }],
            ShowOverwritePrompt = true,
            SuggestedStartLocation = startFolder != null && Directory.Exists(startFolder) ? await owner.StorageProvider.TryGetFolderFromPathAsync(startFolder) : null
        });

        return file?.TryGetLocalPath() ?? string.Empty;
    }

    public static Window GetMainWindow()
    {
        return (Window)((ShellViewModel)Locator.Current.GetService<ILabManager>()!).GetView();
    }
}
