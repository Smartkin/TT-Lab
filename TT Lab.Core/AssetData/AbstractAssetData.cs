using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.AssetData;

/// <summary>
/// An asset's payload, what its data file keeps and its editors edit: the asset (<see cref="SerializableAsset"/>) is the metadata, its data
/// is loaded when something asks for it (<see cref="IAsset.GetData{T}"/>) and let go of again. A plugin's asset type has a data type of its
/// own deriving from this one
/// </summary>
/// <remarks>
/// <para>
/// Data is kept as JSON by default: the members marked <c>[JsonProperty]</c> (members are opted in, <see cref="JsonObjectAttribute"/>) are
/// written into the asset's <c>.data</c> file by <see cref="SaveInternal"/> and read back by <see cref="LoadInternal"/>. Data kept that way
/// gets everything TT Lab does with data for nothing: per value overrides in the layers of the game's and mods' packages, and links found
/// and rewritten through the link index (Find usages, Replace everywhere, moving, a mod's export renaming packages). Data with a format of
/// its own (overriding <see cref="LoadInternal"/> and <see cref="SaveInternal"/>) is replaced whole by a layer, and its links need a link
/// extractor of the plugin's (<see cref="Project.Links.LinkExtractors"/>).
/// </para>
/// <para>
/// Newtonsoft makes data with a constructor taking no parameters marked <c>[JsonConstructor]</c>, which passes no owner; the asset makes
/// it with its owner (<c>new NoteData(this)</c>) in its <see cref="SerializableAsset.GetData"/>. The properties marked
/// <see cref="Attributes.EditableAttribute"/> are what the inspector shows, and a class marked with
/// <see cref="Attributes.ReferencesAssetsAttribute"/> has its <see cref="LabURI"/> members taken for the asset's references.
/// </para>
/// <para>
/// Data is loaded, exported and let go of on whatever thread needs it: editors load in the background, builds load and export data of many
/// chunks in parallel, each in a scope of its own. Data never touches TT Lab's UI or the current directory.
/// </para>
/// </remarks>
/// <example>
/// The sample plugin's note, data kept as JSON:
/// <code>
/// [ReferencesAssets]
/// public sealed class NoteData : AbstractAssetData
/// {
///     [JsonConstructor]
///     public NoteData() : base(null!) { }
///
///     public NoteData(IAsset owner) : base(owner) { }
///
///     [JsonProperty]
///     [Editable]
///     public string Text { get; set; } = string.Empty;
///
///     [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
///     [Editable]
///     [OnReferenceDeleted(DeletedReferenceAction.Remove)]
///     public List&lt;LabURI&gt; Links { get; set; } = [];
///
///     protected override void Dispose(bool disposing) { }
///
///     // Notes aren't in the game's files, nothing unpacks one
///     public override void Import(LabURI package, string? variant, int? layoutId) { }
///
///     public override ITwinItem Export(ITwinItemFactory factory) => new BaseTwinItem(Encoding.UTF8.GetBytes(Text));
/// }
/// </code>
/// </example>
/// <param name="owner">The asset whose data it is, null for data Newtonsoft makes, which gets its owner when its asset loads it</param>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
public abstract class AbstractAssetData(IAsset owner) : IDocumentModel
{
    private protected Boolean DisposedValue;
    private protected IAsset Owner = owner;

    internal void SetOwner(IAsset owner)
    {
        Owner = owner;
    }

    /// <summary>
    /// The asset whose data this is
    /// </summary>
    public IAsset GetOwner()
    {
        return Owner;
    }

    // A list longer than the game takes fails the build, made before its editor stopped at the limit or edited by hand
    private protected void CheckCount(string what, int count, int max)
    {
        if (count > max)
        {
            throw new InvalidOperationException($"{Owner.Alias} has {count} {what}, the game takes at most {max}");
        }
    }

    /// <summary>
    /// Whether the data was let go of (<see cref="Dispose()"/>): the asset's <see cref="SerializableAsset.GetData"/> makes new data and loads
    /// it from its file instead of handing out disposed data
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public virtual Boolean Disposed => DisposedValue;

    // The edits made to the data in memory (DocumentViewModel tells them, an undo is one more) and how many of them its asset's files have:
    // a build reads loaded data as its files only while they have every edit (BuildCache). Edits happen on the UI thread, builds read them
    private long _edits;
    private long _savedEdits;

    internal long Edits => Interlocked.Read(ref _edits);

