using TT_Lab.Converter.Converting;
using TT_Lab.Project;
using TT_Lab.Tests.Support;

namespace TT_Lab.Converter.Tests;

// The arguments and what the process ends with: 0 complete, 1 failed, 2 bad arguments
[Collection(ProjectCollection.Name)]
public sealed class CommandLineTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public void Dispose() => _environment.Dispose();

    [Fact]
    public void EveryOptionIsRead()
    {
        var (options, problem) = CommandLine.Parse(["--input", "in", "--output", "out", "--skip-assets", "--skip-music", "--keep-unpacked", "--twinpss", "tool"]);
        Assert.Null(problem);
        Assert.Equal(("in", "out", "tool"), (options!.Input, options.Output, options.Twinpss));
        Assert.True(options.SkipAssets && options.SkipMusic && options.KeepUnpacked);
        Assert.False(options.SkipVideos);
    }

    [Theory]
    [InlineData("--input", "in")]
    [InlineData("--output", "out")]
    [InlineData("--input")]
    [InlineData("--what", "ever")]
    [InlineData("--input", "in", "--output", "out", "--skip-assets", "--skip-music", "--skip-videos")]
    public void BadArgumentsAreTwo(params string[] args)
    {
        Assert.Equal(CommandLine.BadArguments, CommandLine.Run(args, _output, _error));
        Assert.Contains("Usage:", _error.ToString());
    }

    [Fact]
    public void HelpIsZero()
    {
        Assert.Equal(CommandLine.Complete, CommandLine.Run(["--help"], _output, _error));
        Assert.Contains("--skip-videos", _output.ToString());
    }

    [Fact]
    public void WhatKeepsItFromStartingIsOneOnTheStandardError()
    {
        var options = new CommandLine.Options { Input = Path.Combine(_environment.Root, "no disc"), Output = _environment.Output };
        Assert.Equal(CommandLine.Failed, CommandLine.Convert(options, _output, _error, CancellationToken.None));
        Assert.Contains("isn't there", _error.ToString());
    }

    [Fact]
    public void ACompleteConversionIsZeroItsProgressOnTheStandardOutput()
    {
        using var disc = new FakeDisc(TT_Lab.Project.Project.GamePlatform.PS2).AddChunk("Levels\\Earth\\Hub\\Beach.rm2");
        var options = new CommandLine.Options { Input = disc.Folder, Output = _environment.Output, SkipMusic = true, SkipVideos = true };
        Assert.Equal(CommandLine.Complete, CommandLine.Convert(options, _output, _error, CancellationToken.None, new ConverterHooks(_environment.DataFolder)));
        Assert.Contains("Converting the assets", _output.ToString());
        Assert.Contains("Assets: Done", _output.ToString());
        Assert.Equal(string.Empty, _error.ToString());
    }

    [Fact]
    public void AStepFailingIsOneAndNamesTheStep()
    {
        using var disc = new FakeDisc(TT_Lab.Project.Project.GamePlatform.PS2).AddChunk("Levels\\Earth\\Hub\\Beach.rm2");
        Directory.CreateDirectory(Path.Combine(disc.Folder, "FMV"));
        File.WriteAllText(Path.Combine(disc.Folder, "FMV", "Intro.pss"), "intro");
        var options = new CommandLine.Options { Input = disc.Folder, Output = _environment.Output, SkipMusic = true, Twinpss = Path.Combine(_environment.Root, "no twinpss") };
        Assert.Equal(CommandLine.Failed, CommandLine.Convert(options, _output, _error, CancellationToken.None, new ConverterHooks(_environment.DataFolder)));
        Assert.Contains("Videos: Failed", _error.ToString());
        Assert.True(File.Exists(Path.Combine(_environment.Output, OutputFolder.ManifestFile)));
    }

    [Fact]
    public void ACancelledRunIsOne()
    {
        using var disc = new FakeDisc(TT_Lab.Project.Project.GamePlatform.PS2).AddChunk("Levels\\Earth\\Hub\\Beach.rm2");
        var options = new CommandLine.Options { Input = disc.Folder, Output = _environment.Output, SkipMusic = true, SkipVideos = true };
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Equal(CommandLine.Failed, CommandLine.Convert(options, _output, _error, cancel.Token, new ConverterHooks(_environment.DataFolder)));
        Assert.Contains("Cancelled", _error.ToString());
        Assert.False(File.Exists(Path.Combine(_environment.Output, OutputFolder.ManifestFile)));
    }

    [Fact]
    public void TheSelfTestPassesWithATwinpss()
    {
        var tool = FakeTwinpss.Working(Path.Combine(_environment.Root, "tools"));
        Assert.Equal(0, SelfTest.Run(_output, tool.Path));
        Assert.Contains("Self-test passed", _output.ToString());
    }

    [Fact]
    public void TheSelfTestToldOfAVersionWithoutExportPasses()
    {
        var tool = FakeTwinpss.WithoutExport(Path.Combine(_environment.Root, "tools"));
        Assert.Equal(0, SelfTest.Run(_output, tool.Path));
        Assert.Contains("note ", _output.ToString());
        Assert.Contains("--export", _output.ToString());
    }

    [Fact]
    public void TheSelfTestToldOfATwinpssThatCouldntRunPasses()
    {
        var tool = FakeTwinpss.DyingAtOnce(Path.Combine(_environment.Root, "tools"), 127, "a library is missing");
        Assert.Equal(0, SelfTest.Run(_output, tool.Path));
        Assert.Contains($"note {tool.Path} couldn't run: a library is missing", _output.ToString());
    }

    [Fact]
    public void TheSelfTestFailsWithoutOne()
    {
        Assert.Equal(1, SelfTest.Run(_output, Path.Combine(_environment.Root, "no twinpss")));
        Assert.Contains("FAIL twinpss", _output.ToString());
    }
}
