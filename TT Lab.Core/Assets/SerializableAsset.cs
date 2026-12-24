using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using SharpHash.Checksum;
using TT_Lab.AssetData;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;

namespace TT_Lab.Assets;

/// <summary>
/// What every asset type derives from, TT Lab's and a plugin's: the asset's metadata (<see cref="IAsset"/>), written into its
/// <c>&lt;Name&gt;.json</c> by Newtonsoft, and how it gets, saves and builds its data
/// </summary>
/// <remarks>
/// <para>
/// A plugin's asset type is a class of its core part with a public constructor taking no parameters (TT Lab makes assets of it when it reads
/// their files, and once to learn its <see cref="DataExt"/>); it gives its <see cref="Section"/> and its <see cref="GetData"/>, and its
/// <see cref="IconPath"/> and <see cref="Attributes.SupportsViewportAttribute"/> when it wants them. TT Lab registers the plugin's types as it
/// loads the core part (<see cref="TypeKeys"/>), and a project whose files have assets of the type records the plugin as needed: it won't
/// open without it.
/// </para>
/// <para>
/// What goes into the game's files: an asset among a chunk's resources is resolved into its chunk
/// (<see cref="ResolveChunkResources"/>), an asset in a global package's Startup, Extras or Language folder is written as a file of the
/// game (<see cref="ExportToFile"/>) unless it's <see cref="SkipExport"/>. The tree's rows, icons, creation entries, editors and viewport
/// objects of a type are its editor part's.
/// </para>
/// </remarks>
/// <example>
/// The sample plugin's note, which puts its chunk's notes into an item the game never reads:
/// <code>
/// public sealed class Note : SerializableAsset
/// {
///     // No file of the game in a global folder
///     public Note()
///     {
///         SkipExport = true;
///     }
///
///     // No item of the game's sections
///     public override uint Section => 0;
///
///     public override AbstractAssetData GetData()
///     {
///         if (!IsLoaded || AssetData!.Disposed)
///         {
///             AssetData = new NoteData(this);
///             AssetData.Load(DataLoadPath);
///         }
///
///         return AssetData;
///     }
///
///     // A slot has one writer: the chunk's first note puts all of them (NotesText.NotesOf, the chunk's resources that are notes), a second
///     // writer would fail the build. The default chunk has no scenery file
///     public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
///     {
///         if (factory.Chunk is not { Scenery: not null } chunk)
///         {
///             return;
///         }
///
///         var notes = NotesText.NotesOf(chunk.Chunk);
///         if (notes.Count > 0 &amp;&amp; notes[0] == this)
///         {
///             ChunkSlots.Put(chunk, this, ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM), new BaseTwinItem(NotesText.Encode(notes)));
///         }
///     }
/// }
/// </code>
/// </example>
public abstract class SerializableAsset : IAsset
{
    private UInt32 _id;
    private AbstractAssetData? _assetData;
    
    internal virtual String SavePath => $"{Package.GetPackageName()}/{PathInPackage}";
    // What the project added to the game's chunks mirrors where the game's assets are, under the name of the package it extends
    private String PathInPackage => Extends == null ? SavePathInPackage : $"{Extends.GetPackageName()}/{SavePathInPackage}";
    private protected virtual String SavePathInPackage => !string.IsNullOrEmpty(FolderInPackage) ? FolderInPackage
        : string.IsNullOrEmpty(AdditionalPath) ? $"{Type.Name}" : $"{AdditionalPath}/{Type.Name}";
    /// <summary>
    /// The extension of the asset's data file, with its dot: <c>.data</c> for data kept as JSON (the default). TT Lab hot-reloads, indexes
    /// and carries in mods the data files of every registered type's extension, read once from an asset made with the type's constructor
    /// </summary>
    protected virtual String DataExt => ".data";

    /// <summary>
    /// The extension, without its dot, of the game's file <see cref="ExportToFile"/> writes: <c>bin</c> by default
    /// </summary>
    protected virtual String TwinDataExt => "bin";
    private protected virtual Boolean SetIdFromDataHash => false;
    internal Boolean IdIsDataHash => SetIdFromDataHash;

    // The folders of the URI can be named in another case on the disk, a project made on Windows has one startup folder for both of its
    // names (DirectoryCase). A package's folder is the project's (IProject.PackageRoot): a mod's package is in its mod's folder, a composed
    // project's anywhere
    private protected virtual String LoadPath => InProject(Path.Combine(PackageRootOf(Package), URI.GetFilePathInPackage().Replace('/', Path.DirectorySeparatorChar)));
    /// <summary>
    /// Whether the asset is kept in its chunk's file rather than files of its own: a chunk's layout instances, links and particles, not the
    /// default chunk's (<see cref="Chunks.EmbeddedAssets"/>). <see cref="MetadataFile"/> and <see cref="FullDataPath"/> are then the chunk's
    /// file, or what a layer added to a read-only chunk that layer's override of the chunk, and <see cref="FullPath"/> the chunk's folder
    /// </summary>
    internal virtual bool IsEmbedded => false;
    /// <summary>
    /// The data file <see cref="GetData"/> loads (<see cref="AbstractAssetData.Load"/>), relative to the project's folder: the asset's own in
    /// its package, or the data file of the project's override taking its place
    /// </summary>
    // A data file of an override of the game's asset takes the place of the asset's own (OverrideStore), the metadata stays where it is
    protected String DataLoadPath => ProjectContext.Current?.Overrides.ReplacementLoadPath(this) ?? RetailDataLoadPath;
    internal virtual String RetailDataLoadPath => Path.Combine(LoadPath, Data);

