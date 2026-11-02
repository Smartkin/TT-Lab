using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// What a value of a script is, which decides what's written there and what fits it
/// </summary>
public enum AgentLabValueKind
{
    /// <summary>
    /// A float: a literal that lexes as a float, or its bits in hex
    /// </summary>
    Float,

    /// <summary>
    /// An integer
    /// </summary>
    Int,

    /// <summary>
    /// A word or field the game reads as bits, written in hex
    /// </summary>
    Hex,

    /// <summary>
    /// true or false
    /// </summary>
    Bool,

    /// <summary>
    /// An angle in degrees, a tagged argument's
    /// </summary>
    Angle,

    /// <summary>
    /// One of an enum's values (a packet's setting, an assigner's type) or of a list of choices
    /// </summary>
    Enum,

    /// <summary>
    /// An object, a collision surface or a particle system the game reads by its ID or index
    /// </summary>
    Reference,

    /// <summary>
    /// A packed argument as a whole, <c>{name = value, ...}</c>: its fields are values of their own
    /// </summary>
    Fields,

    /// <summary>
    /// An if body's comparison, &gt; or &lt;
    /// </summary>
    Comparison,

    /// <summary>
    /// Any value: a const's
    /// </summary>
    Expression
}

/// <summary>
/// What a value can be besides a literal: one of the instance's own values, which the game reads when it runs
/// </summary>
public enum AgentLabPropertyForm
{
    /// <summary>
    /// Only literals and consts
    /// </summary>
    None,

    /// <summary>
    /// A tagged argument's <c>Prop(n)</c>, the instance's property n; <c>Raw(0x...)</c> keeps bits as they are
    /// </summary>
    Prop,

    /// <summary>
    /// A control packet's data's <c>InstanceFloat[n]</c>, the instance's float n
    /// </summary>
    InstanceFloat
}

/// <summary>
/// What a place of a script (a <see cref="ValueSite"/>) takes: the kind of value, its choices or range, what a new element writes there, what
/// leaving it out amounts to and whether a const's name goes there. It writes a value given for the place the way the decompiler writes it
/// (<see cref="Format"/>), so a value set by an edit reads like a decompiled one
/// </summary>
public sealed class ValueSlot
{
    private static readonly Regex Prop = new(@"^Prop\(\s*([0-9]+)\s*\)$", RegexOptions.CultureInvariant);
    private static readonly Regex Raw = new(@"^Raw\(\s*0x([0-9A-Fa-f]{1,8})\s*\)$", RegexOptions.CultureInvariant);
    private static readonly Regex InstanceFloat = new(@"^InstanceFloat\[\s*([0-9]+)\s*\]$", RegexOptions.CultureInvariant);
    // What a tagged int keeps: 29 bits, signed
    private const long TaggedIntMost = (1L << 28) - 1;
    // Prop(n) keeps the index in 29 bits
    private const long PropertyMost = (1L << 29) - 1;
    // The game's InstanceFloat[n] reads the instance's floats through the data's byte past 0x80, the compiler's array has 126
    private const int InstanceFloats = 126;

    internal ValueSlot(string name, AgentLabValueKind kind, string newValue = null, string defaultValue = null, AgentLabPropertyForm propertyForm = AgentLabPropertyForm.None,
        string enumName = null, IReadOnlyList<string> choices = null, AgentLabReferenceSpec reference = null, long minimum = long.MinValue, long maximum = long.MaxValue,
        bool isOptional = false, string whyNoConstants = null, string description = null, bool isSigned = true, int width = 32, bool takesBits = false)
    {
        Name = name;
        Kind = kind;
        NewValue = newValue;
        DefaultValue = defaultValue;
        PropertyForm = propertyForm;
        EnumName = enumName;
        Choices = choices ?? Array.Empty<string>();
        Reference = reference;
        Minimum = minimum;
        Maximum = maximum;
        IsOptional = isOptional;
        WhyNoConstants = whyNoConstants;
        Description = description;
        IsSigned = isSigned;
        Width = width;
        TakesBits = takesBits;
    }

    /// <summary>
    /// What the place is called: the parameter's, field's, setting's or data's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// What kind of value goes there
    /// </summary>
    public AgentLabValueKind Kind { get; }

    /// <summary>
    /// What a new element writes there (a new command's argument, a new packet's setting), null when a new element doesn't write it
    /// </summary>
    public string NewValue { get; }

    /// <summary>
    /// What leaving the value out amounts to (a field's 0 or none, a window of 0, the weight of the threshold), null when leaving it out is
    /// a value of its own (a packet's data not given) or it's always written
    /// </summary>
    public string DefaultValue { get; }