    internal bool HasUnsavedEdits => Interlocked.Read(ref _edits) != Interlocked.Read(ref _savedEdits);

    internal void NoteEdited() => Interlocked.Increment(ref _edits);

    // The asset's files were written from the data as it was at that many edits
    internal void NoteSaved(long edits) => Interlocked.Exchange(ref _savedEdits, edits);

    ITwinItem? twinRef = null;

    /// <summary>
    /// Reads the data from its file, what an asset's <see cref="SerializableAsset.GetData"/> calls with its
    /// <see cref="SerializableAsset.DataLoadPath"/> when it makes the data
    /// </summary>
    /// <remarks>
    /// The file is read by <see cref="LoadInternal"/>, with the values of the layers above it put in when the asset is one of the game's or a
    /// mod's that the project overrides and its data is kept as JSON the default way. Any thread may load data, and many assets load in
    /// parallel.
    /// </remarks>
    /// <param name="dataPath">The data file, relative to the project's folder or a full path</param>
    /// <param name="settings">Newtonsoft's settings, TT Lab's own when null</param>
    /// <exception cref="JsonSerializationException">The file's JSON doesn't read, the message naming the file</exception>
    public void Load(String dataPath, JsonSerializerSettings? settings = null)
    {
        // Resolved up front and the working directory is left alone, assets load and save in parallel
        var project = ProjectContext.Current!;
        var fullPath = System.IO.Path.Combine(project.ProjectPath, dataPath);
        // A model file the add-on wrote that loading takes and writes again: the Blender that wrote it knows it by what it wrote
        var exported = Tools.Blender.TakenExports.Before(fullPath, Owner);
        try
        {
            if (LayersWithValues(project.Overrides, fullPath) is { } layers)
            {
                ReadLayered(fullPath, project.Overrides, layers, settings);
            }
            else if (Embedded is { } embedded)
            {
                ReadEmbedded(embedded, settings);
            }
            else
            {
                LoadInternal(fullPath, settings);
            }

            ReadSidecars(project, fullPath);
            Tools.Blender.TakenExports.After(fullPath, exported);
            // After what loading wrote itself (materials made in Blender added to the project), the project's watcher doesn't take it for
            // another program's change. An asset read of a chunk's file says nothing of the rest of the file, what its file holds of what
            // another program wrote may have been read before it
            if (Embedded == null)
            {
                AssetFileStamps.Record(fullPath);
            }
        }
        catch (JsonException ex)
        {
            // Newtonsoft only says where in the file, which of thousands of files it was is what finds it, and where in the file a chunk's
            // file's data is its own place
            var what = Embedded is { } embedded ? $"{Assets.Chunks.EmbeddedAssets.PlaceOf(embedded)} in {dataPath}" : dataPath;
            throw new JsonSerializationException($"{what} can't be read: {ex.Message}", ex);
        }
    }

    // The owner when it's kept in its chunk's file, none of the kinds there has a format of its own
    private SerializableAsset? Embedded => Owner is SerializableAsset { IsEmbedded: true } embedded ? embedded : null;

    private void ReadEmbedded(SerializableAsset embedded, JsonSerializerSettings? settings)
    {
        var text = Assets.Chunks.EmbeddedAssets.DataOf(embedded) ?? throw new System.IO.FileNotFoundException($"{embedded.MetadataFile} has no data of {embedded.URI}", embedded.MetadataFile);
        using var jsonReader = new JsonTextReader(new System.IO.StringReader(text));
        JsonSerializer.Create(TwinTypeBinder.ReadSettings(settings)).Populate(jsonReader, this);
        OnRead();
        DisposedValue = false;
    }

    // The JSON of the owner's data file, an embedded owner's in its chunk's file there
    private JToken ReadDocument(string fullPath)
    {
        if (Embedded is not { } embedded)
        {
            return AssetFiles.ReadJson(fullPath);
        }

        var element = AssetFileStamps.PathComparer.Equals(System.IO.Path.GetFullPath(fullPath), System.IO.Path.GetFullPath(embedded.MetadataFile))
            ? Assets.Chunks.EmbeddedAssets.DataOf(embedded)
            : Assets.Chunks.ChunkFiles.Elsewhere(fullPath).Find(Assets.Chunks.EmbeddedAssets.PlaceOf(embedded))?.Data;
        return AssetFiles.ParseToken(element ?? throw new System.IO.FileNotFoundException($"{fullPath} has no data of {embedded.URI}", fullPath));
    }

