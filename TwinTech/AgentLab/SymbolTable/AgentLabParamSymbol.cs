using System.Collections.Generic;
using System.Linq;

namespace Twinsanity.AgentLab.SymbolTable;

internal class AgentLabParamSymbol : AgentLabSymbol
{
    /// <summary>
    /// The fields of a packed parameter, in bit order, null for a plain one
    /// </summary>
    public IReadOnlyList<AgentLabFieldDefinition> Fields { get; }
    /// <summary>
    /// The game never reads it: scripts don't have it, the compiler writes the filler there
    /// </summary>
    public bool IsUnread { get; init; }
    /// <summary>
    /// The fields scripts gave it before (its old layout), which they get an error naming the new ones for; null without any
    /// </summary>
    public IReadOnlyList<AgentLabFieldDefinition> OldFields { get; init; }

    public AgentLabParamSymbol(string name, AgentLabSymbol type = null, IReadOnlyList<AgentLabFieldDefinition> fields = null) : base(name, type)
    {
        Fields = fields;
    }

    /// <summary>
    /// The fields scripts write, the ones the game reads
    /// </summary>
    public IEnumerable<AgentLabFieldDefinition> ReadFields => Fields?.Where(field => !field.IsUnread) ?? Enumerable.Empty<AgentLabFieldDefinition>();

    /// <summary>
    /// The bits a field group starts from: the filler's in the fields the game never reads
    /// </summary>
    public uint FillerBits
    {
        get
        {
            var bits = 0u;
            if (Fields != null)
            {
                foreach (var field in Fields)
                {
                    if (field.IsUnread)
                    {
                        bits |= AgentLabCompilerFiller.Word & field.Mask;
                    }
                }
            }

            return bits;
        }
    }

    /// <summary>
    /// The field scripts can give of the name, null for none
    /// </summary>
    public AgentLabFieldDefinition FindField(string name)
    {
        var field = Find(Fields, name);
        return field is { IsUnread: false } ? field : null;
    }

    /// <summary>
    /// Why a group can't give a field of the name: the game never reads it, it's a field of the old layout (the one of its bits
    /// now), or there's none
    /// </summary>
    public string WhyNoField(string name, string actionName)
    {
        var fields = string.Join(", ", ReadFields.Select(field => field.Name));
        if (Find(Fields, name) is { IsUnread: true })
        {
            return $"The game never reads field {name} of {Name} of {actionName}, leave it out";
        }

        var old = Find(OldFields, name);
        if (old == null)
        {
            return $"Parameter {Name} of {actionName} has no field {name}, it has {fields}";
        }

        var now = Fields?.FirstOrDefault(field => field.Bit == old.Bit && field.Width == old.Width);
        return now switch
        {
            { IsUnread: false } => $"Field {name} of {Name} of {actionName} was renamed to {now.Name}, check its value",
            { IsUnread: true } => $"Field {name} of {Name} of {actionName} held bits the game never reads, leave it out",
            _ => $"Field {name} is of an old layout of {Name} of {actionName}, its fields are now {fields}"
        };
    }

    /// <summary>
    /// A whole dword as its fields the game reads, the way the decompiler writes them
    /// </summary>
    public string AsFields(uint value)
    {
        var parts = ReadFields.Where(field => field.Get(value) != 0).Select(field => field.IsBool ? $"{field.Name} = true" : $"{field.Name} = {field.Get(value)}");
        return "{" + string.Join(", ", parts) + "}";
    }

    private static AgentLabFieldDefinition Find(IReadOnlyList<AgentLabFieldDefinition> fields, string name)
    {
        if (fields == null)
        {
            return null;
        }

        foreach (var field in fields)
        {
            if (field.Name == name)
            {
                return field;
            }
        }

        return null;
    }
}

/// <summary>
/// What the compiler writes for what the game never reads: the NTSC version's tools' uninitialised memory in a command's words and
/// fields, 0 in a condition's parameter (what the NTSC version has there)
/// </summary>
internal static class AgentLabCompilerFiller
{
    public const uint Word = Twinsanity.TwinsanityInterchange.Common.AgentLab.AgentLabDefs.Filler;
    public const ushort ConditionParameter = Twinsanity.TwinsanityInterchange.Common.AgentLab.TwinBehaviourCondition.UnreadParameterFiller;
}

/// <summary>
/// One field of a packed parameter: <see cref="Width"/> bits from <see cref="Bit"/> up
/// </summary>
internal record AgentLabFieldDefinition(string Name, int Bit, int Width, bool IsBool, bool IsSigned, bool IsUnread = false)
{
    public uint Mask => Width >= 32 ? 0xFFFFFFFF : ((1u << Width) - 1) << Bit;

    public bool Fits(long value)
    {
        if (IsBool)
        {
            return value is 0 or 1;
        }

        if (Width >= 32)
        {
            return IsSigned ? value is >= int.MinValue and <= int.MaxValue : value is >= 0 and <= uint.MaxValue;
        }

        return IsSigned ? value >= -(1L << (Width - 1)) && value < 1L << (Width - 1) : value >= 0 && value < 1L << Width;
    }

    public long Get(uint dword)
    {
        var raw = (dword & Mask) >> Bit;
        if (IsSigned && Width < 32 && (raw & (1u << (Width - 1))) != 0)
        {
            return raw - (1L << Width);
        }

        return raw;
    }

    public uint Set(uint dword, long value) => (dword & ~Mask) | (((uint)value << Bit) & Mask);

    public override string ToString() => IsBool ? $"bool {Name}" : $"{(IsSigned ? "sint" : "int")} {Name} : {Width}";
}
