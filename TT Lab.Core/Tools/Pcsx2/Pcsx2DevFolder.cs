using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;

namespace TT_Lab.Tools.Pcsx2;

/// <summary>
/// The folder PCSX2 plays a project from (<c>&lt;project&gt;/build/pcsx2</c>), the root of its host file system: the patched
/// executable, every file of the PS2 archive on its own the way the game asks for it (upper case: LEVELS/EARTH/HUB/BEACH.RM2), and the
/// disc's sound banks, which the game streams through the same loader (CRASH6/MUSIC.MB). Only what changed gets written
/// </summary>
internal sealed class Pcsx2DevFolder(string path)
{
    // The archive's files, sizes and times when its files were taken out, they're only taken out again once it changed or another one is
    // taken (the last build's in its staging folder, the game's own before the first)
    private const string ArchiveStampName = ".archive";

    public string FolderPath { get; } = path;

    public string ExecutablePath(GameRelease release) => Path.Combine(FolderPath, release.Executable);

    // PCSX2 on Linux keeps the case of names, the game asks for them in upper case
    public static string GamePath(string relativePath) => relativePath.Replace('\\', '/').TrimStart('/').ToUpperInvariant();

    /// <summary>
    /// The disc's executable (<see cref="GameRelease.Detect"/>) patched to start in the chunk, with the recorded cutscenes' fixes
    /// (<see cref="CutscenePatch"/>) when the version's builds write cutscenes: whether it changed
    /// </summary>
    public bool WriteExecutable(GameRelease release, string discContentPath, string startChunk, bool cutscenes = false)
    {
        if (release.IsDevelopmentBuild)
        {
            throw new ArgumentException("The development build is booted as it's built, WriteDevelopmentBuild puts it into the folder", nameof(release));
        }

        var retail = File.ReadAllBytes(DiscPath.Find(discContentPath, release.Executable)!);
        if (cutscenes)
        {
            retail = CutscenePatch.Apply(release, retail);
        }

        return WriteIfChanged(ExecutablePath(release), GameExecutable.Patch(release, retail, startChunk));
    }

    /// <summary>
    /// The engine's development build (<see cref="DevelopmentBuild"/>) as the executable, copied when it changed, and STARTCHUNK.TXT naming
    /// the start chunk (one ASCII line with LF), the game's paths of the ones that changed: the game reads both only as it boots
    /// </summary>
    public List<string> WriteDevelopmentBuild(string elfPath, string startChunk)
    {
        if (startChunk.Length == 0 || startChunk.Any(character => character is < ' ' or > '~'))
        {
            throw new ArgumentException($"The development build reads its start chunk as one line of ASCII, {startChunk} isn't one", nameof(startChunk));
        }

        var changed = new List<string>();
        if (CopyIfChanged(elfPath, Path.Combine(FolderPath, DevelopmentBuild.Executable)))
        {
            changed.Add(GamePath(DevelopmentBuild.Executable));
        }

        if (WriteIfChanged(Path.Combine(FolderPath, DevelopmentBuild.StartChunkFile), Encoding.ASCII.GetBytes(startChunk + "\n")))
        {
            changed.Add(GamePath(DevelopmentBuild.StartChunkFile));
        }

        return changed;
    }

    /// <summary>
    /// Every file of the archive in the folder (Crash6/Crash.BH and BD; Play's is <c>Project.Ps2ArchiveFolder</c>, the last build's or the
    /// game's own), taken out again only when it changed or it's another archive
    /// </summary>
    public int ExtractArchive(string archiveFolder)
    {
        var header = DiscPath.Find(archiveFolder, "Crash6", "Crash.BH") ?? throw new FileNotFoundException($"{archiveFolder} has no Crash6/Crash.BH");
        var data = DiscPath.Find(archiveFolder, "Crash6", "Crash.BD") ?? throw new FileNotFoundException($"{archiveFolder} has no Crash6/Crash.BD");
        var stamp = string.Join('\n', new[] { header, data }.Select(file => $"{Path.GetFullPath(file)}:{new FileInfo(file).Length}:{File.GetLastWriteTimeUtc(file).Ticks}"));
        var stampPath = Path.Combine(FolderPath, ArchiveStampName);
        if (File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp)
        {
            return 0;
        }

        var written = 0;
        using (var archive = new FileStream(data, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            foreach (var record in PS2BD.ReadRecords(header))
            {
                var bytes = new byte[record.Length];
                archive.Position = record.Offset;
                archive.ReadExactly(bytes);
                if (WriteIfChanged(Path.Combine(FolderPath, GamePath(record.Path)), bytes))
                {
                    written++;
                }
            }
        }

        // An archive of no files writes nothing that makes the folder
        Directory.CreateDirectory(FolderPath);
        File.WriteAllText(stampPath, stamp);
        return written;
    }

    /// <summary>
    /// The files the archive in the folder has (Crash6/Crash.BH and BD, see <see cref="ExtractArchive"/>), the way the game asks for them
    /// </summary>
    public static HashSet<string> ArchiveFiles(string archiveFolder)
    {
        var header = DiscPath.Find(archiveFolder, "Crash6", "Crash.BH") ?? throw new FileNotFoundException($"{archiveFolder} has no Crash6/Crash.BH");
        return PS2BD.ReadRecords(header).Select(record => GamePath(record.Path)).ToHashSet();
    }

    /// <summary>
    /// A file of the project's in place of the archive's, like Startup/LevelSelect.txt
    /// </summary>
    public bool WriteFile(string relativePath, byte[] bytes) => WriteIfChanged(Path.Combine(FolderPath, GamePath(relativePath)), bytes);

    /// <summary>
    /// The build's files (build/archives, what a build packs into the archive) over the archive's, the game's paths of the ones that changed.
    /// With the game's own archive's files given, the cutscenes' parts the folder has that the build doesn't write any more go (an earlier
    /// build's, copied or taken out of its archive: a cutscene gone, renumbered or shorter), never the game's own
    /// </summary>
    public List<string> CopyBuiltFiles(string buildFilesPath, IReadOnlySet<string>? gamesOwn = null)
    {
        var built = Directory.Exists(buildFilesPath)
            ? Directory.EnumerateFiles(buildFilesPath, "*", SearchOption.AllDirectories).Select(file => (Source: file, GamePath: GamePath(Path.GetRelativePath(buildFilesPath, file)))).ToList()
            : [];
        var changed = built.Where(file => CopyIfChanged(file.Source, Path.Combine(FolderPath, file.GamePath))).Select(file => file.GamePath).ToList();
        if (gamesOwn != null)
        {
            RemoveStaleCutsceneParts(built.Select(file => file.GamePath).ToHashSet(), gamesOwn);
        }

        return changed;
    }

    private void RemoveStaleCutsceneParts(IReadOnlySet<string> built, IReadOnlySet<string> gamesOwn)
    {
        var folder = Path.Combine(FolderPath, GamePath(Twinsanity.TwinsanityInterchange.Common.Cutscenes.TwinCutscene.Folder));
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var gamePath = GamePath(Path.GetRelativePath(FolderPath, file));
            if (!Twinsanity.TwinsanityInterchange.Common.Cutscenes.TwinCutscene.TryParseFileName(Path.GetFileName(file), out _, out _) || built.Contains(gamePath) || gamesOwn.Contains(gamePath))
            {
                continue;
            }

            File.Delete(file);
            Log.WriteLine($"Took {gamePath} out of {FolderPath}, no cutscene of the project writes it", Log.LogType.Debug);
        }
    }

