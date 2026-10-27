using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TT_Lab.Tools.Pcsx2;

// The engine's development build Play boots for a project with engine sources (the decomp's tt-lab branch, tools/build.py --tt-lab-dev,
// build/tt-lab-dev/SLES_525.68.elf; its DEVELOPMENT.md section "What TT Lab's Play relies on" is the contract). It reads its files from
// host0:\ itself and starts in the chunk STARTCHUNK.TXT names, so nothing of it is patched, and TT Lab finds the game's state through its
// symbols instead of a retail release's addresses. g_TtLabDevVersion is the contract's version and every development build's CRC is
// 0x77AB0100 (tools/ps2_crc.py appends the word giving it), so one game settings file serves them all
internal static class DevelopmentBuild
{
    public const UInt32 Crc = 0x77AB0100;
    public const string Executable = "SLES_525.68";
    // One line, the start chunk's path as the archive names chunks, ASCII, read once as the game starts
    public const string StartChunkFile = "STARTCHUNK.TXT";
    public const string VersionSymbol = "g_TtLabDevVersion";
    // A pointer to the game controller: its states' 64 bit word at +0x8, the HUD's delay at +0x14
    public const string GameControllerSymbol = "G_GameController";
    // A pointer to the chunk manager: the chunks loaded in its first halfword, their entries' pointers from +0x4
    public const string ChunkManagerSymbol = "G_ChunkManager";
    // The start chunk as a String: the text's pointer at +0x0, its length at +0x4
    public const string StartChunkSymbol = "G_StartChunk_Path";

    public const UInt32 StatesOffset = 0x8;
    public const UInt32 StartTimerOffset = 0x14;

    public static IReadOnlySet<UInt32> SupportedContracts { get; } = new HashSet<UInt32> { 1 };

    public static IReadOnlyList<string> Symbols { get; } = [GameControllerSymbol, ChunkManagerSymbol, StartChunkSymbol, VersionSymbol];

    public static string SupportedText => string.Join(" and ", SupportedContracts.Order());

    // The release Play drives the development build at the path as: the symbols' addresses in place of a retail release's, refused with the
    // reason when it isn't a development build of a contract this TT Lab plays (an InvalidDataException)
    public static GameRelease ReleaseOf(string elfPath)
    {
        ElfFile elf;
        try
        {
            elf = ElfFile.Read(elfPath);
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException($"{elfPath} isn't a development build of the engine: {exception.Message}", exception);
        }

        return ReleaseOf(elf, Path.GetFileName(elfPath));
    }

    public static GameRelease ReleaseOf(ElfFile elf, string name)
    {
        if (!elf.HasSymbols)
        {
            throw new InvalidDataException($"{name} has no symbol table, which TT Lab's Play reads the game's state through: the engine's development " +
                                           "build keeps it (tools/build.py --tt-lab-dev), a stripped executable can't be played");
        }

        var missing = Symbols.Where(symbol => elf.FindSymbol(symbol) is not { IsDefined: true }).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidDataException($"{name} has no {string.Join(", ", missing)}, which TT Lab's Play reads (the development build's " +
                                           $"contract version {SupportedText}): it isn't a development build of the engine's tt-lab branch");
        }

        var versionSymbol = elf.FindSymbol(VersionSymbol)!.Value;
        if (!elf.TryReadWord(versionSymbol.Value, out var version))
        {
            throw new InvalidDataException($"{name}'s {VersionSymbol} at {versionSymbol.Value:X} isn't in its file");
        }

        if (!SupportedContracts.Contains(version))
        {
            throw new InvalidDataException($"{name} is a development build of contract version {version}, and this TT Lab plays contract version " +
                                           $"{SupportedText} only: the engine sources have to be of a commit whose contract this TT Lab plays");
        }

        if (elf.Crc != Crc)
        {
            throw new InvalidDataException($"{name}'s CRC is {elf.Crc:X8} and a development build's is {Crc:X8} (tools/ps2_crc.py gives it its " +
                                           "CRC): PCSX2 would take it for another executable, with other game settings");
        }

        return new GameRelease("PAL 1.01 (engine)", Executable, "1.01", Crc, Crc, 0, 0, 0, 0, 0,
            elf.FindSymbol(GameControllerSymbol)!.Value.Value, StatesOffset, StartTimerOffset, elf.FindSymbol(ChunkManagerSymbol)!.Value.Value)
        {
            StartChunkString = elf.FindSymbol(StartChunkSymbol)!.Value.Value
        };
    }
}
