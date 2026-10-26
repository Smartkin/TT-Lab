using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GlmSharp;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Plugins;
using TT_Lab.Util;
using Path = TT_Lab.Assets.Instance.Path;

namespace TT_Lab.ViewModels.ResourceTree;

// Where an asset is made: the kind of folder whose Create Asset dialogue offers it, or a chunk's scene
public enum AssetCreationPlace
{
    // Every folder but the project's assets folder
    AnyFolder,
    // The project's own assets folder: packages
    ProjectAssets,
    // A package's levels folder and the folders under it (the game's Levels folder, which only has chunks), folders for chunks only among them
    Levels,
    // The other folders of a package
    Normal,
    // A chunk's folders of its layouts' instances
    ChunkInstances,
    // The default chunk's folders of what only it has
    DefaultOnly,
    // A chunk itself: a resource of it that isn't a layout's instance (a plugin's kind, made without a layout like the chunk's scenery), which
    // only its scene makes. No folder of the tree makes them, a chunk's folder shows none of its resources
    Chunk,
}

// What a creator is given: the new asset, named, numbered and in its package (and layout, for a chunk's instance), which goes into the project
// once the creator succeeds, and the folder it's made in: the one the dialogue was opened on, the chunk's own in its scene
public sealed record AssetCreationContext(IAsset Asset, Folder Folder)
{
    // The chunk whose scene makes it, none in the Create Asset dialogue
    public LevelChunk? Chunk { get; init; }

    // Where the scene puts it, the cursor or in front of the camera while the cursor isn't placed: placing it moves its objects there once
    // it's made. None in the dialogue and for what has no place in the world (the default chunk's tables)
    public vec3? At { get; init; }
}

// A kind of asset made in a place, offered by its name and made through its creator, which can ask for something first (a wave file)
internal sealed class AssetCreationEntry
{
    internal AssetCreationEntry(AssetCreationPlace place, string displayName, Type assetType, Func<AssetCreationContext, AssetCreationStatus>? creator,
        Func<AssetCreationContext, Task<AssetCreationStatus>>? creatorAsync, int? viewportOrder)
    {
        Place = place;
        DisplayName = displayName;
        AssetType = assetType;
        Creator = creator;
        CreatorAsync = creatorAsync;
        ViewportOrder = viewportOrder;
    }

    public AssetCreationPlace Place { get; }

    public string DisplayName { get; }

    public Type AssetType { get; }

    // One of the two
    public Func<AssetCreationContext, AssetCreationStatus>? Creator { get; }

    public Func<AssetCreationContext, Task<AssetCreationStatus>>? CreatorAsync { get; }

    // Its place among what a chunk's scene makes (its menu and the folders of the chunk's resources), lower first, none when the scene doesn't
    public int? ViewportOrder { get; }
}

// What can be made where: the Create Asset dialogue of each kind of folder, and of a chunk's instances and own resources what its scene's menu
// and its kind's folder of the chunk's resources make (the entries with a viewport order). TT Lab's own entries are registered first, a
// plugin's go through Register like them
public static class AssetCreationEntries
{
    private static readonly object RegistrationLock = new();
    // Replaced whole by every registration: the dialogue and the scenes read it while a plugin may be registering
    private static volatile AssetCreationEntry[] _entries = [];

