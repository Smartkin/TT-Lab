using Newtonsoft.Json.Linq;
using TT_Lab.Discs;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// A project records the release of the game each version is made of (Project.Releases), what its mods install on: read from the game's files
// before creating it copies them, and when a version is unpacked again, which takes only the files of that release; a project made before
// they were recorded gets them from its game files when it opens. The game's files are found whatever the case of their folders
[Collection(ProjectCollection.Name)]
public sealed class ReleaseRecordTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _project.Dispose();
        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }
    }

    private string Elsewhere(string name) => Path.Combine(_elsewhere, name);

    // The startup's level select and a level, the game's archive order
    private FakeDisc Ps2Disc(string? release = DiscRelease.Ps2Pal101, int seed = 1, string text = "Hello")
    {
        var rat = new PS2AnyObject { Name = "RAT", FloatProperties = [1], IntProperties = [0, 255] };
        rat.SetID(0x54);
        var disc = new FakeDisc(GamePlatform.PS2, release, seed)
            .AddText("Startup\\LevelSelect.txt", "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n")
            .AddChunk("Levels\\Earth\\Hub\\Beach.rm2", rat)
            .AddText("Language\\English\\Text.txt", text);
        _disposables.Add(disc);
        return disc;
    }

    private FakeDisc XboxDisc(string? release = DiscRelease.XboxPal)
    {
        var disc = new FakeDisc(GamePlatform.Xbox, release)
            .AddText("Startup\\LevelSelect.txt", "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n")
            .AddText("Language\\English\\Text.txt", "Hola");
        _disposables.Add(disc);
        return disc;
    }

    // What the release of a disc is recorded as, worked out apart from what records it
    private static ReleaseRecord RecordOf(FakeDisc disc)
    {
        using var folder = FolderDisc.Open(disc.Folder);
        var name = DiscRelease.NameOf(disc.Release!);
        return new ReleaseRecord(disc.Platform.ToString(), disc.Release!, name, disc.Executable, disc.ExecutableSha256, DiscFingerprint.Compute(folder, disc.Platform));
    }

    private static async Task WaitWhile(Func<bool> busy, string what)
    {
        for (var waited = 0; waited < 60000 && busy(); waited += 20)
        {
            await Task.Delay(20);
        }

        Assert.False(busy(), $"Still {what} after a minute");
    }

    private static RetailUnpack Unpack(string destination, FakeDisc disc, params ReleaseRecord[] releases) => new()
    {
        Destination = destination, Versions = [disc.Platform], DiscFolders = new Dictionary<GamePlatform, string> { [disc.Platform] = disc.Folder }, Releases = releases
    };

    [Fact]
    public async Task CreatingAProjectRecordsTheReleasesOfTheGamesFilesItsMadeOf()
    {
        var ps2 = Ps2Disc();
        var xbox = XboxDisc(DiscRelease.XboxNtsc);
        var manager = new ProjectManager();
        try
        {
            manager.CreateProject("Made", _elsewhere, ps2.Folder, xbox.Folder, true);
            await WaitWhile(() => manager.IsCreatingProject, "creating the project");

            var created = Assert.IsType<TT_Lab.Project.Project>(manager.OpenedProject);
            Assert.True(manager.WorkableProject);
            Assert.Equal([RecordOf(ps2), RecordOf(xbox)], created.Releases);
            Assert.Equal("xbox-ntsc", created.ReleaseOf(GamePlatform.Xbox)!.Id);
            // In the project's file, read back as they were
            var file = Path.Combine(_elsewhere, "Made", "Made.tson");
            Assert.Equal("ps2-pal-1.01", (string)JObject.Parse(File.ReadAllText(file))["Releases"]![0]!["Id"]!);
            Assert.Equal(created.Releases, TT_Lab.Project.Project.ReadProjectFile(file).Releases);
            Assert.All(created.Releases, release => Assert.Empty(release.Problems("The release")));
        }
        finally
        {
            manager.CloseProject();
        }
    }

    // A version of files of no release TT Lab knows is made all the same, without a record: its mods can't be exported
    [Fact]
    public void UnpackingRecordsTheReleasesOfTheGamesFilesItKnows()
    {
        var ps2 = Ps2Disc();
        var unknown = Ps2Disc(null);

        var unpacked = _project.Manager.UnpackRetail(Unpack(Elsewhere("Known"), ps2));
        var unknownUnpacked = _project.Manager.UnpackRetail(Unpack(Elsewhere("Unknown"), unknown));

        Assert.Equal(RecordOf(ps2), unpacked.Releases[GamePlatform.PS2]);
        Assert.Empty(unknownUnpacked.Releases);
        Assert.True(Directory.Exists(Path.Combine(Elsewhere("Unknown"), "assets", RetailPackages.GlobalPs2, "Language")));
        // The other version's disc isn't the version's release
        var check = RetailReleases.TryRead(GamePlatform.Xbox, ps2.Folder, CancellationToken.None, out var why);
        Assert.Null(check);
        Assert.Contains("PS2 version's game files", why);
    }

    public static TheoryData<string?, int, string, string[]> Refused => new()
    {
        { DiscRelease.Ps2Ntsc100, 1, "Hello", ["are PS2 NTSC 1.00's, the project was made from PS2 PAL 1.01's"] },
        { DiscRelease.Ps2Pal101, 2, "Hello", ["isn't the one the project was made from", "SLES_525.68"] },
        { DiscRelease.Ps2Pal101, 1, "Hallo", ["not the files the project was made from (a modified disc or a bad dump)"] },
        { null, 1, "Hello", ["aren't PS2 PAL 1.01's, which the project was made from", "SYSTEM.CNF"] }
    };

    // Another release, another executable of the release, other files of it or files of no release: refused naming both before anything is
    // written, the project and the destination as they were
    [Theory]
    [MemberData(nameof(Refused))]
    public void UnpackingRefusesGameFilesThatArentTheProjectsRelease(string? release, int seed, string text, string[] expected)
    {
        var made = RecordOf(Ps2Disc());
        var other = Ps2Disc(release, seed, text);
        var destination = Elsewhere("Fresh");
        var directory = Directory.GetCurrentDirectory();

        var refusal = Assert.Throws<ProjectException>(() => _project.Manager.UnpackRetail(Unpack(destination, other, made)));

        foreach (var part in expected)
        {
            Assert.Contains(part, refusal.Message);
        }

        Assert.Contains(other.Folder, refusal.Message);
        Assert.False(Directory.Exists(destination));
        Assert.Same(_project.Project, _project.Manager.OpenedProject);
        Assert.False(_project.Manager.IsCreatingProject);
        Assert.Equal(directory, Directory.GetCurrentDirectory());
        // The project's own release with its own files is taken
        Assert.Equal(made, _project.Manager.UnpackRetail(Unpack(Elsewhere("Same"), Ps2Disc(), made)).Releases[GamePlatform.PS2]);
    }

    // A project made before releases were recorded gets them from the game's files it has once, when it opens: the next opening writes nothing
    [Fact]
    public async Task AProjectWithoutRecordsGetsThemWhenItOpens()
    {
        var disc = Ps2Disc();
        _project.Project.DiscContentPathPS2 = disc.Folder;
        _project.WriteRetail();
        Assert.Null(JObject.Parse(File.ReadAllText(_project.ProjectFile))["Releases"]!.First);

        var opened = await Open();

        Assert.Equal([RecordOf(disc)], opened.Releases);
        Assert.Equal([RecordOf(disc)], TT_Lab.Project.Project.ReadProjectFile(_project.ProjectFile).Releases);
        var written = File.ReadAllBytes(_project.ProjectFile);
        await Open();
        Assert.Equal(written, File.ReadAllBytes(_project.ProjectFile));
    }

    // A project file that can't be written opens all the same, without its records
    [Fact]
    public async Task AProjectWhoseFileCantBeWrittenOpensWithoutTheRecords()
    {
        _project.Project.DiscContentPathPS2 = Ps2Disc().Folder;
        _project.WriteRetail();
        var written = File.ReadAllBytes(_project.ProjectFile);
        File.SetAttributes(_project.ProjectFile, FileAttributes.ReadOnly);
        try
        {
            var opened = await Open();

            // Run as root the file takes the records anyway
            Assert.True(opened.Releases.Count == 0 && File.ReadAllBytes(_project.ProjectFile).SequenceEqual(written) || opened.Releases.Count == 1);
        }
        finally
        {
            File.SetAttributes(_project.ProjectFile, FileAttributes.Normal);
        }
    }

    // Shared without the game's packages, a project takes the game's files of the release it was made from alone: another release in the
    // preferences is asked about, the version showing the release it needs
    [Fact]
    public async Task ASharedProjectIsUnpackedFromItsReleasesGameFilesAlone()
    {
        var palDisc = Ps2Disc();
        var made = RecordOf(palDisc);
        _project.Project.RecordRelease(made);
        _project.WriteRetail();
        foreach (var package in RetailPackages.Names)
        {
            Directory.Delete(Path.Combine(_project.AssetsPath, package), true);
        }

        var ntsc = Ps2Disc(DiscRelease.Ps2Ntsc200);
        var check = RetailAssets.Of(_project.ProjectFile, "Test", _project.Project.Releases);
        Assert.Equal(made, check.Versions.Single(version => version.Platform == GamePlatform.PS2).Release);
        Assert.Contains("are PS2 NTSC 2.00's, the project was made from PS2 PAL 1.01's", RetailAssets.WhyNotDisc(GamePlatform.PS2, ntsc.Folder, made));
        Assert.Null(RetailAssets.WhyNotDisc(GamePlatform.PS2, palDisc.Folder, made));
        Assert.Null(RetailAssets.WhyNotDisc(GamePlatform.PS2, ntsc.Folder, null));
        Assert.Contains("doesn't have the PS2 disc's SYSTEM.CNF", RetailAssets.WhyNotDisc(GamePlatform.PS2, _elsewhere, made));

        var host = new AskingHost();
        var asking = new ProjectManager(host) { PreferredDiscFolder = platform => platform == GamePlatform.PS2 ? ntsc.Folder : null };
        Assert.True(asking.OpenProject(_project.Project.ProjectPath));
        await WaitWhile(() => asking.IsOpeningProject, "opening the project");
        var request = Assert.Single(host.Asked);
        Assert.Empty(request.Found);
        Assert.Equal(made, request.Check.Versions.Single(version => version.Platform == GamePlatform.PS2).Release);
        Assert.Null(asking.OpenedProject);

        var opened = await Open(palDisc.Folder);

        Assert.True(opened.GlobalPackagePS2.Enabled);
        Assert.Equal([made], opened.Releases);
    }

    // NTSC's archive is CRASH6/CRASH.BD, a disc copied by another program can have its folders in any case: the unpack read Crash6's and the
    // Xbox's Startup, Levels, Extras and Language folders by those names, and Linux didn't find them
    [Fact]
    public void TheGamesFilesAreFoundWhateverTheirCase()
    {
        var ps2 = Ps2Disc();
        var record = RecordOf(ps2);
        Directory.Move(Path.Combine(ps2.Folder, "Crash6"), Path.Combine(ps2.Folder, "crash6_"));
        Directory.Move(Path.Combine(ps2.Folder, "crash6_"), Path.Combine(ps2.Folder, "CRASH6"));
        File.Move(Path.Combine(ps2.Folder, "CRASH6", "Crash.BH"), Path.Combine(ps2.Folder, "CRASH6", "CRASH.BH"));
        File.Move(Path.Combine(ps2.Folder, "CRASH6", "Crash.BD"), Path.Combine(ps2.Folder, "CRASH6", "crash.bd"));
        var xbox = XboxDisc();
        Directory.Move(Path.Combine(xbox.Folder, "Startup"), Path.Combine(xbox.Folder, "STARTUP"));
        Directory.Move(Path.Combine(xbox.Folder, "Language"), Path.Combine(xbox.Folder, "language"));

        var unpacked = _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = Elsewhere("Fresh"), Versions = [GamePlatform.PS2, GamePlatform.Xbox],
            DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = ps2.Folder, [GamePlatform.Xbox] = xbox.Folder }
        });

        // The archive's fingerprint goes by its files whatever their case
        Assert.Equal(record, unpacked.Releases[GamePlatform.PS2]);
        Assert.True(Directory.Exists(Path.Combine(Elsewhere("Fresh"), "assets", RetailPackages.GlobalPs2, "Language")));
        // The Xbox's folders are named the game's way, like Windows found them
        Assert.Equal(["Startup\\LevelSelect.txt", "Language\\English\\Text.txt"], TT_Lab.Project.Project.GetXboxDiscFiles(xbox.Folder).Select(file => file.Path));
        Assert.True(Directory.Exists(Path.Combine(Elsewhere("Fresh"), "assets", RetailPackages.GlobalXbox, "Language", "English")));
    }

    // The project opened with a manager of its own, the game's files of the preferences those given
    private async Task<TT_Lab.Project.Project> Open(string? ps2Folder = null)
    {
        var manager = new ProjectManager { PreferredDiscFolder = platform => platform == GamePlatform.PS2 ? ps2Folder : null };
        try
        {
            Assert.True(manager.OpenProject(_project.Project.ProjectPath));
            await WaitWhile(() => manager.IsOpeningProject, "opening the project");
            return Assert.IsType<TT_Lab.Project.Project>(manager.OpenedProject);
        }
        finally
        {
            manager.StopTreeWatcher();
        }
    }

    private sealed class AskingHost : IProjectHost
    {
        public List<RetailDiscsRequest> Asked { get; } = [];

        public Task<bool> AskToMigrateAsync(string question) => Task.FromResult(false);

        public void TellMigrated(string summary)
        {
        }

        public Task<IReadOnlyDictionary<GamePlatform, string>?> AskForRetailDiscsAsync(RetailDiscsRequest request)
        {
            Asked.Add(request);
            return Task.FromResult<IReadOnlyDictionary<GamePlatform, string>?>(null);
        }

        public void ReportError(string title, string message)
        {
        }

        public void TellRetailFilesChanged(IReadOnlyCollection<string> paths)
        {
        }

        public Task<LegacySwitchOff> AskLegacySwitchOffAsync(int written) => Task.FromResult(LegacySwitchOff.Cancel);

        public IProgressSession ShowProgress(string title) => new LoggedProgress(title);

        public Task<IReadOnlyList<string>?> AskForModsAsync(MissingModsRequest request) => Task.FromResult<IReadOnlyList<string>?>(null);

        public Task<bool> AskPluginConsentAsync(PluginConsent consent) => Task.FromResult(false);
    }
}
