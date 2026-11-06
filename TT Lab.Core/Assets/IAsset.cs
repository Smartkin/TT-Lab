using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using TT_Lab.AssetData;
using TT_Lab.Util;

namespace TT_Lab.Assets;

/*
 * Some notes here on how some assets are used.
 * Certain assets are created temporarily during project creation and then discarded completely.
 * When finalizing the project all assets are merged together based on how editable they are in
 * external software such as Blender or any other stuff that's more competent than having to write
 * those tools completely ourselves.
 * Temporary assets include:
 * -    Model: Raw models which only contain vertex data
 * -    RigidModel: Models with materials
 * -    Mesh: Same as rigid model
 * -    Skin: Skinned models with materials
 * -    BlendSkins: Skinned models with facial poses
 * All the above-mentioned assets are merged into higher level assets such as Scenery, DynamicScenery, Skydome and OGI
 * which keep them in their TT Lab model files
 */

/// <summary>
/// What <see cref="IAsset.Serialize"/> writes besides the asset's metadata file and what it does with the data after
/// </summary>
[Flags]
public enum SerializationFlags
{
    /// <summary>
    /// The metadata file alone
    /// </summary>
    None = 0,
    /// <summary>
    /// Does nothing any more, kept for the code passing it: every asset is written to its absolute path and the current directory stays as
    /// it is
    /// </summary>
    SetDirectoryToAssets = 0x1,
    /// <summary>
    /// The loaded data's file too (<see cref="AbstractAssetData"/>'s save), after which the data is let go of unless
    /// <see cref="PreserveData"/> is set too
    /// </summary>
    SaveData = 0x2,
    /// <summary>
    /// The asset's references worked out again of its data (<see cref="Attributes.ReferencesAssetsAttribute"/>)
    /// </summary>
    FixReferences = 0x4,
    /// <summary>
    /// The data stays loaded after it's saved: open editors keep working on it
    /// </summary>
    PreserveData = 0x8,
}

/// <summary>
/// An asset of a project: its metadata (what it is, where, its name, URI and game ID), kept in its <c>&lt;Name&gt;.json</c>, and its data
/// (<see cref="AbstractAssetData"/>), loaded when something asks for it. Asset types derive from <see cref="SerializableAsset"/>: the
/// interface has members only TT Lab implements
/// </summary>
/// <remarks>
/// Assets are found through <see cref="AssetManager"/> and link to each other by <see cref="URI"/>. The game's assets and mods' are
/// read-only: saving one writes the project's override of it, which TT Lab takes care of.
/// </remarks>
[JsonObject(MemberSerialization.OptIn)]
public interface IAsset : IDocumentModel
{
    /// <summary>
    /// Where the asset is saved in the assets folder of the project root
    /// </summary>
    internal String SavePath { get; }
    
    /// <summary>
    /// The folder in its package the asset's files are under, before its type's folder: a chunk's path for a chunk's assets
    /// (<c>levels\earth\hub\beach</c>), null for none. Assets made in a folder of a package have their files in that folder instead
    /// </summary>
    [JsonProperty(Required = Required.AllowNull)]
    String? AdditionalPath { get; set; }

    /// <summary>
    /// The folder of its package the asset was made in, where its files are instead of the folder of its type
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal String? FolderInPackage { get; set; }
    
    /// <summary>
    /// The asset's class, written in its file as its type key (<see cref="TypeKeys"/>: its full name)
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    [JsonConverter(typeof(TypeKeyConverter))]
    Type Type { get; }

    /// <summary>
    /// The game's ID of the item the asset is, unique among the items of its kind in a chunk of the game (other chunks and the other version
    /// reuse IDs): links between assets go by <see cref="URI"/>, the build writes <see cref="ExportTwinID"/>. TT Lab gives a new asset of a
    /// plugin's type the lowest ID free among the assets of its type
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    UInt32 ID { get; set; }
    
    internal String HashSalt { get; set; }