    /// <summary>
    /// The ID of the section of a chunk's files the asset's item goes into (TwinTech's <c>Constants</c>): a plugin's type, no item of TT Lab's
    /// sections, gives 0 and puts what it has into a chunk through <see cref="Factory.ChunkSlots"/>
    /// </summary>
    public abstract UInt32 Section { get; }

    /// <inheritdoc/>
    public Type Type { get; set; }

    /// <inheritdoc/>
    public String InvariantName { get; set; }

    /// <inheritdoc/>
    public String Name => string.IsNullOrEmpty(Variation) ? InvariantName : $"{InvariantName}_{Variation}";

    /// <summary>
    /// The asset's <see cref="Alias"/>
    /// </summary>
    public string DocumentName => Alias;

    /// <summary>
    /// Saves the asset with its data, keeping the data loaded and working its references out again: what saving its editor's document does
    /// </summary>
    public virtual void Save()
    {
        // Open editors keep working on this data after saving, it gets released once no editor uses it anymore
        Serialize(SerializationFlags.SaveData | SerializationFlags.SetDirectoryToAssets | SerializationFlags.PreserveData | SerializationFlags.FixReferences);
    }

    internal Boolean Raw { get; set; }

    /// <summary>
    /// The file name of the TT Lab icon the asset is shown with, <c>Common_Node.png</c> unless a type gives another of TT Lab's; a plugin's
    /// own picture is registered with TT Lab's <c>AssetIcons</c>, which takes the place of this one
    /// </summary>
    public virtual String IconPath => "Common_Node.png";

    /// <summary>
    /// Whether the asset's editor shows a viewport: its class has <see cref="SupportsViewportAttribute"/>
    /// </summary>
    public virtual Boolean SupportsViewport => GetType().GetCustomAttribute<SupportsViewportAttribute>() != null;
    internal String Data => $"{Name}{DataExt}";
    internal virtual IReadOnlyList<String> SidecarExtensions => [];
    internal bool MarkedForDeletion { get; private set; }

    /// <inheritdoc/>
    public String? AdditionalPath { get; set; }
    internal String? FolderInPackage { get; set; }
    internal LabURI? Extends { get; set; }

    /// <inheritdoc/>
    public String FullDataPath => InProjectFolder(DataLoadPath);
    internal String FullPath => InProjectFolder(LoadPath);

    /// <summary>
    /// The file holding the asset's metadata
    /// </summary>
    internal virtual String MetadataFile => Path.Combine(FullPath, $"{Name}.json");

    // A sidecar is next to the asset's own data file, where its package has it: a data file of the project's override taking that one's place
    // never moves it, the override keeps its changes of the sidecar as a delta
    internal String SidecarPath(String extension) => InProjectFolder(Path.Combine(LoadPath, $"{Name}{extension}"));

    /// <inheritdoc/>
    public UInt32 ID { get; set; }
    internal string HashSalt { get; set; } = string.Empty;
    internal List<UInt32>? RetailFingerprints { get; set; }
    internal Dictionary<String, List<UInt32>>? RetailPartIds { get; set; }

    // The paths of the chunks whose item became the asset as the game's files were unpacked, in the order they were read, none once the asset is
    // read back: the game reuses IDs for other content in other chunks, and what's shared doesn't tell which chunks have it
    internal IReadOnlyList<String> UnpackedIn => _unpackedIn ?? [];
    private List<String>? _unpackedIn;

    // The assets the parts its item names by their IDs are in the chunk it's unpacked from, which its import finds them as
    // (AssetManager.GetUriByTwinId) and lets go of
    internal Dictionary<(Type Type, UInt32 ID), LabURI>? UnpackedParts { get; set; }

    /// <inheritdoc/>
    // Assets identified by their data's hash have the ID of the chunk's view when the chunk being built has values of its own, and the
    // game's while they're made of what the disc's item was. The layout elements of the chunk being built are numbered the way the game
    // finds them, and a later layer's asset of an ID an earlier layer's has gets the one the build gives it (Mods.IdRemap)
    public UInt32 ExportTwinID => SetIdFromDataHash && OverriddenAsset == null && Factory.ChunkOverrides.Current?.GetView(this) is { } view
        ? view.ExportTwinID
        : SetIdFromDataHash ? Factory.RetailIds.IdOf(this) ?? GetDataHash() : Factory.LayoutIndexes.Current?.IndexOf(this) ?? Mods.IdRemap.BuildIdOf(this);

    // Its game ID kept while it's made of what the disc's item was. The parts of OGIs, sceneries and skies are made again of their
    // owners' model files and found in their owners' RetailPartIds, and the build gives Default.rm2's meshes theirs (PostResolveResources)
    private protected virtual bool KeepsRetailId => false;

