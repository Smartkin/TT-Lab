using System.Buffers.Binary;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Pcsx2;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.Tests.Tools;

// The recorded cutscenes' fixes of the PS2 releases' executables (CutscenePatch): where they go in each release, the CRC they keep, the
// executables they refuse (NTSC 1.00 has none: its game stops when a cutscene's camera plays, and builds refuse its cutscenes, see
// CutsceneBuildTests), Play putting them in for a project's cutscenes and Build ISO for builds with CutScene\*.cts files, and the engines'
// executables that play cutscenes without them. Made-up executables of the releases' words where the fixes go
public sealed class CutscenePatchTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("TTLabCutscenePatch_").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    // Each release's QueueObjectMovie, StartReadCutscene (the cutscene module, PAL less 0x858 in NTSC 2.00) and the never called ParseTokens
    // of SetWobble the code goes into (654 words)
    public static TheoryData<string, uint, uint, uint> Releases => new()
    {
        { GameRelease.Pal.Name, 0x29E5F8, 0x29AA10, 0x21BF48 },
        { GameRelease.Ntsc200.Name, 0x29DDA0, 0x29A1B8, 0x21B7B8 }
    };

    private static GameRelease Release(string name) => GameRelease.All.Single(release => release.Name == name);

    private static uint WordAt(byte[] elf, uint address) => BinaryPrimitives.ReadUInt32LittleEndian(elf.AsSpan(GameExecutable.FileOffset(elf, address)));

    // A j or jal's target
    private static uint Target(uint instruction) => (instruction & 0x3FFFFFF) << 2;

    [Theory]
    [MemberData(nameof(Releases))]
    public void TheFixesGoWhereTheReleasesCodeIsAndKeepItsCrc(string name, uint queueObjectMovie, uint startReadCutscene, uint cave)
    {
        var release = Release(name);
        var retail = TestElf.CutsceneRetail(release);

        var patched = CutscenePatch.Apply(release, retail);

        Assert.Equal(retail.Length, patched.Length);
        Assert.Equal(release.Crc, GameExecutable.Crc(patched));
        var words = CutscenePatch.Of(release).Words;
        foreach (var word in words)
        {
            Assert.Equal(word.Patched, WordAt(patched, word.Address));
            BinaryPrimitives.WriteUInt32LittleEndian(patched.AsSpan(GameExecutable.FileOffset(patched, word.Address)), word.Retail);
        }

        // Nothing else changed
        Assert.Equal(retail, patched);
        var caveEnd = cave + 654 * 4;
        var module = (Start: queueObjectMovie - 0x29E5F8 + 0x29A068, End: queueObjectMovie - 0x29E5F8 + 0x29F620);
        Assert.All(words, word => Assert.True(word.Address >= cave && word.Address < caveEnd || word.Address >= module.Start && word.Address < module.End,
            $"{word.Address:X} is neither the cave's nor the cutscene module's"));
        // QueueObjectMovie jumps into the cave, its delay slot emptied; StartReadCutscene asks the cave's code whether the music's ready
        var queue = words.Single(word => word.Address == queueObjectMovie);
        Assert.Equal(2u, queue.Patched >> 26);
        Assert.InRange(Target(queue.Patched), cave, caveEnd - 4);
        Assert.Equal(0u, words.Single(word => word.Address == queueObjectMovie + 4).Patched);
        var musicReady = words.Single(word => word.Address == startReadCutscene + 0x24);
        Assert.Equal(3u, musicReady.Patched >> 26);
        Assert.InRange(Target(musicReady.Patched), cave, caveEnd - 4);
    }

    [Fact]
    public void NtscOneHundredHasNoFixes()
    {
        var refusal = Assert.Throws<InvalidDataException>(() => CutscenePatch.Of(GameRelease.Ntsc100));
        Assert.Equal("The recorded cutscenes' fixes are only made for PAL 1.01 and NTSC 2.00, not NTSC 1.00", refusal.Message);
        Assert.Throws<InvalidDataException>(() => CutscenePatch.Apply(GameRelease.Ntsc100, TestElf.WithCrc(TestElf.RetailLike(GameRelease.Ntsc100), GameRelease.Ntsc100.Crc)));
    }

    [Fact]
    public void ExecutablesOfNoReleaseOrOtherCodeAreRefused()
    {
        Assert.Same(GameRelease.Ntsc200, CutscenePatch.ReleaseOf(TestElf.CutsceneRetail(GameRelease.Ntsc200)));
        Assert.Throws<InvalidDataException>(() => CutscenePatch.ReleaseOf(TinyIso.BalancedExecutable(0x12345678)));
        // Another release's, and the release's CRC with other code where the fixes go
        Assert.Throws<InvalidDataException>(() => CutscenePatch.Apply(GameRelease.Pal, TestElf.CutsceneRetail(GameRelease.Ntsc200)));
        var other = TestElf.RetailLike(GameRelease.Pal);
        Assert.Throws<InvalidDataException>(() => CutscenePatch.Apply(GameRelease.Pal, TestElf.WithCrc(other, GameRelease.Pal.Crc)));
        Assert.Throws<InvalidDataException>(() => CutscenePatch.Apply(GameRelease.Pal, TinyIso.BalancedExecutable(GameRelease.Pal.Crc)));
    }

    [Fact]
    public void OnlyCutsceneFilesOfTheCutscenesFolderCount()
    {
        var folder = Path.Combine(_root, "files");
        Assert.False(CutscenePatch.HasCutscenes(folder));
        Write(Path.Combine(folder, "Levels", "Earth", "beach.cts"));
        Write(Path.Combine(folder, "CutScene", "notes.txt"));
        Assert.False(CutscenePatch.HasCutscenes(folder));

        Write(Path.Combine(folder, "CutScene", "_000_000.cts"));
        Assert.True(CutscenePatch.HasCutscenes(folder));
        // Play's folder has the game's paths in upper case
        var play = Path.Combine(_root, "pcsx2");
        Write(Path.Combine(play, "CUTSCENE", "_012_001.CTS"));
        Assert.True(CutscenePatch.HasCutscenes(play));
    }

    private static void Write(string path, params byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static void WriteArchive(string discPath, params (string Path, byte[] Bytes)[] files)
    {
        var crash6 = Path.Combine(discPath, "Crash6");
        Directory.CreateDirectory(crash6);
        using var header = new BinaryWriter(File.Create(Path.Combine(crash6, "Crash.BH")));
        using var data = File.Create(Path.Combine(crash6, "Crash.BD"));
        header.Write(0x501);
        foreach (var (path, bytes) in files)
        {
            new BHRecord { Path = path, Offset = (int)data.Position, Length = bytes.Length }.Write(header);
            data.Write(bytes);
        }
    }

    // A disc of the release: its SYSTEM.CNF, executable and archive
    private string MakeDisc(GameRelease release, byte[] executable)
    {
        var disc = Path.Combine(_root, "disc");
        Write(Path.Combine(disc, "SYSTEM.CNF"), TinyIso.SystemCnf(release.Executable, release.Version));
        Write(Path.Combine(disc, release.Executable), executable);
        WriteArchive(disc, ("Startup\\Default.rm2", [1]), ("Levels\\Earth\\Hub\\Beach.rm2", [2]));
        return disc;
    }

    // Play puts the fixes into the executable it patches when the project's builds write cutscenes (Pcsx2Service.HasCutscenes, see
    // CutsceneBuildTests), not when its folder has part files: an earlier build's or archive's stay there. A reload that changes it boots the
    // game again; the executable keeps the CRC of Play's patch
    [Fact]
    public void PlayPutsTheFixesInForTheProjectsCutscenesNotItsFoldersFiles()
    {
        var release = GameRelease.Ntsc200;
        var retail = TestElf.CutsceneRetail(release);
        var disc = MakeDisc(release, retail);
        var project = new TT_Lab.Project.Project("Play", _root, disc, null);
        var folder = new Pcsx2DevFolder(Path.Combine(project.ProjectPath, "build", "pcsx2"));
        const string beach = "Levels\\Earth\\Hub\\Beach";
        Write(Path.Combine(project.GetBuildFilesPath(TT_Lab.Project.Project.GamePlatform.PS2), "CutScene", "_000_000.cts"), 1, 2, 3);

        Pcsx2Service.PrepareToBoot(project, folder, release, beach, []);

        Assert.Equal(GameExecutable.Patch(release, retail, beach), File.ReadAllBytes(folder.ExecutablePath(release)));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(folder.FolderPath, "CUTSCENE", "_000_000.CTS")));
        Assert.True(Pcsx2DevFolder.IsReadAtBoot(Pcsx2DevFolder.GamePath(release.Executable)));
    }

    [Theory]
    [InlineData("PAL 1.01")]
    [InlineData("NTSC 2.00")]
    public void PlaysExecutableHasTheFixesWithCutscenes(string name)
    {
        var release = Release(name);
        var retail = TestElf.CutsceneRetail(release);
        var disc = MakeDisc(release, retail);
        var folder = new Pcsx2DevFolder(Path.Combine(_root, "build", "pcsx2"));
        const string beach = "Levels\\Earth\\Hub\\Beach";

        Assert.True(folder.WriteExecutable(release, disc, beach, cutscenes: true));

        var played = File.ReadAllBytes(folder.ExecutablePath(release));
        Assert.Equal(GameExecutable.Patch(release, CutscenePatch.Apply(release, retail), beach), played);
        Assert.Equal(release.PatchedCrc, GameExecutable.Crc(played));
        Assert.False(folder.WriteExecutable(release, disc, beach, cutscenes: true));
        // The last cutscene gone, the game boots without them again
        Assert.True(folder.WriteExecutable(release, disc, beach));
        Assert.Equal(GameExecutable.Patch(release, retail, beach), File.ReadAllBytes(folder.ExecutablePath(release)));
    }

    // An engine's executable (a project's engine build, an engine mod's) of a decomp before TT Lab's cutscenes' fixes plays them the retail
    // game's way: one with symbols but without g_TtLabCutscenesVersion, or of an older version, is warned about; one without symbols can't tell
    [Fact]
    public void EnginesWithoutTheFixesAreToldApart()
    {
        string Engine(string file, byte[] bytes)
        {
            var path = Path.Combine(_root, file);
            Write(path, bytes);
            return path;
        }

        const uint at = 0x2DAC2C;
        var symbols = new Dictionary<string, uint> { [CutscenePatch.EngineVersionSymbol] = at, ["main"] = 0x100100 };
        Assert.Null(CutscenePatch.WhyEngineLacksFixes(Engine("current.elf", TestElf.Make(symbols, new Dictionary<uint, uint> { [at] = CutscenePatch.EngineVersion }))));
        Assert.Null(CutscenePatch.WhyEngineLacksFixes(Engine("newer.elf", TestElf.Make(symbols, new Dictionary<uint, uint> { [at] = CutscenePatch.EngineVersion + 1 }))));
        Assert.Null(CutscenePatch.WhyEngineLacksFixes(Engine("stripped.elf", TestElf.Make(new Dictionary<string, uint> { ["main"] = 0x100100 }, symbolTable: false))));
        Assert.Null(CutscenePatch.WhyEngineLacksFixes(Engine("bytes.elf", [6, 7, 8])));
        Assert.Null(CutscenePatch.WhyEngineLacksFixes(Path.Combine(_root, "missing.elf")));

        var old = CutscenePatch.WhyEngineLacksFixes(Engine("old.elf", TestElf.Make(new Dictionary<string, uint> { ["main"] = 0x100100 })));
        Assert.Equal("old.elf is of an engine without TT Lab's cutscenes' fixes (it has no g_TtLabCutscenesVersion), its cutscenes play the retail game's way " +
                     "(the music, skipping, ending them): update the engine sources to the pinned commit, or rebuild the mod with them", old);
        var older = CutscenePatch.WhyEngineLacksFixes(Engine("older.elf", TestElf.Make(symbols, new Dictionary<uint, uint> { [at] = 0 })));
        Assert.Equal("older.elf is of an engine of an older version of TT Lab's cutscenes' fixes (g_TtLabCutscenesVersion 0, TT Lab's cutscenes need 1): " +
                     "update the engine sources to the pinned commit, or rebuild the mod with them", older);
    }

    // Build ISO (and the ModManager's image installs, through the same WritePs2Image) put the disc's executable with the fixes on the staged
    // disc when the built files have cutscenes, the disc folder keeping the retail one; an engine's executable in its place stays
    [Theory]
    [InlineData("PAL 1.01")]
    [InlineData("NTSC 2.00")]
    public void BuildIsoPutsTheFixesInOnlyWithCutscenes(string name)
    {
        var release = Release(name);
        var retail = TestElf.CutsceneRetail(release);
        var disc = MakeDisc(release, retail);
        var project = new TT_Lab.Project.Project("Image", _root, null, null) { MakePs2Image = (_, image) => File.WriteAllText(image, "made") };
        var built = Path.Combine(_root, "build", "archives");
        var staging = Path.Combine(_root, "build", "ps2", "disc");
        var image = Path.Combine(_root, "build", "image", "Image.iso");
        Write(Path.Combine(built, "Startup", "Default.rm2"), 4);
        var staged = Path.Combine(staging, release.Executable);

        project.WritePs2Image(disc, built, staging, image);

        Assert.Equal(retail, File.ReadAllBytes(staged));

        Write(Path.Combine(built, "CutScene", "_000_000.cts"), 5);
        project.WritePs2Image(disc, built, staging, image);

        Assert.Equal(CutscenePatch.Apply(release, retail), File.ReadAllBytes(staged));
        Assert.Equal(release.Crc, GameExecutable.Crc(File.ReadAllBytes(staged)));
        Assert.Equal(retail, File.ReadAllBytes(Path.Combine(disc, release.Executable)));

        var engine = Path.Combine(_root, "engine.elf");
        Write(engine, 6, 7, 8);
        project.WritePs2Image(disc, built, staging, image, new Dictionary<string, string> { [release.Executable] = engine });

        Assert.Equal([6, 7, 8], File.ReadAllBytes(staged));

        // One of a decomp before the fixes is warned about
        var warnings = new List<string>();
        void Listener(string line, Log.LogType type)
        {
            if (type == Log.LogType.Warning && line[Log.TextStart(line)..].StartsWith("engine.elf ", StringComparison.Ordinal))
            {
                lock (warnings)
                {
                    warnings.Add(line);
                }
            }
        }

        Write(engine, TestElf.Make(new Dictionary<string, uint> { ["main"] = 0x100100 }));
        Log.LineWritten += Listener;
        try
        {
            project.WritePs2Image(disc, built, staging, image, new Dictionary<string, string> { [release.Executable] = engine });
        }
        finally
        {
            Log.LineWritten -= Listener;
        }

        Assert.Equal(File.ReadAllBytes(engine), File.ReadAllBytes(staged));
        Assert.Contains("has no g_TtLabCutscenesVersion", Assert.Single(warnings));
    }

    // Unknown executables are refused when a build has cutscenes, and left alone when it doesn't
    [Fact]
    public void BuildIsoRefusesTheFixesForAnExecutableOfNoRelease()
    {
        var disc = MakeDisc(GameRelease.Pal, TinyIso.BalancedExecutable(0x0BADC0DE));
        var project = new TT_Lab.Project.Project("Image", _root, null, null) { MakePs2Image = (_, image) => File.WriteAllText(image, "made") };
        var built = Path.Combine(_root, "build", "archives");
        var staging = Path.Combine(_root, "build", "ps2", "disc");
        var image = Path.Combine(_root, "build", "image", "Image.iso");
        Write(Path.Combine(built, "Startup", "Default.rm2"), 4);
        project.WritePs2Image(disc, built, staging, image);

        Write(Path.Combine(built, "CutScene", "_000_000.cts"), 5);

        var refusal = Assert.Throws<InvalidDataException>(() => project.WritePs2Image(disc, built, staging, image));
        Assert.Contains("recorded cutscenes", refusal.Message);
        Assert.Contains("0BADC0DE", refusal.Message);
    }
}
