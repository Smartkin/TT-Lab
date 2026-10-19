using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Twinsanity.AgentLab.AgentLabObjectDescs;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.AgentLab.Resolvers.Interfaces;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab
{
    public class PS2BehaviourCommandsSequence : BaseTwinItem, ITwinBehaviourCommandsSequence
    {
        public ITwinBehaviourCommandsSequence.InstanceType Key { get; set; }
        public byte IndexInGlobalStorage { get; set; }
        public List<KeyValuePair<UInt16, ITwinBehaviourCommandPack>> BehaviourPacks { get; set; }
        public List<ITwinBehaviourCommand> Commands { get; set; }

        Boolean ITwinBehaviourCommandsSequence.HasNext { get; set; }

        protected virtual String Marker => "PS2";

        protected virtual PS2BehaviourCommandPack CreatePack()
        {
            return new PS2BehaviourCommandPack();
        }

        protected virtual PS2BehaviourCommand CreateCommand()
        {
            return new PS2BehaviourCommand();
        }

        public PS2BehaviourCommandsSequence()
        {
            BehaviourPacks = new List<KeyValuePair<UInt16, ITwinBehaviourCommandPack>>();
            Commands = new List<ITwinBehaviourCommand>();
        }

        public override int GetLength()
        {
            return 4 + BehaviourPacks.Sum(pair => pair.Value.GetLength()) + BehaviourPacks.Count * Constants.SIZE_UINT16 + Commands.Sum(com => com.GetLength());
        }

        /// <summary>
        /// Writes the library, the references of its commands by the names of the resolver (an <see cref="IReferenceNameResolver"/>, an
        /// <see cref="IGraphResolver"/>'s), numbers without one
        /// </summary>
        public void Decompile(IResolver resolver, StreamWriter writer, int tabs = 0)
        {
            var names = ReferenceNames.Of(resolver);
            StringUtils.WriteLineTabulated(writer, $"[GlobalIndex({IndexInGlobalStorage})]", tabs);
            StringUtils.WriteLineTabulated(writer, $"[InstanceType({Key})]", tabs);
            StringUtils.WriteLineTabulated(writer, $"library BehaviourLibrary_{id} {{", tabs);

            foreach (var packPair in BehaviourPacks)
            {
                StringUtils.WriteLineTabulated(writer, $"behaviour {(ITwinBehaviourCommandsSequence.GameReservedIds)packPair.Key} {{", tabs + 1);
                packPair.Value.Decompile(names, writer, tabs + 2);
                StringUtils.WriteLineTabulated(writer, "}", tabs + 1);
                writer.WriteLine();
            }
            
            foreach (var cmd in Commands)
            {
                cmd.Decompile(names, writer, tabs + 1);
            }
            StringUtils.WriteLineTabulated(writer, "}", tabs);
        }

        public override void Read(BinaryReader reader, int length)
        {
            var header = reader.ReadInt32();
            Key = (ITwinBehaviourCommandsSequence.InstanceType)(header & 0xFF);
            IndexInGlobalStorage = (Byte)(header >> 8 & 0xFF);
            BehaviourPacks.Clear();
            var packs = (Byte)(header >> 16 & 0xFF);
            for (var i = 0; i < packs; ++i)
            {
                var pack = CreatePack();
                pack.Read(reader, length);
                var scriptId = reader.ReadUInt16();
                var pair = new KeyValuePair<UInt16, ITwinBehaviourCommandPack>(scriptId, pack);
                BehaviourPacks.Add(pair);
            }
            Commands.Clear();
            var com = CreateCommand();
            Commands.Add(com);
            com.Read(reader, length, Commands);
        }

        public override void Write(BinaryWriter writer)
        {
            var newHeader = (Int32)(BehaviourPacks.Count << 16) | (IndexInGlobalStorage << 8) | (Int32)(Key);
            writer.Write(newHeader);
            foreach (var pair in BehaviourPacks)
            {
                pair.Value.Write(writer);
                writer.Write(pair.Key);
            }
            foreach (var com in Commands)
            {
                com.HasNext = !Commands.Last().Equals(com);
                com.Write(writer);
            }
        }

        public void WriteText(StreamWriter writer, Int32 tabs = 0)
        {
            StringUtils.WriteLineTabulated(writer, $"@{Marker} Sequence", tabs);
            StringUtils.WriteLineTabulated(writer, $"BehaviourCommandsSequence() {"{"}", tabs);
            StringUtils.WriteLineTabulated(writer, $"Key = {Key}", tabs + 1);
            StringUtils.WriteLineTabulated(writer, $"IndexInGlobalStorage = {IndexInGlobalStorage}", tabs + 1);
            foreach (var packPair in BehaviourPacks)
            {
                StringUtils.WriteLineTabulated(writer, $"Pack({(ITwinBehaviourCommandsSequence.GameReservedIds)packPair.Key}) {{", tabs + 1);
                packPair.Value.WriteText(writer, tabs + 2);
                StringUtils.WriteLineTabulated(writer, "}", tabs + 1);
            }
            foreach (var cmd in Commands)
            {
                cmd.WriteText(writer, tabs + 1);
            }
            StringUtils.WriteLineTabulated(writer, "}", tabs);
        }

        public void ReadText(StreamReader reader)
        {
            String line = reader.ReadLine().Trim();
            BehaviourPacks.Clear();
            Commands.Clear();
            Debug.Assert(line == $"@{Marker} Sequence", "Trying to parse a commands sequence of a different version");
            while (!line.StartsWith("BehaviourCommandsSequence"))
            {
                line = reader.ReadLine().Trim();
            }
            StringUtils.GetStringInBetween(line, "(", ")");
            while (!line.EndsWith("{"))
            {
                line = reader.ReadLine().Trim();
            }

            while (!line.EndsWith("}"))
            {
                line = reader.ReadLine().Trim();
                if (string.IsNullOrWhiteSpace(line) || line == "}")
                {
                    continue;
                }

                if (line.StartsWith("Key"))
                {
                    Key = Enum.Parse<ITwinBehaviourCommandsSequence.InstanceType>(StringUtils.GetStringAfter(line, "=").Trim());
                    continue;
                }

                if (line.StartsWith("IndexInGlobalStorage"))
                {
                    IndexInGlobalStorage = Byte.Parse(StringUtils.GetStringAfter(line, "=").Trim());
                    continue;
                }
                
                if (line.StartsWith("Pack"))
                {
                    UInt16 arg = ushort.Parse(StringUtils.GetStringInBetween(line, "(", ")"));
                    var pack = CreatePack();
                    BehaviourPacks.Add(new KeyValuePair<UInt16, ITwinBehaviourCommandPack>(arg, pack));
                    while (!line.EndsWith("{"))
                    {
                        line = reader.ReadLine().Trim();
                    }
                    pack.ReadText(reader);
                }
                else
                {
                    var cmd = CreateCommand();
                    Commands.Add(cmd);
                    cmd.ReadText(line);
                }
            }
        }

        public override String ToString()
        {
            using MemoryStream stream = new();
            using StreamWriter writer = new(stream);
            using StreamReader reader = new(stream);
            WriteText(writer);
            writer.Flush();
            stream.Position = 0;
            return reader.ReadToEnd();
        }

        public override String GetName()
        {
            return $"Behaviour Commands Sequence {id:X}";
        }
    }
}