    internal bool RecordsRetailId => KeepsRetailId && !IsInternal;

    // What its data hash has after the data (GetDataHash): the salt given (a PSM's parts, PTCData), else nothing
    private protected virtual string DataSalt => HashSalt;

    /// <summary>
    /// What the asset's item is made of now, compared with its <see cref="RetailFingerprints"/>: its data's and what building it reads of the
    /// asset itself
    /// </summary>
    internal UInt32 Fingerprint()
    {
        var data = GetData().GetFingerprint();
        var settings = Encoding.UTF8.GetBytes(BuildSettings());
        var bytes = new byte[data.Length + settings.Length];
        data.CopyTo(bytes, 0);
        settings.CopyTo(bytes, data.Length);
        return SharpHash.Base.HashFactory.Checksum.CreateCRC(CRCStandard.CRC32).ComputeBytes(bytes).GetUInt32();
    }

    // What building the item reads of the asset besides its data
    private protected virtual string BuildSettings() => string.Empty;
    
    /// <inheritdoc/>
    [Editable]
    [EditorParam(EditorParams.ExplicitOrder, -5)]
    [EditorParam(EditorParams.TextFieldAsciiOnly, true)]
    public String Alias { get; set; }

    /// <summary>
    /// The asset's data while it's loaded, null otherwise (<see cref="GetData"/> loads it); setting it is <see cref="SetData"/>. While a
    /// build's data scope is on the flow it's the scope's data of the asset. The inspector lays the data's properties out after the asset's
    /// </summary>
    [Editable]
    [EditorParam(EditorParams.ExplicitOrder, Int32.MaxValue)]
    [EditorParam(EditorParams.Inline, true)]
    public AbstractAssetData? AssetData
    {
        // Builds work on their scope's data, or on the asset's own when an editor has it loaded
        get => IsInternal || AssetDataScope.Current is not { } scope || !scope.TryGetData(this, out var data) ? _assetData : data;
        set => SetData(value);
    }

    // The asset's own data, never a scope's: what its viewport objects are made of
    internal AbstractAssetData? LoadedData => _assetData;

    /// <inheritdoc/>
    public String Chunk { get; set; }

    // The chunk the asset is one of, by its home package and path
    internal LevelChunk? OwnerChunk => string.IsNullOrEmpty(Chunk) ? null : ProjectContext.Current?.AssetManager?.ChunkAt(this.HomePackage(), Chunk);

    /// <inheritdoc/>
    [Editable(Editor = EditorKeys.Layout)]
    [EditorParam(EditorParams.ExplicitOrder, -4)]
    public Int32? LayoutID { get; set; }

    /// <inheritdoc/>
    public Boolean IsLoaded => AssetData is { Disposed: false };
    internal bool IsInternal { get; set; } = false;
    internal IAsset? InternalOwner { get; set; }

    /// <inheritdoc/>
    public Boolean SkipExport { get; set; } = false;

    internal Dictionary<String, Object?> Parameters { get; set; } = new();

    /// <summary>
    /// The asset a chunk's view is of, views have the asset's URI and data file and are never saved as themselves (<see cref="AssetOverrides.CreateView"/>)
    /// </summary>
    internal IAsset? OverriddenAsset { get; set; }

    /// <inheritdoc/>
    public LabURI URI { get; set; }

    /// <inheritdoc/>
    public LabURI Package { get; set; }

    // Made in TT Lab and not written yet, like an instance placed in a chunk before the chunk gets saved: the project tree keeps it
    // while it has no file
    internal bool IsUnsaved { get; set; }

    // Made in Blender and not written yet (Blender's file saved or synced writes it): the project has it for the link, the tree, Open Asset, the
    // link browsers and Replace Everywhere's don't show it until then
    internal bool IsHiddenUntilSaved { get; set; }
    internal List<LabURI> References { get; set; } = [];

    /// <inheritdoc/>
    public String Variation { get; set; }

    // What IAsset has that plugins don't use is internal there and here (the class's own members, which an explicit implementation hands
    // through: an internal member doesn't implement an interface's)
    String IAsset.SavePath => SavePath;
    String? IAsset.FolderInPackage { get => FolderInPackage; set => FolderInPackage = value; }
    String IAsset.HashSalt { get => HashSalt; set => HashSalt = value; }
    List<UInt32>? IAsset.RetailFingerprints { get => RetailFingerprints; set => RetailFingerprints = value; }
    Dictionary<String, List<UInt32>>? IAsset.RetailPartIds { get => RetailPartIds; set => RetailPartIds = value; }
    LabURI? IAsset.Extends { get => Extends; set => Extends = value; }
    List<LabURI> IAsset.References { get => References; set => References = value; }
    Boolean IAsset.Raw { get => Raw; set => Raw = value; }
    String IAsset.Data => Data;
    IReadOnlyList<String> IAsset.SidecarExtensions => SidecarExtensions;
    bool IAsset.MarkedForDeletion => MarkedForDeletion;
    String IAsset.FullPath => FullPath;
    String IAsset.MetadataFile => MetadataFile;
    Dictionary<String, Object?> IAsset.Parameters => Parameters;
    Boolean IAsset.IsInternal { get => IsInternal; set => IsInternal = value; }
    IAsset? IAsset.InternalOwner { get => InternalOwner; set => InternalOwner = value; }
    void IAsset.UnloadData() => UnloadData();
    bool IAsset.IsReferencingAny(IReadOnlySet<LabURI> assets) => IsReferencingAny(assets);
    void IAsset.FixDeletedReferences(DeletedReferenceFixer fixer) => FixDeletedReferences(fixer);
    void IAsset.RegenerateLinks() => RegenerateLinks();
    UInt32 IAsset.GetDataHash() => GetDataHash();
    void IAsset.Deserialize(String json) => Deserialize(json);
    void IAsset.PostDeserialize() => PostDeserialize();
    void IAsset.Delete() => Delete();
    void IAsset.Import() => Import();