    /// <summary>
    /// What the disc's item of the asset was made of (its fingerprint, and each of its chunks' own versions'), recorded when the disc's
    /// assets were made: the graphics items whose IDs are made of their data are built with <see cref="ID"/>, the game's, while they're
    /// still made of that. None for what TT Lab made
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal List<UInt32>? RetailFingerprints { get; set; }

    /// <summary>
    /// The disc's IDs of the parts the asset's model file holds (an OGI's rigid models, skin and blend skin, a scenery's meshes and LODs, a
    /// sky's meshes, the models they're made of), by the kind of part and what it's made of: reading the file makes the parts again
    /// without their IDs, and a part is built with the ID of what it's still made of
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal Dictionary<String, List<UInt32>>? RetailPartIds { get; set; }

    /// <summary>
    /// The ID the build gives the asset's item: <see cref="ID"/>, unless the build works it out (graphics of their data, a layout's elements
    /// of their place in the chunk being built, a mod's asset of an ID another layer's asset has). Read it while building, it can depend on
    /// what's being built
    /// </summary>
    UInt32 ExportTwinID { get; }

    /// <summary>
    /// The URI of the package the asset is in (<see cref="Assets.Package"/>)
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    LabURI Package { get; set; }

    /// <summary>
    /// The game's package an asset the project added to one of the game's chunks extends, none for every other asset: the asset is of
    /// that package's version and chunks (<see cref="HomePackages.HomePackage"/>), its files are in the project's package under that
    /// package's name, where the project's overrides of the game's assets are
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal LabURI? Extends { get; set; }
        
    /// <summary>
    /// All the assets that are referenced by this one
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    internal List<LabURI> References { get; set; }

    /// <summary>
    /// What tells assets of one name and ID apart: a chunk's path for a chunk's own version of an item of the game, the ID of the project's
    /// package for what the project made, empty for none
    /// </summary>
    [JsonProperty(Required = Required.AllowNull)]
    String Variation { get; set; }

    /// <summary>
    /// The asset's name without its <see cref="Variation"/>, what scripts and lookups by name (<see cref="AssetManager.FindByName{T}"/>)
    /// go by
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    String InvariantName { get; set; }

    /// <summary>
    /// The name with its variation, <c>&lt;InvariantName&gt;_&lt;Variation&gt;</c> (the invariant name alone without one): what its files are
    /// named after and the last part of its <see cref="URI"/>
    /// </summary>
    String Name { get; }

    /// <summary>
    /// The file name of the TT Lab icon the asset is shown with (<c>Common_Node.png</c> by default); a plugin's own picture is registered
    /// with TT Lab's <c>AssetIcons</c>
    /// </summary>
    String IconPath { get; }

    /// <summary>
    /// Whether asset's data is in raw form
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    internal Boolean Raw { get; set; }

    /// <summary>
    /// Path to asset's data
    /// </summary>
    internal String Data { get; }

    /// <summary>
    /// The extensions (with their dots) of the JSON files the asset keeps next to its data file, its sidecars (a behaviour graph's blueprint
    /// layout, .blab): they move, are copied and are deleted with it, and never count for the build. None for most assets
    /// </summary>
    internal IReadOnlyList<String> SidecarExtensions { get; }

    internal bool MarkedForDeletion { get; }
    
    /// <summary>
    /// The full path of the asset's data file: of its package, or of the project's override replacing a game's or mod's asset's data. What
    /// a level chunk's file keeps (its layouts' instances, links and particles) has that file
    /// </summary>
    String FullDataPath { get; }
    
    /// <summary>
    /// Full system path to asset
    /// </summary>
    internal String FullPath { get; }

    /// <summary>
    /// The file holding the asset's metadata: its own <c>&lt;Name&gt;.json</c>, its chunk's for an asset kept in its chunk's file
    /// </summary>
    internal String MetadataFile { get; }

    /// <summary>
    /// The name the asset is shown and renamed by (the project tree, tabs, the inspector), plain ASCII
    /// </summary>
    [JsonProperty(Required = Required.AllowNull)]
    String Alias { get; set; }

