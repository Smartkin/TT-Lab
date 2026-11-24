using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Newtonsoft.Json.Linq;
using TT_Lab.Discs;
using TT_Lab.ModManager.Services;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.ModManager.Views;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Pc.Mods;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.ModManager.Tests;

// The PC port picked in the disc bar in place of the disc's image: its folder is kept on its own, looked at in the background and refused with why, the window's
// texts are its, the installer is given its target, and what was left out is told
[Collection(ModManagerCollection.Name)]
public sealed class PcPortTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private readonly LibraryTests.Dialogs _dialogs = new();
    private readonly Installer _installer = new();
    private MainViewModel? _main;

    public void Dispose()
    {
        _main?.Dispose();
        _environment.Dispose();
    }

    private static readonly DetectedRelease Pal = new(GamePlatform.PS2, TestEnvironment.Pal.Id, TestEnvironment.Pal.Name, TestEnvironment.Pal.Executable,
        TestEnvironment.Pal.ExecutableSha256);

    private sealed class Installer : IInstaller
    {
        public List<ModInstallRequest> Requests { get; } = [];

        public Func<ModInstallRequest, CancellationToken, Task<ModInstallResult>>? Run { get; set; }

        public Task<ModInstallResult> RunAsync(ModInstallRequest request, IProgress<InstallProgress> progress, CancellationToken cancel)
        {
            Requests.Add(request);
            return Run!(request, cancel);
        }
    }

    private sealed class Launcher : IGameLauncher
    {
        public bool IsFound => true;

        public void Play(string image) => throw new InvalidOperationException("Nothing is played here");
    }

    private string Game => Path.Combine(_environment.Root, "Game");

    private MainViewModel Main() => _main = new MainViewModel(_dialogs, _installer, new Launcher());

    // A mod of the library enabled, the disc given with its files checked, the PC port picked
    private MainViewModel Ready()
    {
        _environment.Write(TestEnvironment.Mod("a.one"));
        var main = Main();
        main.Model.Enable("a.one");
        main.Model.SetDisc(new DiscIdentity(Pal, TestEnvironment.Pal.DiscSha256));
        main.Disc.Target = TargetOption.PcPort;
        return main;
    }

    private async Task<MainViewModel> ReadyOverAsync(string game)
    {
        var main = Ready();
        main.Disc.Output = game;
        await main.Install.OutputLooked;
        return main;
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static JObject Saved => JObject.Parse(File.ReadAllText(UserFolders.ModManagerSettingsFile));

    [AvaloniaFact]
    public void TheTargetAndItsFolderAreKept()
    {
        var main = Main();
        Assert.Equal([TargetOption.Image, TargetOption.PcPort], main.Disc.Targets);
        Assert.Equal(["Disc image", "PC port"], main.Disc.Targets.Select(target => target.ToString()));
        Assert.Equal(TargetOption.Image, main.Disc.Target);
        main.Disc.Output = "/out/Modded.iso";

        main.Disc.Target = TargetOption.PcPort;
        Assert.Equal("", main.Disc.Output);
        main.Disc.Output = Game;
        Assert.Equal(("PcPort", Game), ((string?)Saved[ModManagerSettings.InstallTarget], (string?)Saved[ModManagerSettings.PcFolder]));

        // Each has its own, the image one a version
        main.Disc.Target = TargetOption.Image;
        Assert.Equal("/out/Modded.iso", main.Disc.Output);
        main.Disc.Platform = "Xbox";
        Assert.Equal("", main.Disc.Output);
        main.Disc.Target = TargetOption.PcPort;
        Assert.Equal(Game, main.Disc.Output);
        main.Disc.Target = null!;
        Assert.Equal(TargetOption.PcPort, main.Disc.Target);

        main.Dispose();
        main = Main();
        Assert.Equal((TargetOption.PcPort, Game), (main.Disc.Target, main.Disc.Output));
        main.Dispose();
        // A setting of a target there's none of is the image's
        Preferences.SetPreference(ModManagerSettings.InstallTarget, "Switch");
        Assert.Equal((TargetOption.Image, ""), (Main().Disc.Target, _main!.Disc.Output));
    }

    [AvaloniaFact]
    public async Task ItsFolderIsPicked()
    {
        var main = Ready();
        main.Disc.Output = Game;
        _dialogs.Folder = Path.Combine(_environment.Root, "Other");

        await main.Disc.PickOutput.ExecuteAsync();

        Assert.Equal(("The folder the game was converted into", Game), Assert.Single(_dialogs.FoldersAsked));
        Assert.Equal(_dialogs.Folder, main.Disc.Output);
        _dialogs.Folder = null;
        await main.Disc.PickOutput.ExecuteAsync();
        Assert.Equal(Path.Combine(_environment.Root, "Other"), main.Disc.Output);
    }

    [AvaloniaFact]
    public async Task AFolderThatCantTakeModsIsSaidSo()
    {
        var main = Ready();
        await main.Install.OutputLooked;
        Assert.Equal("Choose the folder the game was converted into", main.Install.WhyNotInstall);
        Assert.Equal(main.Install.WhyNotInstall, main.Install.OutputProblem);
        Assert.False(main.Install.Install.CanExecute(null));

        // Nothing is said of it before it's known
        main.Disc.Output = Game;
        Assert.Null(main.Install.WhyNotInstall);
        Assert.Null(main.Install.OutputProblem);
        Assert.Equal(TargetOption.PcPort.InstallHint, main.Install.InstallHint);
        await main.Install.OutputLooked;
        Assert.Equal("The folder isn't there: choose the folder the game was converted into", main.Install.WhyNotInstall);
        Assert.Equal(main.Install.WhyNotInstall, main.Install.OutputProblem);
        Assert.Equal(main.Install.WhyNotInstall, main.Install.InstallHint);

        // Converted meanwhile, which the window looks for once it's back
        TestConvertedGame.Make(Game);
        main.Install.LookAtOutput();
        Assert.Equal("The folder isn't there: choose the folder the game was converted into", main.Install.WhyNotInstall);
        await main.Install.OutputLooked;
        Assert.Null(main.Install.WhyNotInstall);
        Assert.Null(main.Install.OutputProblem);
        Assert.True(main.Install.Install.CanExecute(null));
        Assert.Equal(TargetOption.PcPort.InstallHint, main.Install.InstallHint);

        // Another disc: it's another release's game, which is only said while that disc is there
        main.Model.SetDisc(new DiscIdentity(Pal with { Id = DiscRelease.Ps2Ntsc100, Name = "PS2 NTSC 1.00" }, TestEnvironment.Pal.DiscSha256));
        await main.Install.OutputLooked;
        Assert.Equal("The folder's game is PS2 PAL 1.01, the disc the mods are installed on is PS2 NTSC 1.00: choose the folder that disc was converted into", main.Install.OutputProblem);
        main.Model.SetDisc(new DiscIdentity(Pal with { Platform = GamePlatform.Xbox, Id = DiscRelease.XboxPal, Name = "Xbox PAL" }, TestEnvironment.Pal.DiscSha256));
        await main.Install.OutputLooked;
        Assert.Equal("The PC port takes the PS2 version's mods, the disc is Xbox PAL", main.Install.OutputProblem);
        main.Model.SetDisc(new DiscIdentity(Pal, TestEnvironment.Pal.DiscSha256));
        await main.Install.OutputLooked;
        Assert.Null(main.Install.OutputProblem);

        // The image isn't looked into, and back at the PC port the folder is looked at again
        Directory.Delete(Game, true);
        main.Disc.Target = TargetOption.Image;
        Assert.Equal(("Choose where the image goes", null), (main.Install.WhyNotInstall, main.Install.OutputProblem));
        main.Disc.Target = TargetOption.PcPort;
        await main.Install.OutputLooked;
        Assert.Equal("The folder isn't there: choose the folder the game was converted into", main.Install.OutputProblem);
    }

    // Looked at twice at once, the folder isn't taken for what was said of the one before
    [AvaloniaFact]
    public async Task AFolderStillBeingLookedAtSaysNothingOfTheLastOne()
    {
        TestConvertedGame.Make(Game);
        var main = await ReadyOverAsync(Game);
        Assert.Null(main.Install.WhyNotInstall);

        main.Disc.Output = Path.Combine(_environment.Root, "Other");
        main.Install.LookAtOutput();

        Assert.Null(main.Install.OutputProblem);
        await main.Install.OutputLooked;
        Assert.Equal("The folder isn't there: choose the folder the game was converted into", main.Install.WhyNotInstall);
    }

    // What an output is, told when the test says so
    private sealed class SlowTarget : InstallTarget
    {
        public List<TaskCompletionSource<string?>> Asked { get; } = [];

        public override string Name => "it";

        public override bool ReadsOutput => true;

        public override string? WhyNotOutput(InstallPlan plan, string disc, string output)
        {
            var asked = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (Asked)
            {
                Asked.Add(asked);
            }

            return asked.Task.GetAwaiter().GetResult();
        }

        public override IReadOnlyList<(string Folder, long Bytes)> RoomNeeded(ModInstallRequest request, long discBytes) => [];

        public override InstallOutcome Make(InstallRun run) => throw new NotSupportedException();

        public TargetOption Option => new("Slow", "Slow", this) { Watermark = "", PickText = "", InstallText = "", InstallHint = "Installs it", WithoutThem = "" };

        public async Task<TaskCompletionSource<string?>> AskedAsync(int count)
        {
            for (var i = 0; i < 1000; i++)
            {
                lock (Asked)
                {
                    if (Asked.Count >= count)
                    {
                        return Asked[count - 1];
                    }
                }

                await Task.Delay(10);
            }

            throw new TimeoutException($"The output wasn't looked at {count} times");
        }
    }

    // The same folder looked at twice: what the first look saw is nothing once the second one is back, however late it comes
    [AvaloniaFact]
    public async Task AnOlderLookAtTheFolderSaysNothing()
    {
        var target = new SlowTarget();
        var main = Ready();
        main.Disc.Target = target.Option;
        var older = main.Install.OutputLooked;
        var first = await target.AskedAsync(1);
        main.Install.LookAtOutput();
        var second = await target.AskedAsync(2);

        second.SetResult(null);
        await main.Install.OutputLooked;
        Assert.Null(main.Install.OutputProblem);
        first.SetResult("The conversion into the folder didn't finish");
        await older;

        Assert.Null(main.Install.OutputProblem);
        Assert.True(main.Install.Install.CanExecute(null));
    }

    // The button clicked while the folder just typed is looked at: it installs once that's known, or says why it can't
    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("The folder isn't there")]
    public async Task AnInstallWaitsForTheLookAtTheFolder(string? problem)
    {
        var target = new SlowTarget();
        var main = Ready();
        main.Disc.Target = target.Option;
        _installer.Run = (request, _) => Task.FromResult(new ModInstallResult(request.Output, TestEnvironment.Pal, new ModConflictReport([], [], []), TimeSpan.Zero));
        Assert.True(main.Install.Install.CanExecute(null));

        var installing = main.Install.Install.ExecuteAsync();
        var asked = await target.AskedAsync(1);
        Assert.Empty(_installer.Requests);
        asked.SetResult(problem);
        if (problem == null)
        {
            // Looked at again once it's installed
            (await target.AskedAsync(2)).SetResult(null);
        }

        await installing;

        Assert.Equal(problem == null ? 1 : 0, _installer.Requests.Count);
        Assert.Equal(problem != null, main.Install.Failed);
        if (problem != null)
        {
            Assert.Equal(problem, main.Install.Result);
            Assert.False(main.Install.Install.CanExecute(null));
        }

        // The image's target is asked nothing, whatever is still looked at
        main.Disc.Target = TargetOption.Image;
        Assert.Equal("Choose where the image goes", main.Install.WhyNotInstall);
    }

    // Picked for what was shown when the dialog opened
    [AvaloniaFact]
    public async Task AFolderPickedOnceTheTargetIsAnotherIsStillThePcPorts()
    {
        var main = Ready();
        main.Disc.Target = TargetOption.Image;
        main.Disc.Output = "/out/Modded.iso";
        main.Disc.Target = TargetOption.PcPort;
        var picked = new TaskCompletionSource<string?>();
        _dialogs.PickingFolder = picked.Task;

        var picking = main.Disc.PickOutput.ExecuteAsync();
        main.Disc.Target = TargetOption.Image;
        picked.SetResult(Game);
        await picking;

        Assert.Equal("/out/Modded.iso", main.Disc.Output);
        main.Disc.Target = TargetOption.PcPort;
        Assert.Equal(Game, main.Disc.Output);
    }

    // The window stays until the install stopped, which leaves Mods.zip as it was
    [AvaloniaFact]
    public async Task ClosingTheWindowStopsAnInstallFirst()
    {
        TestConvertedGame.Make(Game);
        var main = await ReadyOverAsync(Game);
        var isStopped = new TaskCompletionSource();
        _installer.Run = async (_, cancel) =>
        {
            await Task.Delay(Timeout.Infinite, cancel).ContinueWith(_ => { }, TaskScheduler.Default);
            await isStopped.Task;
            cancel.ThrowIfCancellationRequested();
            throw new InvalidOperationException("It wasn't stopped");
        };
        var window = new MainWindow();
        window.Attach(main);
        var isClosed = false;
        window.Closed += (_, _) => isClosed = true;
        window.Show();
        var installing = main.Install.Install.ExecuteAsync();
        Assert.True(main.Install.IsInstalling);

        window.Close();
        window.Close();
        Pump();
        Assert.False(isClosed);
        Assert.True(main.Install.IsInstalling);
        isStopped.SetResult();
        await installing;
        Pump();

        Assert.True(isClosed);
        Assert.Equal("Cancelled, Mods.zip is as it was", main.Install.Result);
    }

    [AvaloniaFact]
    public void ClosingTheWindowWithoutAnInstallClosesIt()
    {
        var window = new MainWindow();
        window.Attach(Ready());
        var isClosed = false;
        window.Closed += (_, _) => isClosed = true;
        window.Show();
        window.Close();
        Pump();
        Assert.True(isClosed);
    }

    [AvaloniaFact]
    public async Task TheTextsFollowTheTarget()
    {
        TestConvertedGame.Make(Game);
        var main = await ReadyOverAsync(Game);
        Assert.Equal("Ready to make Mods.zip with 1 mod", main.PlanStatus);
        Assert.Empty(main.PlanMessages);
        Assert.Equal("PCSX2 plays the disc's image, the PC port is a game of its own", main.Install.WhyNotPlay);
        Assert.False(main.Install.Play.CanExecute(null));
        main.Model.Disable(["a.one"]);
        Assert.Equal("Ready to make Mods.zip with 0 mods", main.PlanStatus);
        Assert.Equal(["Warning: No mods are enabled: Mods.zip has none, the PC port is the game as it is"], main.PlanMessages);

        var raised = new List<string?>();
        main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        main.Disc.Target = TargetOption.Image;
        Assert.Equal([nameof(MainViewModel.PlanStatus), nameof(MainViewModel.PlanMessages)], raised);
        Assert.Equal("Ready to make the image with 0 mods", main.PlanStatus);
        Assert.Equal(["Warning: No mods are enabled: the image is the game as it is"], main.PlanMessages);
        Assert.Equal("Make the image first", main.Install.WhyNotPlay);
    }

    [AvaloniaFact]
    public async Task TheInstallerIsGivenTheTargetAndTheFolder()
    {
        TestConvertedGame.Make(Game);
        var main = await ReadyOverAsync(Game);
        var mods = Path.Combine(Game, "Mods.zip");
        string? whyNot = null;
        _installer.Run = (request, _) =>
        {
            whyNot = main.Install.WhyNotInstall;
            return Task.FromResult(new ModInstallResult(mods, TestEnvironment.Pal, new ModConflictReport([], [], []), TimeSpan.FromSeconds(75))
            {
                LeftOut = ["a.one's engine changes: the PC port has its own code", "a.one's Note assets: the PC port doesn't know them"]
            });
        };

        await main.Install.Install.ExecuteAsync();

        var request = Assert.Single(_installer.Requests);
        Assert.Same(TargetOption.PcPort.Target, request.Target);
        Assert.IsType<PcTarget>(request.Target);
        Assert.Equal((Game, main.Model.Plan), (request.Output, request.Plan));
        Assert.Equal("Mods.zip is being made", whyNot);
        Assert.Equal($"Made {mods} in 00:01:15\nLeft out: a.one's engine changes: the PC port has its own code\nLeft out: a.one's Note assets: the PC port doesn't know them", main.Install.Result);
        Assert.Equal("Made Mods.zip", main.Install.Step);
        Assert.False(main.Install.Failed);
        await main.Install.OutputLooked;
        Assert.Null(main.Install.WhyNotInstall);

        // The image's target and path otherwise
        main.Disc.Target = TargetOption.Image;
        main.Disc.Output = Path.Combine(_environment.Root, "Out", "Modded.iso");
        _installer.Run = (image, _) => Task.FromResult(new ModInstallResult(image.Output, TestEnvironment.Pal, new ModConflictReport([], [], []), TimeSpan.Zero));
        await main.Install.Install.ExecuteAsync();
        Assert.Equal((typeof(ImageTarget), main.Disc.Output), (_installer.Requests[^1].Target.GetType(), _installer.Requests[^1].Output));
        Assert.Equal($"Made {main.Disc.Output} in 00:00:00", main.Install.Result);
    }

    // What's running is told by its own target, whichever is picked meanwhile
    [AvaloniaFact]
    public async Task ACancelledInstallLeavesModsZip()
    {
        TestConvertedGame.Make(Game);
        var main = await ReadyOverAsync(Game);
        _installer.Run = async (_, cancel) =>
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException("never");
        };

        var running = main.Install.Install.ExecuteAsync();
        main.Disc.Target = TargetOption.Image;
        Assert.Equal(("Mods.zip is being made", "Mods.zip is being made"), (main.Install.WhyNotInstall, main.Install.WhyNotPlay));
        main.Install.Cancel.Execute(null);
        await running;

        Assert.Equal("Cancelled, Mods.zip is as it was", main.Install.Result);
    }

    [AvaloniaFact]
    public async Task AFailedInstallSaysWhyAndLooksAtTheFolderAgain()
    {
        TestConvertedGame.Make(Game);
        var main = await ReadyOverAsync(Game);
        _installer.Run = (_, _) =>
        {
            File.Delete(Path.Combine(Game, TestConvertedGame.PackageFile));
            return Task.FromException<ModInstallResult>(new ModInstallException(InstallPhase.Package, "The folder has no Resources.zip: convert the game again"));
        };

        await main.Install.Install.ExecuteAsync();

        Assert.Equal(("The folder has no Resources.zip: convert the game again", true), (main.Install.Result, main.Install.Failed));
        await main.Install.OutputLooked;
        Assert.Equal("The folder has no Resources.zip: convert the game again", main.Install.OutputProblem);
    }

    [AvaloniaFact]
    public async Task TheWindowShowsTheTarget()
    {
        var main = Ready();
        main.Disc.Target = TargetOption.Image;
        var window = new MainWindow { DataContext = main };
        window.Show();
        Pump();
        var build = window.FindControl<Button>("BuildImage")!;
        var problem = window.FindControl<TextBlock>("OutputProblem")!;
        var target = window.FindControl<ComboBox>("Target")!;
        Assert.Equal(("Build image", "Save as...", "Where the modded game's image goes"),
            (build.Content, window.FindControl<Button>("PickOutput")!.Content, window.FindControl<TextBox>("Output")!.Watermark));
        Assert.Equal((TargetOption.Image, false), (target.SelectedItem, problem.IsVisible));
        Assert.Equal("Choose where the image goes", ToolTip.GetTip(build));

        target.SelectedItem = TargetOption.PcPort;
        await main.Install.OutputLooked;
        Pump();

        Assert.Equal(TargetOption.PcPort, main.Disc.Target);
        Assert.Equal(("Write Mods.zip", "Folder...", "The folder the game was converted into with TT Lab Converter"),
            (build.Content, window.FindControl<Button>("PickOutput")!.Content, window.FindControl<TextBox>("Output")!.Watermark));
        Assert.Equal((true, "Choose the folder the game was converted into"), (problem.IsVisible, problem.Text));
        Assert.Equal("Ready to make Mods.zip with 1 mod", window.FindControl<TextBlock>("PlanStatus")!.Text);
        Assert.False(build.IsEffectivelyEnabled);
        Assert.False(window.FindControl<Button>("Play")!.IsEffectivelyEnabled);

        // The game converted into the folder in another window, the folder is looked at again once this one is back
        main.Disc.Output = Game;
        await main.Install.OutputLooked;
        Pump();
        Assert.Equal((true, "The folder isn't there: choose the folder the game was converted into"), (problem.IsVisible, problem.Text));
        TestConvertedGame.Make(Game);
        window.Activate();
        Pump();
        await main.Install.OutputLooked;
        Pump();
        Assert.False(problem.IsVisible);
        Assert.True(build.IsEffectivelyEnabled);
        Assert.Equal(TargetOption.PcPort.InstallHint, ToolTip.GetTip(build));
        window.Close();
    }
}