    private DataHash? _dataHash;

    /// <summary>
    /// An asset of the class, its <see cref="Type"/> set; TT Lab gives it the rest as it reads its file or makes it
    /// </summary>
    protected SerializableAsset()
    {
        Raw = true;
        Type = GetType();
    }

    private SerializableAsset(UInt32 id, String name)
    {
        ID = id;
        InvariantName = name;
        Alias = Name;
        Raw = true;
        Type = GetType();
    }

    private protected SerializableAsset(UInt32 id, String name, LabURI package, Boolean needVariant, String variant) : this(id, name)
    {
        Package = package;
        SetVariation(needVariant ? variant : string.Empty);
    }

    // The chunk whose version of the item the asset is by its path, empty for the one that has no variation
    internal void SetVariation(String chunkPath)
    {
        Variation = chunkPath.Replace('\\', '_').Replace('/', '_');
        Alias = Name;
    }

    internal void NoteUnpackedIn(String chunkPath)
    {
        _unpackedIn ??= [];
        if (!_unpackedIn.Contains(chunkPath))
        {
            _unpackedIn.Add(chunkPath);
        }
    }

    internal virtual void RegenerateUri()
    {
        URI = new LabURI($"{Package}/{PathInPackage.Replace('\\', '/')}/{Name}");
    }

    private protected static string InProject(string path)
    {
        return ProjectContext.Current?.ProjectPath is { } projectPath ? DirectoryCase.Resolve(projectPath, path) : path;
    }

    // A path in the project's folder, one of a package outside it (a composed project's) as it is. Joined as text: a URI of an empty folder in
    // its path ("res://P//Name") made a rooted path of its own, which was in the project all the same
    private protected static string InProjectFolder(string path)
    {
        var project = ProjectContext.Current!;
        return project.IsComposed && Path.IsPathFullyQualified(path) ? path : $"{project.ProjectPath}{Path.DirectorySeparatorChar}{path}";
    }

    /// <summary>
    /// The folder of a package's files, relative to the project's folder but for a composed project's packages
    /// </summary>
    internal static string PackageRootOf(LabURI package) => ProjectContext.Current?.PackageRoot(package) ?? Path.Combine("assets", package.GetPackageName());

    internal void RegenerateLinks()
    {
        RegenerateUri();
    }

    // The ID made of the asset's data, the same whatever is loaded: the CRC32 of its data file as saved and the salt after it. The file is
    // hashed as the project's mod has it (the URIs of the packages an export names after the mod renamed, Mods.Export.ModNames), so a player's
    // build and an install give the mod's graphics, and the parts drawing them, the IDs its author's build gives them. Data with values of a
    // layer's override (OverrideStore.DataValuesOf) is the text of what its data file and the values make of it, and what has no data file of
    // its own (internal assets, ones never saved, chunks' views of assets, data never written) its data's text, each with the salt. Kept while
    // the file, the layers, the names and the salt are as they were. The loaded data's text was hashed while it was loaded, so a build's IDs
    // depended on what editors and scenes had loaded, and an asset with unsaved edits got the ID of its edits
    internal UInt32 GetDataHash()
    {
        var project = ProjectContext.Current;
        var names = Mods.Export.ModNames.Of(project);
        // The salt of a part of a picture is its URI (PTCData), a material's its URI (Material.DataSalt)
        var salt = names?.Rename(DataSalt) ?? DataSalt;
        var file = DataFileOf(project);
        if (_dataHash is { } known && known.Holds(names?.Key, salt, file))
        {
            return known.Value;
        }

        UInt32 hashResult;
        if (file is { Values.Count: > 0 })
        {
            hashResult = HashWithValues(project!, file, salt);
        }
        else if (file != null)
        {
            var data = names != null && Mods.Export.ModNames.Renames(names, project!, this)
                ? Mods.Export.ModExporter.DataAsExported(names, project!, this, file.Path)
                : File.ReadAllBytes(file.Path);
            hashResult = HashOf(data, salt);
        }
        else if (IsLoaded && AssetData != null)
        {
            hashResult = HashOf(AssetData.GetStringified() + salt);
        }
        else
        {
            // An internal asset's data kept in its file while creation doesn't use it (CreationWriter)
            hashResult = HashOf(File.ReadAllBytes(FullDataPath), salt);
        }

        // Another write of a file this recent can keep its length and write time (AssetFileStamps), and the text of data with values has the
        // hashes of what it links: their hashes aren't kept
        if (file is not ({ IsRecent: true } or { Values.Count: > 0 }))
        {
            _dataHash = new DataHash(hashResult, names?.Key, salt, file);
        }

        return hashResult;
    }

