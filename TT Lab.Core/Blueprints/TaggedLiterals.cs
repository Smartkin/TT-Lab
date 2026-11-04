using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

// A const's value written as a tagged literal, Float(x), Int(x) or Angle(x) (a tagged angle argument's value made a const, a new angle
// const, or typed so): its node's value pin shows and takes the literal's number alone, an angle's in degrees as AgentLab's Angle(x) has
// it, checked like a tagged argument's number, and the script keeps the literal
internal static class TaggedLiterals
{
    public const string Float = "Float";
    public const string Int = "Int";
    public const string Angle = "Angle";

    private static readonly Regex Literal = new(@"^(Float|Int|Angle)\(\s*(.*?)\s*\)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
    // What a tagged int keeps: 29 bits, signed, a tagged integer argument's range
    private const long IntLeast = -(1L << 28);
    private const long IntMost = (1L << 28) - 1;

    // The tag and number of a value written as a tagged literal, false for another value
    public static bool TryRead(string? value, out string tag, out string number)
    {
        if (value != null && Literal.Match(value.Trim()) is { Success: true } literal)
        {
            tag = literal.Groups[1].Value;
            number = literal.Groups[2].Value;
            return true;
        }

        tag = number = string.Empty;
        return false;
    }

    // The number typed as a tagged argument of the tag's kind writes it: a float's or an angle's a literal that lexes as a float, an
    // integer's in decimal within the 29 bits a tagged one keeps; null when it doesn't read, why saying why
    public static string? Number(string tag, string typed, string label, out string? why)
    {
        why = null;
        var text = typed.Trim();
        if (text.Length == 0)
        {
            return Refuse(out why, $"{label} needs a value");
        }

        if (tag == Int)
        {
            if (!TryInteger(text, out var integer))
            {
                return Refuse(out why, $"{label} takes an integer, not {text}");
            }

            return integer is < IntLeast or > IntMost
                ? Refuse(out why, $"{label} takes {IntLeast.ToString(CultureInfo.InvariantCulture)} to {IntMost.ToString(CultureInfo.InvariantCulture)}, not {text}")
                : integer.ToString(CultureInfo.InvariantCulture);
        }

        if (!TryFloat(text, out var number) || !float.IsFinite(number))
        {
            return Refuse(out why, tag == Angle ? $"{label} takes a number of degrees, not {text}" : $"{label} takes a number, not {text}");
        }

        // No tagged float is a denormal: the compiler takes one for an instance property's bits written as a float
        return float.IsSubnormal(number) ? Refuse(out why, $"{label} takes no denormal float") : AgentLabFormat.Float(number);
    }

    // The literal of the number typed in the tag, null when the number doesn't read
    public static string? Write(string tag, string typed, string label, out string? why)
    {
        return Number(tag, typed, label, out why) is { } number ? $"{tag}({number})" : null;
    }

    // What a tagged const's value pin is, in its tooltip
    public static string Describe(string tag)
    {
        return tag switch
        {
            Angle => "In degrees, the script writing it Angle(value): a tagged angle, which only tagged arguments take",
            Int => "The script writes it Int(value): a tagged integer, which only tagged arguments take",
            _ => "The script writes it Float(value): a tagged float, which only tagged arguments take"
        };
    }

    // A number the way the lexer reads one, a - before it or not: a float's digits or a point first, an integer's in decimal or hex
    private static bool TryFloat(string text, out float value)
    {
        value = 0;
        var negative = text.StartsWith('-');
        var digits = negative ? text[1..].TrimStart() : text;
        if (digits.Length == 0 || !(char.IsAsciiDigit(digits[0]) || digits[0] == '.') || digits.StartsWith("0x", StringComparison.Ordinal) ||
            !float.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var magnitude))
        {
            return false;
        }

        value = negative ? -magnitude : magnitude;
        return true;
    }

    private static bool TryInteger(string text, out long value)
    {
        value = 0;
        var negative = text.StartsWith('-');
        var digits = negative ? text[1..].TrimStart() : text;
        long magnitude;
        if (digits.StartsWith("0x", StringComparison.Ordinal))
        {
            if (digits.Length > 10 || !uint.TryParse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits))
            {
                return false;
            }

            magnitude = bits;
        }
        else if (digits.Length == 0 || !char.IsAsciiDigit(digits[0]) || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out magnitude))
        {
            return false;
        }

        value = negative ? -magnitude : magnitude;
        return true;
    }

    private static string? Refuse(out string? why, string reason)
    {
        why = reason;
        return null;
    }
}
