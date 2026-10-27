using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TT_Lab.Mods;

// A version as semver 2.0 has it: MAJOR.MINOR.PATCH, then a pre-release of dot-separated identifiers after a '-' and build metadata after a
// '+'. Precedence leaves the build out (CompareTo), equality doesn't. The numbers have no leading zeros and fit an int
internal sealed class SemVer : IComparable<SemVer>, IEquatable<SemVer>
{
    private readonly string[] _prerelease;
    private readonly string _text;

    private SemVer(int major, int minor, int patch, string[] prerelease, string? build)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        _prerelease = prerelease;
        Build = build;
        _text = $"{major}.{minor}.{patch}" + (prerelease.Length > 0 ? "-" + string.Join('.', prerelease) : string.Empty) + (build != null ? "+" + build : string.Empty);
    }

    public SemVer(int major, int minor, int patch) : this(major, minor, patch, [], null)
    {
        if (major < 0 || minor < 0 || patch < 0)
        {
            throw new ArgumentOutOfRangeException(major < 0 ? nameof(major) : minor < 0 ? nameof(minor) : nameof(patch), "A version's numbers can't be negative");
        }
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    public IReadOnlyList<string> Prerelease => _prerelease;

    public string? Build { get; }

    public bool IsPrerelease => _prerelease.Length > 0;

    // The version without its pre-release and build
    public SemVer Core => _prerelease.Length == 0 && Build == null ? this : new SemVer(Major, Minor, Patch);

    public static SemVer Parse(string text)
    {
        return TryParse(text, out var version, out var why) ? version : throw new FormatException(why);
    }

    public static bool TryParse(string? text, out SemVer version)
    {
        return TryParse(text, out version, out _);
    }

    public static string? WhyNot(string? text)
    {
        return TryParse(text, out _, out var why) ? null : why;
    }

    private static bool TryParse(string? text, out SemVer version, out string why)
    {
        version = null!;
        if (string.IsNullOrEmpty(text))
        {
            why = "A version can't be empty, it's MAJOR.MINOR.PATCH (1.0.0)";
            return false;
        }

        var rest = text;
        string? build = null;
        var plus = rest.IndexOf('+');
        if (plus >= 0)
        {
            build = rest[(plus + 1)..];
            rest = rest[..plus];
            if (!Identifiers(build, false, out _))
            {
                why = $"{text}'s build metadata after the '+' is dot-separated letters, digits and '-'";
                return false;
            }
        }

        string[] prerelease = [];
        var dash = rest.IndexOf('-');
        if (dash >= 0)
        {
            if (!Identifiers(rest[(dash + 1)..], true, out prerelease))
            {
                why = $"{text}'s pre-release after the '-' is dot-separated letters, digits and '-', its numbers without leading zeros";
                return false;
            }

            rest = rest[..dash];
        }

        var numbers = rest.Split('.');
        if (numbers.Length != 3 || !Number(numbers[0], out var major) || !Number(numbers[1], out var minor) || !Number(numbers[2], out var patch))
        {
            why = $"{text} isn't a version: MAJOR.MINOR.PATCH (1.0.0), three numbers without leading zeros";
            return false;
        }

        version = new SemVer(major, minor, patch, prerelease, build);
        why = string.Empty;
        return true;
    }

    private static bool Number(string text, out int value)
    {
        value = 0;
        return text.Length > 0 && text.All(char.IsAsciiDigit) && (text.Length == 1 || text[0] != '0') &&
               int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool Identifiers(string text, bool numbersWithoutLeadingZeros, out string[] identifiers)
    {
        identifiers = text.Split('.');
        foreach (var identifier in identifiers)
        {
            if (identifier.Length == 0 || !identifier.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'))
            {
                return false;
            }

            if (numbersWithoutLeadingZeros && identifier.Length > 1 && identifier[0] == '0' && identifier.All(char.IsAsciiDigit))
            {
                return false;
            }
        }

        return true;
    }

    public int CompareTo(SemVer? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = Major != other.Major ? Major.CompareTo(other.Major) : Minor != other.Minor ? Minor.CompareTo(other.Minor) : Patch.CompareTo(other.Patch);
        if (core != 0)
        {
            return core;
        }

        // A pre-release comes before its release
        if (_prerelease.Length == 0 || other._prerelease.Length == 0)
        {
            return other._prerelease.Length.CompareTo(_prerelease.Length);
        }

        for (var i = 0; i < Math.Min(_prerelease.Length, other._prerelease.Length); i++)
        {
            var compared = CompareIdentifiers(_prerelease[i], other._prerelease[i]);
            if (compared != 0)
            {
                return compared;
            }
        }

        return _prerelease.Length.CompareTo(other._prerelease.Length);
    }

    // Numbers by their value (no leading zeros, so the longer one is larger), before words, which go by their ASCII order
    private static int CompareIdentifiers(string left, string right)
    {
        var leftNumber = left.All(char.IsAsciiDigit);
        var rightNumber = right.All(char.IsAsciiDigit);
        if (leftNumber && rightNumber)
        {
            return left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(left, right);
        }

        if (leftNumber != rightNumber)
        {
            return leftNumber ? -1 : 1;
        }

        return Math.Sign(string.CompareOrdinal(left, right));
    }

    public bool Equals(SemVer? other) => other is not null && _text == other._text;

    public override bool Equals(object? obj) => obj is SemVer other && Equals(other);

    public override int GetHashCode() => _text.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _text;

    public static bool operator ==(SemVer? left, SemVer? right) => left?.Equals(right) ?? right is null;

    public static bool operator !=(SemVer? left, SemVer? right) => !(left == right);

    public static bool operator <(SemVer left, SemVer right) => left.CompareTo(right) < 0;

    public static bool operator >(SemVer left, SemVer right) => left.CompareTo(right) > 0;

    public static bool operator <=(SemVer left, SemVer right) => left.CompareTo(right) <= 0;

    public static bool operator >=(SemVer left, SemVer right) => left.CompareTo(right) >= 0;
}
