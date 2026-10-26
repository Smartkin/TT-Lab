using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace Twinsanity.TwinsanityInterchange.Common.AgentLab
{
    /// <summary>
    /// The commands and conditions of a version of the game as the decompilation has them (AgentLabSync.py writes them), which
    /// LabActionGenerator.py writes the compiler's definitions of
    /// </summary>
    public class AgentLabDefs
    {
        /// <summary>
        /// What a word or the bits of a field the game never reads hold, the NTSC version's tools' uninitialised memory: scripts
        /// don't have them, the compiler writes this there
        /// </summary>
        public const UInt32 Filler = 0xCDCDCDCD;

        /// <summary>
        /// The conditions by index, both versions have the same (the PS2 definitions keep them)
        /// </summary>
        public Dictionary<String, AgentLabConditionDef> Conditions { get; set; }
        public List<String> CommandSizes { get; set; }
        public List<Int32> DeletedCommands { get; set; }
        public Dictionary<String, AgentLabCommandDef> CommandMap { get; set; }

        public AgentLabConditionDef GetCondition(UInt32 index)
        {
            if (Conditions == null || !Conditions.TryGetValue(index.ToString(), out var condition))
            {
                return null;
            }

            return condition;
        }
    }
    /// <summary>
    /// A condition: its name, the parameter its check reads (none: it reads none, scripts don't give one and the compiler writes 0),
    /// what it does and the names it went by before, which scripts get an error for
    /// </summary>
    public class AgentLabConditionDef
    {
        public String Name { get; set; }
        public String Parameter { get; set; }
        /// <summary>
        /// What the parameter refers to (an object's ID), null for a plain value
        /// </summary>
        public AgentLabReferenceDef ParameterReference { get; set; }
        public String Description { get; set; }
        public List<String> OldNames { get; set; }
        /// <summary>
        /// The game has no condition of the index, scripts naming it get an error
        /// </summary>
        public Boolean Deleted { get; set; }
    }
    public class AgentLabCommandDef
    {
        public String Name { get; set; }
        /// <summary>
        /// Type of each argument dword: single, int32, hex, or the tagged values tfloat, tint and tangle
        /// </summary>
        public List<String> Arguments { get; set; }
        /// <summary>
        /// Names of the arguments in the same order, missing ones get param1, param2...
        /// </summary>
        public List<String> ArgumentNames { get; set; }
        /// <summary>
        /// The fields of the arguments the game packs into one dword (flags, bytes, halfwords), by argument index. The
        /// fields of an argument cover all its 32 bits
        /// </summary>
        public Dictionary<String, List<AgentLabArgumentField>> ArgumentFields { get; set; }
        /// <summary>
        /// What the arguments the game reads whole as an ID or an index refer to, by argument index; a packed field's is its own
        /// <see cref="AgentLabArgumentField.Reference"/>
        /// </summary>
        public Dictionary<String, AgentLabReferenceDef> ArgumentReferences { get; set; }
        /// <summary>
        /// The arguments the game never reads, by index: scripts don't have them, they're the filler
        /// </summary>
        public List<Int32> Unread { get; set; }
        /// <summary>
        /// The fields arguments had before (their old layouts), by argument index, which scripts get an error naming the new ones for
        /// </summary>
        public Dictionary<String, List<AgentLabArgumentField>> OldFields { get; set; }
        /// <summary>
        /// Names the command went by before, which scripts get an error naming the new one for
        /// </summary>
        public List<String> OldNames { get; set; }
        public String Description { get; set; }
        /// <summary>
        /// The game has no command of the index, scripts naming it get an error
        /// </summary>
        public Boolean Deleted { get; set; }

        public Boolean IsUnread(Int32 argument)
        {
            return Unread != null && Unread.Contains(argument);
        }

        public List<AgentLabArgumentField> GetFields(Int32 argument)
        {
            if (ArgumentFields == null || !ArgumentFields.TryGetValue(argument.ToString(), out var fields))
            {
                return null;
            }

            return fields;
        }

        /// <summary>
        /// What the argument read whole refers to, null for a plain value or a packed one (its fields have their own)
        /// </summary>
        public AgentLabReferenceDef GetReference(Int32 argument)
        {
            if (ArgumentReferences == null || !ArgumentReferences.TryGetValue(argument.ToString(CultureInfo.InvariantCulture), out var reference))
            {
                return null;
            }

            return reference;
        }

        /// <summary>
        /// Whether the game reads a reference of the command's words: one that isn't a slot of a list always; a slot of a list (its
        /// <see cref="AgentLabReferenceDef.CountedBy"/>) while its place among the list's slots, the command's references counted by
        /// the same parameter in the order of the arguments and their fields, is below the count's value; and a slot of
        /// RequestFocus's hanging list (<see cref="AgentLabReferenceDef.Hanging"/>) also while its place in that list is below its
        /// count, as long as the list's count isn't 0
        /// </summary>
        /// <param name="argument">The word the reference is in</param>
        /// <param name="field">The packed field that is the reference, null for the whole word's</param>
        /// <param name="arguments">The command's words</param>
        /// <exception cref="InvalidDataException">A count names a parameter or field the command doesn't have</exception>
        public Boolean ReadsReference(Int32 argument, AgentLabArgumentField field, IReadOnlyList<UInt32> arguments)
        {
            var reference = field == null ? GetReference(argument) : field.Reference;
            if (reference == null || String.IsNullOrEmpty(reference.CountedBy))
            {
                return true;
            }

            var count = CountOf(reference.CountedBy, arguments);
            if (count == 0)
            {
                return false;
            }

            if (PlaceOf(argument, field, other => other.CountedBy == reference.CountedBy) < count)
            {
                return true;
            }

            return !String.IsNullOrEmpty(reference.Hanging) && PlaceOf(argument, field, other => other.Hanging == reference.Hanging) < CountOf(reference.Hanging, arguments);
        }

        // The value of a count, parameter or parameter.field, in the command's words
        private Int64 CountOf(String path, IReadOnlyList<UInt32> arguments)
        {
            var dot = path.IndexOf('.');
            var parameter = dot < 0 ? path : path[..dot];
            var argument = ArgumentNames?.IndexOf(parameter) ?? -1;
            if (argument < 0)
            {
                throw new InvalidDataException($"{Name}'s references are counted by {path}, which {Name} doesn't have");
            }

            var word = argument < arguments.Count ? arguments[argument] : 0u;
            if (dot < 0)
            {
                return word;
            }

            var fieldName = path[(dot + 1)..];
            var field = GetFields(argument)?.Find(candidate => candidate.Name == fieldName);
            if (field == null)
            {
                throw new InvalidDataException($"{Name}'s references are counted by {path}, which {Name} doesn't have");
            }

            return field.Get(word);
        }

        // The place of a reference among the command's references a test picks, in the order of the arguments and their fields
        private Int32 PlaceOf(Int32 argument, AgentLabArgumentField field, Predicate<AgentLabReferenceDef> isOfTheList)
        {
            var place = 0;
            var words = WordCount;
            for (var index = 0; index < words; index++)
            {
                var fields = GetFields(index);
                if (fields == null)
                {
                    var reference = GetReference(index);
                    if (reference != null && isOfTheList(reference))
                    {
                        if (index == argument && field == null)
                        {
                            return place;
                        }

                        place++;
                    }

                    continue;
                }

                foreach (var other in fields)
                {
                    if (other.Reference == null || !isOfTheList(other.Reference))
                    {
                        continue;
                    }

                    if (index == argument && field != null && other.Name == field.Name)
                    {
                        return place;
                    }

                    place++;
                }
            }

            return place;
        }

        // How many words the definitions describe
        private Int32 WordCount
        {
            get
            {
                var count = Math.Max(Arguments?.Count ?? 0, ArgumentNames?.Count ?? 0);
                foreach (var key in ArgumentFields?.Keys ?? (IEnumerable<String>)Array.Empty<String>())
                {
                    count = Math.Max(count, Int32.Parse(key, CultureInfo.InvariantCulture) + 1);
                }

                foreach (var key in ArgumentReferences?.Keys ?? (IEnumerable<String>)Array.Empty<String>())
                {
                    count = Math.Max(count, Int32.Parse(key, CultureInfo.InvariantCulture) + 1);
                }

                return count;
            }
        }
    }
    /// <summary>
    /// What a word, a packed field or a condition's parameter refers to, as the definitions keep it: the kind of what it names (an
    /// object by its ID, a collision surface by its ID, a particle system by its index), the values the game gives a meaning of their
    /// own, whether it compares an object's whole ID, whether the game makes an instance of the object and, for a slot of a list, the
    /// count the game reads the slots below of. The numbers are text, hex (<c>0xFF</c>) or decimal (<c>-1</c>), written into the
    /// definitions as they are; what the compiler and decompiler make of it is its <see cref="ToSpec"/>
    /// </summary>
    public class AgentLabReferenceDef
    {
        /// <summary>
        /// What it names: object, surface or particle
        /// </summary>
        public String Kind { get; set; }
        /// <summary>
        /// The value the game reads as nothing (no filter, no instance, no particle system), null for none
        /// </summary>
        public String None { get; set; }
        /// <summary>
        /// The value the game reads as every one (any object, any surface), null for none
        /// </summary>
        public String Any { get; set; }
        /// <summary>
        /// The game compares an object's whole ID, not its low 15 bits
        /// </summary>
        public Boolean Whole { get; set; }
        /// <summary>
        /// The game makes an instance of the object there (SpawnResidentAgent, AttachSpring's end, CreateCrateContents, Shoot), so the
        /// object has to be loaded wherever the script runs: a build brings it into the chunks the script is built into. Every other
        /// place only compares an object's ID
        /// </summary>
        public Boolean Spawns { get; set; }
        /// <summary>
        /// For a slot of a list: the command's parameter holding how many of the list's slots the game reads, <c>parameter.field</c>
        /// for a field of a packed one. The list's slots are the command's references counted by it, in the order of the arguments
        /// and their fields
        /// </summary>
        public String CountedBy { get; set; }
        /// <summary>
        /// For a slot of RequestFocus's hanging list: the parameter or field counting that list, whose slots are the command's
        /// references naming it in order, read below it while the list's count isn't 0
        /// </summary>
        public String Hanging { get; set; }

        /// <summary>
        /// Whether nothing of it is set, which is no reference
        /// </summary>
        [JsonIgnore]
        public Boolean IsEmpty => String.IsNullOrEmpty(Kind) && String.IsNullOrEmpty(None) && String.IsNullOrEmpty(Any) && !Whole && !Spawns
                                  && String.IsNullOrEmpty(CountedBy) && String.IsNullOrEmpty(Hanging);

        /// <summary>
        /// What the compiler and decompiler make of it
        /// </summary>
        /// <exception cref="InvalidDataException">It isn't a reference the definitions can have</exception>
        public AgentLabReferenceSpec ToSpec()
        {
            return AgentLabReferenceSpec.Of(this);
        }

        /// <summary>
        /// A number of a reference: hex with <c>0x</c> (up to 32 bits) or decimal, with a <c>-</c> before it or not, the way the
        /// definitions' lexer reads them
        /// </summary>
        public static Boolean TryParseValue(String text, out Int64 value)
        {
            value = 0;
            if (String.IsNullOrEmpty(text))
            {
                return false;
            }

            var negative = text[0] == '-';
            var digits = negative ? text[1..] : text;
            Int64 magnitude;
            if (digits.StartsWith("0x", StringComparison.Ordinal))
            {
                if (!UInt32.TryParse(digits[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits))
                {
                    return false;
                }

                magnitude = bits;
            }
            else if (digits.Length == 0 || !Char.IsAsciiDigit(digits[0]) || !Int64.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out magnitude))
            {
                return false;
            }

            value = negative ? -magnitude : magnitude;
            return true;
        }

        /// <summary>
        /// The reference as the definitions declare it after an int, <c>&lt;object, none = 0xFF, whole&gt;</c> (the kind, then
        /// none, any, whole, spawns, countedBy and hanging when they're given, the numbers as they're written, the counts quoted like
        /// the descriptions), empty for one of nothing: what LabActionGenerator.py and <see cref="LabDefinitionsWriter"/> write
        /// </summary>
        public override String ToString()
        {
            return LabDefinitionsWriter.Reference(this);
        }
    }
    /// <summary>
    /// One field of a packed argument: <see cref="Width"/> bits from <see cref="Bit"/> up, a bool (1 bit), an unsigned int or a signed int (sint)
    /// </summary>
    public class AgentLabArgumentField
    {
        public const String BoolType = "bool";
        public const String IntType = "int";
        public const String SignedIntType = "sint";

        public String Name { get; set; }
        public Int32 Bit { get; set; }
        public Int32 Width { get; set; }
        public String Type { get; set; }
        /// <summary>
        /// The game never reads the field: scripts don't have it, it's the filler's bits
        /// </summary>
        public Boolean Unread { get; set; }
        /// <summary>
        /// What the field refers to (an object's ID, a collision surface's ID, a particle system's index), null for a plain value
        /// </summary>
        public AgentLabReferenceDef Reference { get; set; }

        public Boolean IsBool => Type == BoolType;
        public Boolean IsSigned => Type == SignedIntType;
        public UInt32 Mask => Width >= 32 ? 0xFFFFFFFF : ((1u << Width) - 1) << Bit;

        /// <summary>
        /// The field's value in a dword, sign extended when signed
        /// </summary>
        public Int64 Get(UInt32 value)
        {
            var raw = (value & Mask) >> Bit;
            if (IsSigned && Width < 32 && (raw & (1u << (Width - 1))) != 0)
            {
                return (Int64)raw - (1L << Width);
            }

            return raw;
        }

        /// <summary>
        /// Whether a value fits the field: 0 or 1 for bools, the unsigned or two's complement range otherwise
        /// </summary>
        public Boolean Fits(Int64 value)
        {
            if (IsBool)
            {
                return value == 0 || value == 1;
            }

            if (Width >= 32)
            {
                return IsSigned ? value >= Int32.MinValue && value <= Int32.MaxValue : value >= 0 && value <= UInt32.MaxValue;
            }

            return IsSigned ? value >= -(1L << (Width - 1)) && value < 1L << (Width - 1) : value >= 0 && value < 1L << Width;
        }

        public UInt32 Set(UInt32 dword, Int64 value)
        {
            return (dword & ~Mask) | (((UInt32)value << Bit) & Mask);
        }

        /// <summary>
        /// The field as the definitions declare it: <c>bool name</c>, <c>int name : width</c> or <c>sint name : width</c>, what it
        /// refers to after its type (<c>int&lt;object, none = 0xFF&gt; object : 16</c>)
        /// </summary>
        public override String ToString()
        {
            var reference = Reference?.ToString() ?? "";
            return IsBool ? $"bool{reference} {Name}" : $"{(IsSigned ? SignedIntType : IntType)}{reference} {Name} : {Width}";
        }
    }
    /// <summary>
    /// The script form of a packed argument: <c>{name = value, ...}</c> with the fields the game reads in the order they're declared, but
    /// those holding what the compiler gives a field a script leaves out (0, a reference's none, else its any)
    /// </summary>
    public static class PackedArgument
    {
        /// <param name="value">The word</param>
        /// <param name="fields">Its fields</param>
        /// <param name="reference">How a reference field's value is written, given the field and its value (the decompiler's names); null
        /// for none, any and numbers (<see cref="AgentLabFormat.ReferenceValue"/> without names)</param>
        public static String Format(UInt32 value, IReadOnlyList<AgentLabArgumentField> fields, Func<AgentLabArgumentField, Int64, String> reference = null)
        {
            var parts = new List<String>();
            foreach (var field in fields)
            {
                var spec = SpecOf(field);
                var fieldValue = field.Get(value);
                if (field.Unread || fieldValue == (spec?.LeftOut ?? 0))
                {
                    continue;
                }

                if (field.IsBool)
                {
                    parts.Add($"{field.Name} = true");
                }
                else if (field.Name.StartsWith("unused"))
                {
                    // leftover tool memory the Xbox's own layouts keep is easier to tell apart in hex
                    parts.Add($"{field.Name} = 0x{(UInt32)fieldValue & (field.Mask >> field.Bit):X}");
                }
                else if (spec != null)
                {
                    parts.Add($"{field.Name} = {reference?.Invoke(field, fieldValue) ?? AgentLabFormat.ReferenceValue(spec, fieldValue, null)}");
                }
                else
                {
                    parts.Add($"{field.Name} = {fieldValue}");
                }
            }

            return "{" + String.Join(", ", parts) + "}";
        }

        // What the field refers to, null for a plain value: its LeftOut is what the compiler gives it left out, like
        // AgentLabParamSymbol.LeftOutBits takes it
        private static AgentLabReferenceSpec SpecOf(AgentLabArgumentField field)
        {
            return field.Reference is { IsEmpty: false } reference ? reference.ToSpec() : null;
        }
    }
}
