using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Caliburn.Micro;
using SharpHash.Checksum;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.Attributes;
using TT_Lab.Project;
using TT_Lab.Rendering;
using TT_Lab.Rendering.Objects;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;
using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.Assets;

public abstract class SerializableAsset : IAsset
{
    private UInt32 _id;
    private AbstractAssetData? _assetData;
    
    public virtual String SavePath => $"{Package.GetPackageName()}/{SavePathInPackage}";
    protected virtual String SavePathInPackage => !string.IsNullOrEmpty(FolderInPackage) ? FolderInPackage
        : string.IsNullOrEmpty(AdditionalPath) ? $"{Type.Name}" : $"{AdditionalPath}/{Type.Name}";
    protected virtual String DataExt => ".data";
    protected virtual String TwinDataExt => "bin";
    protected virtual Boolean SetIdFromDataHash => false;

    // The folders of the URI can be named in another case on the disk, a project made on Windows has one startup folder for both of its
    // names (DirectoryCase)
    protected virtual String LoadPath => InProject(Path.Combine("assets", Package.GetPackageName(), URI.GetFilePathInPackage().Replace('/', Path.DirectorySeparatorChar)));
    protected String DataLoadPath => Path.Combine(LoadPath, Data);
    protected ResourceTreeElementViewModel? ViewModel;
    
    public abstract UInt32 Section { get; }

    public Type Type { get; set; }
    public String InvariantName { get; set; }
    public String Name => string.IsNullOrEmpty(Variation) ? InvariantName : $"{InvariantName}_{Variation}";

    public string DocumentName => Alias;
    public virtual void Save()
    {
        // Open editors keep working on this data after saving, it gets released once no editor uses it anymore
        Serialize(SerializationFlags.SaveData | SerializationFlags.SetDirectoryToAssets | SerializationFlags.PreserveData | SerializationFlags.FixReferences);
    }

    public Boolean Raw { get; set; }
    public virtual String IconPath => "Common_Node.png";
    public virtual Boolean SupportsViewport => GetType().GetCustomAttribute<SupportsViewportAttribute>() != null;
    public String Data => $"{Name}{DataExt}";
    public bool MarkedForDeletion { get; private set; }
    public String? AdditionalPath { get; set; }
    public String? FolderInPackage { get; set; }
    public String FullDataPath => $"{Locator.Current.GetService<ProjectManager>()!.OpenedProject!.ProjectPath}/{DataLoadPath}";
    public String FullPath => $"{Locator.Current.GetService<ProjectManager>()!.OpenedProject!.ProjectPath}/{LoadPath}";
    public UInt32 ID { get; set; }
    public string HashSalt { get; set; } = string.Empty;
    public List<UInt32>? RetailFingerprints { get; set; }
    public Dictionary<String, List<UInt32>>? RetailPartIds { get; set; }
    // Assets identified by their data's hash have the ID of the chunk's view when the chunk being built has values of its own, and the
    // game's while they're made of what the disc's item was. The layout elements of the chunk being built are numbered the way the game
    // finds them
    public UInt32 ExportTwinID => SetIdFromDataHash && OverriddenAsset == null && Factory.ChunkOverrides.Current?.GetView(this) is { } view
        ? view.ExportTwinID
        : SetIdFromDataHash ? Factory.RetailIds.IdOf(this) ?? GetDataHash() : Factory.LayoutIndexes.Current?.IndexOf(this) ?? ID;

    // Its game ID kept while it's made of what the disc's item was. The parts of OGIs, sceneries and skies are made again of their
    // owners' model files and found in their owners' RetailPartIds, and the build gives Default.rm2's meshes theirs (PostResolveResources)
    protected virtual bool KeepsRetailId => false;

    internal bool RecordsRetailId => KeepsRetailId && !IsInternal;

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
    protected internal virtual string BuildSettings() => string.Empty;
    
    [Editable]
    [EditorParam(DocumentCompositeViewModel.EditorExplicitOrder, -5)]
    [EditorParam(TextFieldViewModel.TextFieldAsciiOnly, true)]
    public String Alias { get; set; }
    
    [Editable]
    [EditorParam(DocumentCompositeViewModel.EditorExplicitOrder, Int32.MaxValue)]
    [EditorParam(DocumentCompositeViewModel.EditorInline, true)]
    public AbstractAssetData? AssetData
    {
        // Builds work on their scope's data, or on the asset's own when an editor has it loaded
        get => IsInternal || AssetDataScope.Current is not { } scope || !scope.TryGetData(this, out var data) ? _assetData : data;
        set => SetData(value);
    }