    /// <summary>
    /// Whether the game reads the file only as it boots (the decomp's <c>GameController::Starting</c>): the startup's files (the default
    /// chunk, its particles' decals, the icons, the font, the front end's sounds, the level select) and the language's texts, and the
    /// executable (a retail one gets the recorded cutscenes' fixes once a cutscene is built) and the development build's start chunk. It
    /// reads the others when it needs them
    /// </summary>
    public static bool IsReadAtBoot(string gamePath) => gamePath.StartsWith("STARTUP/") || gamePath.StartsWith("LANGUAGE/CODE/") || gamePath.StartsWith("LANGUAGE/AGENTLAB/") ||
                                                       gamePath is DevelopmentBuild.Executable or DevelopmentBuild.StartChunkFile ||
                                                       GameRelease.All.Any(release => GamePath(release.Executable) == gamePath);

    /// <summary>
    /// The music and speech banks next to the archive (Crash6/*.mh and *.mb), which twinmusic edits
    /// </summary>
    public int CopySoundBanks(string discContentPath)
    {
        var folder = DiscPath.Find(discContentPath, "Crash6");
        if (folder == null)
        {
            return 0;
        }

        return Directory.EnumerateFiles(folder)
            .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".mh" or ".mb")
            .Count(file => CopyIfChanged(file, Path.Combine(FolderPath, "CRASH6", Path.GetFileName(file).ToUpperInvariant())));
    }

    // A copy gets its source's time, so a copy whose size and time still match is up to date, and one of the same bytes only takes the
    // source's time: Play builds the chunks whose assets are loaded again, the default chunk with them, and they mostly come out the same.
    // Written next to it and moved in, the game never reads half a file
    private static bool CopyIfChanged(string source, string destination)
    {
        var sourceInfo = new FileInfo(source);
        var destinationInfo = new FileInfo(destination);
        if (destinationInfo.Exists && destinationInfo.Length == sourceInfo.Length)
        {
            if (destinationInfo.LastWriteTimeUtc == sourceInfo.LastWriteTimeUtc)
            {
                return false;
            }

            if (HaveSameBytes(source, destination))
            {
                TakeTime(destination, sourceInfo.LastWriteTimeUtc);
                return false;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + ".tmp";
        File.Copy(source, temporary, true);
        File.SetLastWriteTimeUtc(temporary, sourceInfo.LastWriteTimeUtc);
        MoveIn(temporary, destination);
        return true;
    }

    // Files of the same length a block at a time, the music bank is hundreds of megabytes
    private static bool HaveSameBytes(string first, string second)
    {
        using var firstStream = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var secondStream = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var firstBlock = new byte[0x10000];
        var secondBlock = new byte[0x10000];
        while (true)
        {
            var read = firstStream.ReadAtLeast(firstBlock, firstBlock.Length, false);
            if (secondStream.ReadAtLeast(secondBlock, secondBlock.Length, false) != read || !firstBlock.AsSpan(0, read).SequenceEqual(secondBlock.AsSpan(0, read)))
            {
                return false;
            }

            if (read < firstBlock.Length)
            {
                return true;
            }
        }
    }

    private static void TakeTime(string destination, DateTime time)
    {
        try
        {
            File.SetLastWriteTimeUtc(destination, time);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It only spares comparing the bytes again next time
        }
    }

    // Windows doesn't replace a file something has open, the game may be reading it
    private static void MoveIn(string temporary, string destination)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temporary, destination, true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 50)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static bool WriteIfChanged(string destination, byte[] bytes)
    {
        var info = new FileInfo(destination);
        if (info.Exists && info.Length == bytes.Length && File.ReadAllBytes(destination).AsSpan().SequenceEqual(bytes))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        MoveIn(temporary, destination);
        return true;
    }
}
