using Newtonsoft.Json;
using System;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;

namespace TT_Lab.Project
{
    /// <summary>
    /// A TT Lab project, the open one being <see cref="ProjectContext.Current"/>: its packages, its assets and where it is. What a plugin
    /// reads of a project; TT Lab creates, opens, saves and builds projects
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public interface IProject
    {
        /// <summary>
        /// The project's assets
        /// </summary>
        AssetManager AssetManager { get; }

        /// <summary>
        /// The project's own package, named after the project: its overrides of the game's assets and what it adds to the game's chunks
        /// </summary>
        Package BasePackage { get; }

        /// <summary>
        /// The PS2 version's global package, <c>Global PS2</c>: Startup's, Extras' and Language's files and the default chunk's assets
        /// </summary>
        Package GlobalPackagePS2 { get; }

        /// <summary>
        /// The Xbox version's global package, <c>Global XBOX</c>
        /// </summary>
        Package GlobalPackageXbox { get; }

        /// <summary>
        /// The PS2 version's package, <c>PS2</c>: its levels' assets. Off (<see cref="Package.Enabled"/>) in a project made without the PS2
        /// disc
        /// </summary>
        Package Ps2Package { get; }

        /// <summary>
        /// The Xbox version's package, <c>XBOX</c>. Off in a project made without the Xbox disc
        /// </summary>
        Package XboxPackage { get; }

        /// <summary>
        /// The project's ID, made once with the project
        /// </summary>
        [JsonProperty(Required = Required.Always)]
        Guid UUID { get; }

        /// <summary>
        /// The project's name
        /// </summary>
        [JsonProperty(Required = Required.Always)]
        string Name { get; internal set; }

        /// <summary>
        /// The folder the project was made in, which held the project's folder then; where it is now is <see cref="ProjectPath"/>
        /// </summary>
        [JsonProperty(Required = Required.Always)]
        string Path { get; internal set; }

        /// <summary>
        /// The project's copy of the PS2 disc's files, null for a project of the Xbox version alone. Builds never write it
        /// </summary>
        [JsonProperty(Required = Required.AllowNull)]
        string? DiscContentPathPS2 { get; internal set; }

        /// <summary>
        /// The project's copy of the Xbox disc's files, null for a project of the PS2 version alone. Builds never write it
        /// </summary>
        [JsonProperty(Required = Required.AllowNull)]
        string? DiscContentPathXbox { get; internal set; }

        /// <summary>
        /// When the project's file was last written
        /// </summary>
        [JsonProperty(Required = Required.Always)]
        DateTime LastModified { get; internal set; }

        /// <summary>
        /// The version of TT Lab's project format the project is of
        /// </summary>
        [JsonProperty(Required = Required.Always)]
        string Version { get; }

        /// <summary>
        /// Whether the game's packages are written in place (legacy mode, which can't export a mod), rather than read-only with the project's
        /// own package overriding them
        /// </summary>
        [JsonProperty]
        bool LegacyMode { get; internal set; }

        /// <summary>
        /// The project's folder, a full path: where its file, <c>assets</c>, <c>build</c> and the rest of it are
        /// </summary>
        string ProjectPath { get; }

        /// <summary>
        /// The overrides of the game's assets the project's own package has, read before the assets when the project opens
        /// </summary>
        internal Assets.Overrides.OverrideStore Overrides { get; }

        /// <summary>
        /// The chunks' JSON files as the project reads and writes them
        /// </summary>
        internal Assets.Chunks.ChunkFiles ChunkFiles { get; }

        /// <summary>
        /// The mods the project depends on, in the order their layers apply in (what each depends on before it), extracted read-only into
        /// the project's mods folder
        /// </summary>
        internal System.Collections.Generic.IReadOnlyList<ProjectMod> Mods { get; }

        /// <summary>
        /// The mods' manifests and folders as the project read them, in the order of <see cref="Mods"/>
        /// </summary>
        internal System.Collections.Generic.IReadOnlyList<LoadedMod> LoadedMods { get; }

        /// <summary>
        /// Whether the project is put together of folders elsewhere (the ModManager's install): every package of it is read-only, and it's
        /// only built
        /// </summary>
        bool IsComposed { get; }

        /// <summary>
        /// The folder of a package's files: assets/&lt;name&gt; for the project's own packages, mods/&lt;id&gt;/assets/&lt;name&gt; for a mod's
        /// (relative to the project's folder), the folders it's put together of for a composed project's (absolute)
        /// </summary>
        internal string PackageRoot(LabURI package);

        /// <summary>
        /// The mod a package is one of, none for the game's and the project's own packages
        /// </summary>
        internal LoadedMod? ModOf(LabURI? package);

        /// <summary>
        /// The version of the game an asset is of: its package's, the version that package was made on (what the project adds to one of the
        /// game's chunks is of the chunk's version), PS2 when it can't tell
        /// </summary>
        Project.GamePlatform VersionOf(IAsset asset);

        internal void CreateBasePackages();

        internal void CopyDiscContents();

        /// <summary>
        /// Unpacks PS2 assets data into project readable format
        /// </summary>
        /// <param name="gate">Keeps reading the chunks within the memory budget</param>
        internal void UnpackAssetsPS2(MemoryGate gate);

        /// <summary>
        /// Unpacks XBox assets data into project readable format
        /// </summary>
        /// <param name="gate">Keeps reading the chunks within the memory budget</param>
        internal void UnpackAssetsXbox(MemoryGate gate);

        /// <summary>
        /// Generates a specifically given chunk
        /// </summary>
        /// <param name="chunkUri">Chunk's URI</param>
        /// <param name="itemFactory">Factory to generate its data from (optional)</param>
        internal void PackChunk(LabURI chunkUri, ITwinItemFactory? itemFactory = null);

        /// <summary>
        /// Packs all the assets back into Twinsanity's PS2 format
        /// </summary>
        internal void PackAssetsPS2(Build.BuildProfile? profile = null);

        /// <summary>
        /// Packs all the assets back into Twinsanity's XBox format
        /// </summary>
        internal void PackAssetsXbox(Build.BuildProfile? profile = null);

        /// <summary>
        /// Builds the version of the game the profile names without the chunks it leaves out
        /// </summary>
        internal void Build(Build.BuildProfile profile);

        /// <summary>
        /// Creates the BD/BH archives and the PS2 compatible ISO
        /// </summary>
        internal void CreatePs2ArchivesAndIso();

        /// <summary>
        /// Puts the Xbox game together from the disc's files and the ones the last build wrote
        /// </summary>
        internal void CreateXboxGame();

        /// <summary>
        /// Dump on disk in JSON format
        /// </summary>
        /// <param name="isWritten">Assets written already, creating a project writes them as they get imported</param>
        internal void Serialize(Func<IAsset, bool>? isWritten = null);

        /// <summary>
        /// Initializes project directories
        /// </summary>
        internal void CreateProjectStructure();
    }
}