    // The asset's own data, never a scope's: what a build takes for its files while an editor shows it (BuildCache)
    internal AbstractAssetData? LoadedData => _assetData;

    public String Chunk { get; set; }
    [Editable(EditorDescType = typeof(LayoutEditorDesc))]
    [EditorParam(DocumentCompositeViewModel.EditorExplicitOrder, -4)]
    public Int32? LayoutID { get; set; }
    public Boolean IsLoaded => AssetData is { Disposed: false };
    public bool IsInternal { get; set; } = false;
    public IAsset? InternalOwner { get; set; }
    public Boolean SkipExport { get; set; } = false;

    public Dictionary<String, Object?> Parameters { get; set; } = new();

    /// <summary>
    /// The asset a chunk's view is of, views have the asset's URI and data file and are never saved as themselves (<see cref="AssetOverrides.CreateView"/>)
    /// </summary>
    public IAsset? OverriddenAsset { get; internal set; }

    public LabURI URI { get; set; }
    public LabURI Package { get; set; }

    // Made in TT Lab and not written yet, like an instance placed in a chunk before the chunk gets saved: the project tree keeps it
    // while it has no file
    public bool IsUnsaved { get; internal set; }

    // Made in Blender and not written yet (Blender's file saved or synced writes it): the project has it for the link, the tree, Open Asset and
    // the link browsers don't show it until then
    public bool IsHiddenUntilSaved { get; internal set; }
    public List<LabURI> References { get; set; } = [];
    public String Variation { get; set; }

    private DataHash? _dataHash;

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

    protected SerializableAsset(UInt32 id, String name, LabURI package, Boolean needVariant, String variant) : this(id, name)
    {
        Package = package;
        Variation = needVariant ? variant.Replace('\\', '_').Replace('/', '_') : string.Empty;
        Alias = Name;
    }

    public virtual void RegenerateUri()
    {
        URI = new LabURI($"{Package}/{SavePathInPackage.Replace('\\', '/')}/{Name}");
    }

    private static string InProject(string path)
    {
        return Locator.Current.GetService<ProjectManager>()?.OpenedProject?.ProjectPath is { } projectPath ? DirectoryCase.Resolve(projectPath, path) : path;
    }

    public void RegenerateLinks()
    {
        RegenerateUri();
    }

    // What its data hash has last (GetDataHash): the salt given (a PSM's parts, PTCData), else nothing
    protected virtual string DataSalt => HashSalt;

    // The ID made of the asset's data, the same whatever is loaded: the CRC32 of its data file as saved, then what building the item reads of
    // the asset itself (BuildSettings) and the salt. What has no data file of its own (internal assets, ones never saved, chunks' views of
    // assets, data never written) hashes its data's text before them: a view's file is its asset's, which would give a chunk's own version of a
    // material the shared one's ID. Kept while the file and what's after it are as they were. The loaded data's text was hashed while it was
    // loaded and kept for the session, so a build's IDs followed what editors and scenes had loaded, and an edit saved kept the ID it had before
    public UInt32 GetDataHash()
    {
        // A texture's function, format, mips and leftovers: a copy of a picture without mips is another item, which got the picture's ID and
        // was left out of a chunk drawing both (RemoveDuplicates)
        var after = BuildSettings() + DataSalt;
        var file = DataFileOf();
        if (_dataHash is { } known && known.Holds(after, file))
        {
            return known.Value;
        }

        UInt32 hashResult;
        if (file != null)
        {
            hashResult = HashOfFile(file.Path, after);
        }
        else if (IsLoaded && AssetData != null)
        {
            hashResult = HashOf(AssetData.GetStringified() + after);
        }
        else
        {
            // An internal asset's data kept in its file while creation doesn't use it (CreationWriter)
            hashResult = HashOfFile(FullDataPath, after);
        }

        // Another write of a file this recent can keep its length and write time (AssetFileStamps)
        if (file is not { IsRecent: true })
        {
            _dataHash = new DataHash(hashResult, after, file);
        }

        return hashResult;
    }