    /// <summary>
    /// What the place takes besides literals: one of the instance's own values
    /// </summary>
    public AgentLabPropertyForm PropertyForm { get; }

    /// <summary>
    /// The enum a <see cref="AgentLabValueKind.Enum"/> place takes a value of, null otherwise
    /// </summary>
    public string EnumName { get; }

    /// <summary>
    /// The values an enum or comparison takes, or the numbers a place takes only some of (a graph's own priority), none otherwise
    /// </summary>
    public IReadOnlyList<string> Choices { get; }

    /// <summary>
    /// What a <see cref="AgentLabValueKind.Reference"/> place refers to, null otherwise
    /// </summary>
    public AgentLabReferenceSpec Reference { get; }

    /// <summary>
    /// The least integer the place holds (a field's, a condition's parameter's, a reference's)
    /// </summary>
    public long Minimum { get; }

    /// <summary>
    /// The largest integer the place holds
    /// </summary>
    public long Maximum { get; }

    /// <summary>
    /// Whether the value can be left out: a statement or line taken out, a field left out of its braces, a packet's data not given
    /// </summary>
    public bool IsOptional { get; }

    /// <summary>
    /// Whether a const's name can be written there: the compiler takes no const where a reference, an attribute's number, the comparison or
    /// restart goes. An enum's place (a packet's setting, an assigner's type) takes a const of a value of its enum
    /// </summary>
    public bool TakesConstants => WhyNoConstants == null;

    /// <summary>
    /// Why no const's name can be written there, null when one can
    /// </summary>
    public string WhyNoConstants { get; }

    /// <summary>
    /// What the place is, as the definitions say it (a field's type and what it refers to), null without
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Whether a field holds a signed integer
    /// </summary>
    public bool IsSigned { get; }

    /// <summary>
    /// How many bits a field takes, 32 for a word
    /// </summary>
    public int Width { get; }

    // A plain float word of a command, which takes a hex number as its bits (the compiler reads one as the integer's value in the body's
    // values and a packet's data, as a raw word of any type in a tagged argument)
    internal bool TakesBits { get; }

    /// <summary>
    /// Whether what's written there (null for nothing) compiles to what a new element has there: a new command's argument, a field or
    /// statement left out, a new packet's setting. A const's name or anything else written is never a new element's
    /// </summary>
    public bool IsNewValue(string written)
    {
        if (written == null)
        {
            return NewValue == null || (DefaultValue != null && SameValue(DefaultValue, NewValue));
        }

        var newValue = NewValue ?? DefaultValue;
        return newValue != null && SameValue(written, newValue);
    }

    /// <summary>
    /// Whether two values written for the place compile to the same: numbers by what they're read as (-0.0 isn't 0.0), none and any by
    /// their numbers, the rest as written
    /// </summary>
    public bool SameValue(string first, string second)
    {
        if (first == null || second == null)
        {
            return first == second;
        }

        first = first.Trim();
        second = second.Trim();
        if (first == second)
        {
            return true;
        }

        switch (Kind)
        {
            case AgentLabValueKind.Float:
            case AgentLabValueKind.Angle:
                return ValueText.TryFloatBits(first, out var a) && ValueText.TryFloatBits(second, out var b) && a == b;
            case AgentLabValueKind.Int:
            case AgentLabValueKind.Hex:
                return ValueText.TryInteger(first, out var x) && ValueText.TryInteger(second, out var y) && x == y;
            case AgentLabValueKind.Reference:
                return ReferenceNumber(first) is { } one && ReferenceNumber(second) is { } other && one == other;
            default:
                return false;
        }
    }

    /// <summary>
    /// The value as the decompiler writes it for the place, or null when it doesn't read for the place, with why: a float as a literal that
    /// lexes as one (2 is 2.0) or, given in hex, of those bits (a plain float word of a command keeps them in hex where no literal gives them
    /// back, a tagged argument as Raw(0x...)), an integer in decimal within the place's range (its bits in hex where no decimal lexes),
    /// a hex place's in hex, true or false, an enum's value, a reference's none, any, number, name or string (quoted where it isn't a name),
    /// Prop(n) and Raw(0x...) for a tagged argument, InstanceFloat[n] for a packet's data, any value for a const. A const's name isn't one:
    /// the edits take those before
    /// </summary>
    public string Format(string text, out string why)
    {
        why = null;
        var value = text?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            why = $"{Name} needs a value";
            return null;
        }

        if (PropertyForm == AgentLabPropertyForm.Prop)
        {
            if (Prop.Match(value) is { Success: true } prop)
            {
                return ValueText.TryInteger(prop.Groups[1].Value, out var index) && index <= PropertyMost
                    ? $"Prop({index.ToString(CultureInfo.InvariantCulture)})"
                    : Refuse(out why, $"{Name}'s instance property is 0 to {PropertyMost.ToString(CultureInfo.InvariantCulture)}");
            }

            if (Raw.Match(value) is { Success: true } raw)
            {
                return $"Raw(0x{uint.Parse(raw.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture):X8})";
            }
        }