    /// <summary>
    /// The path of the chunk the asset is one of (a layout's instance, a chunk's scenery, links and particles, a plugin's resource a chunk's
    /// scene made), null or empty for the others
    /// </summary>
    [JsonProperty(Required = Required.AllowNull)]
    String Chunk { get; }

    /// <summary>
    /// The asset's address in the project (<see cref="LabURI"/>): what links to it keep and <see cref="AssetManager.GetAsset(LabURI)"/>
    /// finds it by. It changes when the asset is moved or renamed, which rewrites the links
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    LabURI URI { get; set; }

    /// <summary>
    /// TT Lab WPF specific data
    /// </summary>
    [JsonProperty(Required = Required.AllowNull)]
    internal Dictionary<String, Object?> Parameters { get; }

    /// <summary>
    /// The layout (0 to 7) of a layout's instance (object instances, triggers, cameras, positions, paths, AI positions and paths, the default
    /// chunk's collision surfaces), null for every other asset
    /// </summary>
    [JsonProperty(Required = Required.AllowNull)]
    Int32? LayoutID { get; set; }

    /// <summary>
    /// The ID of the section of a chunk's files the asset's item goes into (TwinTech's <c>Constants</c>); 0 for assets that are no item of
    /// a section of their own, a plugin's put theirs into a chunk through <see cref="Factory.ChunkSlots"/>
    /// </summary>
    UInt32 Section { get; }

    /// <summary>
    /// Whether the asset's data is in memory and not let go of
    /// </summary>
    Boolean IsLoaded { get; }
    
    /// <summary>
    /// Whether the data was loaded internally from other asset, and it holds the ownership of that resource
    /// </summary>
    internal Boolean IsInternal { get; set; }

    /// <summary>
    /// For internal assets the asset whose data created them
    /// </summary>
    /// <remarks>Internal assets get recreated whenever their owner's data is loaded so they're dropped once the owner isn't loaded anymore</remarks>
    internal IAsset? InternalOwner { get; set; }

    /// <summary>
    /// Whether the build writes no file of the asset of its own: what's written by its owner (a PSM's parts), and assets that are no file of
    /// the game in a global package's Startup, Extras or Language folder, whose assets are written as the game's files (a plugin's note).
    /// A chunk's resources are resolved into their chunk whatever it says
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    Boolean SkipExport { get; set; }

    /// <summary>
    /// Whether the asset's editor shows a viewport (<see cref="Attributes.SupportsViewportAttribute"/> on its class); what the viewport
    /// shows is TT Lab's viewport object providers'
    /// </summary>
    Boolean SupportsViewport { get; }

    /// <summary>
    /// Loads in asset's data if it's not loaded
    /// </summary>
    /// <returns>Asset's data</returns>
    protected AbstractAssetData GetData();
        
    /// <summary>
    /// Gives the asset new data in place of what it has (disposing that), unsaved until the asset is saved with its data: what an importer
    /// or a creation entry does with a new asset's data. While a build's data scope is on the flow, the data is the scope's
    /// </summary>
    /// <param name="data">The data, made for this asset (<c>new XData(asset)</c>)</param>
    void SetData(AbstractAssetData data);

    /// <summary>
    /// Stops holding on to the loaded data so it can be collected, the next access loads it from disk again
    /// </summary>
    /// <remarks>The data isn't disposed because renderers may still hold on to it</remarks>
    internal void UnloadData();

    /// <summary>
    /// Adds new resource reference
    /// </summary>
    /// <param name="reference">Resource to reference</param>
    internal void AddReference(LabURI reference)
    {
        if (reference == LabURI.Empty || References.Contains(reference))
        {
            return;
        }
            
        References.Add(reference);
    }

    /// <summary>
    /// Whether the asset references any of the given assets
    /// </summary>
    /// <param name="assets">Assets to check for</param>
    internal bool IsReferencingAny(IReadOnlySet<LabURI> assets);

    /// <summary>
    /// Fixes up the references to deleted assets, whether anything gets changed depends on the fixer
    /// </summary>
    /// <param name="fixer">Fixer holding the deleted assets and their replacements</param>
    internal void FixDeletedReferences(DeletedReferenceFixer fixer);