    static AssetCreationEntries()
    {
        ExtensionLedger.AddRegistry(nameof(AssetCreationEntries), key =>
        {
            var (place, assetType) = ((AssetCreationPlace, Type))key;
            Remove(place, assetType);
        });
        using var ttLab = ExtensionLedger.AsTtLab();
        Register(AssetCreationPlace.ProjectAssets, "Package", typeof(Package), creation => AssetDataFactory.CreatePackageData(creation.Asset));
        Register(AssetCreationPlace.AnyFolder, "Folder", typeof(Folder), creation => AssetDataFactory.CreateFolderData(creation.Folder, creation.Asset));
        Register(AssetCreationPlace.Levels, "Chunk", typeof(LevelChunk), creation => AssetDataFactory.CreateChunkData(creation.Folder, creation.Asset));
        Register(AssetCreationPlace.Normal, "Game Object", typeof(GameObject), creation => AssetDataFactory.CreateGameObjectData(creation.Asset));
        Register(AssetCreationPlace.Normal, "Game Model", typeof(OGI), creation => AssetDataFactory.CreateOgiData(creation.Asset));
        Register(AssetCreationPlace.Normal, "Behaviour", typeof(BehaviourGraph), creation => AssetDataFactory.CreateBehaviourData(creation.Asset));
        Register(AssetCreationPlace.Normal, "Sound Effect", typeof(SoundEffect), CreateSoundEffectAsync);
        Register(AssetCreationPlace.Normal, "Skydome", typeof(Skydome), creation => AssetDataFactory.CreateSkydomeData(creation.Asset));
        // The scene's menu has them in their viewport order: object instances, positions, triggers, cameras, AI positions, AI paths and paths.
        // It makes object instances of the chunk's default object, AI paths between two AI positions and paths of four points its own way
        // (ViewportViewModel.CreateResource)
        Register(AssetCreationPlace.ChunkInstances, "AI Path", typeof(AiPath), creation => AssetDataFactory.CreateAiPathData(creation.Asset), viewportOrder: 60);
        Register(AssetCreationPlace.ChunkInstances, "AI Position", typeof(AiPosition), creation => AssetDataFactory.CreateAiPositionData(creation.Asset), viewportOrder: 50);
        Register(AssetCreationPlace.ChunkInstances, "Camera", typeof(Camera), creation => AssetDataFactory.CreateCameraData(creation.Asset), viewportOrder: 40);
        Register(AssetCreationPlace.ChunkInstances, "Object Instance", typeof(ObjectInstance), creation => AssetDataFactory.CreateObjectInstanceData(creation.Asset), viewportOrder: 10);
        Register(AssetCreationPlace.ChunkInstances, "Path", typeof(Path), creation => AssetDataFactory.CreatePathData(creation.Asset), viewportOrder: 70);
        Register(AssetCreationPlace.ChunkInstances, "Position", typeof(Position), creation => AssetDataFactory.CreatePositionData(creation.Asset), viewportOrder: 20);
        Register(AssetCreationPlace.ChunkInstances, "Trigger", typeof(Trigger), creation => AssetDataFactory.CreateTriggerData(creation.Asset), viewportOrder: 30);
        Register(AssetCreationPlace.DefaultOnly, "Collision Surface", typeof(CollisionSurface), creation => AssetDataFactory.CreateCollisionSurfaceData(creation.Asset), viewportOrder: 90);
        Register(AssetCreationPlace.DefaultOnly, "Instance Template", typeof(InstanceTemplate), creation => AssetDataFactory.CreateInstanceTemplateData(creation.Asset), viewportOrder: 80);
    }

    // The place's entry of the asset type, which the Create Asset dialogue of the place's folders makes with the creator. With a viewport order
    // a chunk's scene makes it too, with the same creator: a chunk's instances in a layout (ChunkInstances and DefaultOnly) and the chunk's own
    // resources without one (Chunk, which no folder makes, so they need the order). The folder of their kind of the chunk's resources offers
    // every one, the scene's menu those with a place in the world, at the cursor (not the default chunk's tables, DefaultOnly). Registered
    // again for the place, the last one is the entry, where the first one was in the place's list
    public static void Register(AssetCreationPlace place, string displayName, Type assetType, Func<AssetCreationContext, AssetCreationStatus> creator,
        int? viewportOrder = null)
    {
        ArgumentNullException.ThrowIfNull(creator);
        Register(new AssetCreationEntry(place, displayName, assetType, creator, null, viewportOrder));
    }

    // A creator awaiting something first (a file the user picks): only the dialogue makes the asset, never a chunk's scene
    public static void Register(AssetCreationPlace place, string displayName, Type assetType, Func<AssetCreationContext, Task<AssetCreationStatus>> creator)
    {
        ArgumentNullException.ThrowIfNull(creator);
        Register(new AssetCreationEntry(place, displayName, assetType, null, creator, null));
    }

    internal static void Register(AssetCreationEntry entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.DisplayName, "displayName");
        ArgumentNullException.ThrowIfNull(entry.AssetType, "assetType");
        // The dialogue shows one made without arguments
        if (!typeof(IAsset).IsAssignableFrom(entry.AssetType) || entry.AssetType.IsAbstract || entry.AssetType.GetConstructor(Type.EmptyTypes) == null)
        {
            throw new ArgumentException($"{entry.AssetType.Name} isn't an asset class made without arguments", "assetType");
        }

        if (entry.Place == AssetCreationPlace.Chunk && (entry.ViewportOrder == null || entry.Creator == null))
        {
            throw new ArgumentException($"Only a chunk's scene makes a chunk's own resources, give the {entry.AssetType.Name} a viewport order and a creator it doesn't await",
                "viewportOrder");
        }

        if (entry.ViewportOrder != null && !IsMadeByTheScene(entry))
        {
            throw new ArgumentException($"A chunk's scene makes its layouts' instances and its own resources (Chunk), a {entry.AssetType.Name} of {entry.Place} is neither",
                "viewportOrder");
        }