    // The layers with values of the owner's data, when it's the owner's data file that's read and the data is kept as JSON the default way:
    // the overrides of the game's assets (OverrideStore). Other files (a copy's, a kept one) are read as they are
    private IReadOnlyList<LayerOverride>? LayersWithValues(OverrideStore store, string fullPath)
    {
        if (Owner is not { IsInternal: false } owner || store.DataValuesOf(owner) is not { Count: > 0 } layers || !AssetOverrides.CanOverrideData(GetType()) ||
            !AssetFileStamps.PathComparer.Equals(System.IO.Path.GetFullPath(fullPath), System.IO.Path.GetFullPath(owner.FullDataPath)))
        {
            return null;
        }

        return layers;
    }

    // The owner's sidecars when it's its data file that's read (a data file of its override's too), never a copy's or a kept one: its own next
    // to its data file in its package with its layers' deltas (OverrideStore.EffectiveSidecar). A sidecar that can't be read is told and the
    // data has none of it, its file stays as it is until the data has one of its own. A composed project (the ModManager's) builds and never
    // reads them
    private void ReadSidecars(IProject project, string fullPath)
    {
        if (this is not ISidecarData sidecars || Owner is not SerializableAsset { IsInternal: false } owner || project.IsComposed ||
            !AssetFileStamps.PathComparer.Equals(System.IO.Path.GetFullPath(fullPath), System.IO.Path.GetFullPath(owner.FullDataPath)))
        {
            return;
        }

        foreach (var extension in sidecars.SidecarExtensions)
        {
            try
            {
                if (project.Overrides.EffectiveSidecar(owner, extension, sidecars.SidecarRoot(extension)) is { } sidecar)
                {
                    sidecars.ReadSidecar(extension, sidecar);
                }
            }
            catch (Exception exception) when (exception is JsonException or System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"{owner.Alias}'s {extension} file ({owner.SidecarPath(extension)}) couldn't be read, it's left as it is and not used: {exception.Message}",
                    Log.LogType.Warning);
            }
        }
    }

    // The owner's sidecars next to its own data file in its package when that's the file written, a file only when its text isn't the
    // sidecar's already. The writer's temporary data file of an override (SaveTo) has none: the override keeps their deltas
    private void SaveSidecars(string fullPath)
    {
        if (this is not ISidecarData sidecars || Owner is not SerializableAsset { IsInternal: false } owner ||
            !AssetFileStamps.PathComparer.Equals(System.IO.Path.GetFullPath(fullPath), System.IO.Path.GetFullPath(System.IO.Path.Combine(owner.FullPath, owner.Data))))
        {
            return;
        }

        var folder = System.IO.Path.GetDirectoryName(fullPath)!;
        foreach (var extension in sidecars.SidecarExtensions)
        {
            if (sidecars.WriteSidecar(extension) is not { } sidecar)
            {
                continue;
            }

            var path = System.IO.Path.Combine(folder, $"{owner.Name}{extension}");
            if (System.IO.File.Exists(path) && System.IO.File.ReadAllText(path) == SidecarFiles.ToText(sidecar))
            {
                continue;
            }

            using (WriteGuard.Check(path))
            {
                SidecarFiles.Write(path, sidecar);
            }

            AssetFileStamps.Record(path);
        }
    }

    /// <summary>
    /// Reads the data file's JSON with the layers' values put in before the data is filled with it, so what's done once it's read
    /// (<see cref="OnRead"/>) sees them. A value the data can't take fails it naming its override's file
    /// (<see cref="OverrideValuesException"/>)
    /// </summary>
    internal void ReadLayered(String fullPath, OverrideStore store, IReadOnlyList<LayerOverride> layers, JsonSerializerSettings? settings)
    {
        settings = TwinTypeBinder.ReadSettings(settings);
        try
        {
            Fill(this, store.WithDataValues(ReadDocument(fullPath), Owner, GetType(), layers), settings);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Data of its class filled with the file and one layer more at a time tells whose values it can't take
            if (AnotherOfItsClass() == null)
            {
                throw;
            }

            throw AssetFiles.FaultOf(layers, exception,
                count => Fill(AnotherOfItsClass()!, store.WithDataValues(ReadDocument(fullPath), Owner, GetType(), layers.Take(count).ToList()), settings));
        }

        OnRead();
        DisposedValue = false;
    }

    private static void Fill(AbstractAssetData data, JToken json, JsonSerializerSettings settings)
    {
        using var reader = json.CreateReader();
        JsonSerializer.Create(settings).Populate(reader, data);
    }

    // Data of the same class and owner, none when it can't be made like its asset makes it
    private AbstractAssetData? AnotherOfItsClass()
    {
        try
        {
            return (AbstractAssetData?)Activator.CreateInstance(GetType(), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [Owner], null);
        }
        catch (Exception exception) when (exception is MissingMethodException or AmbiguousMatchException or TargetInvocationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the data from the file at the full path, by default filling the data's <c>[JsonProperty]</c> members with the file's JSON and
    /// then calling <see cref="OnRead"/>. Override it, with <see cref="SaveInternal"/>, for data kept in a format of its own (a file
    /// replaced whole by the layers that change it)
    /// </summary>
    /// <param name="dataPath">The data file's full path</param>
    /// <param name="settings">Newtonsoft's settings, TT Lab's own when null</param>
    protected virtual void LoadInternal(String dataPath, JsonSerializerSettings? settings = null)
    {
        using System.IO.FileStream fs = new(dataPath, System.IO.FileMode.Open, System.IO.FileAccess.Read);
        using System.IO.StreamReader reader = new(fs);
        // Read as it's parsed, OGIs keep hundreds of megabytes of animations in theirs and the whole text took several times that
        using var jsonReader = new JsonTextReader(reader);
        JsonSerializer.Create(TwinTypeBinder.ReadSettings(settings)).Populate(jsonReader, this);
        OnRead();
        DisposedValue = false;
    }

    /// <summary>
    /// What's left to do once the data's JSON is read, loaded from its file (with the layers' values put in) or copied from another asset's:
    /// data in it that reading made has no owner yet (a camera's trigger), values of an older version of the plugin's data to bring up to
    /// date. Nothing by default
    /// </summary>
    protected virtual void OnRead()
    {
    }

    /// <summary>
    /// Fills the data with values kept as JSON the way loading its file does, what's done once they're read included
    /// </summary>
    internal void PopulateFrom(string json)
    {
        JsonConvert.PopulateObject(json, this, TwinTypeBinder.ReadSettings());
        OnRead();
    }

    internal void Save(String dataPath, JsonSerializerSettings? settings = null)
    {
        if (DisposedValue)
        {
            return;
        }
        
        var assetsPath = System.IO.Path.Combine(ProjectContext.Current!.ProjectPath, "assets");
        var fullPath = System.IO.Path.Combine(assetsPath, dataPath);
        using (WriteGuard.Check(fullPath))
        {
            SaveInternal(fullPath, settings);
        }

        AssetFileStamps.Record(fullPath);
        Project.Links.LinkIndex.Written(fullPath);
        SaveSidecars(fullPath);
    }

    /// <summary>
    /// The data's JSON the way its data file would have it, what a chunk's file keeps of an asset it keeps. What doesn't serialize throws here,
    /// before anything of the file changed
    /// </summary>
    internal string ToJsonText() => JsonConvert.SerializeObject(this, Formatting.Indented);

    internal virtual string GetStringified()
    {
        return JsonConvert.SerializeObject(this);
    }

    /// <summary>
    /// What the game's item is made of, which tells whether it's still made of what the disc's was (<see cref="IAsset.RetailFingerprints"/>):
    /// every value data kept as JSON has, its links by their URIs
    /// </summary>
    internal virtual byte[] GetFingerprint()
    {
        return System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this));
    }

    /// <summary>
    /// A copy of data kept as JSON for another asset of the owner's type, made the way loading the data makes it
    /// </summary>
    internal AbstractAssetData CopyFor(IAsset asset)
    {
        var copy = (AbstractAssetData)Activator.CreateInstance(GetType(), asset)!;
        copy.PopulateFrom(JsonConvert.SerializeObject(this));
        return copy;
    }

    internal void SaveTo(String dataPath, JsonSerializerSettings? settings = null)
    {
        using (WriteGuard.Check(dataPath))
        {
            SaveInternal(dataPath, settings);
        }

        AssetFileStamps.Record(dataPath);
        Project.Links.LinkIndex.Written(dataPath);
    }

    /// <summary>
    /// Writes the data into the file at the full path, by default its <c>[JsonProperty]</c> members as indented JSON. Called when the asset
    /// is saved with its data (<see cref="SerializationFlags.SaveData"/>), on the thread saving it
    /// </summary>
    /// <remarks>
    /// Make the whole content before opening the file: content that throws halfway left files empty. The game's and mods' assets are never
    /// written: saving one writes the project's override of it, TT Lab picks the path.
    /// </remarks>
    /// <param name="dataPath">The data file's full path</param>
    /// <param name="settings">Newtonsoft's settings, the defaults when null</param>
    protected virtual void SaveInternal(String dataPath, JsonSerializerSettings? settings = null)
    {
        // Made before the file is opened, data that doesn't serialize left it empty
        var json = JsonConvert.SerializeObject(this, Formatting.Indented, settings);
        using System.IO.FileStream fs = new(dataPath, System.IO.FileMode.Create, System.IO.FileAccess.Write);
        using System.IO.BinaryWriter writer = new(fs);
        writer.Write(json.ToCharArray());
        writer.Flush();
        writer.Close();
    }

    /// <summary>
    /// Lets go of what the data holds, called once by <see cref="Dispose()"/>. The data isn't used again: the asset makes new data for the
    /// next one asking
    /// </summary>
    /// <param name="disposing">Always true, the data has no finalizer</param>
    protected abstract void Dispose(Boolean disposing);

    /// <summary>
    /// The owner's alias, the name editors and the History panel show the data by
    /// </summary>
    public string DocumentName => Owner.Alias;

    /// <summary>
    /// Lets go of the data (<see cref="Dispose(bool)"/>) and marks it <see cref="Disposed"/>, once. TT Lab does it when nothing uses the data
    /// any more: the asset saved without keeping its data, a build's scope done with it, the last editor showing it closed
    /// </summary>
    public void Dispose()
    {
        // DO NOT change this code. Put cleanup code in 'Dispose(bool disposing)' method
        if (DisposedValue) return;

        DisposedValue = true;
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    private protected void SetTwinItem(ITwinItem item)
    {
        twinRef = item;
    }

    private protected bool IsTwinItemValid()
    {
        return twinRef != null;
    }

    private protected T GetTwinItem<T>() where T : ITwinItem
    {
        Debug.Assert(twinRef != null && twinRef.GetType().IsAssignableTo(typeof(T)), $"Twin ref must be set to a valid item that's assignable to {typeof(T).Name}");
        return (T)twinRef;
    }

    /// <summary>
    /// Casts the data to a specific data type
    /// </summary>
    /// <typeparam name="T">Type of desired data</typeparam>
    /// <returns>Asset data of a specific type</returns>
    internal T To<T>() where T : AbstractAssetData
    {
        Debug.Assert(GetType().IsAssignableFrom(typeof(T)), $"Attempted to cast to an illegal type {typeof(T).Name}");
        return (T)this;
    }

    /// <summary>
    /// Reads the data from the game's item it's made of, what unpacking the game's files does for TT Lab's own asset types. The game's files
    /// never make assets of a plugin's types (what TwinTech doesn't read is kept as raw items, <see cref="Assets.Raw.RawItemFormat"/>), so a
    /// plugin's data does nothing here
    /// </summary>
    /// <param name="package">The package the asset is unpacked into</param>
    /// <param name="variant">The chunk's path a chunk's own version of an item is unpacked for, null otherwise</param>
    /// <param name="layoutId">The layout of a layout's instance, null otherwise</param>
    public abstract void Import(LabURI package, String? variant, Int32? layoutId);

    /// <summary>
    /// Makes the game's item of the data with the build's factory: what <see cref="SerializableAsset.Export"/> writes into a global file
    /// (<see cref="SerializableAsset.ExportToFile"/>) and what a chunk's resource puts into its chunk. Called on the build's threads, chunks
    /// build in parallel
    /// </summary>
    /// <param name="factory">The build's factory, which makes items of the version being built and knows the chunk being built</param>
    /// <returns>The item, its ID set by TT Lab afterwards</returns>
    public abstract ITwinItem Export(ITwinItemFactory factory);

    // Puts what a build works out as it writes the data in place of what's stored (a chunk link's object matrix, a trigger's quaternion), which needn't
    // go with the rest: values put together of layers don't. Only of data nobody else reads, the stored values are the project's (the PC package's)
    internal virtual void WorkOutBuiltValues()
    {
    }

    internal virtual ITwinItem? ResolveChunkResources(ITwinItemFactory factory, ITwinSection section, uint id, int? layoutId = null)
    {
        if (section.ContainsItem(id))
        {
            return null;
        }

        // A listing's sections only tell which IDs they have (ChunkLister)
        var item = factory.Resolution.Lister == null ? Export(factory) : new BaseTwinItem();
        section.AddItem(item);
        return item;
    }

    internal void NullifyReference()
    {
        twinRef = null;
    }
}