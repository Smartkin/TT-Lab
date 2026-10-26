using System;
using System.IO;
using System.Threading;
using TT_Lab.Discs;
using TT_Lab.Mods;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project;

/// <summary>
/// The release of the game a project's version is unpacked from (<see cref="Project.Releases"/>): read from a folder of the version's game
/// files (<see cref="DiscRelease"/>, the executable and the files unpacking reads), and checked against the one the project was made from
/// </summary>
internal static class RetailReleases
{
    /// <summary>
    /// The release of the version's game files in the folder with their fingerprint, what a project and its mods record. Throws an
    /// <see cref="InvalidDataException"/> saying why when they're no release of the version TT Lab knows (a modified executable, another
    /// game, the other version's disc)
    /// </summary>
    public static ReleaseRecord Read(GamePlatform platform, string folder, CancellationToken cancel = default)
    {
        using var disc = Open(folder);
        var release = DetectIn(disc, platform);
        return new ReleaseRecord(platform.ToString(), release.Id, release.Name, release.Executable, release.ExecutableSha256,
            DiscFingerprint.Compute(disc, platform, null, cancel));
    }

    /// <summary>
    /// The release of the version's game files without their fingerprint, a quick look (the executable is read, the files unpacking reads
    /// aren't): the same exceptions as <see cref="Read"/>
    /// </summary>
    public static DetectedRelease Detect(GamePlatform platform, string folder)
    {
        using var disc = Open(folder);
        return DetectIn(disc, platform);
    }

    /// <summary>
    /// <see cref="Read"/>, or null with why when the files are no release TT Lab knows or can't be read
    /// </summary>
    public static ReleaseRecord? TryRead(GamePlatform platform, string folder, CancellationToken cancel, out string why)
    {
        try
        {
            why = string.Empty;
            return Read(platform, folder, cancel);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            why = exception.Message;
            return null;
        }
    }

    /// <summary>
    /// Why the release found in the folder isn't the one the project was made from, naming both; none when it's the same release with the
    /// same files
    /// </summary>
    public static string? WhyNotTheProjects(ReleaseRecord made, ReleaseRecord found, string folder)
    {
        // A record's platform is the version's name, PS2 or Xbox
        var version = made.Platform;
        if (!made.IsSameRelease(found))
        {
            return $"The {version} game files in {folder} are {found.Name}'s, the project was made from {made.Name}'s. Give the files of {made.Name}.";
        }

        if (!string.Equals(made.ExecutableSha256, found.ExecutableSha256, StringComparison.OrdinalIgnoreCase))
        {
            return $"The {version} game files in {folder} are {made.Name}'s, but their executable {found.Executable} isn't the one the project was made from " +
                   $"(SHA-256 {Short(found.ExecutableSha256)}, the project's {Short(made.ExecutableSha256)}): a modified disc?";
        }

        return made.Matches(found)
            ? null
            : $"The {version} game files in {folder} are {made.Name}'s, but not the files the project was made from (a modified disc or a bad dump): " +
              $"their fingerprint is {Short(found.DiscSha256)}, the project's {Short(made.DiscSha256)}.";
    }

    /// <summary>
    /// Why a release found in a folder without its fingerprint (<see cref="Detect"/>) isn't the one the project was made from, none when it
    /// is: whether its files are the same is only known once they're read
    /// </summary>
    public static string? WhyNotTheProjects(ReleaseRecord made, DetectedRelease found, string folder)
    {
        if (made.Platform == found.Platform.ToString() && made.Id == found.Id)
        {
            return null;
        }

        return $"The {RetailAssets.Describe(found.Platform)} game files in {folder} are {found.Name}'s, the project was made from {made.Name}'s. Give the files of {made.Name}.";
    }

    private static string Short(string sha256) => sha256.Length > 12 ? sha256[..12] : sha256;

    private static DiscSource Open(string folder)
    {
        if (!Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"{folder} isn't a folder");
        }

        return FolderDisc.Open(folder);
    }

    // The other version's disc or another game isn't the version's release, whatever release it is
    private static DetectedRelease DetectIn(IDiscSource disc, GamePlatform platform)
    {
        var release = DiscRelease.Detect(disc);
        if (release.Platform != platform)
        {
            throw new InvalidDataException($"{disc.Location} has the {RetailAssets.Describe(release.Platform)} version's game files ({release.Name}), not the {RetailAssets.Describe(platform)} version's");
        }

        return release;
    }
}
