using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Project.Links;

namespace TT_Lab.Assets.Chunks;

/// <summary>
/// The assets kept in a chunk's file instead of files of their own (<see cref="SerializableAsset.IsEmbedded"/>): what a save, a read or a
/// delete of one does. An asset of the chunk's package is an element of the chunk's JSON file, what a layer added to a chunk of a read-only
/// package is an element of that layer's override of the chunk
/// </summary>
internal static class EmbeddedAssets
{
    private static IProject Project => ProjectContext.Current ?? throw new InvalidOperationException("An asset of a chunk's file is read and written within a project");

    /// <summary>
    /// What the asset is found by in its chunk's file, its URI's part after the chunk's folder
    /// </summary>
    public static string PlaceOf(IAsset asset)
    {
        var uri = asset.URI.ToString();
        var at = uri.LastIndexOf($"/{asset.Type.Name}/", StringComparison.Ordinal);
        return at < 0 ? ChunkElements.PlaceOf(asset.Type.Name, asset.LayoutID, asset.Name) : uri[(at + 1)..];
    }

    private static ChunkJsonFile FileOf(SerializableAsset asset) => Project.ChunkFiles.At(asset.MetadataFile);

    private static bool IsAddition(SerializableAsset asset) => asset.Extends != null;

    /// <summary>
    /// Whether the asset's file has it
    /// </summary>
    public static bool Has(SerializableAsset asset)
    {
        return IsAddition(asset) ? Project.Overrides.AddedOf(asset.URI) != null : FileOf(asset).Find(PlaceOf(asset)) != null;
    }

    /// <summary>
    /// The JSON of the asset's data as its file has it, without its layers' values: none without any
    /// </summary>
    public static string? DataOf(SerializableAsset asset)
    {
        return IsAddition(asset) ? Project.Overrides.AddedOf(asset.URI)?.Element.Data?.ToString(Formatting.Indented) : FileOf(asset).Find(PlaceOf(asset))?.Data;
    }

    /// <summary>
    /// The asset's metadata as its file has it, as JSON its own file would have
    /// </summary>
    public static string MetadataOf(SerializableAsset asset)
    {
        return MetadataIn(asset, FileOf(asset).Path);
    }

    /// <summary>
    /// The metadata of the asset's element in a file of the same place elsewhere (a fresh unpack of the game's packages), none when it hasn't it
    /// </summary>
    public static string? MetadataIn(SerializableAsset asset, ChunkJsonFile file)
    {
        var element = file.Find(PlaceOf(asset));
        return element == null ? null : Metadata(element, asset.Type, asset.URI, asset.Package, asset.Chunk).ToString(Formatting.None);
    }

    private static string MetadataIn(SerializableAsset asset, string path)
    {
        if (IsAddition(asset))
        {
            var added = Project.Overrides.AddedOf(asset.URI) ?? throw new System.IO.FileNotFoundException($"{asset.URI} isn't in {path}", path);
            return Metadata(added.Element with { Chunk = asset.Chunk });
        }

        return MetadataIn(asset, Project.ChunkFiles.At(path)) ?? throw new System.IO.FileNotFoundException($"{asset.URI} isn't in {path}", path);
    }

    /// <summary>
    /// What an element's asset's file would have: everything of the asset that isn't the element's is its chunk's, or the same for every
    /// asset of its kind
    /// </summary>
    public static JObject Metadata(ChunkElement element, Type type, LabURI uri, LabURI package, string chunkPath)
    {
        var parameters = element.Parameters == null ? null : AssetFiles.ParseObject(element.Parameters);
        return Metadata(type, element.Name, element.Id, element.Alias, chunkPath, element.MovedToLayout ?? element.Layout, parameters, uri, package, null, element.Variation, element.Data);
    }

    /// <summary>
    /// What the file of an asset a layer added to a chunk would have, of the chunk's path its element is given
    /// </summary>
    public static string Metadata(AddedElement element)
    {
        var type = ChunkElements.TypeOf(element.Kind)!;
        return Metadata(type, element.Name, element.Id, element.Alias, element.Chunk!, element.MovedToLayout ?? element.Layout, element.Parameters as JObject, element.Uri, element.Package,
            element.Extends, element.Variation, element.Data?.ToString(Formatting.None)).ToString(Formatting.None);
    }