        if (PropertyForm == AgentLabPropertyForm.InstanceFloat && InstanceFloat.Match(value) is { Success: true } instance)
        {
            return ValueText.TryInteger(instance.Groups[1].Value, out var index) && index < InstanceFloats
                ? $"InstanceFloat[{index.ToString(CultureInfo.InvariantCulture)}]"
                : Refuse(out why, $"{Name}'s instance float is 0 to {InstanceFloats - 1}");
        }

        switch (Kind)
        {
            case AgentLabValueKind.Float:
            case AgentLabValueKind.Angle:
                return FormatFloat(value, out why);
            case AgentLabValueKind.Int:
                return FormatInteger(value, false, out why);
            case AgentLabValueKind.Hex:
                return FormatInteger(value, true, out why);
            case AgentLabValueKind.Bool:
                return value is "true" or "false" ? value : Refuse(out why, $"{Name} takes true or false, not {value}");
            case AgentLabValueKind.Enum:
            case AgentLabValueKind.Comparison:
                return Choices.Contains(value) ? value : Refuse(out why, $"{Name} takes {Listed(Choices)}, not {value}");
            case AgentLabValueKind.Reference:
                return FormatReference(value, out why);
            case AgentLabValueKind.Fields:
                return AgentLabFragment.Parse(FragmentKind.Factor, value) is { Error: null, Value.Kind: ArgumentKind.Fields } && !ValueText.HasComment(value)
                    ? value
                    : Refuse(out why, $"{Name} takes its fields, {{name = value, ...}}");
            default:
                var fragment = AgentLabFragment.Parse(FragmentKind.Expression, value);
                if (fragment.Error != null)
                {
                    return Refuse(out why, $"{value} doesn't read, {fragment.Error}");
                }

                return ValueText.HasComment(value) ? Refuse(out why, $"{value} has a comment, it would take in what's after it") : value;
        }
    }

    /// <summary>
    /// The place's kind and name, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Kind} {Name}";
    }

    // A float written the way the place reads it: hex is the compiler's integer anywhere but in a plain float word of a command (its bits) and
    // a tagged argument (a raw word of any type), so the body's values and a packet's data get a literal of the float, whose bits a hex value
    // gives
    private string FormatFloat(string value, out string why)
    {
        why = null;
        float number;
        if (ValueText.IsHex(value))
        {
            if (!ValueText.TryInteger(value, out var bits) || bits is < 0 or > uint.MaxValue)
            {
                return Refuse(out why, $"{Name} takes a number or a float's 32 bits in hex, not {value}");
            }

            if (TakesBits)
            {
                return "0x" + bits.ToString("X8", CultureInfo.InvariantCulture);
            }

            if (PropertyForm == AgentLabPropertyForm.Prop)
            {
                return $"Raw(0x{bits.ToString("X8", CultureInfo.InvariantCulture)})";
            }

            number = BitConverter.UInt32BitsToSingle((uint)bits);
        }
        else if (!ValueText.TryFloat(value, out number))
        {
            return Refuse(out why, $"{Name} takes a number, not {value}");
        }

        if (!float.IsFinite(number))
        {
            return Refuse(out why, $"{Name} takes a number, not {value}");
        }

        if (TakesBits)
        {
            return TaggedValue.FloatLiteral(number) ?? "0x" + BitConverter.SingleToUInt32Bits(number).ToString("X8", CultureInfo.InvariantCulture);
        }

        // No tagged float is a denormal: the compiler takes one for an instance property's bits written as a float
        if (PropertyForm == AgentLabPropertyForm.Prop && float.IsSubnormal(number))
        {
            return Refuse(out why, $"{Name} takes no denormal float: Prop(n) for an instance property, Raw(0x...) for the bits as they are");
        }

        return AgentLabFormat.Float(number);
    }

    private string FormatInteger(string value, bool hex, out string why)
    {
        why = null;
        if (!ValueText.TryInteger(value, out var number))
        {
            return Refuse(out why, $"{Name} takes {(Kind == AgentLabValueKind.Hex ? "a number" : "an integer")}, not {value}");
        }

        if (number < Minimum || number > Maximum)
        {
            return Refuse(out why, $"{Name} takes {Minimum.ToString(CultureInfo.InvariantCulture)} to {Maximum.ToString(CultureInfo.InvariantCulture)}, not {value}");
        }

        if (Choices.Count > 0 && !Choices.Contains(number.ToString(CultureInfo.InvariantCulture)))
        {
            return Refuse(out why, $"{Name} takes {Listed(Choices)}, not {value}");
        }

        if (hex)
        {
            var bits = Width >= 32 ? unchecked((uint)number) : (uint)number & (uint)((1L << Width) - 1);
            return "0x" + bits.ToString(Width >= 32 ? "X8" : "X", CultureInfo.InvariantCulture);
        }

        return number is > int.MinValue and <= int.MaxValue ? number.ToString(CultureInfo.InvariantCulture) : "0x" + unchecked((uint)number).ToString("X8", CultureInfo.InvariantCulture);
    }

    private string FormatReference(string value, out string why)
    {
        why = null;
        if (value == AbstractSyntaxTree.ReferenceNode.NoneWord)
        {
            return Reference.None != null ? value : Refuse(out why, $"{Name} has no none");
        }

        if (value == AbstractSyntaxTree.ReferenceNode.AnyWord)
        {
            return Reference.Any != null ? value : Refuse(out why, $"{Name} has no any");
        }

        if (ValueText.TryInteger(value, out var number))
        {
            return number >= Minimum && number <= Maximum
                ? AgentLabFormat.ReferenceNumber(number)
                : Refuse(out why, $"{Name} takes {Minimum.ToString(CultureInfo.InvariantCulture)} to {Maximum.ToString(CultureInfo.InvariantCulture)}, not {value}");
        }

        if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0] && value.IndexOf(value[0], 1) == value.Length - 1)
        {
            return value;
        }

        return AgentLabFormat.CanBeReference(value) ? AgentLabFormat.Reference(value) : Refuse(out why, $"{value} has both quote characters, no string of a script can hold it");
    }

    // A reference's value as a number: none, any or the number written; null for a name or string
    private long? ReferenceNumber(string text)
    {
        if (text == AbstractSyntaxTree.ReferenceNode.NoneWord)
        {
            return Reference?.None;
        }

        if (text == AbstractSyntaxTree.ReferenceNode.AnyWord)
        {
            return Reference?.Any;
        }

        return ValueText.TryInteger(text, out var number) ? number : null;
    }

    private static string Listed(IReadOnlyList<string> choices)
    {
        return choices.Count switch
        {
            0 => "nothing",
            1 => choices[0],
            _ => string.Join(", ", choices.Take(choices.Count - 1)) + " or " + choices[^1]
        };
    }

    private static string Refuse(out string why, string reason)
    {
        why = reason;
        return null;
    }
}

