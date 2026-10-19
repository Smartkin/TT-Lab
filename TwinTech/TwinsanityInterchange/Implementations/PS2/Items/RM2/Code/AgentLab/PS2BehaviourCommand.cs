using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Twinsanity.AgentLab.AgentLabObjectDescs;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Resolvers.Interfaces;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab
{
    public class PS2BehaviourCommand : ITwinBehaviourCommand
    {
        public UInt32 Bitfield { get; set; }
        public UInt16 CommandIndex { get; set; }
        public List<UInt32> Arguments { get;
            set; }
        public virtual AgentLabVersion Version => AgentLabVersion.PS2;

        /// <summary>
        /// Commands of the platform, the Xbox version gave some of them more arguments
        /// </summary>
        protected virtual AgentLabDefs Defs => PS2BehaviourGraph.GetAgentLabDefs();

        Boolean ITwinBehaviourCommand.HasNext { get; set; }

        public UInt32 CommandSize
        {
            get
            {
                return GetSize(CommandIndex);
            }
        }

        protected virtual UInt32 GetSize(UInt16 index)
        {
            return GetCommandSize(index);
        }

        protected virtual PS2BehaviourCommand CreateNext()
        {
            return new PS2BehaviourCommand();
        }

        public PS2BehaviourCommand()
        {
            Arguments = new List<UInt32>();
        }

        public int GetLength()
        {
            return 4 + (Arguments?.Count ?? 0) * 4;
        }

        public void Compile()
        {
            return;
        }

        /// <summary>
        /// Writes the command, its references by the names of the resolver (an <see cref="IReferenceNameResolver"/>, an
        /// <see cref="IGraphResolver"/>'s), numbers without one
        /// </summary>
        public void Decompile(IResolver resolver, StreamWriter writer, int tabs = 0)
        {
            WriteText(writer, tabs, ReferenceNames.Of(resolver));
        }

        public void Read(BinaryReader reader, int length)
        {
            Bitfield = reader.ReadUInt32();
            CommandIndex = (UInt16)(Bitfield & 0xFFFF);
            Arguments.Clear();
            if (CommandSize - 0xC > 0)
            {
                var args = (CommandSize - 0xC) / 4;
                for (int i = 0; i < args; ++i)
                {
                    Arguments.Add(reader.ReadUInt32());
                }
            }
        }

        public void Read(BinaryReader reader, int length, IList<ITwinBehaviourCommand> commands)
        {
            Read(reader, length);
            var hasNext = (Bitfield & 0x1000000) != 0;
            if (hasNext)
            {
                var com = CreateNext();
                commands.Add(com);
                com.Read(reader, length, commands);
            }
        }

        public void Write(BinaryWriter writer)
        {
            UInt32 newBitfield = CommandIndex;
            ITwinBehaviourCommand downCast = this;
            if (downCast.HasNext)
            {
                newBitfield |= 0x1000000;
            }
            // In reality all Bitfields should be obsoleted and only used to construct
            // the member variables during Read only, but for unresearched stuff we need
            // to carry over the unknown bits to preserve consistency
            newBitfield |= Bitfield & 0xFEFF0000;
            writer.Write(newBitfield);
            foreach (UInt32 arg in Arguments)
            {
                writer.Write(arg);
            }
        }

        public void WriteText(StreamWriter writer, Int32 tabs = 0)
        {
            WriteText(writer, tabs, NumbersOnlyReferences.Instance);
        }

        /// <summary>
        /// Writes the command the way scripts write it, its references (objects, collision surfaces, particle systems) by the names given
        /// </summary>
        public void WriteText(StreamWriter writer, Int32 tabs, IReferenceNameResolver references)
        {
            AgentLabDefs defs = Defs;
            StringUtils.WriteTabulated(writer, $"{MapCommand(CommandIndex, defs)}(", tabs);
            // Scripts don't have the arguments the game never reads, whatever the game's files left there
            defs.CommandMap.TryGetValue(CommandIndex.ToString(), out var def);
            var written = 0;
            for (Int32 i = 0; i < Arguments.Count; ++i)
            {
                if (def != null && def.IsUnread(i))
                {
                    continue;
                }

                if (written++ > 0)
                {
                    writer.Write(", ");
                }

                writer.Write(ToStringArgument(Arguments[i], i, def, references ?? NumbersOnlyReferences.Instance));
            }
            writer.WriteLine(");");
        }

        private string MapCommand(UInt32 index, AgentLabDefs defs)
        {
            string str_index = index.ToString();
            if (defs.CommandMap.ContainsKey(str_index))
            {
                return defs.CommandMap[str_index].Name;
            }
            else
            {
                return $"AUnknown_{str_index}";
            }
        }

        private string ToStringArgument(UInt32 arg, Int32 pos, AgentLabCommandDef def, IReferenceNameResolver references)
        {
            if (def?.GetFields(pos) is { } fields)
            {
                return PackedArgument.Format(arg, fields, (field, value) => ReferenceText(def, pos, field, value, references));
            }

            var type = ArgumentType(pos, def);
            if (def?.GetReference(pos) is { IsEmpty: false })
            {
                // A whole word's value is signed when the word is
                return ReferenceText(def, pos, null, type == "int32" ? unchecked((Int32)arg) : arg, references);
            }

            var tagged = TaggedValue.TypeOfLabType(type);
            if (tagged != null)
            {
                return TaggedValue.Format(arg, tagged.Value);
            }

            return type switch
            {
                // The NTSC tools' memory is no value (a motion block's words only other kinds read have it)
                "int32" or "single" when arg == AgentLabDefs.Filler => "0x" + arg.ToString("X8"),
                // The lexer reads a negative literal's magnitude as an int, which int.MinValue's doesn't fit
                "int32" when arg == 0x80000000 => "0x80000000",
                "int32" => BitConverter.ToInt32(BitConverter.GetBytes(arg), 0).ToString(),
                "int16" => BitConverter.ToInt16(BitConverter.GetBytes(0xFFFF & arg), 0).ToString(),
                "uint32" => arg.ToString(),
                "uint16" => (0xFFFF & arg).ToString(),
                "byte" => (0xFF & arg).ToString(),
                // NaN, infinities and denormals have no literal, their bits are written in hex which compiles back as they are
                "single" => TaggedValue.FloatLiteral(BitConverter.UInt32BitsToSingle(arg)) ?? "0x" + arg.ToString("X8"),
                _ => "0x" + arg.ToString("X8"),
            };
        }

        // A reference's value: by the names given where the game reads it, as a plain number in a slot of a list past the list's count, a
        // leftover the game never reads (a field holding what's left out is left out before)
        private String ReferenceText(AgentLabCommandDef def, Int32 argument, AgentLabArgumentField field, Int64 value, IReferenceNameResolver references)
        {
            if (!def.ReadsReference(argument, field, Arguments))
            {
                return AgentLabFormat.ReferenceNumber(value);
            }

            var spec = (field == null ? def.GetReference(argument) : field.Reference).ToSpec();
            return ReferenceNames.Write(references, spec, value);
        }

        private static string ArgumentType(Int32 pos, AgentLabCommandDef def)
        {
            if (def == null)
            {
                return "hex";
            }

            return pos < def.Arguments.Count ? def.Arguments[pos].ToLower() : "hex";
        }

        private static string ArgumentType(Int32 pos, UInt32 index, AgentLabDefs defs)
        {
            defs.CommandMap.TryGetValue(index.ToString(), out var def);
            return ArgumentType(pos, def);
        }

        private UInt32 ToArgumentString(string arg, Int32 pos, UInt32 index, AgentLabDefs defs)
        {
            var type = arg.StartsWith("0x") ? "hex" : ArgumentType(pos, index, defs);
            var tagged = TaggedValue.TypeOfLabType(type);
            if (tagged != null)
            {
                return TaggedValue.Parse(arg, tagged.Value);
            }

            switch (type)
            {
                case "int32":
                    {
                        Int32 val = Convert.ToInt32(arg);
                        return BitConverter.ToUInt32(BitConverter.GetBytes(val), 0);
                    }
                case "int16":
                    {
                        Int16 val = Convert.ToInt16(arg);
                        return BitConverter.ToUInt32(BitConverter.GetBytes(val), 0);
                    }
                case "uint32":
                    {
                        UInt32 val = Convert.ToUInt32(arg);
                        return BitConverter.ToUInt32(BitConverter.GetBytes(val), 0);
                    }
                case "uint16":
                    {
                        UInt16 val = Convert.ToUInt16(arg);
                        return BitConverter.ToUInt16(BitConverter.GetBytes(val), 0);
                    }
                case "byte":
                    {
                        Byte val = Convert.ToByte(arg);
                        return BitConverter.ToUInt32(new byte[1] { val }, 0);
                    }
                case "single":
                    {
                        Single val = Convert.ToSingle(arg, CultureInfo.InvariantCulture);
                        return BitConverter.ToUInt32(BitConverter.GetBytes(val), 0);
                    }
                case "hex":
                default:
                    return Convert.ToUInt32(arg[2..], 16);
            }
        }

        public void ReadText(String line)
        {
            AgentLabDefs defs = Defs;
            Arguments.Clear();
            Debug.Assert(line.StartsWith($"@{Version}"), "Trying to parse PS2 command as a different version");
            if (line.StartsWith($"@{Version} ById_"))
            {
                CommandIndex = ushort.Parse(StringUtils.GetStringInBetween(line, "ById_", "("));
            }
            else
            {
                String cmd_Name = StringUtils.GetStringAfter(StringUtils.GetStringBefore(line, "("), $"@{Version}").Trim();
                CommandIndex = ushort.Parse(defs.CommandMap.FirstOrDefault(x => x.Value.Name == cmd_Name).Key);
            }
            String[] args = StringUtils.GetStringInBetween(line, "(", ")").Split(',');
            for (Int32 i = 0; i < args.Length; ++i)
            {
                if (string.IsNullOrWhiteSpace(args[i]))
                {
                    continue;
                }
                Arguments.Add(ToArgumentString(args[i].Trim(), i, CommandIndex, defs));
            }
        }

        public static UInt32 GetCommandSize(UInt16 index)
        {
            // Filled before being published since chunks get read from multiple threads
            commandSizeMap ??= BuildSizeMap(PS2BehaviourGraph.GetAgentLabDefs());
            return index < commandSizeMap.Length ? commandSizeMap[index] : 0;
        }

        protected static UInt32[] BuildSizeMap(AgentLabDefs defs)
        {
            var sizes = new UInt32[1024];
            var commandSizes = defs.CommandSizes;
            Debug.Assert(commandSizes.Count == 1024, "Command sizes table must contain 1024 entries");
            for (Int32 i = 0; i < commandSizes.Count; i++)
            {
                sizes[i] = Convert.ToUInt32(commandSizes[i][2..], 16);
            }

            return sizes;
        }

        static UInt32[] commandSizeMap = null;

    }
}