    // What the data file and the layers' values make of the data, read on its own whatever is loaded: its text has what it links by their
    // hashes, which a player's project has the same of as a mod's author's, where the values name them by URIs, the mod's in the player's
    // project and the author's own in a project that names no mod. Data of a class TT Lab can't tell is its file and the values as their files
    // keep them
    private UInt32 HashWithValues(IProject project, DataFile file, string salt)
    {
        if (AssetFiles.DataTypeOf(this) is not { } dataType)
        {
            return HashOf(File.ReadAllBytes(file.Path), [..file.Values.Select(layer => layer.Data.ToString()), salt]);
        }

        var data = (AbstractAssetData)Activator.CreateInstance(dataType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [this], null)!;
        data.ReadLayered(file.Path, project.Overrides, file.Values, null);
        return HashOf(data.GetStringified() + salt);
    }

    // The data file a data hash is made of: none for data without a file of its own (internal assets, ones never saved, chunks' views of
    // assets) and data that was never written
    private DataFile? DataFileOf(IProject? project)
    {
        if (project == null || IsInternal || IsUnsaved || OverriddenAsset != null)
        {
            return null;
        }

        var path = FullDataPath;
        var info = new FileInfo(path);
        return info.Exists ? new DataFile(path, info.Length, info.LastWriteTimeUtc, project.Overrides.DataValuesOf(this)) : null;
    }

    // A data file with its length and write time and the layers with values of its data, which the override store reads anew when their
    // files change: compared by themselves, a record compares its list as one object
    private sealed record DataFile(string Path, long Length, DateTime Written, IReadOnlyList<LayerOverride> Values)
    {
        public bool IsRecent => DateTime.UtcNow - Written < AssetFileStamps.SameTickWindow;

        public bool IsSameAs(DataFile other) =>
            Path == other.Path && Length == other.Length && Written == other.Written && Values.SequenceEqual(other.Values);
    }

    // A data hash and what it was made of: the names of the project's mod, the salt and the data file as it was
    private sealed record DataHash(UInt32 Value, string? Names, string Salt, DataFile? File)
    {
        public bool Holds(string? names, string salt, DataFile? file) =>
            Names == names && Salt == salt && (File == null ? file == null : file != null && File.IsSameAs(file));
    }

    // The CRC32 of the text's UTF-8 bytes: the ID the build gives loaded data of the text (GetStringified and the salt), and the ID of a
    // package, chunk or file of the game outside of chunks of its URI
    internal static UInt32 HashOf(string stringified)
    {
        return SharpHash.Base.HashFactory.Checksum.CreateCRC(CRCStandard.CRC32).ComputeString(stringified, new UTF8Encoding()).GetUInt32();
    }

    // The CRC32 of the bytes and the texts' UTF-8 bytes after them: the ID made of a data file and its salt
    internal static UInt32 HashOf(byte[] bytes, params string[] after)
    {
        var crc = SharpHash.Base.HashFactory.Checksum.CreateCRC(CRCStandard.CRC32);
        crc.Initialize();
        crc.TransformBytes(bytes);
        foreach (var text in after)
        {
            crc.TransformBytes(Encoding.UTF8.GetBytes(text));
        }

        return crc.TransformFinal().GetUInt32();
    }

    /// <inheritdoc/>
    public virtual void Serialize(SerializationFlags serializationFlags = SerializationFlags.None)
    {
        // Views share the file of the asset they're of
        if (OverriddenAsset != null)
        {
            return;
        }

        // The project records the plugin of an asset's type the first time one is written
        ProjectPlugins.Note(this);

        // The edits the files get, taken before they're written: one made meanwhile isn't in them
        var edits = AssetData?.Edits ?? 0;

        // The game's assets save into the project's overrides of them while their packages are read-only
        if (OverrideWriter.Takes(this))
        {
            OverrideWriter.Save(this, serializationFlags);
            FinishSave(serializationFlags, edits);
            return;
        }

        if (IsEmbedded)
        {
            SaveEmbedded(serializationFlags, edits);
            return;
        }

        // What isn't taken into an override of the project's never goes into a read-only package (an internal asset of one). In legacy mode
        // what's written of the game's assets is recorded
        WriteGuard.CheckReadOnly(FullPath);
        var path = DirectoryCase.Create(FullPath);
        using var legacyWrite = LegacyWrites.Watch(this, [MetadataFile, Path.Combine(path, Data), ..SidecarExtensions.Select(extension => Path.Combine(path, $"{Name}{extension}"))]);
        
        // Created or loaded data needs to be saved on disk but then disposed of since we are not going to need it
        // unless user wishes to edit the exact asset
        if (IsLoaded && serializationFlags.HasFlag(SerializationFlags.SaveData))
        {
            AssetData!.Save(Path.Combine(path, Data));
        }

        FinishSave(serializationFlags, edits);
        if (MarkedForDeletion)
        {
            return;
        }
        
        // Made before the file is opened, metadata that doesn't serialize left it empty and the asset out of the project
        var json = JsonConvert.SerializeObject(this, Formatting.Indented);
        using (FileStream fs = new(Path.Combine(path, $"{Name}.json"), FileMode.Create, FileAccess.Write))
        using (BinaryWriter writer = new(fs))
        {
            writer.Write(json.ToCharArray());
        }

        IsUnsaved = false;
        Project.Links.LinkIndex.Saved(this);
        if (IsHiddenUntilSaved)
        {
            IsHiddenUntilSaved = false;
            ShowInTree();
        }
    }

