using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using TT_Lab.Assets;
using TT_Lab.Discs;
using TT_Lab.ModManager.Services;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.ModManager.Views;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.ModManager.Tests;

// Build Image runs the installer with the plan, the disc and the image of the disc bar, its phases, failures and cancel shown; the Conflicts
// tab tells what the mods touch before and what they do to each other after an install; Play boots a PS2 image once it's there
[Collection(ModManagerCollection.Name)]
public sealed class InstallTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private readonly LibraryTests.Dialogs _dialogs = new();
    private readonly FakeInstaller _installer = new();
    private readonly FakeLauncher _launcher = new();
    private MainViewModel? _main;

    public void Dispose()
    {
        _main?.Dispose();
        _environment.Dispose();
    }

    private static readonly DetectedRelease Pal = new(GamePlatform.PS2, TestEnvironment.Pal.Id, TestEnvironment.Pal.Name, TestEnvironment.Pal.Executable,
        TestEnvironment.Pal.ExecutableSha256);

    private sealed class FakeInstaller : IInstaller
    {
        public List<ModInstallRequest> Requests { get; } = [];

        public Func<ModInstallRequest, IProgress<InstallProgress>, CancellationToken, Task<ModInstallResult>>? Run { get; set; }

        public Task<ModInstallResult> RunAsync(ModInstallRequest request, IProgress<InstallProgress> progress, CancellationToken cancel)
        {
            Requests.Add(request);
            return Run!(request, progress, cancel);
        }
    }

    private sealed class FakeLauncher : IGameLauncher
    {
        public List<string> Played { get; } = [];

        public string? Refusal { get; set; }

        public bool IsFound { get; set; } = true;

        public void Play(string image)
        {
            if (Refusal != null)
            {
                throw new InvalidOperationException(Refusal);
            }

            Played.Add(image);
        }
    }

    private static ModConflictReport NoConflicts => new([], [], []);

    // A mod of the library enabled, the disc given with its files checked, the image to write named
    private MainViewModel Ready()
    {
        _environment.Write(TestEnvironment.Mod("a.one"));
        _main = new MainViewModel(_dialogs, _installer, _launcher);
        _main.Model.Enable("a.one");
        _main.Model.SetDisc(new DiscIdentity(Pal, TestEnvironment.Pal.DiscSha256));
        _main.Disc.Output = Path.Combine(_environment.Root, "Out", "Modded.iso");
        return _main;
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task TheInstallersPhasesAndFailuresReachTheView()
    {
        var main = Ready();
        Assert.Null(main.Install.WhyNotInstall);
        Assert.True(main.Install.Install.CanExecute(null));
        var seen = new List<(string Phase, string Step, bool IsInstalling, bool CanCancel)>();
        _installer.Run = async (request, progress, _) =>
        {
            progress.Report(new InstallProgress(InstallPhase.Release, "Copying the game's files", 0.5));
            await Task.Yield();
            seen.Add((main.Install.Phase, main.Install.Step, main.Install.IsInstalling, main.Install.Cancel.CanExecute(null)));
            progress.Report(new InstallProgress(InstallPhase.Build, "Building the game's files"));
            await Task.Yield();
            seen.Add((main.Install.Phase, main.Install.Step, main.Install.IsInstalling, main.Install.Cancel.CanExecute(null)));
            return new ModInstallResult(request.Output, TestEnvironment.Pal, NoConflicts, TimeSpan.FromSeconds(75));
        };

        await main.Install.Install.ExecuteAsync();
        Pump();

        var request = Assert.Single(_installer.Requests);
        Assert.Same(main.Model.Plan, request.Plan);
        Assert.Equal(main.Disc.Output, request.Output);
        Assert.Equal(ModManagerSettings.DataFolderPath, request.DataFolder);
        Assert.Equal([("Preparing the game's files", "Copying the game's files", true, true), ("Building the game's files", "Building the game's files", true, true)], seen);
        Assert.False(main.Install.IsInstalling);
        Assert.Equal($"Made {main.Disc.Output} in 00:01:15", main.Install.Result);
        Assert.False(main.Install.Failed);
        Assert.True(main.Install.Install.CanExecute(null));

        // Refused: the reason shown
        _installer.Run = (_, _, _) => Task.FromException<ModInstallResult>(new ModInstallException(InstallPhase.Build, "Installing failed while building the game's files: no room"));
        await main.Install.Install.ExecuteAsync();
        Assert.Equal("Installing failed while building the game's files: no room", main.Install.Result);
        Assert.True(main.Install.Failed);

        // Cancelled while it runs
        var started = new TaskCompletionSource();
        _installer.Run = async (_, _, cancel) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException("never");
        };
        var running = main.Install.Install.ExecuteAsync();
        await started.Task;
        Assert.True(main.Install.IsInstalling);
        Assert.False(main.Install.Install.CanExecute(null));
        main.Install.Cancel.Execute(null);
        await running;
        Assert.Equal("Cancelled, the image is as it was", main.Install.Result);
        Assert.False(main.Install.IsInstalling);
    }

    // Build Image says why it's off: the plan's reason, or no image to write
    [AvaloniaFact]
    public void BuildImageSaysWhyItsOff()
    {
        var main = Ready();
        main.Model.SetDisc(null);
        Assert.Equal("Choose the game's disc to install the mods on", main.Install.WhyNotInstall);
        Assert.False(main.Install.Install.CanExecute(null));
        main.Model.SetDisc(new DiscIdentity(Pal, TestEnvironment.Pal.DiscSha256));
        main.Disc.Output = "";
        Assert.Equal("Choose where the image goes", main.Install.WhyNotInstall);
    }

    // Play boots a PS2 image once it's there, never an Xbox one; what keeps PCSX2 from starting is shown
    [AvaloniaFact]
    public void PlayNeedsAPs2Image()
    {
        var main = Ready();
        Assert.Equal("Make the image first", main.Install.WhyNotPlay);
        Assert.False(main.Install.Play.CanExecute(null));
        Directory.CreateDirectory(Path.GetDirectoryName(main.Disc.Output)!);
        File.WriteAllText(main.Disc.Output, "image");
        Assert.Null(main.Install.WhyNotPlay);

        main.Install.Play.Execute(null);
        Assert.Equal([main.Disc.Output], _launcher.Played);
        _launcher.Refusal = "PCSX2 isn't found: set its executable in the settings, or install it";
        main.Install.Play.Execute(null);
        Assert.Equal(_launcher.Refusal, main.Install.Result);
        Assert.True(main.Install.Failed);

        main.Disc.Platform = "Xbox";
        Assert.Contains("PCSX2 plays the PS2 version's images", main.Install.WhyNotPlay);
        Assert.False(main.Install.Play.CanExecute(null));
    }

    // Without a PCSX2 the settings or the computer have, Play asks for its executable, which the settings keep; cancelled, nothing plays
    [AvaloniaFact]
    public async Task PlayAsksForPcsx2WhenNoneIsFound()
    {
        var main = Ready();
        Directory.CreateDirectory(Path.GetDirectoryName(main.Disc.Output)!);
        File.WriteAllText(main.Disc.Output, "image");
        _launcher.IsFound = false;
        var before = Preferences.GetPreference<string>(Preferences.Pcsx2Path);
        try
        {
            await main.Install.Play.ExecuteAsync();
            Assert.Equal(1, _dialogs.Pcsx2Asked);
            Assert.Empty(_launcher.Played);
            Assert.Equal("Play needs PCSX2: install it, or choose its executable", main.Install.Result);
            Assert.True(main.Install.Failed);

            var pcsx2 = Path.Combine(_environment.Root, "pcsx2-qt");
            _dialogs.Pcsx2 = pcsx2;
            await main.Install.Play.ExecuteAsync();

            Assert.Equal(2, _dialogs.Pcsx2Asked);
            Assert.Equal(pcsx2, Preferences.GetPreference<string>(Preferences.Pcsx2Path));
            Assert.Contains("pcsx2-qt", File.ReadAllText(Preferences.FilePath));
            Assert.Equal([main.Disc.Output], _launcher.Played);
            Assert.False(main.Install.Failed);

            // Found, nothing's asked
            _launcher.IsFound = true;
            await main.Install.Play.ExecuteAsync();
            Assert.Equal(2, _dialogs.Pcsx2Asked);
        }
        finally
        {
            Preferences.SetPreference(Preferences.Pcsx2Path, before);
        }
    }

    // Before an install the tab lists the assets two mods change by their packages, after one each value and its winner, and what blocks them
    [AvaloniaFact]
    public async Task TheConflictsTabShowsWhatTheModsDoToEachOther()
    {
        var rat = "PS2/GameObject/Rat";
        WriteModOverriding(TestEnvironment.Mod("a.one"), rat, "PS2/GameObject/Crab");
        WriteModOverriding(TestEnvironment.Mod("b.two", dependencies: ["a.one"]), rat);
        _main = new MainViewModel(_dialogs, _installer, _launcher);
        _main.Model.Enable("b.two");

        var touched = Assert.Single(_main.Conflicts.Lines);
        Assert.Equal(new ConflictLine("a.one and b.two change PS2/GameObject/Rat", false), touched);

        _main.Model.SetDisc(new DiscIdentity(Pal, TestEnvironment.Pal.DiscSha256));
        _main.Disc.Output = Path.Combine(_environment.Root, "Modded.iso");
        var uri = new LabURI("res://PS2/GameObject/Rat");
        // Assets of one ID the install gave new IDs are told after the values
        var crab = new LayerAsset("a.one", "a.one", new LabURI("res://a.one/GameObject/Crab"), "Crab");
        var lobster = new LayerAsset("b.two", "b.two", new LabURI("res://b.two/GameObject/Lobster"), "Lobster");
        var given = new GivenId("object", GamePlatform.PS2, 0x500, 1, lobster, crab);
        var report = new ModConflictReport(
            [new ModConflict(uri, "Rat", "AssetData.ExitPointCount", ["a.one", "b.two"], "b.two", ModConflictKind.SameValue, "b.two sets AssetData.ExitPointCount of Rat, which a.one set to another value: b.two's applies")],
            [], [new IdCollision("object", GamePlatform.PS2, 0x500, [crab, lobster])], [given]);
        _installer.Run = (request, _, _) => Task.FromResult(new ModInstallResult(request.Output, TestEnvironment.Pal, report, TimeSpan.Zero));
        await _main.Install.Install.ExecuteAsync();

        Assert.Equal([new ConflictLine("b.two sets AssetData.ExitPointCount of Rat, which a.one set to another value: b.two's applies", false),
            new ConflictLine("b.two's object Lobster is built with the ID 1: a.one's Crab has its ID 500", false)], _main.Conflicts.Lines);
        Assert.StartsWith("What the mods do to each other", _main.Conflicts.Summary);

        // Refused for what keeps them from being installed together: told first, blocking
        var collision = new ChunkPathCollision(GamePlatform.PS2, "levels/mods/crabland",
            [new LayerAsset("a.one", "a.one", new LabURI("res://a.one/levels/mods/crabland/crabland"), "crabland"), new LayerAsset("b.two", "b.two", new LabURI("res://b.two/levels/mods/crabland/crabland"), "crabland")]);
        var blocked = new ModConflictReport([], [collision], []);
        _installer.Run = (_, _, _) => Task.FromException<ModInstallResult>(new ModInstallException(InstallPhase.Checks, "The mods can't be installed together") { Conflicts = blocked });
        await _main.Install.Install.ExecuteAsync();

        Assert.Equal([new ConflictLine(collision.Description, true)], _main.Conflicts.Lines);
        Assert.Equal("These mods can't be installed together:", _main.Conflicts.Summary);
        // Another plan's mods: what the packages touch again
        _main.Model.Disable(["b.two"]);
        Assert.Empty(_main.Conflicts.Lines);
    }

    // The settings list each release's cache with its size and clear it
    [AvaloniaFact]
    public async Task TheSettingsListAndClearTheReleasesCaches()
    {
        var cache = new RetailCache(ModManagerSettings.DataFolderPath);
        var folder = cache.FolderOf(TestEnvironment.Pal);
        Directory.CreateDirectory(Path.Combine(folder, "disc"));
        File.WriteAllBytes(Path.Combine(folder, "disc", "SLES_525.68"), new byte[3 << 20]);
        File.WriteAllText(Path.Combine(folder, "release.json"),
            $"{{\"Format\":1,\"Record\":{{\"Platform\":\"PS2\",\"Id\":\"{TestEnvironment.Pal.Id}\",\"Name\":\"PS2 PAL 1.01\",\"Executable\":\"SLES_525.68\"," +
            $"\"ExecutableSha256\":\"{TestEnvironment.Pal.ExecutableSha256}\",\"DiscSha256\":\"{TestEnvironment.Pal.DiscSha256}\"}},\"Unpack\":1}}");

        var settings = new SettingsViewModel(_dialogs);
        await settings.CachesRead;
        var window = new SettingsWindow { DataContext = settings };
        window.Show();
        Pump();

        var row = Assert.Single(settings.Caches);
        Assert.Equal(("PS2 PAL 1.01", "3.0 MB"), (row.Name, row.Size));
        Assert.True(window.FindControl<TextBlock>("CachesHeader")!.IsVisible);
        await row.Clear.ExecuteAsync();
        Pump();
        Assert.Empty(settings.Caches);
        Assert.False(window.FindControl<TextBlock>("CachesHeader")!.IsVisible);
        Assert.Empty(cache.List());
        Assert.False(Directory.Exists(Path.Combine(folder, "disc")));
        window.Close();
    }

    // The window binds the install's controls, the rows show their versions
    [AvaloniaFact]
    public void TheWindowShowsTheInstall()
    {
        var main = Ready();
        var window = new MainWindow { DataContext = main };

        window.Show();
        Pump();

        Assert.True(window.FindControl<Button>("BuildImage")!.IsEffectivelyEnabled);
        Assert.False(window.FindControl<Button>("Play")!.IsEffectivelyEnabled);
        Assert.False(window.FindControl<Button>("CancelInstall")!.IsVisible);
        var row = window.FindControl<ListBox>("Library")!.GetRealizedContainers().OfType<ListBoxItem>().Single();
        Assert.Contains(row.GetLogicalDescendants().OfType<TextBlock>(), text => text.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Any(run => run.Text == "1.0.0") == true);
        window.Close();
    }

    // A mod package of the library with overrides of the assets (their places in its own package's folder)
    private void WriteModOverriding(ModManifest manifest, params string[] assets)
    {
        var path = Path.Combine(_environment.Library, $"{manifest.Id}-{manifest.Version}.ttmod");
        using var file = File.Create(path);
        using var writer = new ModPackageWriter(file, manifest);
        writer.Add(ModPackageLayout.PackageFileOf(manifest.Id), "{}"u8.ToArray());
        foreach (var asset in assets)
        {
            writer.Add($"assets/{manifest.Id}/{asset}.override", "{}"u8.ToArray());
        }

        writer.Finish();
    }
}
