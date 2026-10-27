using Newtonsoft.Json;
using System;
using System.IO;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.AssetData.Code.Behaviour
{
    internal class BehaviourCommandsSequenceData : AbstractAssetData
    {
        
        private static string _newSequenceTemplate = """
                                                    // IT IS CURRENTLY NOT RECOMMENDED TO CREATE MORE BEHAVIOUR LIBRARIES
                                                    // 1. At a time only 8 can be loaded into game's memory
                                                    // 2. These behaviours are highly unexplored in how they actually function
                                                    // 3. These behaviours can ONLY be used for Pickup and Projectile objects
                                                    // If you wish to continue do remember to look at retail's global index usage to not collide with them
                                                    // otherwise this most likely will result in a game crash or undefined behaviour
                                                    [InstanceType(Pickup)] // Pickup or Projectile
                                                    [GlobalIndex(5)] // From 0 to 7
                                                    library NewBehaviourLibrary {
                                                         ClearTrail(); // Call to any one and only one action is required
                                                    }
                                                    """;
        
        public BehaviourCommandsSequenceData(IAsset asset) : base(asset)
        {
            Code = _newSequenceTemplate[..];
        }

        public BehaviourCommandsSequenceData(IAsset asset, ITwinBehaviourCommandsSequence codeModel) : this(asset)
        {
            SetTwinItem(codeModel);
        }

        [Editable(Caption = "Behaviour Commands Sequence Editor", Orientation = EditorOrientation.Top, Editor = EditorKeys.Code)]
        [EditorParam(EditorParams.ValidateAgentLabCode, true)]
        public String Code { get; set; }

        protected override void SaveInternal(string dataPath, JsonSerializerSettings? settings = null)
        {
            using FileStream fs = new(dataPath, FileMode.Create, FileAccess.Write);
            using BinaryWriter writer = new(fs);
            writer.Write(Code.ToCharArray());
        }

        protected override void LoadInternal(String dataPath, JsonSerializerSettings? settings = null)
        {
            using FileStream fs = new(dataPath, FileMode.Open, FileAccess.Read);
            using StreamReader reader = new(fs);
            Code = reader.ReadToEnd();
        }

        protected override void Dispose(Boolean disposing)
        {
            Code = "";
        }

        public override void Import(LabURI package, String? variant, Int32? layoutId)
        {
            Code = ScriptDecompiler.Decompile(Owner, GetTwinItem<ITwinBehaviourCommandsSequence>());
        }

        // The chunks of a build share the compile of a library, like a behaviour graph's
        public AgentLabCompiler.CompilerResult GetCompiledSequence(ITwinItemFactory factory)
        {
            return factory.CompiledScripts.GetOrAdd((Owner.URI, (Int32)Owner.ID, Code), _ =>
            {
                using var ms = new MemoryStream();
                using var writer = new StreamWriter(ms);
                writer.Write(Code);
                writer.Flush();

                ms.Position = 0;
                return factory.GenerateBehaviourCommandsSequence(ms, Owner);
            });
        }

        /// <summary>
        /// What the library's commands refer to by names and strings, the chunk being built's (<see cref="ChunkResolution.Take"/>)
        /// </summary>
        public ScriptReferenceSet GetReferences(ITwinItemFactory factory)
        {
            return factory.Resolution.Take(Owner.URI, GetCompiledSequence(factory));
        }

        internal override ITwinItem? ResolveChunkResources(ITwinItemFactory factory, ITwinSection section, UInt32 id, Int32? layoutId = null)
        {
            GetReferences(factory);
            return base.ResolveChunkResources(factory, section, id, layoutId);
        }

        public override ITwinItem Export(ITwinItemFactory factory)
        {
            return GetCompiledSequence(factory).ItemOf<ITwinBehaviourCommandsSequence>(Owner);
        }
    }
}