    // In the folder listing it: the tree makes its row there
    private void ShowInTree()
    {
        void Show()
        {
            if (ProjectContext.Current != null && AssetRelocation.FolderListing(this) is { } listing)
            {
                ProjectFolders.TellAdded(listing, this);
            }
        }

        if (MainThread.Current.CheckAccess())
        {
            Show();
        }
        else
        {
            MainThread.Current.Post(Show);
        }
    }

    // Its element in the file of its chunk: its data's JSON with the rest, or the data the file has. Written before what's done with the data
    // once it's saved, a failed write leaves the data as it is. Its references aren't stored, they're worked out of the data when it's read
    private void SaveEmbedded(SerializationFlags serializationFlags, long edits)
    {
        if (!MarkedForDeletion)
        {
            Chunks.EmbeddedAssets.Save(this, IsLoaded && serializationFlags.HasFlag(SerializationFlags.SaveData) ? AssetData!.ToJsonText() : null);
        }

        FinishSave(serializationFlags, edits);
        if (MarkedForDeletion)
        {
            return;
        }

        IsUnsaved = false;
        Project.Links.LinkIndex.Saved(this);
    }

    // What a save does once the data is written: its files have the edits it had (a build reads it as them while they have every edit,
    // BuildCache), the references worked out of the data again when asked, the data let go of unless it's kept. Without saving the data its
    // references are worked out of it loaded for that
    private void FinishSave(SerializationFlags serializationFlags, long edits)
    {
        var fixReferences = serializationFlags.HasFlag(SerializationFlags.FixReferences);
        if (serializationFlags.HasFlag(SerializationFlags.SaveData))
        {
            if (!IsLoaded)
            {
                return;
            }

            AssetData!.NoteSaved(edits);
            if (fixReferences)
            {
                References.Clear();
                ExtractReferences(GetData());
            }

            if (!serializationFlags.HasFlag(SerializationFlags.PreserveData))
            {
                DisposeData();
            }

            return;
        }

        if (fixReferences)
        {
            References.Clear();
            ExtractReferences(GetData());
            if (!serializationFlags.HasFlag(SerializationFlags.PreserveData))
            {
                DisposeData();
            }
        }
    }

    // What a save that kept the data leaves for once nothing else needs it
    internal void LetGoOfData() => DisposeData();

    internal virtual void Deserialize(String json)
    {
        JsonConvert.PopulateObject(json, this);
    }

    /// <summary>
    /// Reads the asset's metadata file into it again the way opening the project does, its layers' values merged in: every member the file
    /// keeps is replaced, a dictionary's keys and a list's elements included, and what the file leaves out gets a new asset's value
    /// </summary>
    internal void ReadSaved()
    {
        var saved = AssetFiles.ReadMetadata(this, ProjectContext.Current?.Overrides);
        AssetFiles.CopySerialized(saved, this);
        // What the index read of the metadata in memory, unsaved changes included, is read again
        Project.Links.LinkIndex.Saved(this);
    }

    internal virtual void PostDeserialize() { }
        
    internal virtual void Delete()
    {
        if (MarkedForDeletion)
        {
            return;
        }

        // The game's assets stay while their packages are read-only
        if (PackageAccess.WhyNotDeletable(this) is { } why)
        {
            throw new ReadOnlyPackageException(why, Package);
        }
        
        MarkedForDeletion = true;
        DisposeData(true);
        AssetManager.Get().RemoveAsset(this);

        // Internal assets are stored within their owner's data
        if (IsInternal)
        {
            return;
        }

        // Its own files, its sidecars with them, not the data file of an override of the project's, which goes with the override
        var project = ProjectContext.Current!;
        if (IsEmbedded)
        {
            Chunks.EmbeddedAssets.Remove(this);
        }
        else
        {
            string[] files = [MetadataFile, Path.Combine(project.ProjectPath, RetailDataLoadPath), ..SidecarExtensions.Select(SidecarPath)];
            using (LegacyWrites.Watch(this, files))
            {
                foreach (var file in files.Where(File.Exists))
                {
                    WriteGuard.CheckReadOnly(file);
                    File.Delete(file);
                }
            }
        }

        bool hadOverride;
        lock (project.Overrides.WriteLockOf(this))
        {
            hadOverride = OverrideWriter.DeleteOwn(project.Overrides, this);
        }

        if (hadOverride)
        {
            project.Overrides.TellLayerChanged([this]);
        }
    }

