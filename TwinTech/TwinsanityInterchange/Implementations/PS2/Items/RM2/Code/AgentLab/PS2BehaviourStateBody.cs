using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Twinsanity.AgentLab.AgentLabObjectDescs;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers;
using Twinsanity.AgentLab.Resolvers.Interfaces;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab
{
    public class PS2BehaviourStateBody : ITwinBehaviourStateBody
    {
        public UInt32 Bitfield { get; set; }
        public Boolean HasStateJump { get; set; }
        public Int32 JumpToState { get; set; }
        public Boolean RestartsState { get; set; }
        public TwinBehaviourCondition Condition { get; set; }
        public List<ITwinBehaviourCommand> Commands { get; set; }
        public Boolean IsCompletionBody { get; set; }

        bool ITwinBehaviourStateBody.HasNext { get; set; }

        protected virtual PS2BehaviourCommand CreateCommand()
        {
            return new PS2BehaviourCommand();
        }

        public PS2BehaviourStateBody()
        {
            Commands = new List<ITwinBehaviourCommand>();
        }

        public int GetLength()
        {
            return 4 + (HasStateJump ? 4 : 0) + (Commands?.Sum(command => command.GetLength()) ?? 0) + (Condition?.GetLength() ?? 0);
        }

        public void Compile()
        {
            return;
        }

        /// <summary>
        /// Whether the body decompiles to a completion block, which compiles back to the always passing condition
        /// </summary>
        public Boolean IsPlainCompletion => IsCompletionBody && (Condition == null || Condition.IsPlainNext);

        public void Decompile(IResolver resolver, StreamWriter writer, int tabs = 0)
        {
            if (IsPlainCompletion)
            {
                StringUtils.WriteLineTabulated(writer, AgentLabFormat.CompletionHead, tabs);
                Condition?.DecompileValues(writer, tabs + 1, true);
            }
            else if (Condition == null)
            {
                // Only bodies made by hand lack a condition, the game's all have one
                StringUtils.WriteLineTabulated(writer, AgentLabFormat.ElseHead, tabs);
            }
            else
            {
                Condition.Decompile(resolver, writer, tabs);
            }

            if (RestartsState)
            {
                StringUtils.WriteLineTabulated(writer, AgentLabFormat.RestartStatement(true), tabs + 1);
            }

            tabs += 1;
            foreach (var cmd in Commands)
            {
                cmd.Decompile(resolver, writer, tabs);
            }

            if (HasStateJump)
            {
                StringUtils.WriteLineTabulated(writer, AgentLabFormat.Execute(AgentLabFormat.StateName(JumpToState)), tabs);
            }

            tabs -= 1;
            StringUtils.WriteLineTabulated(writer, AgentLabFormat.CloseBrace, tabs);
        }

        public void Read(BinaryReader reader, int length)
        {
            Bitfield = reader.ReadUInt32();
            var hasStateJump = (Bitfield & 0x400) != 0;
            var hasCondition = (Bitfield & 0x200) != 0;
            var commandsAmt = Bitfield & 0xFF;
            HasStateJump = hasStateJump;
            RestartsState = (Bitfield & 0x100) != 0;
            if (HasStateJump)
            {
                JumpToState = reader.ReadInt32();
            }
            if (hasCondition)
            {
                Condition = new TwinBehaviourCondition();
                Condition.Read(reader, length);
            }
            Commands.Clear();
            for (var i = 0; i < commandsAmt; ++i)
            {
                var com = CreateCommand();
                Commands.Add(com);
                com.Read(reader, length);
            }
        }

        public void Write(BinaryWriter writer)
        {
            UInt32 newBitfield = (UInt32)Commands.Count;
            ITwinBehaviourStateBody downCast = this;
            if (downCast.HasNext)
            {
                newBitfield |= 0x800;
            }
            if (HasStateJump)
            {
                newBitfield |= 0x400;
            }
            if (Condition != null)
            {
                newBitfield |= 0x200;
            }
            if (RestartsState)
            {
                newBitfield |= 0x100;
            }
            
            Bitfield = newBitfield;
            writer.Write(newBitfield);
            if (HasStateJump)
            {
                writer.Write(JumpToState);
            }
            Condition?.Write(writer);
            foreach (var com in Commands)
            {
                com.HasNext = !Commands.Last().Equals(com);
                com.Write(writer);
            };
        }
        public void WriteText(StreamWriter writer, Int32 tabs = 0)
        {
            StringUtils.WriteLineTabulated(writer, "Body {", tabs);
 
            if (HasStateJump)
            {
                StringUtils.WriteLineTabulated(writer, $"next_state = {JumpToState}", tabs + 1);
            }
            if (RestartsState)
            {
                StringUtils.WriteLineTabulated(writer, "restarts_state", tabs + 1);
            }
            Condition?.WriteText(writer, tabs + 1);
            foreach (var cmd in Commands)
            {
                cmd.WriteText(writer, tabs + 1);
            }
            StringUtils.WriteLineTabulated(writer, "}", tabs);
        }

        public void ReadText(StreamReader reader)
        {
            String line = "";
            Condition = null;
            Commands.Clear();
            while (!line.EndsWith("}"))
            {
                line = reader.ReadLine().Trim();
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                if (line.StartsWith("next_state "))
                {
                    JumpToState = int.Parse(StringUtils.GetStringAfter(line, "="));
                    HasStateJump = true;
                }
                else if (line.StartsWith("restarts_state"))
                {
                    RestartsState = true;
                }
                else if (line.StartsWith("Condition"))
                {
                    Condition = new TwinBehaviourCondition();
                    String condName = StringUtils.GetStringInBetween(line, "Condition ", "(").Trim();
                    Condition.Parameter = ushort.Parse(StringUtils.GetStringInBetween(line, "(", ")"));
                    while (!line.EndsWith("{"))
                    {
                        line = reader.ReadLine().Trim();
                    }
                    Condition.ReadText(reader, condName);
                }
                else if (!line.StartsWith("}"))
                {
                    var cmd = CreateCommand();
                    cmd.ReadText(line);
                    Commands.Add(cmd);
                }
            }
        }
    }
}
