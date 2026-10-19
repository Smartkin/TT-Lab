using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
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
    public class PS2BehaviourGraph : TwinBehaviourWrapper, ITwinBehaviourGraph
    {
        private static AgentLabDefs AgentLabDefs = null;

        public static AgentLabDefs GetAgentLabDefs()
        {
            if (AgentLabDefs == null)
            {
                JsonSerializerOptions options = new()
                {
                    ReadCommentHandling = JsonCommentHandling.Skip
                };
                AgentLabDefs = JsonSerializer.Deserialize<AgentLabDefs>(EmbeddedFiles.ReadText("AgentLabDefsPS2.json"), options);
            }
            return AgentLabDefs;
        }

        public String Name { get; set; }
        public Int32 StartState { get; set; }
        public List<ITwinBehaviourState> ScriptStates { get; set; }

        protected virtual PS2BehaviourState CreateState()
        {
            return new PS2BehaviourState();
        }

        protected virtual PS2BehaviourStateBody CreateStateBody()
        {
            return new PS2BehaviourStateBody();
        }

        public PS2BehaviourGraph()
        {
            ScriptStates = new List<ITwinBehaviourState>();
        }

        public override int GetLength()
        {
            var totalLen = 4 + Name.Length + 8;
            totalLen += ScriptStates.Sum(s => s.GetLength());
            totalLen += base.GetLength();
            return totalLen;
        }

        public override String GetName()
        {
            return Name;
        }

        /// <summary>
        /// Writes the graph with the starter of the resolver (an <see cref="IGraphResolver"/>) and its references by its names
        /// (<see cref="IGraphResolver.GetReferenceNames"/>, or the resolver's own when it's an <see cref="IReferenceNameResolver"/>),
        /// numbers without them
        /// </summary>
        public override void Decompile(IResolver resolver, StreamWriter writer, int tabs = 0)
        {
            var graphResolver = resolver as IGraphResolver;
            var starter = graphResolver?.GetStarterResolver()?.ResolveStarter();
            var names = ReferenceNames.Of(resolver);
            
            StringUtils.WriteLineTabulated(writer, AgentLabFormat.StartFromAttribute(AgentLabFormat.StateName(StartState)), tabs);
            var priority = starter?.Priority ?? Priority;
            StringUtils.WriteLineTabulated(writer, AgentLabFormat.PriorityAttribute(priority), tabs);
            // The graph has a priority of its own next to its starter's
            if (starter != null && Priority != 0)
            {
                StringUtils.WriteLineTabulated(writer, AgentLabFormat.GraphPriorityAttribute(Priority), tabs);
            }
            StringUtils.WriteLineTabulated(writer, AgentLabFormat.BehaviourHeader(Name), tabs);

            if (starter != null)
            {
                writer.WriteLine();
                starter.Decompile(graphResolver.GetStarterResolver().GetAssignerResolvers(), writer, tabs + 1);
            }

            foreach (var state in ScriptStates)
            {
                state.Decompile(names, writer, tabs + 1);
            }
            StringUtils.WriteLineTabulated(writer, AgentLabFormat.CloseBrace, tabs);
        }

        public override void Read(BinaryReader reader, int length)
        {
            base.Read(reader, length);
            var NameLen = reader.ReadInt32();
            Name = GameText.ReadString(reader, NameLen);
            var statesAmt = reader.ReadInt32();
            StartState = reader.ReadInt32();
            ScriptStates.Clear();
            for (int i = 0; i < statesAmt; ++i)
            {
                var state = CreateState();
                state.Index = i;
                state.Read(reader, length);
                ScriptStates.Add(state);
            }
            foreach (var state in ScriptStates)
            {
                state.Bodies.Clear();
                var bodiesAmt = state.Bitfield & 0x1F;
                for (var i = 0; i < bodiesAmt; ++i)
                {
                    var stateBody = CreateStateBody();
                    state.Bodies.Add(stateBody);
                    stateBody.Read(reader, length);
                }
            }
        }

        public override void Write(BinaryWriter writer)
        {
            base.Write(writer);
            writer.Write(Name.Length);
            GameText.Write(writer, Name);
            writer.Write(ScriptStates.Count);
            writer.Write(StartState);
            foreach (var state in ScriptStates)
            {
                state.HasNext = !ScriptStates.Last().Equals(state);
                state.Write(writer);
            }
            foreach (var state in ScriptStates)
            {
                foreach (var body in state.Bodies)
                {
                    body.HasNext = !state.Bodies.Last().Equals(body);
                    body.Write(writer);
                }
            }
        }

        public void WriteText(StreamWriter writer, Int32 tabs = 0)
        {
            StringUtils.WriteLineTabulated(writer, $"Script({Name}) {"{"}", tabs);
            StringUtils.WriteLineTabulated(writer, $"StartState = {StartState}", tabs + 1);
            StringUtils.WriteLineTabulated(writer, $"Priority = {Priority}", tabs + 1);
            int i = 0;
            foreach (var state in ScriptStates)
            {
                state.WriteText(writer, i, tabs + 1);
                ++i;
            }
            StringUtils.WriteLineTabulated(writer, "}", tabs + 0);
            writer.Flush();
        }

        public void ReadText(StreamReader reader)
        {
            String line = "";
            ScriptStates.Clear();
            while (!line.StartsWith("Script"))
            {
                line = reader.ReadLine().Trim();
            }
            Name = StringUtils.GetStringInBetween(line, "(", ")");
            while (!line.EndsWith("{"))
            {
                line = reader.ReadLine().Trim();
            }
            while (!line.EndsWith("}"))
            {
                line = reader.ReadLine().Trim();
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                if (line.StartsWith("StartState"))
                {
                    StartState = Int32.Parse(StringUtils.GetStringAfter(line, "="));
                }
                if (line.StartsWith("Priority"))
                {
                    Priority = Byte.Parse(StringUtils.GetStringAfter(line, "="));
                }
                if (line.StartsWith("State_"))
                {
                    String arg = StringUtils.GetStringInBetween(line, "(", ")");
                    Int32 index = int.Parse(StringUtils.GetStringInBetween(line, "_", "("));
                    while (ScriptStates.Count <= index)
                    {
                        ScriptStates.Add(CreateState());
                    }
                    var state = ScriptStates[index];
                    if (string.IsNullOrWhiteSpace(arg))
                    {
                        state.BehaviourIndexOrSlot = -1;
                    }
                    else
                    {
                        state.BehaviourIndexOrSlot = short.Parse(StringUtils.GetStringInBetween(line, "(", ")"));
                    }
                    while (!line.EndsWith("{"))
                    {
                        line = reader.ReadLine().Trim();
                    }
                    state.ReadText(reader);

                }
            }
        }
        public override String ToString()
        {
            using MemoryStream stream = new();
            StreamWriter writer = new(stream);
            StreamReader reader = new(stream);
            WriteText(writer);
            writer.Flush();
            stream.Position = 0;
            return reader.ReadToEnd();
        }
    }
}