    /// <summary>
    /// The asset's data: what <see cref="AssetData"/> has while it's loaded and not disposed, else data of the type's data class made with
    /// the asset as its owner and loaded from <see cref="DataLoadPath"/>. Called from any thread (see the class's example)
    /// </summary>
    public abstract AbstractAssetData GetData();

    /// <inheritdoc/>
    public virtual void SetData(AbstractAssetData data)
    {
        if (data is null || data == AssetData)
        {
            return;
        }

        if (!IsInternal && AssetDataScope.Current is { } scope)
        {
            scope.SetData(this, data);
            return;
        }
        
        DisposeData(true);
        _assetData = data;
        if (IsInternal)
        {
            InvariantName += $"_{GetDataHash():X}";
        }
    }

    /// <summary>
    /// The asset got edited in memory (a document's change of it, an undo included): its loaded data, and the data of what it's part of, have
    /// an edit their files don't have until they're saved, which a build reads as no files' (BuildCache)
    /// </summary>
    internal void NoteEdited()
    {
        for (IAsset? asset = this; asset != null; asset = asset.IsInternal ? asset.InternalOwner : null)
        {
            (asset as SerializableAsset)?._assetData?.NoteEdited();
        }
    }

    internal void UnloadData()
    {
        // Internal assets and ones never saved have no data file of their own to load it back from
        if (IsInternal || IsUnsaved)
        {
            return;
        }

        _assetData = null;
    }

    internal virtual void Import()
    {
        AssetData!.Import(Package, Variation, LayoutID);
        ExtractReferences(AssetData);
        AssetData.NullifyReference();
        UnpackedParts = null;
    }

    /// <summary>
    /// The game's item of the asset: its data loaded when it isn't, exported (<see cref="AbstractAssetData.Export"/>) and let go of by the
    /// build. Called on the build's threads
    /// </summary>
    /// <param name="factory">The build's factory</param>
    public virtual ITwinItem Export(Factory.ITwinItemFactory factory)
    {
        if (!IsLoaded)
        {
            AssetData = GetData();
        }
        var item = AssetData!.Export(factory);
        DisposeData();
        return item;
    }

    /// <summary>
    /// Writes <see cref="Export"/>'s item as the game's file <see cref="ExportFileName"/> in the directory: what the build does with a
    /// global package's Startup, Extras and Language assets that aren't <see cref="SkipExport"/>. Called on the build's threads
    /// </summary>
    /// <param name="factory">The build's factory</param>
    /// <param name="directory">Where the file goes</param>
    public virtual void ExportToFile(Factory.ITwinItemFactory factory, string directory)
    {
        PreResolveResources();
        var item = Export(factory);
        using var itemFile = new FileStream(Path.Combine(directory, ExportFileName), FileMode.Create, FileAccess.Write);
        using var binaryWriter = new BinaryWriter(itemFile);
        item.Write(binaryWriter);
        binaryWriter.Flush();
        binaryWriter.Close();
    }

    /// <summary>
    /// The name of the game's file <see cref="ExportToFile"/> writes, <c>&lt;InvariantName&gt;.&lt;TwinDataExt&gt;</c>
    /// </summary>
    public string ExportFileName => $"{InvariantName}.{TwinDataExt}";

    internal virtual void PreResolveResources() { }

    internal virtual void PostResolveResources(Factory.ITwinItemFactory factory, ITwinSection section, ITwinItem? item)
    {
        var exportId = ExportTwinID;
        // HACK: Default.rm2 Meshes have hardcoded IDs >:(
        if (section.GetParent() == null && item is ITwinMesh)
        {
            exportId = ID;
        }
        item?.SetID(exportId);
        item?.Compile();
    }

    /// <summary>
    /// Lets go of the asset's data
    /// </summary>
    public virtual void Dispose()
    {
        DisposeData();
    }

    // Creating a project keeps internal assets' data in a file once no write uses it and loads it back from there when a write needs it
    // again (CreationWriter). Setting an internal asset's data the usual way names it after the data, which would move its file
    internal void KeepInternalData(string path)
    {
        AssetData!.Save(path);
        DisposeData(true);
    }

    internal void DisposeInternalData()
    {
        DisposeData(true);
    }

    internal void LoadKeptData(Type dataType, string path)
    {
        var data = (AbstractAssetData)Activator.CreateInstance(dataType, this)!;
        data.Load(path);
        _assetData = data;
    }

    private protected void DisposeData(bool force = false)
    {
        if (IsInternal && !force)
        {
            return;
        }

        // A build only releases what its scope loaded, the asset's own data is an editor's
        if (!IsInternal && AssetDataScope.Current is { } scope)
        {
            scope.ReleaseData(this);
            return;
        }
        
        // The field is cleared directly because the AssetData setter ignores nulls, which left every disposed data referenced by its asset
        if (!IsLoaded)
        {
            _assetData = null;
            return;
        }

        AssetData?.Dispose();
        _assetData = null;
    }

