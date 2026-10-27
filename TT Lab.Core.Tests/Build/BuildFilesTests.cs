using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Build;

// What a program without TT Lab's menus builds a game with (the ModManager): the version's files into the build folder, then its image made
// of them and the disc's files
[Collection(ProjectCollection.Name)]
public sealed class BuildFilesTests : IDisposable
{
    private readonly TestProject _project = new();

    public BuildFilesTests()
    {
        var global = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(global.Name, "Startup"), Path.Combine(global.Name, "Language", "Code"));
        var defaultChunk = _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default");
        _project.GetFolder(global, "Startup").AddChild(defaultChunk);
        // A default chunk's file needs its particles, a level's without systems will do
        var particles = _project.Add(new Particles { Chunk = "startup/default" }, "Global Particles", Constants.LEVEL_PARTICLES_ITEM);
        particles.SetData(new ParticleData(particles));
        particles.Serialize(SerializationFlags.SaveData);
        defaultChunk.ChunkResources.Add(particles.URI);
        var english = _project.Add(new TextFile { GlobalPath = "Language/Code" }, "English");
        english.SetData(new TextFileData(english, "Hello"));
        _project.GetFolder(global, "Language", "Code").AddChild(english);
    }

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    // The IDs given to the animations of chunks the project doesn't have (an install's of other mods) are let go of by a build of what it has,
    // so the IDs the next animations get don't depend on what was built before; a chunk built alone (Play's) keeps them, the build folder can
    // still have those chunks
    [Fact]
    public void ABuildOfWhatTheProjectHasLetsGoOfTheAnimationIdsOfChunksItHasnt()
    {
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var ids = AnimationIds.Load(Project.ProjectPath, GamePlatform.PS2, []);
        var dance = ids.KeyOf([9, 9, 9]);
        var id = ids.IdOf(dance, 7, "Gone's dance").ToString("X");
        var cache = BuildCache.Load(Project.ProjectPath, _project.AssetManager);
        cache.AnimationIds = ids;
        var output = Path.Combine(Project.ProjectPath, "build", "archives", "Levels", "mods", "gone.rm2");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, "another install's chunk");
        cache.Record("chunk:res://Mod/levels/mods/gone", [], [output], animations: new Dictionary<string, UInt32> { [AnimationIds.DependencyOf(dance, 7)] = Convert.ToUInt32(id, 16) });
        cache.Save();
        ids.Save();
        bool StillGiven() => AnimationIds.Load(Project.ProjectPath, GamePlatform.PS2, []).StillGives(AnimationIds.DependencyOf(dance, 7), id);

        Project.PackChunk(_project.AssetManager.GetAllAssetsOf<LevelChunk>().Single().URI);
        Assert.True(StillGiven());

        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.False(StillGiven());
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void TheVersionsFilesAreWhatItsImageIsMadeOf()
    {
        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        Assert.Equal(Path.Combine(Project.ProjectPath, "build", "archives"), files);
        Assert.True(File.Exists(Path.Combine(files, "Startup", "Default.rm2")));
        Assert.Equal("Hello", File.ReadAllText(Path.Combine(files, "Language", "Code", "English.txt")));

        var disc = Path.Combine(Project.ProjectPath, "disc", "ps2");
        Directory.CreateDirectory(Path.Combine(disc, "Crash6"));
        File.WriteAllBytes(Path.Combine(disc, "SYSTEM.CNF"), [1]);
        using (var header = new BinaryWriter(File.Create(Path.Combine(disc, "Crash6", "Crash.BH"))))
        using (var data = File.Create(Path.Combine(disc, "Crash6", "Crash.BD")))
        {
            header.Write(0x501);
            new BHRecord { Path = "Startup\\Default.rm2", Offset = 0, Length = 1 }.Write(header);
            data.WriteByte(2);
        }

        var packed = new List<string>();
        Project.MakePs2Image = (folder, image) =>
        {
            packed.Add(folder);
            File.WriteAllBytes(image, []);
        };
        var image = Path.Combine(Project.ProjectPath, "build", "image", "Test.iso");
        Project.WritePs2Image(disc, files, Project.GetPs2StagingPath(), image);

        var staged = PS2BD.ReadRecords(Path.Combine(Project.GetPs2StagingPath(), "Crash6", "Crash.BH")).Select(record => record.Path).Order(StringComparer.Ordinal);
        Assert.Equal(["Language\\Code\\English.txt", "Startup\\Default.rm2"], staged);
        Assert.Equal([Project.GetPs2StagingPath()], packed);
        Assert.True(File.Exists(image));
        // The disc's archive is the game's
        Assert.Equal([2], File.ReadAllBytes(Path.Combine(disc, "Crash6", "Crash.BD")));
    }

    // The folder has the version's files and nothing else: what's left of a chunk the project no longer has (an install's of other mods) goes,
    // with the folders that leaves empty, and the files the build keeps stay as they were
    [Fact]
    public void TheFolderHasNothingOfChunksTheProjectNoLongerHas()
    {
        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var defaultChunk = Path.Combine(files, "Startup", "Default.rm2");
        var built = File.GetLastWriteTimeUtc(defaultChunk);
        var gone = Path.Combine(files, "Levels", "mods", "crabland");
        Directory.CreateDirectory(Path.GetDirectoryName(gone)!);
        File.WriteAllBytes($"{gone}.rm2", [1]);
        File.WriteAllBytes($"{gone}.sm2", [1]);
        File.WriteAllBytes(Path.Combine(files, "Language", "Code", "French.txt"), [1]);

        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        Assert.False(Directory.Exists(Path.Combine(files, "Levels", "mods")));
        Assert.True(Directory.Exists(Path.Combine(files, "Levels")));
        Assert.Equal(["English.txt"], Directory.GetFiles(Path.Combine(files, "Language", "Code")).Select(Path.GetFileName));
        Assert.Equal(built, File.GetLastWriteTimeUtc(defaultChunk));
    }

    [Fact]
    public void ACancelledBuildStopsBeforeWritingAnything()
    {
        Assert.Throws<OperationCanceledException>(() => Project.BuildFiles(GamePlatform.PS2, new CancellationToken(true)));
        Assert.False(File.Exists(Path.Combine(Project.ProjectPath, "build", "archives", "Startup", "Default.rm2")));
    }

    [Fact]
    public void AVersionWhoseGamesPackageIsOffIsntBuilt()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => Project.BuildFiles(GamePlatform.Xbox, CancellationToken.None));

        Assert.Contains(Project.GlobalPackageXbox.Name, refusal.Message);
    }
}
