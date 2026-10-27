using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using TT_Lab.AssetData.Graphics.SubModels;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.SM;

namespace TT_Lab.Assets.Factory
{
    public interface ITwinItemFactory
    {
        public Package GlobalPackage { get; internal set; }
        internal bool IsDefaultResolution { get; set; }
        internal string ChunkPath { get; set; }
        /// <summary>
        /// The versions of the items that differ between chunks the chunk being built has, by their type and ID
        /// </summary>
        internal IReadOnlyDictionary<(Type, UInt32), LabURI>? ChunkVersions { get; set; }
        /// <summary>
        /// The chunk being built's own values of the assets it shares with other chunks
        /// </summary>
        internal ChunkOverrides? Overrides { get; set; }
        /// <summary>
        /// What the chunk being built has resolved so far
        /// </summary>
        internal ChunkResolution Resolution { get; }
        /// <summary>
        /// Behaviours compiled by this build, shared by the factories of its chunks
        /// </summary>
        internal ConcurrentDictionary<(LabURI Graph, Int32 Id, String Script), AgentLabCompiler.CompilerResult> CompiledBehaviours { get; }
        /// <summary>
        /// Objects' command packs and command sequences compiled by this build, shared by the factories of its chunks like the behaviours:
        /// by the asset whose script it is, its ID and the script
        /// </summary>
        internal ConcurrentDictionary<(LabURI Holder, Int32 Id, String Script), AgentLabCompiler.CompilerResult> CompiledScripts { get; }
        /// <summary>
        /// The IDs the build gives animations, shared by the factories of its chunks
        /// </summary>
        internal AnimationIds AnimationIds { get; }
        /// <summary>
        /// The warnings the build gave, shared by the factories of its chunks: what's wrong with an asset many chunks have is told once
        /// </summary>
        internal ConcurrentDictionary<string, byte> Warned { get; }
        /// <summary>
        /// The chunks the build's profile leaves out, links to them are dropped from the chunks being written
        /// </summary>
        internal IReadOnlySet<LabURI> ExcludedChunks { get; set; }
        /// <summary>
        /// The chunks the chunk being built links to, dropped ones included, for the build cache
        /// </summary>
        internal List<LabURI> LinkedChunks { get; }
        /// <summary>
        /// The version of the game the factory makes items of
        /// </summary>
        public Project.Project.GamePlatform Platform { get; }
        /// <summary>
        /// The chunk being built, its sections and what puts items into them (<see cref="ChunkSlots"/>), none outside a chunk's build
        /// </summary>
        public ChunkBuild? Chunk { get; internal set; }
        /// <summary>
        /// The build the factory's chunks are of and the steps it runs, shared by the factories of its chunks, none outside a build
        /// </summary>
        public Project.Build.BuildRun? Run { get; internal set; }

        /// <summary>
        /// A factory of the same build for a chunk, chunks build in parallel with a factory each
        /// </summary>
        internal ITwinItemFactory ForChunk();

        internal ITwinBlendSkin GenerateBlendSkin(Int32 blendsAmount, List<BlendPartExport> parts);
        ITwinLOD GenerateLOD(Stream stream);
        ITwinMaterial GenerateMaterial(Stream stream);
        ITwinMesh GenerateMesh(Stream stream);
        internal ITwinModel GenerateModel(List<RigidPartExport> parts);
        ITwinRigidModel GenerateRigidModel(Stream stream);
        internal ITwinSkin GenerateSkin(List<SkinPartExport> parts);
        ITwinSkydome GenerateSkydome(Stream stream);
        ITwinTexture GenerateTexture();
        ITwinAnimation GenerateAnimation(Stream stream);
        /// <summary>
        /// Compiles a graph's script (its ID, then the text). The requester's package tells which behaviours the script's states can name
        /// </summary>
        internal AgentLabCompiler.CompilerResult GenerateBehaviourGraph(Stream stream, IAsset? requester = null);
        /// <summary>
        /// Compiles a command sequence's script, its references looked up for the requester, the sequence's asset
        /// </summary>
        internal AgentLabCompiler.CompilerResult GenerateBehaviourCommandsSequence(Stream stream, IAsset? requester = null);
        /// <summary>
        /// Compiles an object's command pack, its references looked up for the requester, the object
        /// </summary>
        internal AgentLabCompiler.CompilerResult GenerateBehaviourCommandPack(Stream stream, IAsset? requester = null);
        ITwinObject GenerateObject(Stream stream);
        ITwinOGI GenerateOGI(Stream stream);
        ITwinSound GenerateSound();
        ITwinAIPath GenerateAIPath(Stream stream);
        ITwinAIPosition GenerateAIPosition(Stream stream);
        ITwinCamera GenerateCamera(Stream stream);
        ITwinInstance GenerateInstance(Stream stream);
        ITwinPath GeneratePath(Stream stream);
        ITwinPosition GeneratePosition(Stream stream);
        ITwinSurface GenerateSurface(Stream stream);
        ITwinTemplate GenerateTemplate(Stream stream);
        ITwinTrigger GenerateTrigger(Stream stream);
        ITwinCollision GenerateCollision(Stream stream);
        ITwinParticle GenerateParticle(Stream stream);
        ITwinDefaultParticle GenerateDefaultParticle(Stream stream);
        ITwinDynamicScenery GenerateDynamicScenery(Stream stream);
        ITwinLink GenerateLink(Stream stream);
        ITwinScenery GenerateScenery(Stream stream);
        internal ITwinSection GenerateFrontend(List<ITwinSound> sounds);
        ITwinPSF GenerateFont(List<ITwinPTC> pages, List<VectorCharacterData> characterData, Int32 spaceIdentifier);
        ITwinPTC GeneratePTC(UInt32 texID, UInt32 matID, ITwinTexture texture, ITwinMaterial material);
        ITwinPSM GeneratePSM(List<ITwinPTC> ptcs);
        internal ITwinSection GenerateDefault();
        internal ITwinSection GenerateRM();
        internal ITwinSection GenerateSM();
    }
}
