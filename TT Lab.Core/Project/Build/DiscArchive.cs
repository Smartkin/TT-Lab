using System;
using System.Collections.Generic;
using System.IO;
using TT_Lab.Tools.Pcsx2;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;

namespace TT_Lab.Project.Build;

// A folder's PS2 archive, Crash6/Crash.BH and BD in any case: the one the last build made (its staging folder's) or the game's own (the
// disc folder's, which builds don't write). A chunk a build profile leaves out and that was never built is taken from one, the build's
// archive is made of the build folder alone and needs every chunk
internal sealed class DiscArchive
{
    private readonly Dictionary<string, BHRecord> _records = new(StringComparer.Ordinal);

    private DiscArchive(string dataPath, IEnumerable<BHRecord> records)
    {
        DataPath = dataPath;
        foreach (var record in records)
        {
            _records.TryAdd(Normalize(record.Path), record);
        }
    }

    /// <summary>
    /// The archive's data, Crash.BD
    /// </summary>
    public string DataPath { get; }

    public static bool IsIn(string? folder) => FilesIn(folder) != null;

    public static DiscArchive? Open(string? folder)
    {
        var files = FilesIn(folder);
        if (files == null)
        {
            return null;
        }

        var (headerPath, dataPath) = files.Value;
        try
        {
            var records = PS2BD.ReadRecords(headerPath);
            // A header of another archive than its data (one of them written over) would copy whatever is where it says
            var length = new FileInfo(dataPath).Length;
            if (records.Find(record => record.Offset < 0 || record.Length < 0 || (Int64)record.Offset + record.Length > length) is { } outside)
            {
                Log.WriteLine($"The archive {dataPath} doesn't have all of its files, {outside.Path} would be past its end", Log.LogType.Warning);
                return null;
            }

            return new DiscArchive(dataPath, records);
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ArgumentException)
        {
            Log.WriteLine($"The archive {dataPath} couldn't be read: {ex.Message}", Log.LogType.Warning);
            return null;
        }
    }

    // PAL extracts have Crash6/Crash.BH, NTSC ones CRASH6/CRASH.BH
    private static (string Header, string Data)? FilesIn(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        var header = DiscPath.Find(folder, "Crash6", "Crash.BH");
        var data = DiscPath.Find(folder, "Crash6", "Crash.BD");
        return header != null && data != null && File.Exists(header) && File.Exists(data) ? (header, data) : null;
    }

    // The game's archive has Levels\AltEarth\Core\treasure.rm2 where the build writes Levels/altearth/core/treasure.rm2
    internal static string Normalize(string path)
    {
        return path.Replace('\\', '/').TrimStart('/').ToLowerInvariant();
    }

    public bool Contains(string archivePath) => _records.ContainsKey(Normalize(archivePath));

    // Whether the archive had every file, nothing is written otherwise
    public bool TryCopy(IReadOnlyList<(string ArchivePath, string Destination)> files)
    {
        foreach (var (archivePath, _) in files)
        {
            if (!Contains(archivePath))
            {
                return false;
            }
        }

        using var bd = new FileStream(DataPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        foreach (var (archivePath, destination) in files)
        {
            var record = _records[Normalize(archivePath)];
            var bytes = new byte[record.Length];
            bd.Position = record.Offset;
            bd.ReadExactly(bytes);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllBytes(destination, bytes);
        }

        return true;
    }
}
