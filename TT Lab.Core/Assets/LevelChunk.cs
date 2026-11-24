using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets.Chunks;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Project;
using TT_Lab.Util;

namespace TT_Lab.Assets;

/// <summary>
/// A level chunk, what the game loads as a piece of a level: the files the build writes of it under the game's Levels folder (its
/// resources' RM and its scenery's SM; a version's default chunk, Startup's, has the RM alone) and what its scene in TT Lab edits. It lists
/// its resources (<see cref="ChunkResources"/>), whose assets have the chunk's path as their <see cref="IAsset.Chunk"/> and their files in
/// its folder, but for what a level chunk's own file keeps: its layouts' instances, links and particles. Plugins read chunks, TT Lab makes,
/// edits and saves them
/// </summary>
[SupportsViewport]
public class LevelChunk : SerializableAsset
{
    private protected override String SavePathInPackage => string.IsNullOrEmpty(AdditionalPath) ? "levels" : $"{AdditionalPath}";

    /// <summary>
    /// The chunk's icon
    /// </summary>
    public override string IconPath => "Scene.png";

    /// <summary>
    /// The URIs of what the chunk has, in its order: its layouts' instances, its scenery, links and particles, its raw items and the
    /// resources of a plugin's kinds a chunk's scene makes. Building the chunk resolves each into the chunk's files
    /// (<see cref="SerializableAsset.ResolveChunkResources"/>). TT Lab keeps it: change a chunk through its scene, never this list
    /// </summary>
    // Shown like the project tree, a folder for each kind of resource
    [JsonProperty(Required = Required.Always, ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [Editable(Caption = "Resources", Editor = EditorKeys.ChunkResources, Orientation = EditorOrientation.Top)]
    [OnReferenceDeleted(DeletedReferenceAction.Remove)]
    [OverrideList(ListOverride.ByUri)]
    public List<LabURI> ChunkResources { get; set; } = [];

    // The chunk's versions of the objects and sounds that differ between chunks, and of the OGIs it has another one of than most, the build
    // puts them in whatever references them
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [OnReferenceDeleted(DeletedReferenceAction.Remove)]
    [OverrideList(ListOverride.ByUri)]
    internal List<LabURI> ItemVersions { get; set; } = [];

    // The chunk's own values of assets it shares with other chunks, applied when it gets built
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [OverrideList(ListOverride.ByKey, Key = nameof(AssetOverride.Asset), Ordered = false)]
    internal List<AssetOverride> Overrides { get; set; } = [];

    /// <summary>
    /// The sky the chunk draws first, <see cref="LabURI.Empty"/> for none (a default chunk never has one)
    /// </summary>
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorParam(EditorParams.ExplicitOrder, -4)]
    [EditorParam(EditorParams.BrowseType, typeof(Skydome))]
    [EditorParam(EditorParams.IncludeEmpty, true)]
    [EditorHiddenWhen(nameof(IsGlobalDefaultChunk))]
    [OnReferenceDeleted(DeletedReferenceAction.Clear)]
    public LabURI Skydome { get; set; } = LabURI.Empty;

    /// <summary>
    /// A chunk for reading one, what TT Lab makes chunks with
    /// </summary>
    public LevelChunk()
    {
        SkipExport = false;
    }

    internal LevelChunk(LabURI package, String name) : base(0, name, package, false, "")
    {
        SkipExport = false;
    }

    // The game has no ID of a chunk: its URI's hash is the same whenever the game's files are unpacked, a random one never was
    internal override void RegenerateUri()
    {
        base.RegenerateUri();
        ID = HashOf(URI);
    }

    /// <summary>
    /// The chunk's path in its package, its folder and where the build writes it: <see cref="IAsset.AdditionalPath"/>
    /// (<c>levels\earth\hub\beach</c>, with the separators of the system the project was made on, so split it on both), <c>levels</c>
    /// without one
    /// </summary>
    public string GetChunkPath() => SavePathInPackage;

    /// <summary>
    /// Whether the asset is one of the chunk's: of its path and its home package (<see cref="HomePackages.HomePackage"/>), what the project
    /// added to one of the game's chunks included, the other version's chunk at the same path not
    /// </summary>
    internal bool Owns(IAsset asset)
    {
        return asset is SerializableAsset { Chunk: { } path } && path == AdditionalPath && asset.HomePackage() == this.HomePackage();
    }

    // The chunk a resource of a chunk belongs to (a layout's instance, the scenery, its links and particles, a plugin's kind of a chunk's own
    // resource), by its home package and path: a plugin's kind, which isn't an instance, got a tab of its own
    internal static LevelChunk? Owning(IAsset asset)
    {
        return asset is SerializableAsset { Chunk: { } path } ? AssetManager.Get().ChunkAt(asset.HomePackage(), path) : null;
    }

    /// <summary>
    /// Whether it's a version's default chunk (Startup's <c>Default</c> in a global package): the game reads it as it boots and keeps it,
    /// it has no scenery file, and what it has is every level's (crates, wumpa fruit, the collision surfaces)
    /// </summary>
    public bool IsGlobalDefaultChunk
    {
        get
        {
            var project = ProjectContext.Current;
            if (project == null || !Name.Equals(DefaultName, StringComparison.InvariantCultureIgnoreCase))
            {
                return false;
            }

            return Package == project.GlobalPackagePS2.URI || Package == project.GlobalPackageXbox.URI;
        }
    }

    private const string DefaultName = "default";

    /// <summary>
    /// Whether the chunk of the path in the package is a version's default chunk, known without the chunk or the opened project: what's in it
    /// keeps files of its own
    /// </summary>
    internal static bool IsDefaultChunk(LabURI package, string path)
    {
        return RetailPackages.IsGlobal(package) && path[(path.LastIndexOfAny(['/', '\\']) + 1)..].Equals(DefaultName, StringComparison.InvariantCultureIgnoreCase);
    }

    /// <summary>
    /// Whether its file keeps its resources' elements: every level chunk, not a default chunk
    /// </summary>
    internal bool KeepsElements => !string.IsNullOrEmpty(AdditionalPath) && !IsDefaultChunk(Package, AdditionalPath);

    /// <summary>
    /// Lets go of the chunk's resources' data as well as its own
    /// </summary>
    public override void Dispose()
    {
        var assetManager = AssetManager.Get();
        foreach (var chunkResource in ChunkResources)
        {
            // Closing the chunk's tab disposes what it lists, one that isn't in the project anymore has nothing to release
            if (!assetManager.DoesAssetExist(chunkResource))
            {
                Log.WriteLine($"{Name} lists {chunkResource}, which isn't in the project", Log.LogType.Warning);
                continue;
            }

            assetManager.GetAsset(chunkResource).Dispose();
        }
        
        base.Dispose();
    }

    // Chunk's resources are kept by the chunk itself rather than its data
    internal override bool IsReferencingAny(IReadOnlySet<LabURI> assets)
    {
        return base.IsReferencingAny(assets) || assets.Contains(Skydome) || ChunkResources.Any(assets.Contains) || ItemVersions.Any(assets.Contains)
               || Overrides.Any(@override => assets.Contains(@override.Asset) || @override.GetLinkedAssets().Any(assets.Contains));
    }

    internal override void FixDeletedReferences(DeletedReferenceFixer fixer)
    {
        base.FixDeletedReferences(fixer);
        fixer.FixProperties(this, nameof(ChunkResources), nameof(Skydome), nameof(ItemVersions), nameof(Overrides));
        Overrides.RemoveAll(@override => @override.Asset == LabURI.Empty);
        FixOverrideValues(fixer);
    }

    // The chunk's own values are fixed the way the asset's are, each member of its data the way it's marked, and they stay where they
    // still differ from the asset's. Fixing a copy of the asset as well makes it not matter whether the asset got fixed already
    private void FixOverrideValues(DeletedReferenceFixer fixer)
    {
        var assetManager = AssetManager.Get();
        foreach (var @override in Overrides.Where(@override => @override.GetLinkedAssets().Any(fixer.IsDeleted)).ToList())
        {
            var asset = assetManager.GetAsset(@override.Asset);
            var view = AssetOverrides.CreateView(asset, @override.Values);
            var shared = AssetOverrides.CreateView(asset, new Dictionary<string, JToken>());
            view.FixDeletedReferences(fixer);
            shared.FixDeletedReferences(fixer);
            if (!fixer.IsDryRun)
            {
                @override.Values = AssetOverrides.Diff(AssetOverrides.GetDocument(shared, shared.GetData()), AssetOverrides.GetDocument(view, view.GetData()));
            }
        }

        Overrides.RemoveAll(@override => @override.Values.Count == 0);
    }

    internal AssetOverride? GetOverride(LabURI asset) => Overrides.FirstOrDefault(@override => @override.Asset == asset);

    /// <summary>
    /// Saves the chunk with its resources, what saving its scene does
    /// </summary>
    public override void Save()
    {
        using var batch = ChunkWriteBatch.Begin();
        var assetManager = AssetManager.Get();
        var allCurrentAssets = ChunkResources.Select(assetManager.GetAsset).ToList();
        // A new resource the writer takes (in a game's package) has no files of the game's to override and is refused, before the chunk is
        // written: its override listed the resource, which never got files and wasn't in the project opened again
        foreach (var asset in allCurrentAssets.OfType<SerializableAsset>().Where(asset => asset.IsUnsaved && OverrideWriter.Takes(asset)))
        {
            OverrideWriter.CheckHasFiles(asset);
        }

        var chunkFolder = GetChunkFolder();
        foreach (var asset in chunkFolder.Children.Select(assetManager.GetAsset))
        {
            if (asset == this)
            {
                continue;
            }
            
            //asset.Delete();
        }
        
        base.Save();
        foreach (var asset in allCurrentAssets)
        {
            if (!assetManager.DoesAssetExist(asset.URI))
            {
                assetManager.AddAsset(asset);
            }

            // The game's resources saved into overrides are saved by the document that changed them (its changed assets): the layers below
            // aren't read again for every instance of the chunk. A new one is saved here, it was checked above
            if (OverrideWriter.Takes(asset) && asset is not SerializableAsset { IsUnsaved: true })
            {
                continue;
            }

            asset.Save();
        }
    }

    /// <summary>
    /// Writes the chunk's file (a chunk is its metadata and what the file keeps of its resources, it has no data file); a game's chunk writes
    /// the project's override of it
    /// </summary>
    public override void Serialize(SerializationFlags serializationFlags = SerializationFlags.None)
    {
        if (MarkedForDeletion)
        {
            return;
        }

        // A game's chunk saves into the project's override of it while its package is read-only
        if (OverrideWriter.Takes(this))
        {
            OverrideWriter.Save(this, serializationFlags);
            return;
        }

        // By its URI like every asset: the chunk's path has the separators of the system the project was made on, a Windows path is the
        // name of one folder on Linux, and its folder can be named in another case (the default chunk's in a project made on Windows)
        WriteGuard.CheckReadOnly(FullPath);
        var path = DirectoryCase.Create(FullPath);
        var file = Path.Combine(path, $"{Name}.json");
        if (KeepsElements)
        {
            ProjectContext.Current!.ChunkFiles.At(file).SaveChunk(JObject.FromObject(this), this);
            Project.Links.LinkIndex.Saved(this);
            return;
        }

        using var legacyWrite = LegacyWrites.Watch(this, file);
        var json = JsonConvert.SerializeObject(this, Formatting.Indented);
        using (FileStream fs = new(file, FileMode.Create, FileAccess.Write))
        using (BinaryWriter writer = new(fs))
        {
            writer.Write(json.ToCharArray());
            writer.Flush();
        }

        Project.Links.LinkIndex.Saved(this);
    }

    // What was waiting to be written of its file goes with it
    internal override void Delete()
    {
        base.Delete();
        if (KeepsElements && ProjectContext.Current is { } project)
        {
            project.ChunkFiles.At(MetadataFile).Forget();
        }
    }

    internal Folder GetChunkFolder()
    {
        var assetManager = AssetManager.Get();
        var packageFolder = assetManager.GetAsset<Package>(Package).GetPackageFolder();
        var path = GetChunkPath().Replace('\\', '/');
        var uri = new LabURI($"{packageFolder.URI}/{path}");
        if (assetManager.DoesAssetExist(uri))
        {
            return assetManager.GetAsset<Folder>(uri);
        }

        // Folders are named after their directories, which can be named in another case than the chunk's path (DirectoryCase)
        var folder = packageFolder;
        foreach (var name in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var children = folder.Children.Where(assetManager.DoesAssetExist).Select(assetManager.GetAsset).OfType<Folder>().ToList();
            folder = children.FirstOrDefault(child => child.Alias == name) ?? children.FirstOrDefault(child => child.Alias.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"The folder of the chunk {path} isn't in the project");
        }

        return folder;
    }

    /// <summary>
    /// Empty data, a new one each time: a chunk keeps everything in its own file
    /// </summary>
    public override AbstractAssetData GetData()
    {
        return new DummyData(this);
    }

    internal override void Import()
    {
    }

    /// <summary>
    /// None, a chunk is files of its own, not an item of a section
    /// </summary>
    public override uint Section { get; }
}