    // The data file a data hash is made of: none for data without a file of its own (internal assets, ones never saved, chunks' views of
    // assets) and data that was never written
    private DataFile? DataFileOf()
    {
        if (IsInternal || IsUnsaved || OverriddenAsset != null || Locator.Current.GetService<ProjectManager>()?.OpenedProject == null)
        {
            return null;
        }

        var path = FullDataPath;
        var info = new FileInfo(path);
        return info.Exists ? new DataFile(path, info.Length, info.LastWriteTimeUtc) : null;
    }

    private sealed record DataFile(string Path, long Length, DateTime Written)
    {
        public bool IsRecent => DateTime.UtcNow - Written < AssetFileStamps.SameTickWindow;
    }

    // A data hash and what it was made of: what's after the data and the data file as it was
    private sealed record DataHash(UInt32 Value, string After, DataFile? File)
    {
        public bool Holds(string after, DataFile? file) => After == after && File == file;
    }

    // The ID the build gives loaded data of the text (GetStringified and the salt)
    public static UInt32 HashOf(string stringified)
    {
        return SharpHash.Base.HashFactory.Checksum.CreateCRC(CRCStandard.CRC32).ComputeString(stringified, new UTF8Encoding()).GetUInt32();
    }

    // The CRC32 of the file's bytes and the text's UTF-8 bytes after them: the ID made of a data file. Read while a write can have it open
    // (creation writes the materials of the parts it reads meanwhile)
    internal static UInt32 HashOfFile(string path, string after)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var crc = SharpHash.Base.HashFactory.Checksum.CreateCRC(CRCStandard.CRC32);
        crc.Initialize();
        crc.TransformStream(stream);
        if (after.Length > 0)
        {
            crc.TransformBytes(Encoding.UTF8.GetBytes(after));
        }