    /// <summary>
    /// The asset's data, loaded from its file first when it isn't (on the calling thread, from any thread)
    /// </summary>
    /// <typeparam name="T">The data's type or one it derives from</typeparam>
    /// <exception cref="InvalidCastException">The data isn't a <typeparamref name="T"/></exception>
    T GetData<T>() where T : AbstractAssetData
    {
        return (T)GetData();
    }

    /// <summary>
    /// Sets or creates the parameter
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="key"></param>
    /// <param name="value"></param>
    internal void SetParameter<T>(String key, T value)
    {
        Parameters[key] = value;
    }

    /// <summary>
    /// Gets the parameter as a specific type
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="key"></param>
    /// <returns></returns>
    internal T? GetParameter<T>(String key)
    {
        var retT = typeof(T);
        if (retT.IsEnum)
        {
            return MiscUtils.ConvertEnum<T?>(Parameters[key]);
        }
        return (T?)Parameters[key];
    }

    /// <summary>
    /// Regenerates the URI if package, subpackage or variation was changed
    /// </summary>
    internal void RegenerateLinks();

    /// <summary>
    /// Gets the asset's data hash as CRC32 checksum
    /// </summary>
    /// <returns>The resulting hash value</returns>
    internal UInt32 GetDataHash();

    /// <summary>
    /// Writes the asset's metadata file, and its data file with <see cref="SerializationFlags.SaveData"/>; a game's or mod's asset writes the
    /// project's override of it instead. Editors save through their documents: call it for an asset no editor has open (an importer
    /// replacing an asset's data)
    /// </summary>
    /// <param name="serializationFlags">What's written besides the metadata and what's done with the data after</param>
    void Serialize(SerializationFlags serializationFlags = SerializationFlags.None);

    /// <summary>
    /// Read data from the disk
    /// </summary>
    internal void Deserialize(String json);

    /// <summary>
    /// Called if asset needs to do anything else after being deserialized
    /// </summary>
    internal void PostDeserialize();

    /// <summary>
    /// Removes the asset from the project and deletes its files from the disk drive
    /// </summary>
    /// <remarks>References other assets have to it are left as is, use <see cref="AssetDeletion"/> to fix them up as well</remarks>
    internal void Delete();

    /// <summary>
    /// Finishes import on Project Creation stage
    /// </summary>
    internal void Import();

    /// <summary>
    /// The game's item of the asset, made by its data's <see cref="AbstractAssetData.Export"/> with the build's factory. Called on the
    /// build's threads
    /// </summary>
    /// <param name="factory">The build's factory</param>
    Twinsanity.TwinsanityInterchange.Interfaces.ITwinItem Export(Factory.ITwinItemFactory factory);

    /// <summary>
    /// Writes the asset as a file of the game, <see cref="ExportFileName"/> in the directory: what the build does with a global package's
    /// Startup, Extras and Language assets that aren't <see cref="SkipExport"/>. Called on the build's threads
    /// </summary>
    /// <param name="factory">The build's factory</param>
    /// <param name="directory">Where the file goes, never the current directory: saving an asset while a build runs could change that</param>
    void ExportToFile(Factory.ITwinItemFactory factory, string directory);

    /// <summary>
    /// The name of the file <see cref="ExportToFile"/> writes into its directory
    /// </summary>
    string ExportFileName { get; }

    /// <summary>
    /// Puts what the asset is into the chunk being built: its item into the section, with what it refers to resolved in turn, or for a
    /// plugin's type whatever it puts into the chunk's files through <see cref="Factory.ChunkSlots"/>. Called for each of a chunk's
    /// resources (and what they refer to) on the chunk's worker thread, chunks build in parallel
    /// </summary>
    /// <param name="factory">The chunk's factory, <see cref="Factory.ITwinItemFactory.Chunk"/> the chunk being built</param>
    /// <param name="section">The section of the chunk's resources the asset is resolved into</param>
    void ResolveChunkResources(Factory.ITwinItemFactory factory, Twinsanity.TwinsanityInterchange.Interfaces.ITwinSection section);
}