using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Threading;
using TT_Lab.Converter.Converting;
using TT_Lab.Converter.Services;
using TT_Lab.Converter.ViewModels;
using TT_Lab.Converter.Views;
using TT_Lab.Discs;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Tests;

// The window: the input read and said what it is, why Convert is off, a run's progress and how it ended, the choices remembered
[Collection(ProjectCollection.Name)]
public sealed class WindowTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeConverter _converter = new();
    private MainViewModel? _main;
    private FakeDisc? _disc;

    public void Dispose()
    {
        _main?.Dispose();
        _disc?.Dispose();
        _environment.Dispose();
    }

    private sealed class FakeDialogs : IDialogs
    {
        public string? Image { get; set; }

        public string? Folder { get; set; }

        public List<string> Opened { get; } = [];

        public Task<string?> PickDiscImageAsync() => Task.FromResult(Image);

        public Task<string?> PickFolderAsync(string title, string? start = null) => Task.FromResult(Folder);

        public void OpenFolder(string folder) => Opened.Add(folder);
    }

    private sealed class FakeConverter : IConverter
    {
        public List<ConvertRequest> Requests { get; } = [];

        public Func<ConvertRequest, IProgress<ConvertProgress>, CancellationToken, Task<ConvertResult>>? Run { get; set; }

        public Task<ConvertResult> RunAsync(ConvertRequest request, IProgress<ConvertProgress> progress, CancellationToken cancel)
        {
            Requests.Add(request);
            return Run!(request, progress, cancel);
        }
    }

    private static ConvertResult Finished(string output, StepState videos = StepState.Done) => new(output, new SourceSummary("disc", "ps2-pal-1.01", "PS2 PAL 1.01", null),
    [
        new StepResult("Assets", StepState.Done, "19694 assets", 19694),
        new StepResult("Music", StepState.Done, "83 tracks of 6 banks", 83),
        new StepResult("Videos", videos, videos == StepState.Failed ? "twinpss isn't there" : "21 videos", 21)
    ], TimeSpan.FromMinutes(2));

    private MainViewModel Main() => _main = new MainViewModel(_dialogs, _converter);

    private async Task<MainViewModel> ReadyAsync()
    {
        _disc = new FakeDisc(GamePlatform.PS2);
        var main = Main();
        await main.UseInputAsync(_disc.Folder);
        main.Output = _environment.Output;
        return main;
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task ADiscIsSaidToBeItsReleaseChecked()
    {
        var main = await ReadyAsync();
        Assert.Equal("PS2 PAL 1.01 (SLES_525.68), checked", main.InputStatus);
        Assert.False(main.IsInputProblem);
        Assert.Null(main.WhyNotConvert);
    }

    [AvaloniaFact]
    public async Task TheXboxVersionSaysWhyNot()
    {
        _disc = new FakeDisc(GamePlatform.Xbox);
        var main = Main();
        await main.UseInputAsync(_disc.Folder);
        Assert.True(main.IsInputProblem);
        Assert.Contains("Xbox", main.InputStatus);
        Assert.NotNull(main.WhyNotConvert);
        Assert.False(main.Convert.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task TheButtonsPickTheInputAndTheOutput()
    {
        _disc = new FakeDisc(GamePlatform.PS2);
        var main = Main();
        _dialogs.Folder = _disc.Folder;
        await main.PickFolder.ExecuteAsync();
        Assert.Equal(_disc.Folder, main.Input);
        _dialogs.Folder = _environment.Output;
        await main.PickOutput.ExecuteAsync();
        Assert.Equal(_environment.Output, main.Output);
    }

    [AvaloniaFact]
    public async Task ConvertIsOffUntilItCanRun()
    {
        var main = Main();
        Assert.Equal("Choose the game's disc or a TT Lab project", main.WhyNotConvert);
        main = await ReadyAsync();
        main.Output = string.Empty;
        Assert.Equal("Choose the folder the files go into", main.WhyNotConvert);
        main.Output = _environment.Output;
        main.ConvertAssets = main.ConvertMusic = main.ConvertVideos = false;
        Assert.Equal("Tick what's converted", main.WhyNotConvert);
        main.ConvertMusic = true;
        Directory.CreateDirectory(_environment.Output);
        await File.WriteAllTextAsync(Path.Combine(_environment.Output, "Holiday.jpg"), "sun");
        main.Output = string.Empty;
        main.Output = _environment.Output;
        Assert.Contains("other files", main.WhyNotConvert);
    }

    [AvaloniaFact]
    public async Task AConversionGoesWithWhatsTicked()
    {
        var main = await ReadyAsync();
        main.ConvertVideos = false;
        main.KeepUnpacked = true;
        _converter.Run = (request, _, _) => Task.FromResult(Finished(request.Output));
        await main.Convert.ExecuteAsync();
        var request = Assert.Single(_converter.Requests);
        Assert.Equal((_disc!.Folder, _environment.Output), (request.Input, request.Output));
        Assert.True(request.Assets && request.Music && request.KeepUnpacked);
        Assert.False(request.Videos);
    }

    [AvaloniaFact]
    public async Task ItsStepsShowAndItsEndNamesWhatsInTheFolder()
    {
        var main = await ReadyAsync();
        var release = new TaskCompletionSource<ConvertResult>();
        IProgress<ConvertProgress>? reporter = null;
        _converter.Run = (_, progress, _) =>
        {
            reporter = progress;
            return release.Task;
        };
        var running = main.Convert.ExecuteAsync();
        Assert.True(main.IsConverting);
        Assert.False(main.Convert.CanExecute(null));
        reporter!.Report(new ConvertProgress(ConvertStep.Music, "Music: track 7", 0.5));
        Pump();
        Assert.Equal(("Converting the music", "Music: track 7", 0.5, true), (main.Step, main.Message, main.Progress, main.IsProgressKnown));

        release.SetResult(Finished(_environment.Output));
        await running;
        Assert.False(main.IsConverting);
        Assert.False(main.Failed);
        Assert.Contains("Converted in 00:02:00", main.Result);
        Assert.Contains(_environment.Output, main.Result);
        Assert.Contains("Assets: 19694 assets", main.Result);
        Assert.Contains("Videos: 21 videos", main.Result);
    }

    [AvaloniaFact]
    public async Task AStepFailingIsShownAsAFailure()
    {
        var main = await ReadyAsync();
        _converter.Run = (request, _, _) => Task.FromResult(Finished(request.Output, StepState.Failed));
        await main.Convert.ExecuteAsync();
        Assert.True(main.Failed);
        Assert.Contains("twinpss isn't there", main.Result);
    }

    [AvaloniaFact]
    public async Task WhatKeepsItFromStartingIsShown()
    {
        var main = await ReadyAsync();
        _converter.Run = (_, _, _) => throw new ConvertException("The game's files are gone");
        await main.Convert.ExecuteAsync();
        Assert.True(main.Failed);
        Assert.Equal("The game's files are gone", main.Result);
    }

    [AvaloniaFact]
    public async Task CancelStopsItAndTheFolderIsSaidToBeIncomplete()
    {
        var main = await ReadyAsync();
        _converter.Run = async (_, _, cancel) =>
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException();
        };
        var running = main.Convert.ExecuteAsync();
        Assert.True(main.Cancel.CanExecute(null));
        await main.Cancel.ExecuteAsync();
        await running;
        Assert.False(main.IsConverting);
        Assert.Contains("Cancelled", main.Result);
    }

    [AvaloniaFact]
    public async Task CancellingSaysItsStoppingUntilItHas()
    {
        var main = await ReadyAsync();
        var release = new TaskCompletionSource<ConvertResult>();
        IProgress<ConvertProgress>? reporter = null;
        _converter.Run = (_, progress, _) =>
        {
            reporter = progress;
            return release.Task;
        };
        var running = main.Convert.ExecuteAsync();
        await main.Cancel.ExecuteAsync();
        Assert.True(main.IsStopping);
        Assert.Equal("Stopping", main.Step);
        Assert.False(main.Cancel.CanExecute(null));
        reporter!.Report(new ConvertProgress(ConvertStep.Music, "Music: track 7", 0.5));
        Pump();
        Assert.Equal("Stopping", main.Step);

        release.SetCanceled();
        await running;
        Assert.False(main.IsStopping);
        Assert.False(main.IsConverting);
    }

    // Gone at once, Main returned with the unpacked game left behind and twinpss running
    [AvaloniaFact]
    public async Task ClosingWhileItRunsStopsItFirstAndThenCloses()
    {
        var main = await ReadyAsync();
        var release = new TaskCompletionSource<ConvertResult>();
        var cancelled = false;
        _converter.Run = (_, _, cancel) =>
        {
            cancel.Register(() => cancelled = true);
            return release.Task;
        };
        var window = new MainWindow();
        window.Attach(main);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Show();
        var running = main.Convert.ExecuteAsync();

        window.Close();
        Pump();

        Assert.True(cancelled);
        Assert.False(closed);
        Assert.True(window.IsVisible);
        Assert.Equal("Stopping", main.Step);
        Assert.Contains("Stopping", string.Concat(window.FindControl<TextBlock>("Step")!.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)));

        release.SetCanceled();
        await running;
        Pump();
        Assert.True(closed);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public async Task ClosingWithNothingRunningCloses()
    {
        var main = await ReadyAsync();
        var window = new MainWindow();
        window.Attach(main);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Show();
        window.Close();
        Pump();
        Assert.True(closed);
    }

    [AvaloniaFact]
    public async Task TheOutputTypedIsTakenFromWhereTheWindowStarted()
    {
        var main = await ReadyAsync();
        main.Output = Path.Combine("typed", "out");
        _converter.Run = (request, _, _) => Task.FromResult(Finished(request.Output));
        await main.Convert.ExecuteAsync();
        Assert.Equal(Path.GetFullPath(Path.Combine("typed", "out")), Assert.Single(_converter.Requests).Output);
    }

    [AvaloniaFact]
    public async Task LeavingOutWhatDidntFinishTurnsConvertOff()
    {
        var main = await ReadyAsync();
        Directory.CreateDirectory(_environment.Output);
        await File.WriteAllTextAsync(Path.Combine(_environment.Output, OutputFolder.InProgressFile), new OutputState { Running = [OutputState.AssetsStep] }.ToJson(true).ToString());
        main.Output = string.Empty;
        main.Output = _environment.Output;
        Assert.Null(main.WhyNotConvert);
        main.ConvertAssets = false;
        Assert.Contains("didn't finish its Assets", main.WhyNotConvert);
    }

    [AvaloniaFact]
    public async Task TheChoicesAreRemembered()
    {
        var main = await ReadyAsync();
        main.ConvertMusic = false;
        main.KeepUnpacked = true;
        main.Dispose();
        ConverterSettings.Save();
        ConverterSettings.Load();
        var again = Main();
        Assert.Equal(_disc!.Folder, again.Input);
        Assert.Equal(_environment.Output, again.Output);
        Assert.False(again.ConvertMusic);
        Assert.True(again.KeepUnpacked);
    }

    [AvaloniaFact]
    public async Task TheWindowShowsIt()
    {
        var main = await ReadyAsync();
        var window = new MainWindow { DataContext = main };
        window.Show();
        Pump();
        Assert.Equal("TT Lab Converter", window.Title);
        Assert.Equal("PS2 PAL 1.01 (SLES_525.68), checked", window.FindControl<TextBlock>("InputStatus")!.Text);
        Assert.Equal(_environment.Output, window.FindControl<TextBox>("Output")!.Text);
        Assert.True(window.FindControl<CheckBox>("ConvertAssets")!.IsChecked);
        Assert.True(window.FindControl<Button>("Convert")!.IsEffectivelyEnabled);
        Assert.False(window.FindControl<Button>("Cancel")!.IsVisible);
        Assert.False(window.FindControl<ProgressBar>("Progress")!.IsVisible);
        _converter.Run = (request, _, _) => Task.FromResult(Finished(request.Output));
        await main.Convert.ExecuteAsync();
        Pump();
        Assert.Contains("Converted in", window.FindControl<TextBlock>("Result")!.Text);
        Assert.True(window.FindControl<Button>("OpenOutput")!.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TheConverterHasTtLabsLook()
    {
        var application = Application.Current!;
        Assert.Equal(ThemeVariant.Dark, application.RequestedThemeVariant);
        Assert.IsAssignableFrom<Styles>(application.Styles[0] is StyleInclude include ? include.Loaded : application.Styles[0]);
    }

    [Fact]
    public void TheConverterIsAnAppOfTheCoreAlone()
    {
        var references = typeof(MainViewModel).Assembly.GetReferencedAssemblies().Select(reference => reference.Name).ToList();
        Assert.Contains("TT Lab.Core", references);
        Assert.DoesNotContain("TT Lab", references);
        Assert.DoesNotContain(references, name => name!.StartsWith("Dock", StringComparison.Ordinal) || name.StartsWith("Silk.NET", StringComparison.Ordinal));
    }
}
