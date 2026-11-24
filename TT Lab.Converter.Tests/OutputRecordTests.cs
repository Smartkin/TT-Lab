using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Converter.Converting;
using TT_Lab.Discs;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Tests;

// What a conversion may do to the folder it's given: paths meant where the run started, only what's recorded ever taken out, nothing touched before the
// run can go, the steps left out keeping their files and telling the truth about them
[Collection(ProjectCollection.Name)]
public sealed class OutputRecordTests : IDisposable
{
    private const string Video = "Intro.pss";

    private readonly TestEnvironment _environment = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly string _startedIn = Directory.GetCurrentDirectory();

    public void Dispose()
    {
        Directory.SetCurrentDirectory(_startedIn);
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _environment.Dispose();
    }

    private string Output => _environment.Output;

    private string Manifest => Path.Combine(Output, OutputFolder.ManifestFile);

    private string Mark => Path.Combine(Output, OutputFolder.InProgressFile);

    private string Tool => FakeTwinpss.Working(Path.Combine(_environment.Root, "tools")).Path;

    private FakeDisc Disc(string release = DiscRelease.Ps2Pal101)
    {
        var disc = new FakeDisc(GamePlatform.PS2, release).AddChunk("Levels\\Earth\\Hub\\Beach.rm2");
        _disposables.Add(disc);
        Directory.CreateDirectory(Path.Combine(disc.Folder, "FMV"));
        File.WriteAllText(Path.Combine(disc.Folder, "FMV", Video), "intro");
        return disc;
    }

    private ConvertRequest Request(FakeDisc disc, bool assets = true, bool videos = true) => new()
    {
        Input = disc.Folder, Output = Output, Assets = assets, Music = false, Videos = videos, Twinpss = Tool, DataFolder = _environment.DataFolder
    };

    private static Task<ConvertResult> Run(ConvertRequest request, IProgress<ConvertProgress>? progress = null, CancellationToken cancel = default) =>
        new GameConverter().RunAsync(request, progress, cancel);

    private JObject ManifestJson => JObject.Parse(File.ReadAllText(Manifest));

    private void EditManifest(Action<JObject> edit)
    {
        var json = ManifestJson;
        edit(json);
        File.WriteAllText(Manifest, json.ToString());
    }

    private void EditMark(Action<JObject> edit)
    {
        var json = JObject.Parse(File.ReadAllText(Mark));
        edit(json);
        File.WriteAllText(Mark, json.ToString());
    }

