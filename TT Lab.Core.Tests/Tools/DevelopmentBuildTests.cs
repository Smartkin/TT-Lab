using System.Buffers.Binary;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Pcsx2;
using FakePcsx2 = TT_Lab.Tests.Tools.Pcsx2Tests.FakePcsx2;

namespace TT_Lab.Tests.Tools;

// Playing the engine's development build (the decomp's tt-lab branch, contract 1): its ELF read for its symbols and version word, the
// release Play drives it as, PINE finding its start chunk through its String, and what the dev folder and PCSX2's settings get for it.
// Made-up ELFs (TestElf), no build of the engine's
public sealed class DevelopmentBuildTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"TTLabDevBuild_{Guid.NewGuid():N}");

    public DevelopmentBuildTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string Refusal(byte[] elf) => Assert.Throws<InvalidDataException>(() => DevelopmentBuild.ReleaseOf(ElfFile.Parse(elf), "SLES_525.68.elf")).Message;

    [Fact]
    public void TheElfsSymbolsAndWordsAreRead()
    {
        var bytes = TestElf.Make(new Dictionary<string, uint> { ["G_Thing"] = 0x100200, ["g_Other"] = 0x100300 },
            new Dictionary<uint, uint> { [0x100200] = 0xdeadbeef, [0x100300] = 7 });

        var elf = ElfFile.Parse(bytes);

        Assert.True(elf.HasSymbols);
        Assert.Equal(2, elf.SymbolCount);
        Assert.Equal(0x100200u, elf.FindSymbol("G_Thing")!.Value.Value);
        Assert.True(elf.FindSymbol("G_Thing")!.Value.IsGlobal);
        Assert.Null(elf.FindSymbol("G_thing"));
        Assert.True(elf.TryReadWord(0x100200, out var word));
        Assert.Equal(0xdeadbeefu, word);
        Assert.True(elf.TryReadWord(0x100300, out word));
        Assert.Equal(7u, word);
        // Below and past what the segment's file bytes cover
        Assert.False(elf.TryReadWord(0xffffc, out _));
        Assert.False(elf.TryReadWord(0x100310, out _));
        Assert.Equal(TestElf.LoadAddress, Assert.Single(elf.Segments).Address);
        Assert.Equal(GameExecutable.Crc(bytes), elf.Crc);
    }

    [Fact]
    public void ACrcIsAppendedTheWayTheDecompsToolAppendsIt()
    {
        var elf = TestElf.Make(new Dictionary<string, uint> { ["main"] = 0x100040 }, crc: 0x77AB0100);

        Assert.Equal(0u, (uint)elf.Length % 4);
        Assert.Equal(0x77AB0100u, ElfFile.Parse(elf).Crc);
        Assert.Equal(0x12345678u, GameExecutable.Crc(TestElf.WithCrc([1, 2, 3, 4, 5], 0x12345678)));
    }

    [Fact]
    public void TheReleaseHasTheSymbolsAddresses()
    {
        var path = Write("SLES_525.68.elf", TestElf.Development());

        var release = DevelopmentBuild.ReleaseOf(path);

        Assert.True(release.IsDevelopmentBuild);
        Assert.Equal("PAL 1.01 (engine)", release.Name);
        Assert.Equal("SLES_525.68", release.Executable);
        Assert.Equal("1.01", release.Version);
        Assert.Equal(0x77AB0100u, release.Crc);
        Assert.Equal(0x77AB0100u, release.PatchedCrc);
        Assert.Equal(TestElf.GameControllerAddress, release.GameControllerPointer);
        Assert.Equal(TestElf.ChunkManagerAddress, release.ChunkManagerPointer);
        Assert.Equal(TestElf.StartChunkAddress, release.StartChunkString);
        Assert.Equal(0x8u, release.StatesOffset);
        Assert.Equal(0x14u, release.StartTimerOffset);
        // Nothing of it is patched
        Assert.All(new[] { release.LoosePrefix, release.LaunchArguments, release.StartChunkGap, release.StartChunkLoad, release.BeachLiteral },
            address => Assert.Equal(0u, address));
        Assert.Null(release.LevelSelectPatch);
        Assert.DoesNotContain(release, GameRelease.All);
        Assert.All(GameRelease.All, retail => Assert.False(retail.IsDevelopmentBuild));
    }

    [Fact]
    public void AStrippedElfOrAnotherFileIsRefused()
    {
        var stripped = TestElf.Make(new Dictionary<string, uint>(), new Dictionary<uint, uint> { [TestElf.VersionAddress] = 1 }, DevelopmentBuild.Crc, symbolTable: false);

        Assert.False(ElfFile.Parse(stripped).HasSymbols);
        Assert.Contains("no symbol table", Refusal(stripped));

        var notAnElf = Write("SLES_525.68.elf", "#!/bin/sh\n"u8.ToArray());
        var message = Assert.Throws<InvalidDataException>(() => DevelopmentBuild.ReleaseOf(notAnElf)).Message;
        Assert.Contains(notAnElf, message);
        Assert.Contains("isn't an ELF file", message);
    }

    [Fact]
    public void AMissingSymbolIsNamed()
    {
        var message = Refusal(TestElf.Development(without: [DevelopmentBuild.ChunkManagerSymbol, DevelopmentBuild.VersionSymbol]));

        Assert.Contains("G_ChunkManager, g_TtLabDevVersion", message);
        Assert.DoesNotContain("G_GameController", message);
    }

    // TT Lab 2.0.0 plays contract 1 only, the message names both versions
    [Fact]
    public void AnotherContractVersionIsRefusedNamingBoth()
    {
        var message = Refusal(TestElf.Development(version: 2));

        Assert.Contains("contract version 2", message);
        Assert.Contains("contract version 1 only", message);
        Assert.Equal([1u], DevelopmentBuild.SupportedContracts);
    }

    // The build's link before tools/ps2_crc.py and an executable of another CRC would get another executable's game settings
    [Fact]
    public void AnotherCrcIsRefused()
    {
        var other = Refusal(TestElf.Development(crc: 0x77AB0001));
        Assert.Contains("77AB0001", other);
        Assert.Contains("77AB0100", other);

        Assert.Contains("77AB0100", Refusal(TestElf.Development(crc: null)));
    }

    [Fact]
    public void PlaysSessionReadsTheDevelopmentBuildsStartChunkIgnoringCase()
    {
        var release = DevelopmentBuild.ReleaseOf(ElfFile.Parse(TestElf.Development()), "dev");
        var pcsx2 = new FakePcsx2();
        using var pine = new PineClient(pcsx2);

        // Before the game read STARTCHUNK.TXT, the String has no text
        Assert.False(Pcsx2Session.PlaysSession(pine, release, "Levels\\Earth\\Hub\\Beach"));

        pcsx2.Memory[TestElf.StartChunkAddress] = 0x5000;
        pcsx2.Memory[TestElf.StartChunkAddress + 4] = 22;
        pcsx2.Poke(0x5000, "levels\\earth\\hub\\beach");

        Assert.True(Pcsx2Session.PlaysSession(pine, release, "Levels\\Earth\\Hub\\Beach"));
        Assert.False(Pcsx2Session.PlaysSession(pine, release, "Levels\\Earth\\Hub\\Beach2"));
        Assert.False(Pcsx2Session.PlaysSession(pine, release, "Levels\\Earth\\Hub\\Bea"));
        // A retail release's gap holds nothing there
        Assert.False(Pcsx2Session.PlaysSession(pine, GameRelease.Pal, "Levels\\Earth\\Hub\\Beach"));
        pcsx2.Memory[TestElf.StartChunkAddress + 4] = 0x7fffffff;
        Assert.False(Pcsx2Session.PlaysSession(pine, release, "Levels\\Earth\\Hub\\Beach"));
    }

    [Fact]
    public void RunningGameReadsStatesAndTheTimerAtTheSymbolsAddresses()
    {
        var release = DevelopmentBuild.ReleaseOf(ElfFile.Parse(TestElf.Development()), "dev");
        var pcsx2 = new FakePcsx2();
        const uint controller = 0x9870c0;
        const uint manager = 0x9a0000;
        pcsx2.Memory[TestElf.GameControllerAddress] = controller;
        pcsx2.Memory[controller + 0xC] = 0x18u << 18 | 12u << 12 | 7u << 6;
        pcsx2.Memory[controller + 0x14] = 9;
        pcsx2.Memory[TestElf.ChunkManagerAddress] = manager;
        pcsx2.Memory[manager] = 1;
        pcsx2.Memory[manager + 4] = 0x6000;
        pcsx2.Memory[0x6000] = 0x7000;
        pcsx2.Memory[0x6004] = 21;
        pcsx2.Poke(0x7000, "levels\\earth\\hub\\huba");
        var game = new RunningGame(new PineClient(pcsx2), release);

        Assert.Equal(GameState.Playing, game.State);
        game.Request(GameState.LoadStartChunk);
        game.SkipStartNotices();

        Assert.Equal(6u << 18 | 12u << 12 | 7u << 6, pcsx2.Memory[controller + 0xC]);
        Assert.Equal(0u, pcsx2.Memory[controller + 0x14]);
        Assert.Equal(["levels\\earth\\hub\\huba"], game.LoadedChunks());
    }

    [Fact]
    public void TheDevFolderTakesTheBuildAndTheStartChunkOnlyWhenTheyChanged()
    {
        var elf = Write("SLES_525.68.elf", TestElf.Development());
        var release = DevelopmentBuild.ReleaseOf(elf);
        var folder = new Pcsx2DevFolder(Path.Combine(_root, "build", "pcsx2"));
        var executable = Path.Combine(folder.FolderPath, "SLES_525.68");
        var startChunk = Path.Combine(folder.FolderPath, "STARTCHUNK.TXT");

        Assert.Equal(["SLES_525.68", "STARTCHUNK.TXT"], folder.WriteDevelopmentBuild(elf, "Levels\\Earth\\Hub\\Beach"));
        Assert.Equal(File.ReadAllBytes(elf), File.ReadAllBytes(executable));
        Assert.Equal("Levels\\Earth\\Hub\\Beach\n"u8.ToArray(), File.ReadAllBytes(startChunk));
        Assert.Equal(executable, folder.ExecutablePath(release));
        Assert.Empty(folder.WriteDevelopmentBuild(elf, "Levels\\Earth\\Hub\\Beach"));

        Assert.Equal(["STARTCHUNK.TXT"], folder.WriteDevelopmentBuild(elf, "Levels\\Earth\\Cavern\\CavEnt"));
        Assert.Equal("Levels\\Earth\\Cavern\\CavEnt\n"u8.ToArray(), File.ReadAllBytes(startChunk));

        File.WriteAllBytes(elf, TestElf.Development(crc: null));
        File.SetLastWriteTimeUtc(elf, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(["SLES_525.68"], folder.WriteDevelopmentBuild(elf, "Levels\\Earth\\Cavern\\CavEnt"));
        Assert.Equal(File.ReadAllBytes(elf), File.ReadAllBytes(executable));
        Assert.Empty(Directory.EnumerateFiles(folder.FolderPath, "*.tmp"));

        Assert.Throws<ArgumentException>(() => folder.WriteDevelopmentBuild(elf, "Levels\\Earth\\Hub\\Bèach"));
        Assert.Throws<ArgumentException>(() => folder.WriteDevelopmentBuild(elf, "Levels\\Earth\nHub"));
        Assert.Throws<ArgumentException>(() => folder.WriteExecutable(release, _root, "Levels\\Earth\\Hub\\Beach"));
    }

    // The game reads its executable and the start chunk only as it boots: a reload that changed them boots it again (a retail executable
    // changes once the recorded cutscenes' fixes go into it)
    [Theory]
    [InlineData("SLES_525.68", true)]
    [InlineData("STARTCHUNK.TXT", true)]
    [InlineData("STARTUP/LEVELSELECT.TXT", true)]
    [InlineData("LEVELS/EARTH/HUB/BEACH.RM2", false)]
    [InlineData("SLUS_209.09", true)]
    [InlineData("SLUS_209.10", false)]
    public void TheDevelopmentBuildAndItsStartChunkAreReadAtBoot(string gamePath, bool readAtBoot)
    {
        Assert.Equal(readAtBoot, Pcsx2DevFolder.IsReadAtBoot(gamePath));
    }

    // Its game settings turn the host file system and PINE on and no patches: the level select is built in, and a pnach of the retail
    // executable's addresses would write into other code. One the user put there is left alone with a warning
    [Fact]
    public void TheDevelopmentBuildsGameSettingsHaveNoPatchesAndNoPnachIsWritten()
    {
        var pcsx2Folder = Path.Combine(_root, "pcsx2");
        Directory.CreateDirectory(pcsx2Folder);
        var executable = Path.Combine(pcsx2Folder, "pcsx2-qt");
        File.WriteAllText(executable, "");
        File.WriteAllText(Path.Combine(pcsx2Folder, "portable.ini"), "");
        var install = Pcsx2Install.Find(executable)!;
        var release = DevelopmentBuild.ReleaseOf(ElfFile.Parse(TestElf.Development()), "dev");

        install.WriteGameSettings(release);
        install.WritePatches(release);

        var settingsPath = install.GameSettingsPath(release);
        Assert.Equal(Path.Combine(pcsx2Folder, "gamesettings", "77AB0100.ini"), settingsPath);
        var settings = File.ReadAllText(settingsPath);
        Assert.Contains("HostFs = true", settings);
        Assert.Contains("EnablePINE = true", settings);
        Assert.Contains($"PINESlot = {Pcsx2Install.PineSlot}", settings);
        Assert.Contains("SaveStateOnShutdown = false", settings);
        Assert.Contains("[UI]\nConfirmShutdown = false\n", settings);
        Assert.DoesNotContain("EnablePatches", settings);
        Assert.False(File.Exists(install.PatchesPath(release)));
        Assert.False(Directory.Exists(Path.Combine(pcsx2Folder, "patches")));

        Directory.CreateDirectory(Path.GetDirectoryName(install.PatchesPath(release))!);
        File.WriteAllText(install.PatchesPath(release), "patch=1,EE,00100000,word,00000000\n");
        var warnings = new List<string>();
        void Listen(string line, Log.LogType type)
        {
            if (type == Log.LogType.Warning && line.Contains(install.PatchesPath(release)))
            {
                lock (warnings)
                {
                    warnings.Add(line);
                }
            }
        }

        Log.LineWritten += Listen;
        try
        {
            install.WritePatches(release);
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        Assert.Single(warnings);
        Assert.Equal("patch=1,EE,00100000,word,00000000\n", File.ReadAllText(install.PatchesPath(release)));
        // A retail release's patch is TT Lab's own and written as before
        install.WritePatches(GameRelease.Pal);
        Assert.True(File.Exists(install.PatchesPath(GameRelease.Pal)));
    }

    [Fact]
    public void AnElfOfBrokenHeadersIsRefused()
    {
        var elf = TestElf.Development();
        var sectionHeaders = BinaryPrimitives.ReadUInt32LittleEndian(elf.AsSpan(0x20));
        BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(0x20), (uint)elf.Length);
        Assert.Throws<InvalidDataException>(() => ElfFile.Parse(elf));

        BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(0x20), sectionHeaders);
        BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(0x34 + 16), 0x7fffffff);
        Assert.Throws<InvalidDataException>(() => ElfFile.Parse(elf));

        // A symbol table's entries of a size no ELF has (.symtab is the third section of TestElf's)
        var hugeEntries = TestElf.Development();
        var symbolTable = (int)BinaryPrimitives.ReadUInt32LittleEndian(hugeEntries.AsSpan(0x20)) + 2 * 0x28;
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(hugeEntries.AsSpan(symbolTable + 4)));
        BinaryPrimitives.WriteUInt32LittleEndian(hugeEntries.AsSpan(symbolTable + 36), 0x80000000);
        Assert.Throws<InvalidDataException>(() => ElfFile.Parse(hugeEntries));

        Assert.Throws<InvalidDataException>(() => ElfFile.Parse(new byte[0x20]));
        var bigEndian = TestElf.Development();
        bigEndian[5] = 2;
        Assert.Throws<InvalidDataException>(() => ElfFile.Parse(bigEndian));
    }
}
