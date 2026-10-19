using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Discs;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Install;

// The disc an install is made of: its release as DiscRelease tells it from the executable, and its fingerprint (DiscFingerprint) once it's
// worked out, none until then
public sealed record DiscIdentity(DetectedRelease Release, string? Fingerprint);

public enum ReleaseMismatchKind
{
    // The mod has nothing of the disc's version of the game
    OtherVersion,
    // It's made for another release of the version
    OtherRelease,
    // The disc is the release the mod is made for, but not its files: a modified disc, a bad dump
    OtherFiles
}

public sealed record ReleaseMismatch(ReleaseMismatchKind Kind, string Message);

// Whether a mod installs with this core and on a disc. A mod installs only on the release it was made from (Q10): the disc's release ID, its
// executable's SHA-256 and the fingerprint of the files unpacking reads all have to be the mod's record's
public static class Compatibility
{
    // Why this core can't install the mod on any disc: a manifest of a newer format, a TT Lab of another major version or a newer one, a
    // plugin of a plugin API it doesn't load (ModManifest.WhyNotCompatible). None when it can
    public static string? WhyNot(ModManifest manifest, SemVer? ttLab = null) => manifest.WhyNotCompatible(ttLab ?? ModManifest.CurrentTtLab);

    // The mod's release of the version, none when the mod has nothing of that version
    public static ReleaseRecord? ReleaseFor(ModManifest manifest, GamePlatform platform)
    {
        return manifest.Releases.FirstOrDefault(release => release.Platform == platform.ToString());
    }

    // The releases the mod installs on, to show: "PS2 PAL 1.01 and Xbox NTSC"
    public static string Needs(ModManifest manifest) => string.Join(" and ", manifest.Releases.Select(release => release.Name));

    // Why the mod doesn't install on the disc, none when it does or the disc's files aren't worked out yet (its release is known then)
    public static ReleaseMismatch? CheckRelease(ModManifest manifest, DiscIdentity disc)
    {
        var release = disc.Release;
        var version = release.Platform.ToString();
        var needed = ReleaseFor(manifest, release.Platform);
        if (needed == null)
        {
            return new ReleaseMismatch(ReleaseMismatchKind.OtherVersion,
                $"{manifest.Name} has nothing of the {version} version, the disc is {release.Name}: it installs on {Needs(manifest)}");
        }

        if (needed.Id != release.Id)
        {
            return new ReleaseMismatch(ReleaseMismatchKind.OtherRelease, $"{manifest.Name} needs {needed.Name}, the disc is {release.Name}");
        }

        if (!string.Equals(needed.ExecutableSha256, release.ExecutableSha256, StringComparison.OrdinalIgnoreCase))
        {
            return new ReleaseMismatch(ReleaseMismatchKind.OtherFiles,
                $"The disc's {release.Executable} isn't {needed.Name}'s, which {manifest.Name} was made from: a modified disc?");
        }

        if (disc.Fingerprint != null && !string.Equals(needed.DiscSha256, disc.Fingerprint, StringComparison.OrdinalIgnoreCase))
        {
            return new ReleaseMismatch(ReleaseMismatchKind.OtherFiles,
                $"The disc's game files differ from the release {manifest.Name} was made from, {needed.Name} (a modified disc or a bad dump)");
        }

        return null;
    }

    // The mods' releases' names of the version, what an install needs of a disc: every one each mod needs
    public static IReadOnlyList<string> ReleasesNeeded(IEnumerable<ModManifest> mods, GamePlatform platform)
    {
        return mods.Select(mod => ReleaseFor(mod, platform)?.Name).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
    }
}
