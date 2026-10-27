using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using TT_Lab.Mods;
using TT_Lab.Tools.Pcsx2;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Discs;

// A release of Crash Twinsanity a disc is, by its ID (what mods and engine changes name), its name to show, its executable and that's SHA-256
internal sealed record DetectedRelease(GamePlatform Platform, string Id, string Name, string Executable, string ExecutableSha256);

// The releases TT Lab knows and which one a disc is. The PS2 ones are GameRelease's (SYSTEM.CNF's boot file and version, the executable
// checked by its CRC: a modified executable is no release), the Xbox ones go by default.xbe's certificate (the title ID, the regions and the
// version)
internal static class DiscRelease
{
    public const string Ps2Pal101 = "ps2-pal-1.01";
    public const string Ps2Ntsc100 = "ps2-ntsc-1.00";
    public const string Ps2Ntsc200 = "ps2-ntsc-2.00";
    public const string XboxPal = "xbox-pal";
    public const string XboxNtsc = "xbox-ntsc";

    private const string XboxExecutable = "default.xbe";
    private const string SystemCnf = "SYSTEM.CNF";
    private const int MostSystemCnfBytes = 64 << 10;
    private const int MostPs2ExecutableBytes = 32 << 20;

    private static readonly (GameRelease Release, string Id)[] Ps2Releases =
    [
        (GameRelease.Pal, Ps2Pal101),
        (GameRelease.Ntsc100, Ps2Ntsc100),
        (GameRelease.Ntsc200, Ps2Ntsc200)
    ];

    private static readonly (UInt32 Regions, UInt32 Version, string Id, string Name)[] XboxReleases =
    [
        (4, 0x13080402, XboxPal, "Xbox PAL"),
        (7, 1, XboxNtsc, "Xbox NTSC")
    ];

    // Every release TT Lab knows, by ID: its platform and name
    public static IReadOnlyList<(string Id, GamePlatform Platform, string Name)> Known { get; } =
    [
        .. Ps2Releases.Select(release => (release.Id, GamePlatform.PS2, NameOf(release.Release))),
        .. XboxReleases.Select(release => (release.Id, GamePlatform.Xbox, release.Name))
    ];

    // A release's name to show ("PS2 PAL 1.01"), the ID when TT Lab doesn't know it
    public static string NameOf(string id) => Known.FirstOrDefault(release => release.Id == id).Name ?? id;

    // The PS2 release of an ID, none for the Xbox ones and IDs TT Lab doesn't know
    public static GameRelease? Ps2ReleaseOf(string id) => Ps2Releases.FirstOrDefault(release => release.Id == id).Release;

    public static DetectedRelease Detect(IDiscSource disc)
    {
        ArgumentNullException.ThrowIfNull(disc);
        var name = Path.GetFileName(disc.Location.TrimEnd('/', '\\'));
        if (disc.Find(SystemCnf) is { } systemCnf)
        {
            return DetectPs2(disc, systemCnf, name);
        }

        if (disc.Find(XboxExecutable) is { } xbe)
        {
            return DetectXbox(disc, xbe, name);
        }

        throw new InvalidDataException($"{name} has neither {SystemCnf} (the PS2 disc's) nor {XboxExecutable} (the Xbox disc's): it isn't a disc of Crash Twinsanity");
    }

    // The release and the disc's fingerprint, what a project and a mod record
    public static ReleaseRecord Record(IDiscSource disc)
    {
        var release = Detect(disc);
        return new ReleaseRecord(release.Platform.ToString(), release.Id, release.Name, release.Executable, release.ExecutableSha256,
            DiscFingerprint.Compute(disc, release.Platform));
    }

    private static DetectedRelease DetectPs2(IDiscSource disc, DiscEntry systemCnf, string name)
    {
        var (executable, version) = GameRelease.ReadSystemCnf(Encoding.Latin1.GetString(ReadAll(disc, systemCnf, MostSystemCnfBytes)));
        var (release, id) = Ps2Releases.FirstOrDefault(known => known.Release.Executable.Equals(executable, StringComparison.OrdinalIgnoreCase) && known.Release.Version == version);
        if (release == null)
        {
            throw new InvalidDataException($"{name} is {executable} version {version}, a release of the PS2 version TT Lab doesn't know (it knows {GameRelease.Supported})");
        }

        var file = disc.Find(executable) ?? throw new InvalidDataException($"{name} has no {executable}, which its {SystemCnf} boots");
        var bytes = ReadAll(disc, file, MostPs2ExecutableBytes);
        var crc = GameExecutable.Crc(bytes);
        if (crc != release.Crc)
        {
            throw new InvalidDataException($"{name}'s {executable} isn't the {release.Name} release's executable (its CRC is {crc:X8}, the release's {release.Crc:X8}): a modified disc?");
        }

        return new DetectedRelease(GamePlatform.PS2, id, NameOf(release), file.Path, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    private static DetectedRelease DetectXbox(IDiscSource disc, DiscEntry xbe, string name)
    {
        XbeCertificate certificate;
        using (var stream = disc.Open(xbe))
        {
            certificate = XbeCertificate.Read(stream);
        }

        if (certificate.TitleId != XbeCertificate.TwinsanityTitleId)
        {
            throw new InvalidDataException($"{name} is {certificate.TitleName} (title {certificate.TitleId:X8}), not Crash Twinsanity ({XbeCertificate.TwinsanityTitleId:X8})");
        }

        var release = XboxReleases.FirstOrDefault(known => known.Regions == certificate.Regions && known.Version == certificate.Version);
        if (release.Id == null)
        {
            throw new InvalidDataException($"{name} is a release of the Xbox version TT Lab doesn't know (regions {certificate.Regions:X}, version {certificate.Version:X8}), it knows "
                                           + string.Join(" and ", XboxReleases.Select(known => known.Name)));
        }

        string sha256;
        using (var stream = disc.Open(xbe))
        {
            sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }

        return new DetectedRelease(GamePlatform.Xbox, release.Id, release.Name, xbe.Path, sha256);
    }

    private static string NameOf(GameRelease release) => $"PS2 {release.Name}";

    private static byte[] ReadAll(IDiscSource disc, DiscEntry file, int mostBytes)
    {
        if (file.Length > mostBytes)
        {
            throw new InvalidDataException($"{file.Path} is {file.Length} bytes, more than the game's has");
        }

        using var stream = disc.Open(file);
        var bytes = new byte[file.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
