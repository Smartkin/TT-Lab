using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Controls;

/// <summary>
/// Asks for the folders of the game's files a project without the game's packages is unpacked from: the versions its packages need, at
/// least one when they need none, each of the release the project was made from. The folders by version, none when cancelled
/// </summary>
internal partial class RetailDiscsDialogue : Window
{
    private readonly RetailDiscsRequest? _request;
    private readonly Dictionary<GamePlatform, (TextBox Folder, TextBlock Status, RetailAssets.Version Version)> _rows = new();
    private Button? _unpack;
    private IReadOnlyDictionary<GamePlatform, string>? _answer;

    public RetailDiscsDialogue()
    {
        InitializeComponent();
    }

    internal RetailDiscsDialogue(RetailDiscsRequest request) : this()
    {
        _request = request;
        var missing = request.Check.Versions.Where(version => version.Missing).ToList();
        var noneRequired = missing.All(version => !version.Required);
        var releases = missing.Where(version => version.Release != null).Select(version => version.Release!.Name).ToList();
        Message.Text = $"{request.Check.ProjectName} has its own packages but not the game's, which a shared project can't have. TT Lab unpacks them from the game's files "
                       + "the way creating a project does, copying the files into the project's disc folder. "
                       + (noneRequired
                           ? "Its packages don't use the game's assets, unpack at least one version of the game."
                           : $"Its packages use the {string.Join(" and ", missing.Where(version => version.Required).Select(version => RetailAssets.Describe(version.Platform)))} version's assets.")
                       + (releases.Count > 0 ? $" It was made from {string.Join(" and ", releases)}, the game's files have to be {(releases.Count > 1 ? "those releases'" : "that release's")}." : "");
        foreach (var version in missing)
        {
            AddRow(version, request.Found.GetValueOrDefault(version.Platform));
        }

        _unpack = AddButton("Unpack", true, false, Answer);
        AddButton("Cancel", false, true, Close);
        Check();
    }

    internal static async Task<IReadOnlyDictionary<GamePlatform, string>?> Ask(RetailDiscsRequest request)
    {
        var dialogue = new RetailDiscsDialogue(request);
        await dialogue.ShowDialog(UiUtils.GetMainWindow());
        return dialogue._answer;
    }

    private void AddRow(RetailAssets.Version version, string? found)
    {
        var name = RetailAssets.Describe(version.Platform);
        var release = version.Release == null ? "" : $" of {version.Release.Name} ({version.Release.Executable}), the release the project was made from";
        var title = new TextBlock
        {
            Text = $"{name} game files ({(version.Required ? "needed" : "optional")}): the folder with the {(version.Platform == GamePlatform.Xbox ? "disc's default.xbe" : "disc's SYSTEM.CNF")}{release}",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        };
        var folder = new TextBox { Text = found ?? string.Empty, MinWidth = 420 };
        var browse = new Button { Content = "Browse...", Margin = new Avalonia.Thickness(6, 0, 0, 0), Padding = new Avalonia.Thickness(8, 3) };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Avalonia.Media.Brushes.Gray };
        folder.TextChanged += (_, _) => Check();
        browse.Click += async (_, _) =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = $"{name} game files" });
            if (picked.Count > 0)
            {
                folder.Text = picked[0].Path.LocalPath;
            }
        };
        var line = new DockPanel();
        DockPanel.SetDock(browse, Avalonia.Controls.Dock.Right);
        line.Children.Add(browse);
        line.Children.Add(folder);
        var row = new StackPanel { Spacing = 3 };
        row.Children.Add(title);
        row.Children.Add(line);
        row.Children.Add(status);
        Versions.Children.Add(row);
        _rows[version.Platform] = (folder, status, version);
    }

    // Why the row's folder won't do, none when it will. Looked at again every time: the folder's files may have changed meanwhile, and the
    // release is told by the executable alone
    private static string? WhyNot(GamePlatform platform, string? folder, RetailAssets.Version version) => RetailAssets.WhyNotDisc(platform, folder, version.Release);

    // The folders given that have the game's files of the project's releases, and whether they do: every needed version, at least one when
    // none is needed
    private Dictionary<GamePlatform, string> Folders()
    {
        return _rows.Where(row => WhyNot(row.Key, row.Value.Folder.Text, row.Value.Version) == null).ToDictionary(row => row.Key, row => row.Value.Folder.Text!);
    }

    private void Check()
    {
        foreach (var (platform, (folder, status, version)) in _rows)
        {
            status.Text = string.IsNullOrWhiteSpace(folder.Text) ? "Not unpacked."
                : WhyNot(platform, folder.Text, version) is { } why ? why
                : version.Release != null ? $"The game's files of {version.Release.Name} are there."
                : "The game's files are there.";
        }

        var folders = Folders();
        var suffice = _request != null && RetailAssets.Suffice(_request.Check, folders)
                                       && _rows.All(row => string.IsNullOrWhiteSpace(row.Value.Folder.Text) || folders.ContainsKey(row.Key));
        Problem.Text = suffice ? string.Empty : "Give the folders of the game's files needed, the ones given have to have the game's files of the releases asked for.";
        if (_unpack != null)
        {
            _unpack.IsEnabled = suffice;
        }
    }

    private void Answer()
    {
        var folders = Folders();
        if (_request == null || !RetailAssets.Suffice(_request.Check, folders))
        {
            return;
        }

        _answer = folders;
        Close();
    }

    private Button AddButton(string text, bool isDefault, bool isCancel, Action click)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 90,
            Margin = new Avalonia.Thickness(5),
            Padding = new Avalonia.Thickness(8, 3),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            IsDefault = isDefault,
            IsCancel = isCancel,
        };
        button.Click += (_, _) => click();
        Answers.Children.Add(button);
        return button;
    }
}