    private static JObject Metadata(Type type, string name, UInt32 id, string? alias, string chunkPath, int? layout, JObject? parameters, LabURI uri, LabURI package, LabURI? extends,
        string? variation, string? data)
    {
        var assetName = string.IsNullOrEmpty(variation) ? name : $"{name}_{variation}";
        var metadata = new JObject
        {
            ["Type"] = TypeKeys.KeyOf(type),
            ["InvariantName"] = name,
            ["Raw"] = true,
            ["AdditionalPath"] = null,
            ["ID"] = id,
            ["Alias"] = alias ?? (string.IsNullOrEmpty(variation) ? name : assetName),
            ["Chunk"] = chunkPath,
            ["LayoutID"] = layout,
            ["SkipExport"] = false,
            ["Parameters"] = parameters ?? new JObject(),
            ["URI"] = Link(uri),
            ["Package"] = Link(package),
            ["References"] = new JArray(ReferencesIn(data).Select(reference => (object)Link(reference))),
            ["Variation"] = variation ?? string.Empty
        };
        if (extends != null)
        {
            metadata["Extends"] = Link(extends);
        }

        return metadata;
    }

    private static JObject Link(string uri) => new() { ["_uri"] = uri };

    /// <summary>
    /// What an element's data links to, what the asset's references are worked out of: they aren't stored
    /// </summary>
    public static IEnumerable<string> ReferencesIn(string? data)
    {
        if (data == null)
        {
            return [];
        }

        var empty = LabURI.Empty.ToString();
        return AssetLinks.UrisIn(data).Where(uri => uri != empty).Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// Writes the asset's element, with the data given (the data's JSON, an element's indentation added here), the data its file has without
    /// any. Written at once or with the batch on the flow
    /// </summary>
    public static void Save(SerializableAsset asset, string? data)
    {
        if (IsAddition(asset))
        {
            OverrideWriter.SaveAddition(asset, data);
            return;
        }

        var file = FileOf(asset);
        WriteGuard.CheckReadOnly(file.Path);
        // A chunk's first write has its metadata: a chunk of the project saved after what it has. Without a chunk it's a late save of what a
        // deleted chunk had, or of a chunk being made in a batch that writes it: the file gets no element without its metadata
        if (!file.HasHead() && asset.OwnerChunk is { } chunk)
        {
            chunk.Serialize();
        }

        var place = PlaceOf(asset);
        if (file.Put(place, existing => ElementOf(asset, place, existing, data)))
        {
            LegacyWrites.RecordSave(asset);
        }
    }

    /// <summary>
    /// Makes the copy of an asset an element of the file of its chunk's copy, which isn't in the project yet
    /// </summary>
    /// <param name="copy">The copy</param>
    /// <param name="file">The file of its chunk's copy</param>
    /// <param name="data">Its data's JSON</param>
    /// <param name="isFileText">Whether that's the text a chunk's file has, else it's moved to where it goes</param>
    public static void Copy(SerializableAsset copy, ChunkJsonFile file, string? data, bool isFileText)
    {
        var place = PlaceOf(copy);
        var layout = ChunkElements.LayoutOf(place);
        file.Put(place, _ => ElementOf(copy, place, null, null) with
        {
            IsTakenOut = false,
            Data = data == null || isFileText ? data : ChunkElements.Indented(data, ChunkDocument.ValueIndentOf(layout))
        });
    }

    /// <summary>
    /// Writes the data the asset's file has with what's edited of its text (<see cref="DataOf"/>), the rest of its element as it was
    /// </summary>
    public static void SaveDataText(SerializableAsset asset, string text)
    {
        if (IsAddition(asset))
        {
            OverrideWriter.SaveAddition(asset, text);
            return;
        }

        var file = FileOf(asset);
        WriteGuard.CheckReadOnly(file.Path);
        var place = PlaceOf(asset);
        file.Put(place, existing => ElementOf(asset, place, existing, null) with { Data = text });
    }

    private static ChunkElement ElementOf(SerializableAsset asset, string place, ChunkElement? existing, string? data)
    {
        var layout = ChunkElements.LayoutOf(place);
        return new ChunkElement
        {
            Kind = asset.Type.Name,
            Layout = layout,
            Name = asset.InvariantName,
            Id = asset.ID,
            Variation = string.IsNullOrEmpty(asset.Variation) ? null : asset.Variation,
            Alias = asset.Alias == asset.InvariantName ? null : asset.Alias,
            MovedToLayout = asset.LayoutID == layout ? null : asset.LayoutID,
            Parameters = ParametersOf(asset, ChunkDocument.ValueIndentOf(layout)),
            IsTakenOut = existing?.IsTakenOut ?? !IsListed(asset),
            Data = data == null ? existing?.Data : ChunkElements.Indented(data, ChunkDocument.ValueIndentOf(layout))
        };
    }

    // None of a camera without subtypes, whose keys a new one has anyway
    private static string? ParametersOf(SerializableAsset asset, int indentation)
    {
        return asset.Parameters.Values.All(value => value == null) ? null : ChunkElements.Indented(JsonConvert.SerializeObject(asset.Parameters, Formatting.Indented), indentation);
    }

    private static bool IsListed(SerializableAsset asset) => asset.OwnerChunk?.ChunkResources.Contains(asset.URI) != false;

    /// <summary>
    /// What another program wrote of the project's chunks' files (the project's watcher): what TT Lab wrote itself left alone, the assets of
    /// elements that are new read into the project and the ones of elements that went taken out of it, a chunk's list the file's, but for
    /// what an open editor shows, which the editors let go of as they read the file again. The editors read what's in the file themselves,
    /// asking about their unsaved changes first
    /// </summary>
    public static void FollowFiles(IProject project, IEnumerable<string> paths)
    {
        var changed = paths.Where(project.ChunkFiles.Knows).Where(path => !AssetFileStamps.IsAsRecorded(path)).ToList();
        if (changed.Count == 0)
        {
            return;
        }

        // Not the files TT Lab recorded any more: those put back with their time (a backup) are another change
        changed.ForEach(AssetFileStamps.Forget);
        var assets = project.AssetManager;
        var chunks = assets.GetAllAssetsOf<LevelChunk>().Where(chunk => chunk.KeepsElements).ToLookup(chunk => AssetFileStamps.Normalize(chunk.MetadataFile), AssetFileStamps.PathComparer);
        foreach (var path in changed)
        {
            project.ChunkFiles.At(path).Forget();
            if (chunks[AssetFileStamps.Normalize(path)].FirstOrDefault() is not { } chunk)
            {
                continue;
            }

            try
            {
                Follow(project, chunk, path);
            }
            catch (Exception exception) when (exception is System.IO.InvalidDataException or JsonException or System.IO.IOException or ProjectException)
            {
                Log.WriteLine($"{path} changed outside TT Lab but couldn't be read, TT Lab keeps what it has: {exception.Message}", Log.LogType.Warning);
            }
        }
    }

    private static void Follow(IProject project, LevelChunk chunk, string path)
    {
        var assets = project.AssetManager;
        var read = AssetFiles.ReadFile(path, project.Overrides, isOtherProgramsWrite: true).Skip(1).ToList();
        var uris = read.Select(asset => asset.URI).ToHashSet();
        LinkIndex.AssetsChanged(uris);
        foreach (var asset in read.Where(asset => !assets.DoesAssetExist(asset.URI)))
        {
            assets.AddAsset(asset);
            asset.PostDeserialize();
        }

        foreach (var gone in assets.GetAssets().OfType<SerializableAsset>().Where(asset => asset.IsEmbedded && asset.Extends == null && !asset.IsUnsaved && chunk.Owns(asset) && !uris.Contains(asset.URI)).ToList())
        {
            if (Hosting.EditorHost.Current?.IsShown(gone.URI) != true)
            {
                assets.RemoveAsset(gone);
            }
        }

        // What builds and saves go by: its list is the file's, what's taken out of the project isn't on it, what came into it is. A chunk an
        // editor shows takes it as the editor reads the file again
        if (Hosting.EditorHost.Current?.IsShown(chunk.URI) != true)
        {
            chunk.ReadSaved();
        }
    }

    /// <summary>
    /// Takes the asset out of its file: whether the file had it
    /// </summary>
    public static bool Remove(SerializableAsset asset)
    {
        if (IsAddition(asset))
        {
            return OverrideWriter.RemoveAddition(asset);
        }

        var file = FileOf(asset);
        WriteGuard.CheckReadOnly(file.Path);
        if (!file.Remove(PlaceOf(asset)))
        {
            return false;
        }

        LegacyWrites.RecordSave(asset);
        return true;
    }
}
