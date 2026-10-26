using System;
using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Mods;

// A release of the game a project was made from and its mods install on: the platform (PS2, Xbox), the release's ID (ps2-pal-1.01,
// xbox-ntsc, Discs.DiscRelease), its name to show, the executable and its SHA-256, and the disc's fingerprint: the SHA-256 of the listing of
// the files unpacking reads (Discs.DiscFingerprint). Hashes are lowercase hex
internal sealed record ReleaseRecord(string Platform, string Id, string Name, string Executable, string ExecutableSha256, string DiscSha256)
{
    // The same release with the same game files, whatever it's called
    public bool Matches(ReleaseRecord other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return IsSameRelease(other) && string.Equals(ExecutableSha256, other.ExecutableSha256, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(DiscSha256, other.DiscSha256, StringComparison.OrdinalIgnoreCase);
    }

    // The same release, its files the same or not (a modified disc, a bad dump)
    public bool IsSameRelease(ReleaseRecord other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(Platform, other.Platform, StringComparison.Ordinal) && string.Equals(Id, other.Id, StringComparison.Ordinal);
    }

    internal IEnumerable<string> Problems(string where)
    {
        if (Platform is not ("PS2" or "Xbox"))
        {
            yield return $"{where}'s platform is {Platform ?? "missing"}, it's PS2 or Xbox";
        }

        if (string.IsNullOrEmpty(Id))
        {
            yield return $"{where} has no ID";
        }
        else if (!IsReleaseId(Id))
        {
            yield return $"{where}'s ID {Id} isn't a release's: lowercase letters and digits between '-' and '.' (ps2-pal-1.01)";
        }
        else if (Platform is "PS2" or "Xbox" && !Id.StartsWith(Platform.ToLowerInvariant() + "-", StringComparison.Ordinal))
        {
            yield return $"{where}'s ID {Id} isn't of a {Platform} release";
        }

        if (string.IsNullOrWhiteSpace(Name) || Name.Any(char.IsControl))
        {
            yield return $"{where} has no name to show";
        }

        if (!IsFileName(Executable))
        {
            yield return $"{where}'s executable isn't the name of a file of the disc";
        }

        if (!IsSha256(ExecutableSha256))
        {
            yield return $"{where}'s executable SHA-256 isn't 64 lowercase hex digits";
        }

        if (!IsSha256(DiscSha256))
        {
            yield return $"{where}'s disc SHA-256 isn't 64 lowercase hex digits";
        }
    }

    internal static bool IsReleaseId(string? id)
    {
        return !string.IsNullOrEmpty(id) && id.Length <= 64 && id.Split('-', '.').All(part => part.Length > 0 && part.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9'));
    }

    internal static bool IsSha256(string? text) => IsLowercaseHex(text, 64);

    internal static bool IsLowercaseHex(string? text, int length)
    {
        return text != null && text.Length == length && text.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    internal static bool IsFileName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && name != "." && name != ".." &&
               name.All(character => character >= ' ' && character <= '~' && character is not ('/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'));
    }
}
