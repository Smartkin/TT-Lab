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
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab
{
    public class PS2BehaviourCommandPack : ITwinBehaviourCommandPack
    {
        public List<ITwinBehaviourCommand> Commands { get; set; }

        public PS2BehaviourCommandPack()
        {
            Commands = new List<ITwinBehaviourCommand>();
        }

        protected virtual String Marker => "PS2";

        protected virtual PS2BehaviourCommand CreateCommand()
        {
            return new PS2BehaviourCommand();
        }

        public int GetLength()
        {
            return 4 + Commands.Sum(com => com.GetLength());
        }

        public void Compile()
        {
            return;
        }

        /// <summary>
        /// Writes the commands, their references by the names of the resolver (an <see cref="IReferenceNameResolver"/>, an
        /// <see cref="IGraphResolver"/>'s), numbers without one
        /// </summary>
        public void Decompile(IResolver resolver, StreamWriter writer, int tabs = 0)
        {
            var names = ReferenceNames.Of(resolver);
            foreach (var cmd in Commands)
            {
                cmd.Decompile(names, writer, tabs);
            }
        }

        public void Read(BinaryReader reader, int length)
        {
            var amt = reader.ReadInt32();
            Commands.Clear();
            for (var i = 0; i < amt; ++i)
            {
                var com = CreateCommand();
                Commands.Add(com);
                com.Read(reader, length);
            }
        }

        public void Write(BinaryWriter writer)
        {
            writer.Write(Commands.Count);
            foreach (var com in Commands)
            {
                com.HasNext = !Commands.Last().Equals(com);
                com.Write(writer);
            }
        }

        public void WriteText(StreamWriter writer, Int32 tabs = 0)
        {
            StringUtils.WriteLineTabulated(writer, $"@{Marker} Pack", tabs);
            foreach (var cmd in Commands)
            {
                cmd.WriteText(writer, tabs);
            }
        }

        public bool ReadText(StreamReader reader)
        {
            String line = reader.ReadLine().Trim();
            Debug.Assert(line == $"@{Marker} Pack", "Attepting to parse a command pack of a different version");
            while (!reader.EndOfStream)
            {
                line = reader.ReadLine().Trim();
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                if (line.EndsWith("}"))
                {
                    return false;
                }
                var cmd = CreateCommand();
                cmd.ReadText(line);
                Commands.Add(cmd);
            }
            return true;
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
    }
}
