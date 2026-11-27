using System.Security.Cryptography;
using System.Text;
using TT_Lab.Discs;
using TT_Lab.Assets.Factory;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox.Items.RMX;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox.Items.RMX.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Support;

/// <summary>
/// A folder of made-up game files laid out the way creating a project takes them: the PS2 version's SYSTEM.CNF, its executable and its
/// archive (Crash6/Crash.BH and Crash.BD, empty until files are added), the Xbox version's default.xbe and its files loose in their folders.
/// Its executable is a release's (PAL 1.01's, Xbox PAL's unless another is asked for, or none), which DiscRelease tells by its SYSTEM.CNF and
/// the executable's CRC, by the XBE's certificate. Deleted with it
/// </summary>
public sealed class FakeDisc : IDisposable
{
    private readonly List<(string Path, byte[] Content)> _files = [];

    public FakeDisc(GamePlatform platform) : this(platform, platform == GamePlatform.Xbox ? DiscRelease.XboxPal : DiscRelease.Ps2Pal101)
    {
    }

    /// <param name="release">The release the disc is, one of <see cref="DiscRelease.Known"/>'s IDs, null for files of no release TT Lab knows
    /// (an empty SYSTEM.CNF or default.xbe)</param>
    /// <param name="seed">Makes the PS2 executable's other bytes another file of the same release</param>
    /// <param name="executable">The executable in place of the made-up one (a PS2 one has to have the release's CRC, an Xbox one its
    /// certificate)</param>
    public FakeDisc(GamePlatform platform, string? release, int seed = 1, byte[]? executable = null)
    {
        Platform = platform;
        Release = release;
        Folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        WriteRelease(seed, executable);
        if (platform == GamePlatform.PS2)
        {
            WriteArchive();
        }
    }

    public GamePlatform Platform { get; }

    /// <summary>
    /// The release's ID, null for files of no release
    /// </summary>
    public string? Release { get; }

    /// <summary>
    /// The executable's name on the disc (the PS2 release's, default.xbe) and its SHA-256, what the release's record has
    /// </summary>
    public string Executable { get; private set; } = string.Empty;

    public string ExecutableSha256 { get; private set; } = string.Empty;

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

    /// <summary>
    /// A level chunk's resource file (the PS2 version's .rm2, the Xbox version's .rmx) of the game objects, of the disc's version's classes,
    /// every other section empty and no scenery file: an object of an ID another chunk has other content of becomes a variant, which the
    /// unpack's merge makes that chunk's override of the first chunk's object
    /// </summary>
    public FakeDisc AddChunk(string path, params ITwinObject[] objects)
    {
        var isXbox = Platform == GamePlatform.Xbox;
        var chunk = (isXbox ? new XboxItemFactory() : new PS2ItemFactory()).GenerateRM();
        var gameObjects = chunk.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION);
        foreach (var gameObject in objects)
        {
            gameObject.BehaviourPack ??= isXbox ? new XboxBehaviourCommandPack() : new PS2BehaviourCommandPack();
            gameObjects.AddItem(gameObject);
        }

        // The build adds a chunk's collision and particles once it made them, the unpack reads them of every chunk
        var collision = isXbox ? new XboxAnyCollisionData { Version = PS2AnyCollisionData.GameVersion } : new PS2AnyCollisionData { Version = PS2AnyCollisionData.GameVersion };
        collision.SetID(Constants.LEVEL_COLLISION_ITEM);
        chunk.AddItem(collision);
        var particles = isXbox ? new XboxAnyParticleData() : new PS2AnyParticleData();
        particles.SetID(Constants.LEVEL_PARTICLES_ITEM);
        chunk.AddItem(particles);
        return Add(path, chunk);
    }

    private void WriteRelease(int seed, byte[]? given)
    {
        byte[] executable;
        if (Platform == GamePlatform.Xbox)
        {
            Executable = "default.xbe";
            var (regions, version) = Release switch
            {
                null => (0u, 0u),
                DiscRelease.XboxPal => (4u, 0x13080402u),
                DiscRelease.XboxNtsc => (7u, 1u),
                _ => throw new ArgumentException($"{Release} isn't an Xbox release", "release")
            };
            executable = given ?? (Release == null ? [] : TinyIso.Xbe(XbeCertificate.TwinsanityTitleId, regions, version));
        }
        else
        {
            var release = Release == null ? null : DiscRelease.Ps2ReleaseOf(Release) ?? throw new ArgumentException($"{Release} isn't a PS2 release", "release");
            File.WriteAllBytes(Path.Combine(Folder, "SYSTEM.CNF"), release == null ? [] : TinyIso.SystemCnf(release.Executable, release.Version));
            if (release == null)
            {
                return;
            }

            Executable = release.Executable;
            executable = given ?? TinyIso.BalancedExecutable(release.Crc, seed: seed);
        }

        File.WriteAllBytes(Path.Combine(Folder, Executable), executable);
        ExecutableSha256 = Convert.ToHexString(SHA256.HashData(executable)).ToLowerInvariant();
    }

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
