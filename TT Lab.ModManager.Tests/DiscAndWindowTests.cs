using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.Discs;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.ModManager.Views;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Pcsx2;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.ModManager.Tests;

// The disc bar reads the release of an image or a folder and works its game files' fingerprint out once, remembering it; the main window
// shows the library
[Collection(ModManagerCollection.Name)]
public sealed class DiscAndWindowTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private readonly LibraryTests.Dialogs _dialogs = new();
    private MainViewModel? _main;

    public void Dispose()
    {
        _main?.Dispose();
        _environment.Dispose();
    }

    private static readonly (string Path, byte[] Content)[] PalFiles =
    [
        ("SYSTEM.CNF", TinyIso.SystemCnf(GameRelease.Pal.Executable, GameRelease.Pal.Version)),
        (GameRelease.Pal.Executable, TinyIso.BalancedExecutable(GameRelease.Pal.Crc)),
        ("Crash6/Crash.BH", [1, 2, 3, 4]),
        ("Crash6/Crash.BD", Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray())
    ];

    private string PalImage()
    {
        var image = Path.Combine(_environment.Root, "Crash Twinsanity.iso");
        File.WriteAllBytes(image, TinyIso.Make(PalFiles).Bytes);
        return image;
    }

    [AvaloniaFact]
    public async Task ADiscsReleaseAndFingerprintAreWorkedOutOnce()
    {
        var image = PalImage();
        _main = new MainViewModel(_dialogs);
        Assert.Equal("Choose the game's PS2 disc: its image or the folder of its files.", _main.Disc.Status);

        _dialogs.DiscImage = image;
        await _main.Disc.PickImage.ExecuteAsync();

        Assert.Equal("PS2 PAL 1.01 (SLES_525.68), checked", _main.Disc.Status);
        Assert.False(_main.Disc.IsChecking);
        using (var disc = DiscSource.Open(image))
        {
            Assert.Equal(DiscFingerprint.Compute(disc, GamePlatform.PS2), _main.Model.Disc!.Fingerprint);
        }

        Assert.Equal(DiscRelease.Ps2Pal101, _main.Model.Disc.Release.Id);
        Assert.Equal(image, ModManagerSettings.Map(ModManagerSettings.DiscInputs)["PS2"]);
        var remembered = Assert.Single(ModManagerSettings.Map(ModManagerSettings.Fingerprints));
        Assert.Equal(DiscViewModel.StampOf(image), remembered.Key);

        // Opened again it reads the release and takes the fingerprint remembered
        _main.Dispose();
        _main = new MainViewModel(_dialogs);
        for (var waited = 0; waited < 10000 && _main.Model.Disc?.Fingerprint == null; waited += 20)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(remembered.Value, _main.Model.Disc!.Fingerprint);
        Assert.Single(ModManagerSettings.Map(ModManagerSettings.Fingerprints));
    }

    [AvaloniaFact]
    public async Task WhatIsntTheGamesDiscIsSaidSo()
    {
        var notADisc = Path.Combine(_environment.Root, "notes.iso");
        File.WriteAllText(notADisc, "not an image");
        _main = new MainViewModel(_dialogs);

        await _main.Disc.UseAsync(notADisc);

        Assert.Contains("isn't a disc image TT Lab reads", _main.Disc.Status);
        Assert.Null(_main.Model.Disc);
        // A folder of the game's files is a disc too
        var folder = Path.Combine(_environment.Root, "disc");
        foreach (var (path, content) in PalFiles)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
            File.WriteAllBytes(Path.Combine(folder, path), content);
        }

        await _main.Disc.UseAsync(folder);
        Assert.Equal("PS2 PAL 1.01 (SLES_525.68), checked", _main.Disc.Status);
        Assert.StartsWith("folder|", DiscViewModel.StampOf(folder));
    }

    [AvaloniaFact]
    public void TheMainWindowShowsTheLibrary()
    {
        _environment.Write(TestEnvironment.Mod("a.one"));
        _main = new MainViewModel(_dialogs);
        var window = new MainWindow { DataContext = _main };

        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("TT Lab ModManager 2.0.0", window.Title);
        var library = window.FindControl<ListBox>("Library")!;
        Assert.Single(library.Items);
        Assert.Equal("Choose the game's disc to install the mods on", window.FindControl<TextBlock>("PlanStatus")!.Text);
        window.Close();
    }

    // The other windows' XAML loads and binds
    [AvaloniaFact]
    public void TheDialoguesShow()
    {
        var settings = new SettingsWindow { DataContext = new SettingsViewModel(_dialogs) };
        settings.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(_environment.Library, settings.FindControl<TextBox>("LibraryFolder")!.Text);
        settings.Close();

        var message = new MessageWindow();
        message.Show();
        message.Close();
    }
}
