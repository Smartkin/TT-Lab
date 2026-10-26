using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using TT_Lab.Util;
using TT_Lab.ViewModels.Mods;

namespace TT_Lab.Controls;

// Project > Mods...: the project's mods, adding, updating, removing and ordering them, and the Conflicts tab, which looks for what the mods
// do to each other the first time it's shown
internal partial class ProjectModsDialogue : Window
{
    private static readonly FilePickerFileType ModPackages = new("TT Lab mods") { Patterns = ["*.ttmod", "*.TTMOD"] };

    private bool _lookedForConflicts;

    public ProjectModsDialogue()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not ProjectModsViewModel viewModel)
            {
                return;
            }

            viewModel.CloseRequested += Close;
            viewModel.PickPackages = PickPackagesAsync;
            viewModel.PickPackage = PickPackageAsync;
        };
        Tabs.SelectionChanged += (_, _) =>
        {
            if (Tabs.SelectedItem == ConflictsTab && !_lookedForConflicts && DataContext is ProjectModsViewModel viewModel)
            {
                _lookedForConflicts = true;
                viewModel.FindConflictsCommand.Execute().Subscribe();
            }
        };
    }

    internal static Task Show(ProjectModsViewModel viewModel)
    {
        return new ProjectModsDialogue { DataContext = viewModel }.ShowDialog(UiUtils.GetMainWindow());
    }

    private async Task<IReadOnlyList<string>> PickPackagesAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Mods to add", AllowMultiple = true, FileTypeFilter = [ModPackages] });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToList();
    }

    private async Task<string?> PickPackageAsync(string mod)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = $"Another version of {mod}", AllowMultiple = false, FileTypeFilter = [ModPackages] });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