    /// <summary>
    /// Puts the asset into the chunk being built (see <see cref="IAsset.ResolveChunkResources"/>): by default its data's item goes into the
    /// section once per chunk, with its <see cref="ExportTwinID"/>, the chunk's own values and versions of a shared asset taken. A plugin's
    /// type that is no item of a section overrides it and puts its items through <see cref="Factory.ChunkSlots.Put"/> (see the class's
    /// example); look up what it's made of through <see cref="AssetManager"/>, so the build cache knows what the chunk depends on
    /// </summary>
    /// <param name="factory">The chunk's factory, <see cref="Factory.ITwinItemFactory.Chunk"/> the chunk being built</param>
    /// <param name="section">The section of the chunk's resources the asset is resolved into</param>
    public virtual void ResolveChunkResources(Factory.ITwinItemFactory factory, ITwinSection section)
    {
        if (OverrideViewOf(factory) is { } view)
        {
            view.ResolveChunkResources(factory, section);
            return;
        }

        if (ChunkVersionOf(factory) is { } version)
        {
            version.ResolveChunkResources(factory, section);
            return;
        }

        // Game objects, their instances and behaviours of the other version run its commands, some of which differ
        if (factory.GlobalPackage != null && AssetVersions.WhyNotUsableBy(factory.GlobalPackage.URI, this) is { } why)
        {
            throw new InvalidOperationException(why);
        }

        if (!factory.Resolution.Begin(this, section))
        {
            return;
        }

        try
        {
            var data = GetData();
            PreResolveResources();
            var item = data.ResolveChunkResources(factory, section, ExportTwinID, LayoutID);
            PostResolveResources(factory, section, item);
            section.RemoveDuplicates(ExportTwinID);
            if (item != null)
            {
                factory.Resolution.Lister?.Put(this);
            }

            DisposeData();
        }
        finally
        {
            factory.Resolution.End(this, section);
        }
    }

    /// <summary>
    /// The asset with the chunk being built's own values when it has some
    /// </summary>
    private protected IAsset? OverrideViewOf(Factory.ITwinItemFactory factory)
    {
        return OverriddenAsset == null ? factory.Overrides?.GetView(this) : null;
    }

    internal void SetViewData(AbstractAssetData data)
    {
        _assetData = data;
    }

    /// <summary>
    /// Whether the chunk being built has the asset as its own version of its item (its item versions, <see cref="Factory.ITwinItemFactory.ChunkVersions"/>):
    /// an object or a sound the disc had in the chunk, a startup object a level had a version of its own of
    /// </summary>
    internal static bool IsChunksOwnVersion(Factory.ITwinItemFactory factory, IAsset asset)
    {
        return factory.ChunkVersions != null && factory.ChunkVersions.TryGetValue(Mods.IdRemap.ItemOf(asset), out var version) && version == asset.URI;
    }

    /// <summary>
    /// The chunk being built's own version of the item when it differs from this one
    /// </summary>
    internal IAsset? ChunkVersionOf(Factory.ITwinItemFactory factory)
    {
        if (factory.ChunkVersions == null || !factory.ChunkVersions.TryGetValue(Mods.IdRemap.ItemOf(this), out var version) || version == URI)
        {
            return null;
        }

        var assetManager = AssetManager.Get();
        return assetManager.DoesAssetExist(version) ? assetManager.GetAsset(version) : null;
    }

    internal virtual bool IsReferencingAny(IReadOnlySet<LabURI> assets)
    {
        return References.Any(assets.Contains);
    }

    internal virtual void FixDeletedReferences(DeletedReferenceFixer fixer)
    {
        fixer.FixObject(GetData());
    }

    private void ExtractReferences(object? data)
    {
        if (data?.GetType().GetCustomAttribute<ReferencesAssetsAttribute>() is null)
        {
            return;
        }
            
        var props = data.GetType().GetProperties();
        foreach (var prop in props)
        {
            // Text holds no links, and an indexer takes an index. What isn't stored is made of what is (an OGI's material slots of its
            // models' parts, whose data importing mustn't read)
            if (prop.PropertyType == typeof(string) || prop.GetIndexParameters().Length > 0 || prop.GetCustomAttribute<JsonIgnoreAttribute>() != null)
            {
                continue;
            }

            if (prop.PropertyType.IsAssignableTo(typeof(LabURI)))
            {
                var uri = prop.GetValue(data) as LabURI;
                if (uri != null)
                {
                    ((IAsset)this).AddReference(uri);
                }
            }
            else if (prop.PropertyType.IsAssignableTo(typeof(IEnumerable<LabURI>)))
            {
                if (prop.GetValue(data) is not IEnumerable<LabURI> refList)
                {
                    continue;
                }
                    
                foreach (var @ref in refList)
                {
                    ((IAsset)this).AddReference(@ref);
                }
            }
            else if (prop.PropertyType.IsAssignableTo(typeof(IEnumerable)))
            {
                if (prop.GetValue(data) is not IEnumerable list)
                {
                    continue;
                }

                foreach (var item in list)
                {
                    ExtractReferences(item);
                }
            }
            else
            {
                ExtractReferences(prop.GetValue(data));
            }
        }
    }
}