using System;
using System.Diagnostics;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab;

/// <summary>
/// A place a reference is written in: what it refers to, the values the place holds, what it's called in errors and what reads it. The
/// check and the compiler work a reference's value out through it alike: none and any the spec's values, a number as it's written within
/// the place's range, a name or string looked up, then refused above an object's 15 bits, masked, and refused where the place can't hold
/// it or reads it as none or any
/// </summary>
internal sealed class AgentLabReferenceSlot
{
    // A condition's parameter is the high 15 bits of its first word (TwinBehaviourCondition.Write)
    public const long ConditionParameterMost = 0x7FFF;
    // A state's child behaviour is a signed halfword whose -1 is no child
    public const long ChildBehaviourMost = Int16.MaxValue;
    // The game finds an object by its ID's low 15 bits, an ID past them is another object's
    public const long ObjectIdMost = 0x7FFF;

    private AgentLabReferenceSlot(AgentLabReferenceSpec spec, string place, string reader, long least, long most)
    {
        Spec = spec;
        Place = place;
        Reader = reader;
        Least = least;
        Most = most;
    }

    public AgentLabReferenceSpec Spec { get; }
    // The place in words, starting lower case: "field object of flags of SendUserMessage"
    public string Place { get; }
    // What reads the value: a command, a condition or a state
    public string Reader { get; }
    public long Least { get; }
    public long Most { get; }

    public static AgentLabReferenceSlot OfField(AgentLabArgumentField field, string parameter, string command)
    {
        var most = field.Width >= 32 ? UInt32.MaxValue : (1L << field.Width) - 1;
        return new AgentLabReferenceSlot(AgentLabParamSymbol.SpecOf(field), $"field {field.Name} of {parameter} of {command}", command, 0, most);
    }

    // A whole word: an int32 written signed or its bits in hex
    public static AgentLabReferenceSlot OfWord(AgentLabParamSymbol parameter, string command)
    {
        return new AgentLabReferenceSlot(parameter.ReferenceSpec, $"parameter {parameter.Name} of {command}", command, Int32.MinValue, UInt32.MaxValue);
    }

    public static AgentLabReferenceSlot OfCondition(AgentLabParamSymbol parameter, string condition)
    {
        return new AgentLabReferenceSlot(parameter.ReferenceSpec, $"parameter {parameter.Name} of {condition}", condition, 0, ConditionParameterMost);
    }

    public static AgentLabReferenceSlot OfChild(string state)
    {
        return new AgentLabReferenceSlot(ReferenceNode.ChildBehaviour, $"the child behaviour of state {state}", $"state {state}", 0, ChildBehaviourMost);
    }

    // What the place takes, as an error says it: "an object's name, a string, a number or none"
    public string Takes
    {
        get
        {
            var forms = $"{NameOf(Spec.Kind)}, a string, a number";
            if (Spec.None != null && Spec.Any != null)
            {
                return forms + ", none or any";
            }

            if (Spec.None != null)
            {
                return forms + " or none";
            }

            if (Spec.Any != null)
            {
                return forms + " or any";
            }

            var last = forms.LastIndexOf(", ", StringComparison.Ordinal);
            return forms[..last] + " or" + forms[(last + 1)..];
        }
    }

    // The place starting a sentence
    public string PlaceStarting => char.ToUpperInvariant(Place[0]) + Place[1..];