        // A plugin's entry (its type's or its creator's) is its own: it can't take the place of one TT Lab or another plugin has
        var owner = ExtensionLedger.OwnerOf(entry.AssetType, entry.Creator, entry.CreatorAsync);
        if (!ExtensionLedger.Claim(nameof(AssetCreationEntries), (entry.Place, entry.AssetType), owner, $"{entry.DisplayName} ({entry.Place})"))
        {
            return;
        }

        lock (RegistrationLock)
        {
            var entries = _entries.ToList();
            var index = entries.FindIndex(registered => registered.Place == entry.Place && registered.AssetType == entry.AssetType);
            if (index >= 0)
            {
                entries[index] = entry;
            }
            else
            {
                entries.Add(entry);
            }

            _entries = entries.ToArray();
        }
    }

    // Tests take what they registered out again
    internal static bool Remove(AssetCreationPlace place, Type assetType)
    {
        ExtensionLedger.Release(nameof(AssetCreationEntries), (place, assetType));
        lock (RegistrationLock)
        {
            var entries = _entries.Where(entry => entry.Place != place || entry.AssetType != assetType).ToArray();
            var removed = entries.Length != _entries.Length;
            _entries = entries;
            return removed;
        }
    }

    // The place's entries in their order
    internal static IReadOnlyList<AssetCreationEntry> In(AssetCreationPlace place) => _entries.Where(entry => entry.Place == place).ToList();

    // What the folder's Create Asset dialogue offers, in its order
    internal static IReadOnlyList<AssetCreationEntry> For(Folder folder) => PlacesOf(folder).SelectMany(In).ToList();

    // Where the folder makes assets: the project's assets folder packages, every other folder folders and what its kind of folder holds
    internal static IReadOnlyList<AssetCreationPlace> PlacesOf(Folder folder)
    {
        // The packages are the project's assets folder's, a package's own assets folder is a folder like the others
        if (folder.Alias == "assets" && folder.Parent == LabURI.Empty)
        {
            return [AssetCreationPlace.ProjectAssets];
        }

        return KindOf(folder) is { } kind ? [AssetCreationPlace.AnyFolder, kind] : [AssetCreationPlace.AnyFolder];
    }

    // What a chunk's scene and the folders of its resources make, in the scene's order
    internal static IReadOnlyList<AssetCreationEntry> ViewportEntries =>
        _entries.Where(entry => entry.ViewportOrder != null).OrderBy(entry => entry.ViewportOrder!.Value).ToList();

    // What the scene's menu offers of them, in its order: the default chunk's tables (DefaultOnly) have no place in the world, only the
    // folders of the chunk's resources make them
    internal static IReadOnlyList<AssetCreationEntry> SceneMenuEntries => ViewportEntries.Where(entry => entry.Place != AssetCreationPlace.DefaultOnly).ToList();

    // The entry a chunk's scene makes the type with, none when it doesn't make it
    internal static AssetCreationEntry? ViewportEntryOf(Type assetType) => ViewportEntries.FirstOrDefault(entry => entry.AssetType == assetType);

    // The scene makes a layout's instance in a layout and a chunk's own resource without one
    private static bool IsMadeByTheScene(AssetCreationEntry entry) => entry.Place switch
    {
        AssetCreationPlace.ChunkInstances or AssetCreationPlace.DefaultOnly => typeof(SerializableInstance).IsAssignableFrom(entry.AssetType),
        AssetCreationPlace.Chunk => true,
        _ => false,
    };

    private static AssetCreationPlace? KindOf(Folder folder)
    {
        var mark = folder.Mark;
        if (mark.HasFlag(FolderMark.ChunksOnly))
        {
            return CanHoldChunks(folder) ? AssetCreationPlace.Levels : null;
        }

        if (mark.HasFlag(FolderMark.InChunk))
        {
            return mark.HasFlag(FolderMark.DefaultOnly) ? AssetCreationPlace.DefaultOnly : AssetCreationPlace.ChunkInstances;
        }

        if (mark.HasFlag(FolderMark.Normal))
        {
            return CanHoldChunks(folder) ? AssetCreationPlace.Levels : AssetCreationPlace.Normal;
        }

        return null;
    }

    // The levels folder and the folders under it are the game's Levels folder, which only has chunks
    private static bool CanHoldChunks(Folder folder) => folder.GetPathInLevels() != null;

    // A sound effect is a wave file the user picks
    private static async Task<AssetCreationStatus> CreateSoundEffectAsync(AssetCreationContext creation)
    {
        var file = await UiUtils.GetFileFromDialogueAsync("Choose a wave file...", "Sound files", ["*.wav"]);
        if (string.IsNullOrEmpty(file))
        {
            Log.WriteLine("No sound file provided.");
            return AssetCreationStatus.Failed;
        }

        return AssetDataFactory.CreateSoundEffectData(creation.Asset, file);
    }
}