// The numbers values are written as, read the way the lexer reads them (a sign before them is an operation of the script's, which typed
// values may have)
internal static class ValueText
{
    public static bool IsHex(string text)
    {
        var digits = text.StartsWith('-') ? text[1..] : text;
        return digits.StartsWith("0x", StringComparison.Ordinal);
    }

    // An integer in decimal or hex (up to 32 bits), with a - before it or not
    public static bool TryInteger(string text, out long value)
    {
        value = 0;
        var negative = text.StartsWith('-');
        var digits = negative ? text[1..].TrimStart() : text;
        if (digits.StartsWith("0x", StringComparison.Ordinal))
        {
            if (digits.Length > 10 || !uint.TryParse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits))
            {
                return false;
            }

            value = negative ? -(long)bits : bits;
            return true;
        }

        if (digits.Length == 0 || !char.IsAsciiDigit(digits[0]) || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var magnitude) ||
            magnitude > uint.MaxValue)
        {
            return false;
        }

        value = negative ? -magnitude : magnitude;
        return true;
    }

    // A float in decimal (an integer's too), with a - before it or not
    public static bool TryFloat(string text, out float value)
    {
        value = 0;
        var negative = text.StartsWith('-');
        var digits = negative ? text[1..].TrimStart() : text;
        if (digits.Length == 0 || !(char.IsAsciiDigit(digits[0]) || digits[0] == '.') || IsHex(digits) ||
            !float.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var magnitude))
        {
            return false;
        }

        value = negative ? -magnitude : magnitude;
        return true;
    }

    // What a float written as a literal or its bits in hex is
    public static bool TryFloatBits(string text, out uint bits)
    {
        if (IsHex(text))
        {
            var ok = TryInteger(text, out var value) && value is >= 0 and <= uint.MaxValue;
            bits = ok ? (uint)value : 0;
            return ok;
        }

        if (TryFloat(text, out var number))
        {
            bits = BitConverter.SingleToUInt32Bits(number);
            return true;
        }

        bits = 0;
        return false;
    }

    // A text put in among others' tokens has no comment: it would run to its line's end over them
    public static bool HasComment(string text) => SyntaxModelBuilder.Comments(AgentLabLexer.Tokenize(text)).Count > 0;
}