    /// <summary>
    /// The value the reference compiles to, null for a name or string without a resolver to look it up
    /// </summary>
    /// <param name="node">The reference</param>
    /// <param name="resolver">What looks names and strings up and tells what's wrong with a number, null to leave them</param>
    /// <param name="warn">Told what may be wrong with a reference that compiles, null when nobody asks</param>
    /// <param name="isRead">Whether the game reads the place: a number where it doesn't (a slot of a list past the list's count) is a
    /// leftover, nothing is asked about it</param>
    /// <exception cref="AgentLabSyntaxException">The reference has no value the place holds, at the reference</exception>
    public long? Encode(ReferenceNode node, IReferenceResolver resolver, Action<string> warn, bool isRead = true)
    {
        switch (node.Form)
        {
            case AgentLabReferenceForm.None:
                return Spec.None ?? throw Error(node, NoSpecial("none"));
            case AgentLabReferenceForm.Any:
                return Spec.Any ?? throw Error(node, NoSpecial("any"));
            case AgentLabReferenceForm.Number:
                if (node.Number < Least || node.Number > Most)
                {
                    throw Error(node, FormattableString.Invariant($"{PlaceStarting} takes {Least} to {Most}, not {node.Text}"));
                }

                // The place's none or any written as a number names nothing, the resolver isn't told the place's values
                if (warn != null && isRead && !IsSame(node.Number, Spec.None) && !IsSame(node.Number, Spec.Any))
                {
                    Warn(warn, resolver?.CheckNumber(Spec.Kind, node.Number));
                }

                return node.Number;
        }

        if (resolver == null)
        {
            return null;
        }

        var lookup = resolver.Lookup(Spec, node.Text, node.IsName);
        if (!lookup.IsFound)
        {
            throw Error(node, lookup.Error);
        }

        if (warn != null)
        {
            Warn(warn, lookup.Warning);
        }

        var value = lookup.Value;
        if (Spec.Kind == AgentLabReferenceKind.Object && !IsObjectId(value))
        {
            throw Error(node, FormattableString.Invariant($"Object {node} has the ID 0x{value:X}, past 0x{ObjectIdMost:X}: the game tells objects apart by their IDs' low 15 bits"));
        }

        var encoded = Spec.Mask == UInt32.MaxValue ? value : value & Spec.Mask;
        if (encoded < Least || encoded > Most)
        {
            throw Error(node, FormattableString.Invariant($"{NounOf(Spec.Kind)} {node} is {encoded}, past what {Place} holds ({Least} to {Most})"));
        }

        if (IsSame(encoded, Spec.None) || IsSame(encoded, Spec.Any))
        {
            var special = IsSame(encoded, Spec.None) ? "none" : "any";
            throw Error(node, FormattableString.Invariant($"{NounOf(Spec.Kind)} {node} has the {ValueWord(Spec.Kind)} {encoded}, which {Reader} reads as {special}"));
        }

        Debug.Assert(NameCompilesTo(Spec, encoded), $"{this} compiled a name to {encoded}, which the decompiler wouldn't ask the name of");
        return encoded;
    }

    /// <summary>
    /// Whether a name or string looked up to the value compiles to it in a place of the spec that holds the value, the values the
    /// decompiler asks the names of (<see cref="Syntax.AgentLabFormat.IsNamed"/>): <see cref="Encode"/> refuses the rest, a value the
    /// place reads as none or any, an object's ID past its low 15 bits (which masking would make another object's) and a behaviour
    /// past a state's child halfword
    /// </summary>
    public static bool NameCompilesTo(AgentLabReferenceSpec spec, long value)
    {
        if (IsSame(value, spec.None) || IsSame(value, spec.Any))
        {
            return false;
        }

        return spec.Kind switch
        {
            AgentLabReferenceKind.Object => IsObjectId(value),
            // a behaviour's only place is a state's child
            AgentLabReferenceKind.Behaviour => value is >= 0 and <= ChildBehaviourMost,
            _ => true
        };
    }

    private static bool IsObjectId(long value) => value is >= 0 and <= ObjectIdMost;

    // The error of none or any written where the place has none, which hover says too
    public string NoSpecial(string special)
    {
        return Spec.Kind == AgentLabReferenceKind.Behaviour
            ? $"{PlaceStarting} takes no {special}, a state without one has empty parentheses"
            : $"{PlaceStarting} takes no {special}, it takes {Takes}";
    }

    private static void Warn(Action<string> warn, string warning)
    {
        if (warning != null)
        {
            warn(warning);
        }
    }

    // The bits written: a special value and a value of the word compare as the same 32 bits (any = -1 is 0xFFFFFFFF), the decompiler's
    // none and any too (AgentLabFormat.ReferenceValue)
    public static bool IsSame(long value, long? special)
    {
        return special != null && unchecked((uint)value) == unchecked((uint)special.Value);
    }

    private static AgentLabSyntaxException Error(ReferenceNode node, string message)
    {
        return node.CoversTokens ? new AgentLabSyntaxException(message, node.FirstToken, node.LastToken) : new AgentLabSyntaxException(message, node.Token);
    }

    public static string NameOf(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => "an object's name",
            AgentLabReferenceKind.CollisionSurface => "a collision surface's name",
            AgentLabReferenceKind.ParticleSystem => "a particle system's name",
            AgentLabReferenceKind.Cutscene => "a cutscene's name",
            _ => "a behaviour's name"
        };
    }

    public static string NounOf(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => "Object",
            AgentLabReferenceKind.CollisionSurface => "Collision surface",
            AgentLabReferenceKind.ParticleSystem => "Particle system",
            AgentLabReferenceKind.Cutscene => "Cutscene",
            _ => "Behaviour"
        };
    }

    private static string ValueWord(AgentLabReferenceKind kind) => kind switch
    {
        AgentLabReferenceKind.ParticleSystem => "index",
        AgentLabReferenceKind.Cutscene => "word",
        _ => "ID"
    };

    public override string ToString() => $"{Place} {Spec}";
}
