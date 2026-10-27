using System;
using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Mods;

// The versions a dependency takes, npm's way: comparators separated by spaces, all of which a version has to satisfy. A comparator is a whole
// version, alone or after '=' (that version), '>=', '>', '<=', '<', '^' (up to the next major, the next minor below 1.0.0, the next patch
// below 0.1.0) or '~' (up to the next minor). A pre-release only satisfies a range with a comparator of a pre-release of its own
// MAJOR.MINOR.PATCH, so ^1.0.0 takes no 2.0.0-beta and >=1.0.0-beta.2 takes 1.0.0-rc.1 but no 1.1.0-alpha. Versions' numbers fit an int, so
// ~1.2147483647.0 goes up to 2.0.0 and ^2147483647.0.0 takes every version from it
internal sealed class VersionRange
{
    private readonly (Operation Operation, SemVer Version)[] _comparators;
    private readonly string _text;

    private VersionRange((Operation Operation, SemVer Version)[] comparators, string text)
    {
        _comparators = comparators;
        _text = text;
    }

    private enum Operation
    {
        Equal,
        Greater,
        GreaterOrEqual,
        Less,
        LessOrEqual
    }

    public static VersionRange Parse(string text)
    {
        return TryParse(text, out var range, out var why) ? range : throw new FormatException(why);
    }

    public static bool TryParse(string? text, out VersionRange range)
    {
        return TryParse(text, out range, out _);
    }

    public static string? WhyNot(string? text)
    {
        return TryParse(text, out _, out var why) ? null : why;
    }

    // ^version: what a dependency on a version takes by default
    public static VersionRange Caret(SemVer version) => Parse("^" + version);

    public static VersionRange Exact(SemVer version) => Parse(version.ToString());

    public bool Contains(SemVer version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (!_comparators.All(comparator => Satisfies(version, comparator.Operation, comparator.Version)))
        {
            return false;
        }

        return !version.IsPrerelease || _comparators.Any(comparator => comparator.Version.IsPrerelease && SameCore(comparator.Version, version));
    }

    public override string ToString() => _text;

    private static bool TryParse(string? text, out VersionRange range, out string why)
    {
        range = null!;
        var tokens = text?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (tokens.Length == 0)
        {
            why = "A version range can't be empty: a version (1.2.0), or comparators like ^1.2.0, ~1.2.0, >=1.2.0 <2.0.0";
            return false;
        }

        var comparators = new List<(Operation, SemVer)>();
        var written = new List<string>();
        foreach (var token in tokens)
        {
            var (prefix, versionText) = token switch
            {
                _ when token.StartsWith(">=", StringComparison.Ordinal) => (">=", token[2..]),
                _ when token.StartsWith("<=", StringComparison.Ordinal) => ("<=", token[2..]),
                _ when token[0] is '>' or '<' or '=' or '^' or '~' => (token[..1], token[1..]),
                _ => (string.Empty, token)
            };
            var whyNotVersion = SemVer.WhyNot(versionText);
            if (whyNotVersion != null)
            {
                why = $"{token} isn't a comparator of a version range: {whyNotVersion}";
                return false;
            }

            var version = SemVer.Parse(versionText);
            written.Add(prefix == "=" ? version.ToString() : prefix + version);
            switch (prefix)
            {
                case "" or "=":
                    comparators.Add((Operation.Equal, version));
                    break;
                case ">=":
                    comparators.Add((Operation.GreaterOrEqual, version));
                    break;
                case ">":
                    comparators.Add((Operation.Greater, version));
                    break;
                case "<=":
                    comparators.Add((Operation.LessOrEqual, version));
                    break;
                case "<":
                    comparators.Add((Operation.Less, version));
                    break;
                case "^":
                    comparators.Add((Operation.GreaterOrEqual, version));
                    AddBelow(comparators, CaretBound(version));
                    break;
                default:
                    comparators.Add((Operation.GreaterOrEqual, version));
                    AddBelow(comparators, LowestPrerelease(version.Major, version.Minor + 1L, 0));
                    break;
            }
        }

        range = new VersionRange(comparators.ToArray(), string.Join(' ', written));
        why = string.Empty;
        return true;
    }

    private static void AddBelow(List<(Operation, SemVer)> comparators, SemVer? bound)
    {
        if (bound != null)
        {
            comparators.Add((Operation.Less, bound));
        }
    }

    private static SemVer? CaretBound(SemVer version)
    {
        if (version.Major > 0)
        {
            return LowestPrerelease(version.Major + 1L, 0, 0);
        }

        return version.Minor > 0 ? LowestPrerelease(0, version.Minor + 1L, 0) : LowestPrerelease(0, 0, version.Patch + 1L);
    }

    // The lowest version of MAJOR.MINOR.PATCH (its first pre-release), so a bound below it leaves out its pre-releases too. A number past an
    // int, which no version has, carries into the one before it (below 0.0.2147483648-0 is below 0.1.0-0), and a major past it is no bound
    private static SemVer? LowestPrerelease(long major, long minor, long patch)
    {
        if (patch > int.MaxValue)
        {
            patch = 0;
            minor++;
        }

        if (minor > int.MaxValue)
        {
            minor = 0;
            major++;
        }

        return major > int.MaxValue ? null : SemVer.Parse($"{major}.{minor}.{patch}-0");
    }

    private static bool Satisfies(SemVer version, Operation operation, SemVer bound)
    {
        var compared = version.CompareTo(bound);
        return operation switch
        {
            Operation.Equal => compared == 0,
            Operation.Greater => compared > 0,
            Operation.GreaterOrEqual => compared >= 0,
            Operation.Less => compared < 0,
            _ => compared <= 0
        };
    }

    private static bool SameCore(SemVer left, SemVer right) => left.Major == right.Major && left.Minor == right.Minor && left.Patch == right.Patch;
}
