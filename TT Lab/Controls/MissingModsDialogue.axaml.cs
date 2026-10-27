using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TT_Lab.Hosting;
using TT_Lab.Util;
using TT_Lab.ViewModels.Mods;

namespace TT_Lab.Controls;

/// <summary>
/// Asks for the packages of the mods a shared project lacks: one per mod, checked to be its; another version than the project lists is
/// confirmed as an update. The packages given, none when cancelled
/// </summary>
internal partial class MissingModsDialogue : Window
{
    private static readonly FilePickerFileType ModPackages = new("TT Lab mods") { Patterns = ["*.ttmod", "*.TTMOD"] };

    private IReadOnlyList<string>? _answer;

    public MissingModsDialogue()
    {
        InitializeComponent();
    }

    internal MissingModsDialogue(MissingModsViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    // What's asked before other versions than the project lists are taken, tests answer it
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> AskToUpdate { get; set; } = ChoiceDialogue.Ask;

    internal static async Task<IReadOnlyList<string>?> Ask(MissingModsRequest request)
    {
        var dialogue = new MissingModsDialogue(new MissingModsViewModel(request));
        await dialogue.ShowDialog(UiUtils.GetMainWindow());
        return dialogue._answer;
    }

    // The packages once the updates among them are confirmed, none when they aren't
    internal static async Task<IReadOnlyList<string>?> ConfirmAsync(MissingModsViewModel viewModel)
    {
        var updates = viewModel.Updates;
        if (updates.Count > 0)
        {
            var listed = string.Join("\n", updates.Select(row => $"• {row.Package!.Manifest.Name}: {row.Package.Manifest.Version} in place of {row.Mod.Version}"));
            var question = $"These are other versions than {viewModel.Request.ProjectName} lists, its file lists them from now on:\n{listed}\n\n" +
                           "TT Lab checks that the other mods take them before it extracts anything.";
            if (await AskToUpdate("Update the project's mods", question, ["Use Them"]) != 0)
            {
                return null;
            }
        }

        return viewModel.Answer();
    }

    private async void Use_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MissingModsViewModel viewModel || await ConfirmAsync(viewModel) is not { } answer)
        {
            return;
        }

        _answer = answer;
        Close();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close();

    private async void Browse_OnClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not MissingModRow row)
        {
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = $"The package of {row.Title}", AllowMultiple = false, FileTypeFilter = [ModPackages] });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            row.Path = path;
        }
    }
}
