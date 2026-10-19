using System.Text;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Support;

/// <summary>
/// A folder of made-up game files laid out the way creating a project takes them: the PS2 version's SYSTEM.CNF and its archive
/// (Crash6/Crash.BH and Crash.BD, empty until files are added), the Xbox version's default.xbe and its files loose in their folders.
/// Deleted with it
/// </summary>
public sealed class FakeDisc : IDisposable
{
    private readonly List<(string Path, byte[] Content)> _files = [];

    public FakeDisc(GamePlatform platform)
    {
        Platform = platform;
        Folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, platform == GamePlatform.Xbox ? "default.xbe" : "SYSTEM.CNF"), "");
        if (platform == GamePlatform.PS2)
        {
            WriteArchive();
        }
    }

    public GamePlatform Platform { get; }

    /// <summary>
    /// The disc's folder, what creating a project and <see cref="TT_Lab.Project.ProjectManager.UnpackRetail"/> take
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// A file of the game at its path on the disc ('\' or '/' between its folders): the PS2 version's go into its archive in the order
    /// they're added (the game's has the startup's files first), the Xbox version's are loose on the disc
    /// </summary>
    public FakeDisc Add(string path, byte[] content)
    {
        var archivePath = path.Replace('/', '\\');
        _files.Add((archivePath, content));
        if (Platform == GamePlatform.Xbox)
        {
            var file = Path.Combine(Folder, archivePath.Replace('\\', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, content);
        }
        else
        {
            WriteArchive();
        }

        return this;
    }

    /// <summary>
    /// A text file of the game, a byte per character like the game's
    /// </summary>
    public FakeDisc AddText(string path, string text) => Add(path, Encoding.Latin1.GetBytes(text));

    /// <summary>
    /// A game item's or section's bytes as a file of the game (a chunk, a save icon)
    /// </summary>
    public FakeDisc Add(string path, ITwinSerializable item) => Add(path, TestGeometry.Serialize(item));

    // The archive's header has a record of every file's path, offset and length, its data has the files one after the other
    private void WriteArchive()
    {
        var crash6 = Path.Combine(Folder, "Crash6");
        Directory.CreateDirectory(crash6);
        using var header = new BinaryWriter(File.Create(Path.Combine(crash6, "Crash.BH")));
        using var data = File.Create(Path.Combine(crash6, "Crash.BD"));
        header.Write(0x501);
        var offset = 0;
        foreach (var (path, content) in _files)
        {
            new BHRecord { Path = path, Offset = offset, Length = content.Length }.Write(header);
            data.Write(content);
            offset += content.Length;
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file still held open only leaves some garbage in the temporary directory
        }
    }
}
