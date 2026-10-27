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
    /// <summary>
    /// What a build makes the game's items with: an item of the version of the game the build is for (the PS2's or the Xbox's classes) of
    /// each kind, and what's being built (<see cref="Platform"/>, <see cref="Chunk"/>, <see cref="Run"/>). TT Lab gives one to every chunk
    /// being built and to the build of the global files; assets get theirs in <see cref="SerializableAsset.ResolveChunkResources"/>,
    /// <see cref="AssetData.AbstractAssetData.Export"/> and <see cref="SerializableAsset.ExportToFile"/>, on the build's threads. Plugins use factories
    /// TT Lab hands them, they never make one
    /// </summary>
    /// <remarks>
    /// The <c>Generate</c> methods that take a stream read an item of the factory's version from it: the stream holds the item's bytes the
    /// way that version's files keep them (what an item of TwinTech writes), is read to its end and closed.
    /// </remarks>
    public interface ITwinItemFactory
    {
        /// <summary>
        /// The global package of the version the factory builds (<c>Global PS2</c> or <c>Global XBOX</c>)
        /// </summary>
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
        /// <summary>
        /// A level of detail item of the factory's version, read from the stream
        /// </summary>
        ITwinLOD GenerateLOD(Stream stream);
        /// <summary>
        /// A material of the factory's version, read from the stream
        /// </summary>
        ITwinMaterial GenerateMaterial(Stream stream);
        /// <summary>
        /// A mesh of the factory's version, read from the stream
        /// </summary>
        ITwinMesh GenerateMesh(Stream stream);
        internal ITwinModel GenerateModel(List<RigidPartExport> parts);
        /// <summary>
        /// A rigid model of the factory's version, read from the stream
        /// </summary>
        ITwinRigidModel GenerateRigidModel(Stream stream);
        internal ITwinSkin GenerateSkin(List<SkinPartExport> parts);
        /// <summary>
        /// A skydome of the factory's version, read from the stream
        /// </summary>
        ITwinSkydome GenerateSkydome(Stream stream);
        /// <summary>
        /// A new, empty texture of the factory's version, for the caller to fill
        /// </summary>
        ITwinTexture GenerateTexture();
        /// <summary>
        /// An animation of the factory's version, read from the stream
        /// </summary>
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
        /// <summary>
        /// A game object of the factory's version, read from the stream
        /// </summary>
        ITwinObject GenerateObject(Stream stream);
        /// <summary>
        /// A model (OGI) of the factory's version, read from the stream
        /// </summary>
        ITwinOGI GenerateOGI(Stream stream);
        /// <summary>
        /// A new, empty sound of the factory's version, for the caller to fill
        /// </summary>
        ITwinSound GenerateSound();
        /// <summary>
        /// An AI path of the factory's version, read from the stream
        /// </summary>
        ITwinAIPath GenerateAIPath(Stream stream);
        /// <summary>
        /// An AI position of the factory's version, read from the stream
        /// </summary>
        ITwinAIPosition GenerateAIPosition(Stream stream);
        /// <summary>
        /// A camera of the factory's version, read from the stream
        /// </summary>
        ITwinCamera GenerateCamera(Stream stream);
        /// <summary>
        /// An object instance of the factory's version, read from the stream
        /// </summary>
        ITwinInstance GenerateInstance(Stream stream);
        /// <summary>
        /// A path of the factory's version, read from the stream
        /// </summary>
        ITwinPath GeneratePath(Stream stream);
        /// <summary>
        /// A position of the factory's version, read from the stream
        /// </summary>
        ITwinPosition GeneratePosition(Stream stream);
        /// <summary>
        /// A collision surface of the factory's version, read from the stream
        /// </summary>
        ITwinSurface GenerateSurface(Stream stream);
        /// <summary>
        /// An instance template of the factory's version, read from the stream
        /// </summary>
        ITwinTemplate GenerateTemplate(Stream stream);
        /// <summary>
        /// A trigger of the factory's version, read from the stream
        /// </summary>
        ITwinTrigger GenerateTrigger(Stream stream);
        /// <summary>
        /// A chunk's collision of the factory's version, read from the stream
        /// </summary>
        ITwinCollision GenerateCollision(Stream stream);
        /// <summary>
        /// A chunk's particles of the factory's version, read from the stream
        /// </summary>
        ITwinParticle GenerateParticle(Stream stream);
        /// <summary>
        /// A default chunk's particles of the factory's version, read from the stream
        /// </summary>
        ITwinDefaultParticle GenerateDefaultParticle(Stream stream);
        /// <summary>
        /// A chunk's dynamic scenery of the factory's version, read from the stream
        /// </summary>
        ITwinDynamicScenery GenerateDynamicScenery(Stream stream);
        /// <summary>
        /// A chunk's links of the factory's version, read from the stream
        /// </summary>
        ITwinLink GenerateLink(Stream stream);
        /// <summary>
        /// A chunk's scenery of the factory's version, read from the stream
        /// </summary>
        ITwinScenery GenerateScenery(Stream stream);
        internal ITwinSection GenerateFrontend(List<ITwinSound> sounds);
        /// <summary>
        /// A font of the factory's version of its pages and characters
        /// </summary>
        /// <param name="pages">The pages, each a picture of characters</param>
        /// <param name="characterData">Every character's box on its page, copied</param>
        /// <param name="spaceIdentifier">The code of the font's first character, the space</param>
        ITwinPSF GenerateFont(List<ITwinPTC> pages, List<VectorCharacterData> characterData, Int32 spaceIdentifier);

        /// <summary>
        /// A picture's part (a PTC) of the factory's version: a texture and the material drawing it
        /// </summary>
        /// <param name="texID">The texture's ID</param>
        /// <param name="matID">The material's ID</param>
        /// <param name="texture">The texture</param>
        /// <param name="material">The material</param>
        ITwinPTC GeneratePTC(UInt32 texID, UInt32 matID, ITwinTexture texture, ITwinMaterial material);

        /// <summary>
        /// A picture (a PSM) of the factory's version made of its parts in their order
        /// </summary>
        /// <param name="ptcs">The parts</param>
        ITwinPSM GeneratePSM(List<ITwinPTC> ptcs);
        internal ITwinSection GenerateDefault();
        internal ITwinSection GenerateRM();
        internal ITwinSection GenerateSM();
    }
}
