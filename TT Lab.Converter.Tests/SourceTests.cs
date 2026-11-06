using Newtonsoft.Json.Linq;
using TT_Lab.Converter.Converting;
using TT_Lab.Discs;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Tests;

// What a conversion takes and gives: a disc checked and unpacked into the ModManager's cache, a cache made here deleted unless it's kept, the Xbox
// version refused, the output folder's rules, a rerun and a cancelled one
[Collection(ProjectCollection.Name)]
public sealed class SourceTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _environment.Dispose();
    }

    private FakeDisc Disc(string? release = DiscRelease.Ps2Pal101, GamePlatform platform = GamePlatform.PS2)
    {
        var disc = new FakeDisc(platform, release)
            .AddText("Startup\\LevelSelect.txt", "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n")
            .AddChunk("Levels\\Earth\\Hub\\Beach.rm2")
            .AddText("Language\\English\\Text.txt", "Hello~World");
        _disposables.Add(disc);
        return disc;
    }

    private ConvertRequest Request(string input, bool keep = false) => new()
    {
        Input = input, Output = _environment.Output, Music = false, Videos = false, KeepUnpacked = keep, DataFolder = _environment.DataFolder
    };

    private string Manifest => Path.Combine(_environment.Output, OutputFolder.ManifestFile);

    private string Releases => Path.Combine(_environment.DataFolder, "releases");

    private bool HasCache => Directory.Exists(Releases) && Directory.GetFiles(Releases, "release.json", SearchOption.AllDirectories).Length > 0;

    [Fact]
    public void ADiscIsCheckedAndNamed()
    {
        var check = ConvertSource.Check(Disc().Folder);
        Assert.True(check.IsUsable);
        Assert.Equal(InputKind.Disc, check.Kind);
        Assert.Equal("PS2 PAL 1.01 (SLES_525.68), checked", check.Description);
        Assert.Equal(DiscRelease.Ps2Pal101, check.Release!.Id);
    }

    [Fact]
    public void AnNtscReleaseIsAReleaseToo()
    {
        var check = ConvertSource.Check(Disc(DiscRelease.Ps2Ntsc200).Folder);
        Assert.True(check.IsUsable, check.Problem);
        Assert.Equal(DiscRelease.Ps2Ntsc200, check.Release!.Id);
    }

    [Fact]
    public void TheXboxVersionIsRefused()
    {
        var disc = new FakeDisc(GamePlatform.Xbox);
        _disposables.Add(disc);
        var check = ConvertSource.Check(disc.Folder);
        Assert.False(check.IsUsable);
        Assert.Contains("Xbox", check.Problem);
    }

    [Fact]
    public async Task TheXboxVersionIsRefusedByAConversion()
    {
        var disc = new FakeDisc(GamePlatform.Xbox);
        _disposables.Add(disc);
        var failure = await Assert.ThrowsAsync<ConvertException>(() => new GameConverter().RunAsync(Request(disc.Folder)));
        Assert.Contains("Xbox", failure.Message);
        Assert.False(File.Exists(Manifest));
    }

    [Fact]
    public void AFolderOfOtherFilesIsNoGame()
    {
        var folder = Path.Combine(_environment.Root, "Other");
        Directory.CreateDirectory(folder);
        var check = ConvertSource.Check(folder);
        Assert.False(check.IsUsable);
    }

    [Fact]
    public async Task ADiscIsUnpackedConvertedAndItsCacheGoes()
    {
        var result = await new GameConverter().RunAsync(Request(Disc().Folder));
        Assert.True(result.Succeeded);
        Assert.Equal(("disc", DiscRelease.Ps2Pal101), (result.Source.Kind, result.Source.ReleaseId));
        var manifest = JObject.Parse(await File.ReadAllTextAsync(Manifest));
        Assert.Equal(GameConverter.Format, (int?)manifest["Format"]);
        Assert.Equal("2.0.0", (string?)manifest["Converter"]);
        Assert.Equal("disc", (string?)manifest["Source"]!["Kind"]);
        Assert.Equal(DiscRelease.Ps2Pal101, (string?)manifest["Source"]!["ReleaseId"]);
        Assert.Equal("PS2 PAL 1.01", (string?)manifest["Source"]!["ReleaseName"]);
        Assert.Equal("Done", (string?)manifest["Steps"]!["Assets"]!["State"]);
        Assert.Equal("Skipped", (string?)manifest["Steps"]!["Music"]!["State"]);
        Assert.Equal(1, (int?)manifest["Counts"]!["TextFile"] - 1);
        Assert.True(File.Exists(Path.Combine(_environment.Output, "PS2", "levels", "earth", "hub", "beach", "beach.json")));
        Assert.True(File.Exists(Path.Combine(_environment.Output, OutputFolder.IndexFile)));
        Assert.False(File.Exists(Path.Combine(_environment.Output, OutputFolder.InProgressFile)));
        Assert.False(HasCache);
    }

    [Fact]
    public async Task AKeptCacheStaysAndOneThatWasThereStays()
    {
        var folder = Disc().Folder;
        await new GameConverter().RunAsync(Request(folder, keep: true));
        Assert.True(HasCache);
        await new GameConverter().RunAsync(Request(folder));
        Assert.True(HasCache);
    }

    private static (Task Waiting, IProgress<ConvertProgress> Progress) WaitingForTheLock()
    {
        var waiting = new TaskCompletionSource();
        return (waiting.Task, new TT_Lab.Mods.Install.InlineProgress<ConvertProgress>(report =>
        {
            if (report.Message.StartsWith("Waiting for another install", StringComparison.Ordinal))
            {
                waiting.TrySetResult();
            }
        }));
    }

    private void MakeCache(string disc, TT_Lab.Mods.ReleaseRecord record)
    {
        using var source = DiscSource.Open(disc);
        new TT_Lab.Mods.Install.RetailCache(_environment.DataFolder).Ensure(source, record, new ProjectManager());
    }

    // Whose it is was told before the lock was had: another process's finished meanwhile went with this conversion's
    [Fact]
    public async Task ACacheAnotherProcessMadeWhileItWaitedStays()
    {
        var folder = Disc().Folder;
        var record = ConvertSource.Check(folder).Release!;
        var cache = new TT_Lab.Mods.Install.RetailCache(_environment.DataFolder);
        var (waiting, progress) = WaitingForTheLock();
        var held = await cache.LockAsync(record);
        var run = new GameConverter().RunAsync(Request(folder), progress);
        await waiting;
        MakeCache(folder, record);
        held.Dispose();

        Assert.True((await run).Succeeded);
        Assert.True(HasCache);
    }

    // Cancelling waited for the lock again to delete what it never made
    [Fact]
    public async Task CancellingTheWaitForTheLockLeavesTheCacheAlone()
    {
        var folder = Disc().Folder;
        var record = ConvertSource.Check(folder).Release!;
        var cache = new TT_Lab.Mods.Install.RetailCache(_environment.DataFolder);
        var (waiting, progress) = WaitingForTheLock();
        using var cancel = new CancellationTokenSource();
        var held = await cache.LockAsync(record);
        var run = new GameConverter().RunAsync(Request(folder), progress, cancel.Token);
        await waiting;
        MakeCache(folder, record);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30)));
        held.Dispose();
        Assert.True(HasCache);
    }

    // A process waiting found the cache between the lock let go of and taken again to delete it, and lost it
    [Fact]
    public async Task WhatWaitsForTheLockFindsTheCacheGone()
    {
        var folder = Disc().Folder;
        var record = ConvertSource.Check(folder).Release!;
        var cache = new TT_Lab.Mods.Install.RetailCache(_environment.DataFolder);
        Task<IDisposable>? waiter = null;
        var progress = new TT_Lab.Mods.Install.InlineProgress<ConvertProgress>(report =>
        {
            if (report.Step == ConvertStep.Assets)
            {
                waiter ??= cache.LockAsync(record);
            }
        });

        await new GameConverter().RunAsync(Request(folder), progress);

        using var held = await waiter!;
        Assert.False(cache.Has(record));
    }

    [Fact]
    public async Task AChunkThatDoesntReadIsNamed()
    {
        var disc = Disc().Add("Levels\\Earth\\Hub\\Damaged.rm2", [0x01, 0x00, 0x00, 0x00, 0x05]);
        var failure = await Assert.ThrowsAsync<ConvertException>(() => new GameConverter().RunAsync(Request(disc.Folder)));
        Assert.Contains("Damaged.rm2 can't be read", failure.Message);
        Assert.False(File.Exists(Manifest));
    }

    [Fact]
    public async Task TheDiscIsOnlyRead()
    {
        var disc = Disc();
        var before = TestFolders.Files(disc.Folder);
        await new GameConverter().RunAsync(Request(disc.Folder));
        Assert.Equal(before, TestFolders.Files(disc.Folder));
    }

    [Fact]
    public async Task ARunOverAFinishedFolderIsFine()
    {
        var folder = Disc().Folder;
        await new GameConverter().RunAsync(Request(folder));
        var stale = Path.Combine(_environment.Output, "PS2", "Stale.json");
        await File.WriteAllTextAsync(stale, "{}");

        var result = await new GameConverter().RunAsync(Request(folder));
        Assert.True(result.Succeeded);
        Assert.True(File.Exists(Manifest));
        Assert.False(File.Exists(stale));
    }

    [Fact]
    public async Task AFolderOfOtherFilesIsRefused()
    {
        Directory.CreateDirectory(_environment.Output);
        var precious = Path.Combine(_environment.Output, "Holiday.jpg");
        await File.WriteAllTextAsync(precious, "sun");
        var failure = await Assert.ThrowsAsync<ConvertException>(() => new GameConverter().RunAsync(Request(Disc().Folder)));
        Assert.Contains("other files", failure.Message);
        Assert.True(File.Exists(precious));
    }

    [Fact]
    public async Task AnotherProgramsManifestIsOtherFiles()
    {
        Directory.CreateDirectory(_environment.Output);
        await File.WriteAllTextAsync(Manifest, "{ \"name\": \"something else\" }");
        Assert.NotNull(OutputFolder.WhyNot(_environment.Output));
    }

    [Fact]
    public void TheOutputCantBeInWhatItsMadeOf()
    {
        var disc = Disc().Folder;
        Assert.NotNull(OutputFolder.WhyNotOver(disc, disc));
        Assert.NotNull(OutputFolder.WhyNotOver(disc, Path.Combine(disc, "Out")));
        Assert.NotNull(OutputFolder.WhyNotOver(disc, Path.GetDirectoryName(disc)!));
        Assert.Null(OutputFolder.WhyNotOver(disc, _environment.Output));
    }

    [Fact]
    public async Task ACancelledRunLeavesNoManifestAndTheNextOneTakesTheFolderOver()
    {
        var folder = Disc().Folder;
        await new GameConverter().RunAsync(Request(folder));
        using var cancel = new CancellationTokenSource();
        var progress = new TT_Lab.Mods.Install.InlineProgress<ConvertProgress>(report =>
        {
            if (report.Step == ConvertStep.Assets)
            {
                cancel.Cancel();
            }
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new GameConverter().RunAsync(Request(folder), progress, cancel.Token));
        Assert.False(File.Exists(Manifest));
        Assert.Null(OutputFolder.WhyNot(_environment.Output));

        var result = await new GameConverter().RunAsync(Request(folder));
        Assert.True(result.Succeeded);
        Assert.True(File.Exists(Manifest));
    }

    [Fact]
    public async Task TheStepsLeftOutKeepTheirFiles()
    {
        var folder = Disc().Folder;
        await new GameConverter().RunAsync(Request(folder));
        var audio = Path.Combine(_environment.Output, OutputFolder.AudioFolder);
        Directory.CreateDirectory(audio);
        var kept = Path.Combine(audio, "audio.json");
        await File.WriteAllTextAsync(kept, "{}");
        await new GameConverter().RunAsync(Request(folder));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public async Task AVideoStepFailingLeavesTheOthersResults()
    {
        var disc = Disc();
        Directory.CreateDirectory(Path.Combine(disc.Folder, "FMV"));
        await File.WriteAllTextAsync(Path.Combine(disc.Folder, "FMV", "Intro.pss"), "intro");
        var request = new ConvertRequest
        {
            Input = disc.Folder, Output = _environment.Output, Music = false, DataFolder = _environment.DataFolder, Twinpss = Path.Combine(_environment.Root, "no twinpss")
        };
        var result = await new GameConverter().RunAsync(request);
        Assert.False(result.Succeeded);
        Assert.Equal(StepState.Done, result.Steps.Single(step => step.Name == "Assets").State);
        Assert.Equal(StepState.Failed, result.Steps.Single(step => step.Name == "Videos").State);
        var manifest = JObject.Parse(await File.ReadAllTextAsync(Manifest));
        Assert.Equal("Failed", (string?)manifest["Steps"]!["Videos"]!["State"]);
        Assert.Contains("isn't there", (string?)manifest["Steps"]!["Videos"]!["Message"]);
    }

    [Fact]
    public void AProjectIsNamed()
    {
        using var project = new TestProject(legacy: false);
        project.Project.RecordRelease(TestMod.Ps2Pal);
        project.Project.WriteProjectFile();
        var check = ConvertSource.Check(project.Project.ProjectPath);
        Assert.True(check.IsUsable, check.Problem);
        Assert.Equal(InputKind.Project, check.Kind);
        Assert.Equal("Project Test (PS2 PAL 1.01)", check.Description);
    }

    // A PS2 version of game files of no release TT Lab knows has none recorded
    [Fact]
    public void AProjectOfNoKnownReleaseIsStillConverted()
    {
        using var project = new TestProject(legacy: false);
        project.Project.WriteProjectFile();
        var check = ConvertSource.Check(project.Project.ProjectPath);
        Assert.True(check.IsUsable, check.Problem);
        Assert.Equal("Project Test (PS2)", check.Description);
    }

    [Fact]
    public void AProjectOfNoPs2VersionIsRefused()
    {
        using var project = new TestProject(legacy: false);
        project.Project.RecordRelease(new TT_Lab.Mods.ReleaseRecord("Xbox", DiscRelease.XboxPal, "Xbox PAL", "default.xbe", new string('a', 64), new string('b', 64)));
        project.Project.WriteProjectFile();
        var check = ConvertSource.Check(project.Project.ProjectPath);
        Assert.False(check.IsUsable);
        Assert.Contains("no PS2 version", check.Problem);
    }

    [Fact]
    public async Task AProjectOfBothVersionsIsConvertedWithoutTheXboxOnes()
    {
        using var project = new TestProject(legacy: false);
        project.Project.RecordRelease(TestMod.Ps2Pal);
        using (RetailWrites.AllowAll())
        {
            var ps2 = project.Add(new TT_Lab.Assets.Code.GameObject(), "Crab", 1, project.Project.Ps2Package);
            ps2.SetData(new TT_Lab.AssetData.Code.GameObjectData(ps2) { Name = "Crab" });
            project.Project.XboxPackage.Enabled = true;
            var xbox = project.Add(new TT_Lab.Assets.Code.GameObject(), "Rat", 2, project.Project.XboxPackage);
            xbox.SetData(new TT_Lab.AssetData.Code.GameObjectData(xbox) { Name = "Rat" });
            project.Project.Serialize();
        }

        project.Project.WriteProjectFile();
        var result = await new GameConverter(project.Manager).RunAsync(new ConvertRequest { Input = project.Project.ProjectPath, Output = _environment.Output, Music = false, Videos = false });
        Assert.True(result.Succeeded);
        Assert.True(File.Exists(Path.Combine(_environment.Output, "PS2", "GameObject", "Crab.json")));
        Assert.False(Directory.Exists(Path.Combine(_environment.Output, "XBOX")));
    }

    // The game finds objects by their IDs: two mods' of one ID are told apart the way a build tells them apart, what refers to them following
    [Fact]
    public async Task ModsAssetsHaveTheIdsABuildGivesThem()
    {
        const uint shared = 0x500;
        using var project = new TestProject();
        project.Project.RecordRelease(TestMod.Ps2Pal);
        new TestChunks(project, GamePlatform.PS2).Make("beach");
        var first = new TestMod(project, "a.first");
        var second = new TestMod(project, "b.second");
        AddObject(project, "Crab", shared, first.Package());
        var lobster = AddObject(project, "Lobster", shared, second.Package());
        TestMod.InstallAll(first, second);
        var request = new ConvertRequest { Input = project.Project.ProjectPath, Output = _environment.Output, Music = false, Videos = false };
        project.Project.WriteProjectFile();

        var result = await new GameConverter(project.Manager).RunAsync(request);
        Assert.True(result.Succeeded, string.Join("; ", result.Steps.SelectMany(step => step.Problems ?? [step.Message])));
        var ids = JObject.Parse(await File.ReadAllTextAsync(Path.Combine(_environment.Output, OutputFolder.IndexFile)))["Objects"]!;
        Assert.Equal("res://a.first/GameObject/Crab", (string?)ids[shared.ToString()]![0]);
        var given = (uint?)JObject.Parse(await File.ReadAllTextAsync(Path.Combine(_environment.Output, "b.second", "GameObject", "Lobster.json")))["ID"];
        Assert.NotEqual(shared, given);
        Assert.Equal(lobster.URI.ToString(), (string?)ids[given.ToString()!]![0]);
    }

    private static TT_Lab.Assets.Code.GameObject AddObject(TestProject project, string name, uint id, TT_Lab.Assets.Package package)
    {
        var gameObject = project.Add(new TT_Lab.Assets.Code.GameObject(), name, id, package);
        gameObject.SetData(new TT_Lab.AssetData.Code.GameObjectData(gameObject) { Name = name.ToUpperInvariant() });
        return gameObject;
    }

    [Fact]
    public async Task AProjectWithoutTheGamesPackagesIsRefusedAndStaysAsItIs()
    {
        using var project = new TestProject(legacy: false);
        project.Project.RecordRelease(TestMod.Ps2Pal);
        project.WriteRetail();
        project.Project.WriteProjectFile();
        var path = project.Project.ProjectPath;
        Directory.Delete(Path.Combine(path, "assets", "PS2"), true);
        Directory.Delete(Path.Combine(path, "assets", "Global PS2"), true);
        var before = TestFolders.Files(path);
        var failure = await Assert.ThrowsAsync<ConvertException>(() => new GameConverter(project.Manager).RunAsync(new ConvertRequest { Input = path, Output = _environment.Output }));
        Assert.Contains("open it in TT Lab", failure.Message);
        Assert.Equal(before, TestFolders.Files(path));
    }
}