        return crc.TransformFinal().GetUInt32();
    }

    public virtual void Serialize(SerializationFlags serializationFlags = SerializationFlags.None)
    {
        // Views share the file of the asset they're of
        if (OverriddenAsset != null)
        {
            return;
        }

        var path = DirectoryCase.Create(FullPath);
        
        // Created or loaded data needs to be saved on disk but then disposed of since we are not going to need it
        // unless user wishes to edit the exact asset
        if (IsLoaded && serializationFlags.HasFlag(SerializationFlags.SaveData))
        {
            // The edits the file gets, taken before it's written: one made meanwhile isn't in it (BuildCache)
            var edits = AssetData!.Edits;
            AssetData!.Save(Path.Combine(path, Data));
            AssetData!.NoteSaved(edits);
            if (serializationFlags.HasFlag(SerializationFlags.FixReferences))
            {
                References.Clear();
                ExtractReferences(GetData());
            }

            if (!serializationFlags.HasFlag(SerializationFlags.PreserveData))
            {
                DisposeData();
            }
        }
        
        if (!serializationFlags.HasFlag(SerializationFlags.SaveData) && serializationFlags.HasFlag(SerializationFlags.FixReferences))
        {
            References.Clear();
            ExtractReferences(GetData());
            DisposeData();
        }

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
        if (IsHiddenUntilSaved)
        {
            IsHiddenUntilSaved = false;
            ShowInTree();
        }
    }

    // In the folder listing it, whose row builds its rows of the folder's list once it's made
    private void ShowInTree()
    {
        void Show()
        {
            if (AssetManager.Get().GetAllAssetsOf<Folder>().FirstOrDefault(folder => folder.Children.Contains(URI)) is { } listing)
            {
                listing.GetResourceTreeElement().AddNewChild(GetResourceTreeElement());
            }
        }

        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Show();
        }
        else
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(Show);
        }
    }

    public virtual void Deserialize(String json)
    {
        JsonConvert.PopulateObject(json, this);
    }

    public virtual void PostDeserialize() { }
        
    public virtual void Delete()
    {
        if (MarkedForDeletion)
        {
            return;
        }
        
        MarkedForDeletion = true;
        DisposeData(true);
        AssetManager.Get().RemoveAsset(this);

        // Internal assets are stored within their owner's data
        if (IsInternal)
        {
            return;
        }

        DeleteFiles();
    }

    /// <summary>
    /// Deletes the asset's files and keeps it in the project unsaved with its data, which the next save writes again: an instance its chunk
    /// got saved without, which undo can put back into the chunk. False when its data couldn't be read, its files are gone all the same
    /// </summary>
    internal bool DeleteFilesKeepingData()
    {
        if (IsInternal || IsUnsaved || OverriddenAsset != null || MarkedForDeletion)
        {
            return true;
        }

        var read = true;
        try
        {
            // Unsaved data is never let go of, there's no file to load it back from
            GetData();
        }
        catch (Exception ex)
        {
            Log.WriteLine($"Couldn't read {Alias} before deleting its files, it can't be put back: {ex.Message}", Log.LogType.Warning);
            read = false;
        }

        IsUnsaved = true;
        DeleteFiles();
        return read;
    }

    private void DeleteFiles()
    {
        var jsonPath = Path.Combine(FullPath, $"{Name}.json");
        if (File.Exists(jsonPath))
        {
            File.Delete(jsonPath);
        }

        if (File.Exists(FullDataPath))
        {
            File.Delete(FullDataPath);
        }
    }

    public virtual List<ViewportObject> GetViewportObjects(ViewportContext viewportContext,
        PropertyNode property)
    {
        var result = new List<ViewportObject>();
        if (_assetData != null)
        {
            result.AddRange(_assetData.GetViewportObjects(viewportContext, property));
        }

        return result;
    }

    public abstract Type GetEditorType();
    public abstract AbstractAssetData GetData();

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

    // The asset got edited in memory (a document's change of it, an undo included): its loaded data, and the data of what it's part of, have
    // an edit their files don't have until they're saved, which a build reads as no files' (BuildCache). A chunk's view counts it for the
    // data it shares with its asset
    internal void NoteEdited()
    {
        for (IAsset? asset = this; asset != null; asset = asset.IsInternal ? asset.InternalOwner : null)
        {
            (asset as SerializableAsset)?._assetData?.NoteEdited();
        }
    }

    public void UnloadData()
    {
        // Internal assets and ones never saved have no data file of their own to load it back from
        if (IsInternal || IsUnsaved)
        {
            return;
        }

        _assetData = null;
    }

    public virtual void Import()
    {
        AssetData!.Import(Package, Variation, LayoutID);
        ExtractReferences(AssetData);
        AssetData.NullifyReference();
    }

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

    public string ExportFileName => $"{InvariantName}.{TwinDataExt}";

    public virtual void PreResolveResources() { }

    public virtual void PostResolveResources(Factory.ITwinItemFactory factory, ITwinSection section, ITwinItem? item)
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

    protected void DisposeData(bool force = false)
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
    protected IAsset? OverrideViewOf(Factory.ITwinItemFactory factory)
    {
        return OverriddenAsset == null ? factory.Overrides?.GetView(this) : null;
    }

    internal void SetViewData(AbstractAssetData data)
    {
        _assetData = data;
    }

    /// <summary>
    /// The chunk being built's own version of the item when it differs from this one
    /// </summary>
    protected IAsset? ChunkVersionOf(Factory.ITwinItemFactory factory)
    {
        if (factory.ChunkVersions == null || !factory.ChunkVersions.TryGetValue((GetType(), ID), out var version) || version == URI)
        {
            return null;
        }

        var assetManager = AssetManager.Get();
        return assetManager.DoesAssetExist(version) ? assetManager.GetAsset(version) : null;
    }

    public virtual bool IsReferencingAny(IReadOnlySet<LabURI> assets)
    {
        return References.Any(assets.Contains);
    }

    public virtual void FixDeletedReferences(DeletedReferenceFixer fixer)
    {
        fixer.FixObject(GetData());
    }

    // Only the row the tree has, none gets made for it
    internal void RemoveFromTree()
    {
        if (ViewModel?.Parent is not { } parent)
        {
            return;
        }

        parent.RemoveChild(ViewModel);
        parent.ClearChildren();
        parent.LoadChildrenBack();
        parent.NotifyOfPropertyChange(nameof(parent.Children));
    }

    public ResourceTreeElementViewModel GetResourceTreeElement(ResourceTreeElementViewModel? parent = null)
    {
        if (ViewModel != null)
        {
            return ViewModel;
        }
            
        ViewModel = CreateResourceTreeElement(parent);
        ViewModel.Init();

        return ViewModel;
    }

    protected virtual ResourceTreeElementViewModel CreateResourceTreeElement(ResourceTreeElementViewModel? parent = null)
    {
        return new ResourceTreeElementViewModel(URI, parent);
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