    private async Task CancelledDuringTheAssets(ConvertRequest request)
    {
        using var cancel = new CancellationTokenSource();
        var progress = new TT_Lab.Mods.Install.InlineProgress<ConvertProgress>(report =>
        {
            if (report.Step == ConvertStep.Assets)
            {
                cancel.Cancel();
            }
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(request, progress, cancel.Token));
    }

    // Windows makes links only for administrators and developer mode
    private static bool TryLink(string path, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(path, target);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string EmptyFolder(string name)
    {
        var folder = Path.Combine(_environment.Root, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private void StartIn(string folder)
    {
        Directory.SetCurrentDirectory(folder);
    }

    // Opening a project moves the current directory, the folder it's read from was taken for the output and lost what it had
    [Fact]
    public async Task ARelativeOutputIsWhereTheRunStarted()
    {
        using var project = new TestProject(legacy: false);
        project.Project.RecordRelease(TestMod.Ps2Pal);
        project.WriteRetail();
        project.Project.WriteProjectFile();
        var path = project.Project.ProjectPath;
        Directory.CreateDirectory(Path.Combine(path, "my-sources"));
        var before = TestFolders.Files(path);
        var work = EmptyFolder("work");
        StartIn(work);

        var result = await new GameConverter(project.Manager).RunAsync(new ConvertRequest { Input = path, Output = ".", Music = false, Videos = false });

        Assert.True(result.Succeeded);
        Assert.Equal(Directory.GetCurrentDirectory(), result.Output);
        Assert.True(File.Exists(Path.Combine(work, OutputFolder.ManifestFile)));
        Assert.Equal(before, TestFolders.Files(path));
        Assert.True(Directory.Exists(Path.Combine(path, "my-sources")));
    }

    // Opening a disc moves it into the cache, which goes at the end
    [Fact]
    public async Task ARelativeOutputOfADiscIsWhereTheRunStarted()
    {
        var disc = Disc();
        var work = EmptyFolder("work");
        StartIn(work);

        var result = await Run(Request(disc) with { Output = "out" });

        Assert.Equal(Path.Combine(Directory.GetCurrentDirectory(), "out"), result.Output);
        Assert.True(File.Exists(Path.Combine(work, "out", OutputFolder.ManifestFile)));
    }

    [Fact]
    public async Task ARelativeTwinpssIsWhereTheRunStarted()
    {
        var disc = Disc();
        StartIn(_environment.Root);
        var result = await Run(Request(disc) with { Twinpss = Path.GetRelativePath(_environment.Root, Tool) });
        Assert.Equal(StepState.Done, result.Steps.Single(step => step.Name == OutputState.VideosStep).State);
    }

    [Fact]
    public async Task ARelativeTwinpssOfTheEnvironmentIsWhereTheRunStarted()
    {
        var disc = Disc();
        Environment.SetEnvironmentVariable(VideoConverter.ToolVariable, Path.GetRelativePath(_environment.Root, Tool));
        StartIn(_environment.Root);
        var result = await Run(Request(disc) with { Twinpss = null });
        Assert.Equal(StepState.Done, result.Steps.Single(step => step.Name == OutputState.VideosStep).State);
    }

    // A user's own things in the output were deleted with what the run wrote
    [Fact]
    public async Task WhatNoConversionWroteStays()
    {
        var disc = Disc();
        await Run(Request(disc));
        var git = Path.Combine(Output, ".git", "config");
        var saves = Path.Combine(Output, "saves", "slot 1");
        var notes = Path.Combine(Output, "notes.txt");
        var stale = Path.Combine(Output, "PS2", "Stale.json");
        foreach (var file in new[] { git, saves, notes, stale })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "mine");
        }

        var result = await Run(Request(disc));

        Assert.True(result.Succeeded);
        Assert.Equal("mine", File.ReadAllText(git));
        Assert.Equal("mine", File.ReadAllText(saves));
        Assert.Equal("mine", File.ReadAllText(notes));
        Assert.False(File.Exists(stale));
    }

    [Fact]
    public async Task WhatNoConversionWroteStaysThroughAnUnfinishedOne()
    {
        var disc = Disc();
        await CancelledDuringTheAssets(Request(disc));
        var saves = Path.Combine(Output, "saves", "slot 1");
        Directory.CreateDirectory(Path.GetDirectoryName(saves)!);
        File.WriteAllText(saves, "mine");

        Assert.True((await Run(Request(disc))).Succeeded);
        Assert.Equal("mine", File.ReadAllText(saves));
    }

    [Fact]
    public async Task TheRecordIsWhatARunWrote()
    {
        await Run(Request(Disc()));
        var folders = ManifestJson["Folders"]!.Values<string>().ToList();
        Assert.Equal(["FMV", "PS2", OutputFolder.IndexFile], folders);
        Assert.False(File.Exists(Mark));
    }

    // Writes go on many threads at once, a name is never written without the mark having it
    [Fact]
    public void EveryNameIsInTheMarkOfARunStillGoing()
    {
        var output = new OutputFolder(Output);
        output.Begin(new OutputState { Running = OutputState.StepNames });
        Parallel.For(0, 64, index => output.WriteBytes($"Package {index % 16}/File {index}", [1]));

        var mark = JObject.Parse(File.ReadAllText(Mark));
        Assert.Equal(Enumerable.Range(0, 16).Select(index => $"Package {index}").Order(StringComparer.Ordinal), mark["Folders"]!.Values<string>());
        Assert.Equal(OutputState.StepNames, mark["Running"]!.Values<string>());
    }

    [Fact]
    public void AStreamedFilesNameIsInTheMark()
    {
        var output = new OutputFolder(Output);
        output.Begin(new OutputState { Running = OutputState.StepNames });
        output.WriteStream("Audio/Music/000.wav", stream =>
        {
            Assert.Equal(["Audio"], JObject.Parse(File.ReadAllText(Mark))["Folders"]!.Values<string>());
            stream.Write([1, 2]);
        });
        Assert.Equal([1, 2], File.ReadAllBytes(Path.Combine(Output, "Audio", "Music", "000.wav")));
    }

    [Fact]
    public void AStreamedFileThatFailsPartwayIsNoFile()
    {
        var output = new OutputFolder(Output);
        output.Begin(new OutputState { Running = OutputState.StepNames });
        var failure = Assert.Throws<IOException>(() => output.WriteStream("Audio/Music/000.wav", stream =>
        {
            stream.Write(new byte[1 << 20]);
            throw new IOException("The disk is full");
        }));
        Assert.Equal("The disk is full", failure.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(Output, "Audio"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void AStreamedFileDoesntTakeOverWhatNoConversionWrote()
    {
        var output = new OutputFolder(Output);
        output.Begin(new OutputState { Running = OutputState.StepNames });
        var mine = Path.Combine(Output, "Audio", "File");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        File.WriteAllText(mine, "mine");
        Assert.Throws<IOException>(() => output.WriteStream("Audio/File", stream => stream.Write([1])));
        Assert.Equal("mine", File.ReadAllText(mine));
    }

    [Fact]
    public void TheMarkIsReplacedWhole()
    {
        var output = new OutputFolder(Output);
        output.Begin(new OutputState());
        output.WriteBytes("PS2/File", [1]);
        Assert.Equal([OutputFolder.InProgressFile, "PS2"], Directory.EnumerateFileSystemEntries(Output).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AManifestWithoutTheRecordIsntTheConverters()
    {
        var disc = Disc();
        await Run(Request(disc));
        EditManifest(json => json.Remove("Folders"));
        var before = TestFolders.Files(Output);

        Assert.Contains("other files", OutputFolder.WhyNot(Output));
        await Assert.ThrowsAsync<ConvertException>(() => Run(Request(disc)));
        Assert.Equal(before, TestFolders.Files(Output));
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("/etc")]
    [InlineData("../sibling")]
    public async Task ANameLeadingElsewhereInAManifestIsRefused(string name)
    {
        var disc = Disc();
        await Run(Request(disc));
        var sibling = Path.Combine(_environment.Root, "sibling");
        Directory.CreateDirectory(sibling);
        File.WriteAllText(Path.Combine(sibling, "File"), "mine");
        EditManifest(json => ((JArray)json["Folders"]!).Add(name));
        var before = TestFolders.Files(Output);

        Assert.Contains("can't be trusted", OutputFolder.WhyNot(Output));
        var failure = await Assert.ThrowsAsync<ConvertException>(() => Run(Request(disc)));
        Assert.Contains("can't be trusted", failure.Message);
        Assert.Equal(before, TestFolders.Files(Output));
        Assert.True(File.Exists(Path.Combine(sibling, "File")));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    public async Task ANameLeadingElsewhereInAMarkIsRefused(string name)
    {
        var disc = Disc();
        await CancelledDuringTheAssets(Request(disc));
        EditMark(json => ((JArray)json["Folders"]!).Add(name));
        var before = TestFolders.Files(Output);

        var failure = await Assert.ThrowsAsync<ConvertException>(() => Run(Request(disc)));
        Assert.Contains("can't be trusted", failure.Message);
        Assert.Equal(before, TestFolders.Files(Output));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not JSON")]
    [InlineData("{}")]
    [InlineData("{ \"Folders\": [ 1 ], \"Running\": [] }")]
    [InlineData("{ \"Folders\": [], \"Running\": [ \"Something\" ] }")]
    public async Task AMarkThatDoesntReadIsRefused(string mark)
    {
        Directory.CreateDirectory(Output);
        await File.WriteAllTextAsync(Mark, mark);
        var precious = Path.Combine(Output, "PS2", "File");
        Directory.CreateDirectory(Path.GetDirectoryName(precious)!);
        await File.WriteAllTextAsync(precious, "mine");

        Assert.Contains("can't be trusted", OutputFolder.WhyNot(Output));
        await Assert.ThrowsAsync<ConvertException>(() => Run(Request(Disc())));
        Assert.True(File.Exists(precious));
        Assert.Equal(mark, await File.ReadAllTextAsync(Mark));
    }

    // Both are only there around a start or a finish: the mark of a run that hadn't cleared anything, or of one that had written its manifest
    [Fact]
    public async Task AManifestGoesBeforeAMark()
    {
        var disc = Disc();
        await Run(Request(disc));
        await File.WriteAllTextAsync(Mark, new JObject { ["Folders"] = new JArray("Something"), ["Running"] = new JArray(OutputState.StepNames.Cast<object>().ToArray()) }.ToString());

        var result = await Run(Request(disc, assets: false));

        Assert.True(result.Succeeded);
        Assert.False(File.Exists(Mark));
    }

    [Fact]
    public async Task ARecordedLinkLosesTheLinkAndNotWhatItLeadsTo()
    {
        var disc = Disc();
        await Run(Request(disc));
        var outside = EmptyFolder("outside");
        await File.WriteAllTextAsync(Path.Combine(outside, "File"), "mine");
        Directory.Delete(Path.Combine(Output, "PS2"), true);
        if (!TryLink(Path.Combine(Output, "PS2"), outside))
        {
            return;
        }

        Assert.True((await Run(Request(disc))).Succeeded);
        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(outside, "File")));
        Assert.Single(Directory.GetFiles(outside));
        Assert.Null(new DirectoryInfo(Path.Combine(Output, "PS2")).LinkTarget);
    }

    // Recorded it would be the next run's to delete
    [Fact]
    public async Task SomethingNoConversionWroteIsntTakenOver()
    {
        var disc = Disc();
        await Run(Request(disc, assets: false));
        var mine = Path.Combine(Output, "PS2", "File");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        await File.WriteAllTextAsync(mine, "mine");

        var result = await Run(Request(disc));

        Assert.False(result.Succeeded);
        Assert.Contains("no conversion wrote", string.Join(' ', result.Steps.Single(step => step.Name == OutputState.AssetsStep).Problems!));
        Assert.DoesNotContain("PS2", ManifestJson["Folders"]!.Values<string>());
        Assert.Equal("mine", await File.ReadAllTextAsync(mine));
    }

    [Theory]
    [InlineData("Audio")]
    [InlineData("audio")]
    [InlineData("FMV")]
    [InlineData("Fmv")]
    public async Task APackageNamedLikeAStepsFolderIsRefused(string name)
    {
        using var project = new TestProject(legacy: false);
        project.Project.RecordRelease(TestMod.Ps2Pal);
        var package = new Package(name);
        package.RegenerateLinks();
        package.AddDependency(project.Project.Ps2Package.URI);
        project.AssetManager.AddAsset(package);
        project.Project.BasePackage.AddDependency(package.URI);
        project.WriteRetail();
        project.Project.WriteProjectFile();

        var failure = await Assert.ThrowsAsync<ConvertException>(() => new GameConverter(project.Manager).RunAsync(new ConvertRequest { Input = project.Project.ProjectPath, Output = Output }));

        Assert.Contains(name, failure.Message);
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task AnInputLinkedIntoTheOutputIsRefused()
    {
        var disc = Disc();
        await Run(Request(disc));
        var inOutput = Path.Combine(Output, "disc");
        Directory.CreateDirectory(inOutput);
        var link = Path.Combine(_environment.Root, "link-to-disc");
        if (!TryLink(link, inOutput))
        {
            return;
        }

        Assert.NotNull(OutputFolder.WhyNotOver(link, Output));
        await Assert.ThrowsAsync<ConvertException>(() => Run(Request(disc) with { Input = link }));
        Assert.True(Directory.Exists(inOutput));
        Assert.True(File.Exists(Manifest));
    }

    [Fact]
    public void AnOutputLinkedIntoTheInputIsRefused()
    {
        var input = EmptyFolder("input");
        var link = Path.Combine(_environment.Root, "link-to-input");
        if (TryLink(link, input))
        {
            Assert.NotNull(OutputFolder.WhyNotOver(input, Path.Combine(link, "out")));
            Assert.NotNull(OutputFolder.WhyNotOver(input, link));
        }
    }

    [Fact]
    public async Task CancellingWhileTheGameOpensLeavesTheOutputAsItWas()
    {
        var disc = Disc();
        await Run(Request(disc));
        var before = TestFolders.Files(Output);
        using var cancel = new CancellationTokenSource();
        var progress = new TT_Lab.Mods.Install.InlineProgress<ConvertProgress>(report =>
        {
            if (report.Message == "Opening the game's assets")
            {
                cancel.Cancel();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(Request(disc), progress, cancel.Token));

        Assert.Equal(before, TestFolders.Files(Output));
        Assert.Equal("Cancelled, the folder is as it was", OutputFolder.AfterCancelling(Output));
    }

    [Fact]
    public async Task AFailureOpeningTheGameLeavesTheOutputAsItWas()
    {
        var disc = Disc();
        await Run(Request(disc));
        var before = TestFolders.Files(Output);
        disc.Add("Levels\\Earth\\Hub\\Damaged.rm2", [0x01, 0x00, 0x00, 0x00, 0x05]);

        await Assert.ThrowsAsync<ConvertException>(() => Run(Request(disc)));

        Assert.Equal(before, TestFolders.Files(Output));
    }

    [Fact]
    public async Task LeavingOutWhatDidntFinishIsRefused()
    {
        var disc = Disc();
        await CancelledDuringTheAssets(Request(disc));
        var before = TestFolders.Files(Output);

        Assert.Contains("didn't finish its Assets", OutputFolder.WhyNot(Output, OutputState.StepsOf(false, false, true)));
        var failure = await Assert.ThrowsAsync<ConvertException>(() => Run(Request(disc, assets: false)));

        Assert.Contains("didn't finish its Assets", failure.Message);
        Assert.Equal(before, TestFolders.Files(Output));
        Assert.True((await Run(Request(disc))).Succeeded);
    }

    // The left-out step finished in an earlier run: it isn't this one's to do again
    [Fact]
    public async Task WhatWasKeptThroughAnUnfinishedRunIsntAskedFor()
    {
        var disc = Disc();
        await Run(Request(disc));
        var videos = ManifestJson["Steps"]!["Videos"]!;
        await CancelledDuringTheAssets(Request(disc, videos: false));
        Assert.Equal(["Assets"], JObject.Parse(await File.ReadAllTextAsync(Mark))["Running"]!.Values<string>());

        var result = await Run(Request(disc, videos: false));

        Assert.True(result.Succeeded);
        Assert.True(JToken.DeepEquals(videos, ManifestJson["Steps"]!["Videos"]));
        Assert.True(File.Exists(Path.Combine(Output, "FMV", "INTRO.mp4")));
    }

    [Fact]
    public async Task AnotherReleaseOverALeftOutStepIsRefused()
    {
        await Run(Request(Disc()));
        var before = TestFolders.Files(Output);

        var failure = await Assert.ThrowsAsync<ConvertException>(() => Run(Request(Disc(DiscRelease.Ps2Ntsc100), videos: false)));

        Assert.Contains("PS2 PAL 1.01", failure.Message);
        Assert.Contains("PS2 NTSC 1.00", failure.Message);
        Assert.Contains("Videos", failure.Message);
        Assert.Equal(before, TestFolders.Files(Output));
    }

    [Fact]
    public async Task AnotherReleaseOverEverythingIsFine()
    {
        await Run(Request(Disc()));
        var result = await Run(Request(Disc(DiscRelease.Ps2Ntsc100)));
        Assert.True(result.Succeeded);
        Assert.Equal(DiscRelease.Ps2Ntsc100, (string?)ManifestJson["Source"]!["ReleaseId"]);
    }

    [Fact]
    public async Task ALeftOutStepWithNoFilesDoesntAskForARelease()
    {
        await Run(Request(Disc(), videos: false));
        Assert.True((await Run(Request(Disc(DiscRelease.Ps2Ntsc100), videos: false))).Succeeded);
    }

    [Fact]
    public async Task NoReleaseIsTheSameAsNoRelease()
    {
        using var project = new TestProject(legacy: false);
        var crab = project.Add(new TT_Lab.Assets.Code.GameObject(), "Crab", 1, project.Project.Ps2Package);
        crab.SetData(new TT_Lab.AssetData.Code.GameObjectData(crab) { Name = "Crab" });
        using (RetailWrites.AllowAll())
        {
            project.Project.Serialize();
        }

        project.Project.WriteProjectFile();
        var request = new ConvertRequest { Input = project.Project.ProjectPath, Output = Output, Music = false, Videos = false };
        Assert.True((await new GameConverter(project.Manager).RunAsync(request)).Succeeded);

        var result = await new GameConverter(project.Manager).RunAsync(request with { Assets = false, Music = true });
        Assert.True(result.Succeeded);

        await Assert.ThrowsAsync<ConvertException>(() => Run(Request(Disc(), assets: false)));
    }

    [Fact]
    public async Task ALeftOutStepKeepsItsEntryAndItsFiles()
    {
        var disc = Disc();
        await Run(Request(disc));
        var videos = ManifestJson["Steps"]!["Videos"]!;
        var video = Path.Combine(Output, "FMV", "INTRO.mp4");

        var result = await Run(Request(disc, videos: false));

        Assert.True(result.Succeeded);
        Assert.True(JToken.DeepEquals(videos, ManifestJson["Steps"]!["Videos"]));
        Assert.Equal("1 videos", result.Steps.Single(step => step.Name == OutputState.VideosStep).Message);
        Assert.Contains("FMV", ManifestJson["Folders"]!.Values<string>());
        Assert.True(File.Exists(video));
    }

    [Fact]
    public async Task LeftOutAssetsKeepTheirCountsAndTheIndex()
    {
        var disc = Disc();
        await Run(Request(disc));
        var counts = ManifestJson["Counts"]!;
        var assets = ManifestJson["Steps"]!["Assets"]!;
        var index = await File.ReadAllTextAsync(Path.Combine(Output, OutputFolder.IndexFile));

        Assert.True((await Run(Request(disc, assets: false))).Succeeded);

        Assert.NotEmpty(counts.Children());
        Assert.True(JToken.DeepEquals(counts, ManifestJson["Counts"]));
        Assert.True(JToken.DeepEquals(assets, ManifestJson["Steps"]!["Assets"]));
        Assert.Equal(index, await File.ReadAllTextAsync(Path.Combine(Output, OutputFolder.IndexFile)));
        Assert.Contains("PS2", ManifestJson["Folders"]!.Values<string>());
    }

    [Fact]
    public async Task ACarriedFailureIsPartOfTheResult()
    {
        var disc = Disc();
        var failed = await Run(Request(disc) with { Twinpss = Path.Combine(_environment.Root, "no twinpss") });
        Assert.False(failed.Succeeded);
        var videos = ManifestJson["Steps"]!["Videos"]!;

        var result = await Run(Request(disc, videos: false));

        Assert.False(result.Succeeded);
        Assert.True(JToken.DeepEquals(videos, ManifestJson["Steps"]!["Videos"]));
    }

    [Fact]
    public async Task ASkippedStepIsOneThatHasNothing()
    {
        var result = await Run(Request(Disc(), videos: false));
        Assert.True(result.Succeeded);
        Assert.Equal("Skipped", (string?)ManifestJson["Steps"]!["Videos"]!["State"]);
        Assert.Equal("Left out", (string?)ManifestJson["Steps"]!["Videos"]!["Message"]);
    }

    [Fact]
    public async Task TheMarkOfARunHasWhatItKeptAndWhatItWasDoing()
    {
        var disc = Disc();
        await Run(Request(disc));
        await CancelledDuringTheAssets(Request(disc, videos: false));
        var mark = JObject.Parse(await File.ReadAllTextAsync(Mark));

        Assert.Equal("Done", (string?)mark["Steps"]!["Videos"]!["State"]);
        Assert.Null(mark["Steps"]!["Assets"]);
        Assert.Contains("FMV", mark["Folders"]!.Values<string>());
        Assert.False(File.Exists(Manifest));
    }

    [Theory]
    [InlineData("res://PS2/../../Outside")]
    [InlineData("res://PS2/./Here")]
    [InlineData("res://../Outside")]
    [InlineData("res://PS2/a\\..\\b")]
    public void AUriCantLeadOutOfTheFolder(string uri)
    {
        Assert.Throws<ConvertException>(() => OutputFolder.FolderPath(uri));
    }
}
