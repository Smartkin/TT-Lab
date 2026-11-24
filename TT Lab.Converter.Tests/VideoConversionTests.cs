using TT_Lab.Converter.Converting;

namespace TT_Lab.Converter.Tests;

// The videos through a made-up twinpss: every PSS of the disc's FMV folder to the same path under FMV, what keeps the tool from running failing this
// step alone, cancelling killing it
public sealed class VideoConversionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    private string Disc => Path.Combine(_root, "disc");

    private string Tools => Path.Combine(_root, "tools");

    private OutputFolder Output { get; }

    public VideoConversionTests()
    {
        Output = new OutputFolder(Path.Combine(_root, "out"));
        var bonus = Path.Combine(Disc, "FMV", "Bonus");
        Directory.CreateDirectory(bonus);
        File.WriteAllText(Path.Combine(Disc, "FMV", "H01_A.pss"), "intro");
        File.WriteAllText(Path.Combine(bonus, "Bonus1.pss"), "bonus");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task EveryVideoGoesToItsPathUnderFmv()
    {
        var progress = new List<ConvertProgress>();
        var result = await VideoConverter.RunAsync(Disc, FakeTwinpss.Working(Tools).Path, Output, new TT_Lab.Mods.Install.InlineProgress<ConvertProgress>(report =>
        {
            lock (progress)
            {
                progress.Add(report);
            }
        }), CancellationToken.None);
        Assert.Equal(StepState.Done, result.State);
        Assert.Equal(2, result.Count);
        Assert.Equal("intro", File.ReadAllText(Output.FullPath("FMV/H01_A.mp4")).Trim());
        Assert.Equal("bonus", File.ReadAllText(Output.FullPath("FMV/BONUS/BONUS1.mp4")).Trim());
        Assert.Empty(Directory.GetFiles(Output.FullPath("FMV"), "*.partial", SearchOption.AllDirectories));
        Assert.Contains(progress, report => report.Fraction is > 0 and < 1);
        Assert.Equal(1, progress.Max(report => report.Fraction));
    }

    [Fact]
    public async Task AFailingVideoSaysWhy()
    {
        var result = await VideoConverter.RunAsync(Disc, FakeTwinpss.Failing(Tools).Path, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Equal(0, result.Count);
        Assert.Equal(2, result.Problems!.Count);
        Assert.Contains(result.Problems, problem => problem.Contains("H01_A.PSS") && problem.Contains("that isn't a video"));
        Assert.False(File.Exists(Output.FullPath("FMV/H01_A.mp4")));
    }

    [Fact]
    public async Task AToolThatCrashedIsRunAgain()
    {
        var result = await VideoConverter.RunAsync(Disc, FakeTwinpss.CrashingOnce(Tools).Path, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Done, result.State);
        Assert.Equal(2, result.Count);
        Assert.Equal("intro", File.ReadAllText(Output.FullPath("FMV/H01_A.mp4")).Trim());
    }

    [Fact]
    public async Task AToolThatKeepsCrashingFailsItsVideo()
    {
        var tool = FakeTwinpss.Crashing(Tools).Path;
        var result = await VideoConverter.RunAsync(Disc, tool, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Contains(result.Problems!, problem => problem.Contains("H01_A.PSS") && problem.Contains("139"));
        Assert.Equal(3, File.ReadAllLines($"{tool}.H01_A.pss").Length);
    }

    [Fact]
    public async Task AVideoThatIsntOneIsntTriedAgain()
    {
        var tool = FakeTwinpss.Failing(Tools).Path;
        var result = await VideoConverter.RunAsync(Disc, tool, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Single(File.ReadAllLines($"{tool}.H01_A.pss"));
    }

    [Fact]
    public async Task AToolFailingPartWayLeavesNothingAndIsntRunAgain()
    {
        var tool = FakeTwinpss.Refusing(Tools).Path;
        var result = await VideoConverter.RunAsync(Disc, tool, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Contains(result.Problems!, problem => problem.Contains("the disk is full"));
        Assert.Empty(Directory.GetFiles(Output.FullPath("FMV"), "*", SearchOption.AllDirectories));
        Assert.Single(File.ReadAllLines($"{tool}.H01_A.pss"));
    }

    // A crash can have said something first
    [Fact]
    public async Task ACrashThatSaidSomethingIsACrash()
    {
        var tool = FakeTwinpss.Crashing(Tools, "x264 [error]: something").Path;
        var result = await VideoConverter.RunAsync(Disc, tool, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Equal(3, File.ReadAllLines($"{tool}.H01_A.pss").Length);
    }

    [Fact]
    public async Task ANoToolFileIsNoVideo()
    {
        var result = await VideoConverter.RunAsync(Disc, FakeTwinpss.WritingNothing(Tools).Path, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.False(File.Exists(Output.FullPath("FMV/H01_A.mp4")));
    }

    [Fact]
    public async Task WhatKeepsItsFolderFromBeingMadeFailsTheVideos()
    {
        Directory.CreateDirectory(Output.Root);
        File.WriteAllText(Output.FullPath("FMV"), "a file");
        var result = await VideoConverter.RunAsync(Disc, FakeTwinpss.Working(Tools).Path, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Equal(2, result.Problems!.Count);
    }

    [Fact]
    public async Task AMissingToolFailsTheStep()
    {
        var result = await VideoConverter.RunAsync(Disc, Path.Combine(_root, "no twinpss"), Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Contains("isn't there", result.Message);
    }

    [Fact]
    public async Task AVersionWithoutExportFailsTheStep()
    {
        var result = await VideoConverter.RunAsync(Disc, FakeTwinpss.WithoutExport(Tools).Path, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Contains("is a version without --export", result.Message);
    }

    // It was told as a version without --export
    [Fact]
    public async Task AToolThatDiesAtOnceIsToldWhatItSaidLast()
    {
        var tool = FakeTwinpss.DyingAtOnce(Tools, 127, "twinpss: libx264.so.165: no version information available", "twinpss: error while loading shared libraries: libavcodec.so.61").Path;
        var result = await VideoConverter.RunAsync(Disc, tool, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Failed, result.State);
        Assert.Equal($"{tool} couldn't run: twinpss: error while loading shared libraries: libavcodec.so.61", result.Message);
    }

    // Windows' loader says nothing but its exit code
    [Fact]
    public async Task AToolThatDiesWithoutAWordIsToldItsExitCode()
    {
        var (exitCode, told) = OperatingSystem.IsWindows() ? (unchecked((int)0xC0000135), "0xC0000135") : (127, "127");
        var tool = FakeTwinpss.DyingAtOnce(Tools, exitCode).Path;
        Assert.Equal($"{tool} couldn't run: it ended with {told}", await VideoConverter.WhyNotAsync(tool));
    }

    [Fact]
    public async Task AToolWhoseUsageHasExportCanConvertWhateverItEndsWith()
    {
        Assert.Null(await VideoConverter.WhyNotAsync(FakeTwinpss.FailingItsHelp(Tools).Path));
    }

    [Fact]
    public async Task AToolThatDoesntAnswerIsToldSo()
    {
        var why = await VideoConverter.WhyNotAsync(FakeTwinpss.NotAnswering(Tools).Path, probeTime: TimeSpan.FromMilliseconds(500));
        Assert.Contains("didn't answer --help", why);
        Assert.DoesNotContain("is a version without", why);
    }

    [Fact]
    public async Task CancellingKillsTheToolAndLeavesNoPartOfAFile()
    {
        using var cancel = new CancellationTokenSource();
        var run = VideoConverter.RunAsync(Disc, FakeTwinpss.Hanging(Tools).Path, Output, new TT_Lab.Mods.Install.InlineProgress<ConvertProgress>(_ => cancel.Cancel()), cancel.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Empty(Directory.GetFiles(Output.FullPath("FMV"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task NoVideosIsASkippedStep()
    {
        Directory.Delete(Path.Combine(Disc, "FMV"), true);
        var result = await VideoConverter.RunAsync(Disc, null, Output, null, CancellationToken.None);
        Assert.Equal(StepState.Skipped, result.State);
    }

    [Fact]
    public void TheToolIsTheOneAskedForTheEnvironmentsOrTheOneInTools()
    {
        var previous = Environment.GetEnvironmentVariable(VideoConverter.ToolVariable);
        try
        {
            Environment.SetEnvironmentVariable(VideoConverter.ToolVariable, "from the environment");
            Assert.Equal("given", VideoConverter.FindTool("given"));
            Assert.Equal("from the environment", VideoConverter.FindTool(null));
        }
        finally
        {
            Environment.SetEnvironmentVariable(VideoConverter.ToolVariable, previous);
        }
    }
}
