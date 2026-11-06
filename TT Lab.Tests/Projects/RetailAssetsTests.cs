using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Splat;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// A project shared without the game's assets (a repository can't have them) has its own packages but not Global PS2, PS2, Global XBOX and
// XBOX: the versions its packages link to are needed, unpacked from the game's files when it opens, from the preferences' folders without
// asking when they have the game's files. A project opened from another folder than the one it was made in is where it's opened
[Collection(ProjectCollection.Name)]
public sealed class RetailAssetsTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly List<string> _temporary = [];
    private readonly List<FakeDisc> _discs = [];

    public void Dispose()
    {
        foreach (var directory in _temporary.Where(Directory.Exists))
        {
            Directory.Delete(directory, true);
        }

        foreach (var disc in _discs)
        {
            disc.Dispose();
        }

        _project.Dispose();
    }

    private string ProjectFile => Path.Combine(_project.Project.ProjectPath, "Test.tson");

    private string Assets => Path.Combine(_project.Project.ProjectPath, "assets");

    // Shared without the game's packages
    private void TakeOutTheGamesPackages(params string[] packages)
    {
        _project.Project.Serialize();
        foreach (var package in packages.Length > 0 ? packages : RetailPackages.Names)
        {
            Directory.Delete(Path.Combine(Assets, package), true);
        }
    }

    private void WriteOwnFile(string package, string name, string text)
    {
        var directory = Path.Combine(Assets, package, "GameObject");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name), text);
    }

    private string Disc(GamePlatform platform)
    {
        var disc = new FakeDisc(platform);
        _discs.Add(disc);
        return disc.Folder;
    }

    private static RetailAssets.Version VersionOf(RetailAssets.Check check, GamePlatform platform) => check.Versions.Single(version => version.Platform == platform);

    // The game's packages under the names TT Lab 1.x and the first builds of 2.0.0 gave them, after the project
    private void NameTheGamesPackagesAfterTheProject()
    {
        _project.Project.Serialize();
        foreach (var name in RetailPackages.Names)
        {
            var named = Path.Combine(Assets, $"{name}_Test");
            Directory.Move(Path.Combine(Assets, name), named);
            File.Move(Path.Combine(named, $"{name}.json"), Path.Combine(named, $"{name}_Test.json"));
        }
    }

    private void WriteVersion(string version)
    {
        var file = JsonNode.Parse(File.ReadAllText(ProjectFile))!;
        file["Version"] = version;
        File.WriteAllText(ProjectFile, file.ToJsonString());
    }

    // Opened with the game's files in the preferences, which a project of this TT Lab without the game's packages gets them unpacked from
    // without asking
    private async Task<Host> OpenWithTheGamesFilesAtHand()
    {
        var host = new Host();
        var disc = Disc(GamePlatform.PS2);
        var manager = new ProjectManager(host) { PreferredDiscFolder = platform => platform == GamePlatform.PS2 ? disc : null };

        Assert.True(manager.OpenProject(_project.Project.ProjectPath));
        for (var waited = 0; waited < 20000 && manager.IsOpeningProject; waited += 20)
        {
            await Task.Delay(20);
        }

        Assert.False(manager.IsOpeningProject);
        Assert.Null(manager.OpenedProject);
        return host;
    }

    private sealed class Host : IProjectHost
    {
        public List<string> Errors { get; } = [];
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

        public void ReportError(string title, string message) => Errors.Add(message);

        public void TellRetailFilesChanged(IReadOnlyCollection<string> paths)
        {
        }

        public Task<LegacySwitchOff> AskLegacySwitchOffAsync(int written) => Task.FromResult(LegacySwitchOff.Cancel);

        public IProgressSession ShowProgress(string title) => new LoggedProgress(title);

        public Task<IReadOnlyList<string>?> AskForModsAsync(MissingModsRequest request) => Task.FromResult<IReadOnlyList<string>?>(null);

        public Task<bool> AskPluginConsentAsync(PluginConsent consent) => Task.FromResult(false);
    }

    [Fact]
    public void TheVersionsTheProjectsPackagesLinkToAreNeeded()
    {
        TakeOutTheGamesPackages();
        // The project's own package depends on every version's packages whatever it has
        var check = RetailAssets.Of(ProjectFile, "Test");
        Assert.Null(check.Problem);
        Assert.True(check.IsMissingAny);
        Assert.All(check.Versions, version => Assert.True(version.Missing));
        Assert.All(check.Versions, version => Assert.False(version.Required));

        // Packages whose names only start like a version's package's, and the names TT Lab 1.x gave the game's packages, need neither version
        foreach (var package in new[] { "PS2 mod", "XBOX Remix" })
        {
            WriteOwnFile(package, "Crate.data", $"{{\"ObjectId\":{{\"_uri\":\"res://{package}/GameObject/CRATE\"}},\"Old\":[\"res://XBOX_Test/x\",\"res://Global PS2_Test/y\"]}}");
            File.WriteAllText(Path.Combine(Assets, package, $"{package}.json"), $"{{\"URI\":{{\"_uri\":\"res://{package}\"}},\"Dependencies\":[{{\"_uri\":\"res://Test\"}}]}}");
        }

        Assert.All(RetailAssets.Of(ProjectFile, "Test").Versions, version => Assert.False(version.Required));

        WriteOwnFile("Test", "Crate.data", "{\"ObjectId\":{\"_uri\":\"res://Global PS2/GameObject/CRATE\"}}");
        check = RetailAssets.Of(ProjectFile, "Test");
        Assert.True(VersionOf(check, GamePlatform.PS2).Required);
        Assert.False(VersionOf(check, GamePlatform.Xbox).Required);

        // A package of the project depending on a version's package needs it
        Directory.CreateDirectory(Path.Combine(Assets, "Mod"));
        File.WriteAllText(Path.Combine(Assets, "Mod", "Mod.json"), "{\"Dependencies\":[{\"_uri\":\"res://XBOX\"}]}");
        Assert.All(RetailAssets.Of(ProjectFile, "Test").Versions, version => Assert.True(version.Required));
    }

    [Fact]
    public void AProjectWithTheGamesPackagesNeedsNothingAndOneWithHalfOfAVersionsCantGetThemBack()
    {
        _project.Project.Serialize();
        Assert.False(RetailAssets.Of(ProjectFile, "Test").IsMissingAny);

        TakeOutTheGamesPackages(RetailPackages.Ps2);
        Assert.Contains("but not PS2", RetailAssets.Of(ProjectFile, "Test").Problem);
    }

    [Fact]
    public void ThePreferencesFoldersDoWhenTheyHaveWhatsNeeded()
    {
        TakeOutTheGamesPackages();
        WriteOwnFile("Test", "Crate.data", "\"res://PS2/GameObject/CRATE\"");
        var check = RetailAssets.Of(ProjectFile, "Test");
        var ps2 = Disc(GamePlatform.PS2);
        var xbox = Disc(GamePlatform.Xbox);

        Assert.True(RetailAssets.IsDisc(GamePlatform.PS2, ps2));
        Assert.False(RetailAssets.IsDisc(GamePlatform.PS2, xbox));
        Assert.False(RetailAssets.IsDisc(GamePlatform.Xbox, null));
        // The PS2 version is needed, the Xbox one isn't
        var onlyXbox = RetailAssets.FromPreferences(check, platform => platform == GamePlatform.Xbox ? xbox : AppContext.BaseDirectory);
        Assert.Equal([GamePlatform.Xbox], onlyXbox.Keys);
        Assert.False(RetailAssets.Suffice(check, onlyXbox));
        var both = RetailAssets.FromPreferences(check, platform => platform == GamePlatform.Xbox ? xbox : ps2);
        Assert.True(RetailAssets.Suffice(check, both));
        Assert.True(RetailAssets.Suffice(check, new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = ps2 }));

        // Packages that need neither take either
        File.Delete(Path.Combine(Assets, "Test", "GameObject", "Crate.data"));
        check = RetailAssets.Of(ProjectFile, "Test");
        Assert.True(RetailAssets.Suffice(check, onlyXbox));
        Assert.False(RetailAssets.Suffice(check, new Dictionary<GamePlatform, string>()));
    }

    [AvaloniaFact]
    public async Task OpeningAProjectWithoutTheGamesPackagesAsksForTheGamesFiles()
    {
        TakeOutTheGamesPackages();
        WriteOwnFile("Test", "Crate.data", "\"res://Global PS2/GameObject/CRATE\"");
        var before = File.ReadAllBytes(ProjectFile);
        var manager = Locator.Current.GetService<ProjectManager>()!;
        LogPanel.Attach(new LogViewModel(new TestProject.NullEventAggregator(), manager));
        var asked = new List<RetailDiscsRequest>();
        manager.PreferredDiscFolder = _ => AppContext.BaseDirectory;
        manager.AskForRetailDiscs = request =>
        {
            asked.Add(request);
            return Task.FromResult<IReadOnlyDictionary<GamePlatform, string>?>(null);
        };
        manager.OpenedProject = null;

        manager.OpenProject(_project.Project.ProjectPath);
        for (var waited = 0; waited < 20000 && asked.Count == 0; waited += 20)
        {
            await Task.Delay(20);
        }

        await Task.Delay(200);
        var request = Assert.Single(asked);
        Assert.True(VersionOf(request.Check, GamePlatform.PS2) is { Missing: true, Required: true });
        Assert.True(VersionOf(request.Check, GamePlatform.Xbox) is { Missing: true, Required: false });
        Assert.Empty(request.Found);
        // Cancelled, it isn't opened and nothing is written
        Assert.Null(manager.OpenedProject);
        Assert.Equal(before, File.ReadAllBytes(ProjectFile));
        Assert.False(Directory.Exists(Path.Combine(Assets, RetailPackages.GlobalPs2)));
        LogPanel.Attach(null);
    }

    // A program without TT Lab's dialogues has nobody to ask for the game's files (the core's headless host), the project doesn't open
    [Fact]
    public async Task WithNobodyToAskForTheGamesFilesTheProjectDoesntOpen()
    {
        TakeOutTheGamesPackages();
        WriteOwnFile("Test", "Crate.data", "\"res://Global PS2/GameObject/CRATE\"");
        var before = File.ReadAllBytes(ProjectFile);
        var manager = new ProjectManager { PreferredDiscFolder = _ => AppContext.BaseDirectory };

        Assert.True(manager.OpenProject(_project.Project.ProjectPath));
        for (var waited = 0; waited < 20000 && manager.IsOpeningProject; waited += 20)
        {
            await Task.Delay(20);
        }

        Assert.False(manager.IsOpeningProject);
        Assert.Null(manager.OpenedProject);
        Assert.Equal(before, File.ReadAllBytes(ProjectFile));
        Assert.False(Directory.Exists(Path.Combine(Assets, RetailPackages.GlobalPs2)));
    }

    // A project of TT Lab 1.x isn't opened, and nothing is unpacked into it first: its game's packages were named after it, missing or not
    // they aren't the ones 2.0.0 has. Shared without them, it had them unpacked into it before its reading refused it
    [Fact]
    public async Task AProjectOfTtLabOneWithoutTheGamesPackagesIsntGivenThem()
    {
        TakeOutTheGamesPackages();
        WriteOwnFile("Test", "Crate.data", "\"res://Global PS2_Test/GameObject/CRATE\"");
        WriteVersion("1.1.0");
        var before = File.ReadAllBytes(ProjectFile);

        var host = await OpenWithTheGamesFilesAtHand();

        Assert.Contains("1.1.0", Assert.Single(host.Errors));
        Assert.Empty(host.Asked);
        // The game's files weren't copied into it
        Assert.False(Directory.Exists(Path.Combine(_project.Project.ProjectPath, "disc", "ps2")));
        Assert.All(RetailPackages.Names, name => Assert.False(Directory.Exists(Path.Combine(Assets, name))));
        Assert.Equal(before, File.ReadAllBytes(ProjectFile));
    }

    // A project of the builds before chunks kept their assets in their files is refused by its reading, nothing is unpacked into it first
    [Theory]
    [InlineData("assets/Test/PS2/levels/beach/ObjectInstance/Layout_0/Crab.json",
        """{ "Type": "TT_Lab.Assets.Instance.ObjectInstance", "Chunk": "levels/beach", "Package": { "_uri": "res://Test" }, "Extends": { "_uri": "res://PS2" } }""")]
    [InlineData("assets/Test/PS2/levels/beach/beach.override", """{ "Format": 1, "Asset": { "_uri": "res://PS2/levels/beach/beach" }, "Type": "TT_Lab.Assets.LevelChunk" }""")]
    public async Task AProjectOfAnEarlierBuildWithoutTheGamesPackagesIsntGivenThem(string file, string text)
    {
        TakeOutTheGamesPackages();
        var path = Path.Combine(_project.Project.ProjectPath, file.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        var before = File.ReadAllBytes(ProjectFile);

        var host = await OpenWithTheGamesFilesAtHand();

        Assert.Contains("Create the project again", Assert.Single(host.Errors));
        Assert.Empty(host.Asked);
        Assert.False(Directory.Exists(Path.Combine(_project.Project.ProjectPath, "disc", "ps2")));
        Assert.All(RetailPackages.Names, name => Assert.False(Directory.Exists(Path.Combine(Assets, name))));
        Assert.Equal(before, File.ReadAllBytes(ProjectFile));
    }

    // The first builds of 2.0.0 named them after the project as well: such a project is made again, not given a second copy of them
    [Fact]
    public async Task AProjectWhoseGamesPackagesAreNamedAfterItIsntGivenThemAgain()
    {
        NameTheGamesPackagesAfterTheProject();

        var check = RetailAssets.Of(ProjectFile, "Test");
        Assert.Contains("Global PS2_Test", check.Problem);
        Assert.Contains("Create the project again", check.Problem);
        var host = await OpenWithTheGamesFilesAtHand();

        Assert.Equal(check.Problem, Assert.Single(host.Errors));
        // The game's files weren't copied into it
        Assert.False(Directory.Exists(Path.Combine(_project.Project.ProjectPath, "disc", "ps2")));
        Assert.All(RetailPackages.Names, name => Assert.False(Directory.Exists(Path.Combine(Assets, name))));
    }

    // A package of the project named like that is the project's own: it's named so as typed
    [Fact]
    public void APackageOfTheProjectNamedLikeTheGamesUsedToBeIsTheProjects()
    {
        TakeOutTheGamesPackages();
        Directory.CreateDirectory(Path.Combine(Assets, "PS2_Test"));
        File.WriteAllText(Path.Combine(Assets, "PS2_Test", "PS2_Test.json"), "{\"InvariantName\":\"PS2_Test\",\"URI\":{\"_uri\":\"res://PS2_Test\"}}");

        var check = RetailAssets.Of(ProjectFile, "Test");

        Assert.Null(check.Problem);
        Assert.All(check.Versions, version => Assert.True(version.Missing));
    }

    // The game's files go into the project's disc folder by their place on the disc, the disc's folder given with a separator at its end
    // or without: without one the PS2 disc's folders went to the root of the file system
    [Fact]
    public void TheGamesFilesAreCopiedIntoTheProjectsDiscFolder()
    {
        var disc = Disc(GamePlatform.PS2);
        Directory.CreateDirectory(Path.Combine(disc, "Crash6"));
        File.WriteAllText(Path.Combine(disc, "Crash6", "Crash.BH"), "header");
        var xbox = Disc(GamePlatform.Xbox);
        Directory.CreateDirectory(Path.Combine(xbox, "Startup"));
        File.WriteAllText(Path.Combine(xbox, "Startup", "Default.rmx"), "chunk");
        var project = _project.Project;
        project.DiscContentPathPS2 = disc;
        project.DiscContentPathXbox = xbox + Path.DirectorySeparatorChar;

        project.CopyDiscContents();

        Assert.Equal("header", File.ReadAllText(Path.Combine(project.ProjectPath, "disc", "ps2", "Crash6", "Crash.BH")));
        Assert.True(File.Exists(Path.Combine(project.ProjectPath, "disc", "ps2", "SYSTEM.CNF")));
        Assert.Equal("chunk", File.ReadAllText(Path.Combine(project.ProjectPath, "disc", "xbox", "Startup", "Default.rmx")));
        Assert.Equal($"{project.ProjectPath}/disc/ps2", project.DiscContentPathPS2);
        Assert.Equal($"{project.ProjectPath}/disc/xbox", project.DiscContentPathXbox);
    }

    [Fact]
    public void AProjectOpenedFromAnotherFolderIsWhereItsOpened()
    {
        var project = _project.Project;
        project.DiscContentPathPS2 = Path.Combine(project.ProjectPath, "disc", "ps2");
        project.DiscContentPathXbox = "/somewhere/else/xbox";
        project.Serialize();
        var elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"), "cloned repository");
        _temporary.Add(Path.GetDirectoryName(elsewhere)!);
        Directory.CreateDirectory(elsewhere);
        File.Copy(ProjectFile, Path.Combine(elsewhere, "Test.tson"));

        var opened = TT_Lab.Project.Project.ReadProjectFile(Path.Combine(elsewhere, "Test.tson"));

        Assert.Equal(elsewhere, opened.ProjectPath);
        Assert.Equal(Path.GetDirectoryName(elsewhere), opened.Path);
        Assert.Equal("Test", opened.Name);
        // The game's files copied into it are in its disc folder, what's elsewhere stays there
        Assert.Equal(Path.Combine(elsewhere, "disc", "ps2"), opened.DiscContentPathPS2);
        Assert.Equal("/somewhere/else/xbox", opened.DiscContentPathXbox);
    }

    // The project's file has the paths of the system it was made on: Linux took a Windows path for the name of one file, and the disc
    // folders of a project made there were lost. Copying the disc wrote its folder after the project's with a slash, and Windows doesn't
    // tell names apart by case
    [Theory]
    [InlineData(@"C:\Users\Someone\TT Projects", @"c:\users\someone\TT Projects\Test/disc/ps2", @"D:\Twinsanity\Xbox")]
    [InlineData("/home/someone/TT Projects", "/home/someone/TT Projects/Test/disc/ps2", "/mnt/discs/Twinsanity Xbox")]
    public void DiscFoldersOfAProjectMadeOnEitherSystemAreWhereItsOpened(string madeIn, string ps2, string xbox)
    {
        _project.Project.Serialize();
        var file = JsonNode.Parse(File.ReadAllText(ProjectFile))!;
        file["Path"] = madeIn;
        file["DiscContentPathPS2"] = ps2;
        file["DiscContentPathXbox"] = xbox;
        var elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"), "Test");
        _temporary.Add(Path.GetDirectoryName(elsewhere)!);
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "Test.tson"), file.ToJsonString());

        var opened = TT_Lab.Project.Project.ReadProjectFile(Path.Combine(elsewhere, "Test.tson"));

        Assert.Equal(elsewhere, opened.ProjectPath);
        Assert.Equal(Path.Combine(elsewhere, "disc", "ps2"), opened.DiscContentPathPS2);
        Assert.Equal(xbox, opened.DiscContentPathXbox);
    }
}
