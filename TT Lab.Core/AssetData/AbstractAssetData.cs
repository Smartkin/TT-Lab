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
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.AssetData;

[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
public abstract class AbstractAssetData(IAsset owner) : IDocumentModel
{
    private protected Boolean DisposedValue;
    private protected IAsset Owner = owner;

    internal void SetOwner(IAsset owner)
    {
        Owner = owner;
    }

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
            else
            {
                LoadInternal(fullPath, settings);
            }

            ReadSidecars(project, fullPath);
            Tools.Blender.TakenExports.After(fullPath, exported);
            // After what loading wrote itself (materials made in Blender added to the project), the project's watcher doesn't take it for
            // another program's change
            AssetFileStamps.Record(fullPath);
        }
        catch (JsonException ex)
        {
            // Newtonsoft only says where in the file, which of thousands of files it was is what finds it
            throw new JsonSerializationException($"{dataPath} can't be read: {ex.Message}", ex);
        }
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
            Fill(this, store.WithDataValues(AssetFiles.ReadJson(fullPath), Owner, GetType(), layers), settings);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Data of its class filled with the file and one layer more at a time tells whose values it can't take
            if (AnotherOfItsClass() == null)
            {
                throw;
            }

            throw AssetFiles.FaultOf(layers, exception,
                count => Fill(AnotherOfItsClass()!, store.WithDataValues(AssetFiles.ReadJson(fullPath), Owner, GetType(), layers.Take(count).ToList()), settings));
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
    /// What's left to do once the data's JSON is read, loaded from its file or copied from another asset's: data in it that reading made
    /// has no owner yet (a camera's trigger)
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

    protected abstract void Dispose(Boolean disposing);

    public string DocumentName => Owner.Alias;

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

    public abstract void Import(LabURI package, String? variant, Int32? layoutId);

    public abstract ITwinItem Export(ITwinItemFactory factory);

    internal virtual ITwinItem? ResolveChunkResources(ITwinItemFactory factory, ITwinSection section, uint id, int? layoutId = null)
    {
        if (section.ContainsItem(id))
        {
            return null;
        }

        var item = Export(factory);
        section.AddItem(item);
        return item;
    }

    internal void NullifyReference()
    {
        twinRef = null;
    }
}