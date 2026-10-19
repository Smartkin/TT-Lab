using TT_Lab.Assets;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Build;

// A chunk a build profile leaves out and that was never built is taken from an archive, the PS2 archive is made of the build folder alone
// and needs every chunk. Builds wrote their archive over the game's in the disc folder, which then had the last build's or the game's own;
// the last build's is in its staging folder now and read first, the game's own stays in the disc folder. Play takes its files the same way
[Collection(ProjectCollection.Name)]
public sealed class DiscArchiveTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private string Disc => Path.Combine(Project.ProjectPath, "disc", "ps2");

    private string FilesPath => Path.Combine(Project.ProjectPath, "build", "archives");

    private LevelChunk AddChunk(string path)
    {
        return _project.Add(new LevelChunk { AdditionalPath = path }, path.Split('/')[^1]);
    }

    private string[] Outputs(string name)
    {
        return [Path.Combine(FilesPath, "Levels", "earth", "hub", $"{name}.rm2"), Path.Combine(FilesPath, "Levels", "earth", "hub", $"{name}.sm2")];
    }

    // The header's records (a path, where its file is in the data and how long), the files one after the other in the data
    private static void WriteArchive(string folder, params (string Path, byte[] Bytes)[] files)
    {
        WriteArchive(folder, "Crash6", "Crash.BH", "Crash.BD", files);
    }

    private static void WriteArchive(string folder, string crash6, string header, string data, params (string Path, byte[] Bytes)[] files)
    {
        Directory.CreateDirectory(Path.Combine(folder, crash6));
        using var headerWriter = new BinaryWriter(File.Create(Path.Combine(folder, crash6, header)));
        using var dataFile = File.Create(Path.Combine(folder, crash6, data));
        headerWriter.Write(0x501);
        foreach (var (path, bytes) in files)
        {
            new BHRecord { Path = path, Offset = (int)dataFile.Position, Length = bytes.Length }.Write(headerWriter);
            dataFile.Write(bytes);
        }
    }

    [Fact]
    public void LeftOutChunksNeverBuiltComeFromTheLastBuildsArchiveThenTheGames()
    {
        var beach = AddChunk("levels/earth/hub/beach");
        var cave = AddChunk("levels/earth/hub/cave");
        var fort = AddChunk("levels/earth/hub/fort");
        var lagoon = AddChunk("levels/earth/hub/lagoon");
        Project.DiscContentPathPS2 = Disc;
        // The game's archive names them its own way, the last build had the beach built again and a chunk made in TT Lab
        WriteArchive(Disc, ("Startup\\Default.rm2", [9]), ("Levels\\Earth\\Hub\\beach.rm2", [1]), ("Levels\\Earth\\Hub\\beach.sm2", [2]),
            ("Levels\\Earth\\Hub\\cave.rm2", [3]), ("Levels\\Earth\\Hub\\cave.sm2", [4]));
        WriteArchive(Project.GetPs2StagingPath(), ("Levels\\earth\\hub\\beach.rm2", [5]), ("Levels\\earth\\hub\\beach.sm2", [6]),
            ("Levels\\earth\\hub\\fort.rm2", [7]), ("Levels\\earth\\hub\\fort.sm2", [8]));
        var excluded = new HashSet<LabURI> { beach.URI, cave.URI, fort.URI, lagoon.URI };
        var leftOut = new TT_Lab.Project.Project.LeftOutChunks(excluded, GamePlatform.PS2, FilesPath, Project.Ps2ArchiveFolders());

        Assert.True(leftOut.Contains(beach));
        Assert.True(leftOut.Keep(beach, Outputs("beach")));
        Assert.Equal([5], File.ReadAllBytes(Outputs("beach")[0]));
        Assert.Equal([6], File.ReadAllBytes(Outputs("beach")[1]));
        Assert.True(leftOut.Keep(cave, Outputs("cave")));
        Assert.Equal([3], File.ReadAllBytes(Outputs("cave")[0]));
        Assert.Equal([4], File.ReadAllBytes(Outputs("cave")[1]));
        Assert.True(leftOut.Keep(fort, Outputs("fort")));
        Assert.Equal([7], File.ReadAllBytes(Outputs("fort")[0]));

        // In neither, it has to be written
        Assert.False(leftOut.Keep(lagoon, Outputs("lagoon")));
        Assert.False(File.Exists(Outputs("lagoon")[0]));

        // Built before, its files stay as they are
        File.WriteAllBytes(Outputs("beach")[0], [10]);
        Assert.True(leftOut.Keep(beach, Outputs("beach")));
        Assert.Equal([10], File.ReadAllBytes(Outputs("beach")[0]));

        // The Xbox game takes the disc's files itself
        var xbox = new TT_Lab.Project.Project.LeftOutChunks(excluded, GamePlatform.Xbox, FilesPath, []);
        Assert.True(xbox.Keep(lagoon, Outputs("lagoon")));
        Assert.False(File.Exists(Outputs("lagoon")[0]));
    }

    [Fact]
    public void BeforeTheFirstBuildTheGamesArchiveIsTheOneThere()
    {
        var beach = AddChunk("levels/earth/hub/beach");
        Project.DiscContentPathPS2 = Disc;
        WriteArchive(Disc, ("Levels\\Earth\\Hub\\beach.rm2", [1]), ("Levels\\Earth\\Hub\\beach.sm2", [2]));
        Assert.Equal(Disc, Project.Ps2ArchiveFolder());

        var leftOut = new TT_Lab.Project.Project.LeftOutChunks(new HashSet<LabURI> { beach.URI }, GamePlatform.PS2, FilesPath, Project.Ps2ArchiveFolders());
        Assert.True(leftOut.Keep(beach, Outputs("beach")));
        Assert.Equal([1], File.ReadAllBytes(Outputs("beach")[0]));

        // Once a build made one, Play takes the files of the last build's
        WriteArchive(Project.GetPs2StagingPath(), ("Levels\\earth\\hub\\beach.rm2", [5]));
        Assert.Equal(Project.GetPs2StagingPath(), Project.Ps2ArchiveFolder());
    }

    [Fact]
    public void AnNtscDiscsArchiveIsFound()
    {
        var ntsc = Path.Combine(_project.Root, "ntsc");
        WriteArchive(ntsc, "CRASH6", "CRASH.BH", "CRASH.BD", ("LEVELS\\EARTH\\HUB\\BEACH.RM2", [1, 2]));

        var archive = DiscArchive.Open(ntsc);

        Assert.NotNull(archive);
        Assert.True(DiscArchive.IsIn(ntsc));
        Assert.True(archive.Contains("Levels/earth/hub/beach.rm2"));
        Assert.Equal(Path.Combine(ntsc, "CRASH6", "CRASH.BD"), archive.DataPath);
    }

    [Fact]
    public void AFolderWithoutAWholeArchiveHasNoneToTakeFrom()
    {
        Assert.Null(DiscArchive.Open(null));
        Assert.Null(DiscArchive.Open(Path.Combine(_project.Root, "nowhere")));
        Assert.False(DiscArchive.IsIn(Path.Combine(_project.Root, "nowhere")));

        var headerOnly = Path.Combine(_project.Root, "header only");
        WriteArchive(headerOnly);
        File.Delete(Path.Combine(headerOnly, "Crash6", "Crash.BD"));
        Assert.Null(DiscArchive.Open(headerOnly));
        Assert.False(DiscArchive.IsIn(headerOnly));

        // A header telling of more than its data has (one of them written over another's), whatever's there isn't the file
        var mismatched = Path.Combine(_project.Root, "mismatched");
        WriteArchive(mismatched, ("Levels\\Earth\\Hub\\beach.rm2", [1, 2, 3]));
        File.WriteAllBytes(Path.Combine(mismatched, "Crash6", "Crash.BD"), [1]);
        Assert.Null(DiscArchive.Open(mismatched));
    }
}
