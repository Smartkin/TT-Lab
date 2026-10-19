using System.Collections.Generic;
using System.Linq;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab.SymbolTable;

internal class AgentLabParamSymbol : AgentLabSymbol
{
    /// <summary>
    /// The fields of a packed parameter, in bit order, null for a plain one
    /// </summary>
    public IReadOnlyList<AgentLabArgumentField> Fields { get; }
    /// <summary>
    /// The game never reads it: scripts don't have it, the compiler writes the filler there
    /// </summary>
    public bool IsUnread { get; init; }
    /// <summary>
    /// The fields scripts gave it before (its old layout), which they get an error naming the new ones for; null without any
    /// </summary>
    public IReadOnlyList<AgentLabArgumentField> OldFields { get; init; }
    /// <summary>
    /// What a plain int parameter (a whole word, a condition's parameter) refers to, null for a plain value or a packed parameter,
    /// whose fields have their own (<see cref="AgentLabArgumentField.Reference"/>)
    /// </summary>
    public AgentLabReferenceDef Reference { get; init; }

    private AgentLabReferenceSpec _referenceSpec;

    /// <summary>
    /// What the compiler makes of <see cref="Reference"/>, null without one
    /// </summary>
    public AgentLabReferenceSpec ReferenceSpec => Reference == null ? null : _referenceSpec ??= Reference.ToSpec();

    public AgentLabParamSymbol(string name, AgentLabSymbol type = null, IReadOnlyList<AgentLabArgumentField> fields = null) : base(name, type)
    {
        Fields = fields;
    }

    /// <summary>
    /// What the compiler makes of a field's reference, null for a field that refers to nothing
    /// </summary>
    public static AgentLabReferenceSpec SpecOf(AgentLabArgumentField field)
    {
        return field.Reference?.ToSpec();
    }

    /// <summary>
    /// The fields scripts write, the ones the game reads
    /// </summary>
    public IEnumerable<AgentLabArgumentField> ReadFields => Fields?.Where(field => !field.Unread) ?? Enumerable.Empty<AgentLabArgumentField>();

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
                    if (field.Unread)
                    {
                        bits |= AgentLabCompilerFiller.Word & field.Mask;
                    }
                }
            }

            return bits;
        }
    }

    /// <summary>
    /// The bits the fields that refer to something have when a field group leaves them out: their none, else their any, else 0
    /// </summary>
    public uint LeftOutBits
    {
        get
        {
            var bits = 0u;
            foreach (var field in ReadFields)
            {
                if (field.Reference != null)
                {
                    bits = field.Set(bits, SpecOf(field).LeftOut);
                }
            }

            return bits;
        }
    }

    /// <summary>
    /// The field scripts can give of the name, null for none
    /// </summary>
    public AgentLabArgumentField FindField(string name)
    {
        var field = Find(Fields, name);
        return field is { Unread: false } ? field : null;
    }

    /// <summary>
    /// Why a group can't give a field of the name: the game never reads it, it's a field of the old layout (the one of its bits
    /// now), or there's none
    /// </summary>
    public string WhyNoField(string name, string actionName)
    {
        var fields = string.Join(", ", ReadFields.Select(field => field.Name));
        if (Find(Fields, name) is { Unread: true })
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
            { Unread: false } => $"Field {name} of {Name} of {actionName} was renamed to {now.Name}, check its value",
            { Unread: true } => $"Field {name} of {Name} of {actionName} held bits the game never reads, leave it out",
            _ => $"Field {name} is of an old layout of {Name} of {actionName}, its fields are now {fields}"
        };
    }

    /// <summary>
    /// A whole dword as its fields the game reads, the way the decompiler writes them
    /// </summary>
    public string AsFields(uint value) => PackedArgument.Format(value, Fields);

    private static AgentLabArgumentField Find(IReadOnlyList<AgentLabArgumentField> fields, string name)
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
