using System;
using System.Linq;
using TT_Lab.Project.Build;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// A file of a chunk the build writes
/// </summary>
public enum ChunkFile
{
    /// <summary>
    /// The resource file, the RM2 or RMX: a default chunk's only file
    /// </summary>
    Resources,
    /// <summary>
    /// The scenery file, the SM2 or SMX, which a default chunk hasn't
    /// </summary>
    Scenery,
}

/// <summary>
/// Where an item goes in a chunk's files: the file, the IDs of the sections down to the item's section (none for the file's root) and the
/// item's ID. The scenery's items 1 to 3 are placeholders the game never reads (<see cref="SceneryUnused"/>), the places a plugin's items
/// can go without the game minding
/// </summary>
/// <param name="File">The file</param>
/// <param name="Sections">The IDs of the sections from the file's root down to the item's section, empty for the root itself</param>
/// <param name="Item">The item's ID in its section</param>
public readonly record struct ChunkSlot(ChunkFile File, UInt32[] Sections, UInt32 Item)
{
    /// <summary>
    /// The scenery file's item of the ID at its root: <c>Constants.SCENERY_UNUSED_1_ITEM</c> to <c>SCENERY_UNUSED_3_ITEM</c> are placeholders
    /// the game never reads
    /// </summary>
    public static ChunkSlot SceneryUnused(UInt32 item) => new(ChunkFile.Scenery, [], item);

    /// <summary>
    /// Whether it's the same place: the file, the sections' IDs in their order and the item's ID
    /// </summary>
    public bool Equals(ChunkSlot other) => File == other.File && Item == other.Item && Sections.AsSpan().SequenceEqual(other.Sections);

    /// <summary>
    /// A hash of the file, the item's ID and the sections' IDs
    /// </summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(File);
        hash.Add(Item);
        foreach (var section in Sections)
        {
            hash.Add(section);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// The slot as messages name it, <c>Scenery item 3</c>, sections and item in hex
    /// </summary>
    public override string ToString() => $"{File} item {string.Concat(Sections.Select(section => $"{section:X}/"))}{Item:X}";
}

/// <summary>
/// What puts items into a chunk's files besides the factories (a plugin's assets, a build step): one writer a slot, which takes the place of
/// the factory's placeholder there (an empty item of no type of its own, the scenery's unused items) or is added to the slot's section, never
/// in place of TT Lab's own items
/// </summary>
/// <remarks>
/// What's put while the chunk's resources resolve (from an asset's <see cref="SerializableAsset.ResolveChunkResources"/>) goes in once
/// they all have, so TT Lab's items are there to be told apart whatever the order of the resources; what a build step puts from its
/// <see cref="Project.Build.BuildStep.ChunkResolved"/> goes in at once.
/// </remarks>
public static class ChunkSlots
{
    /// <summary>
    /// Puts the item into the slot of the chunk being built, its ID set to the slot's. Safe to call from the chunk's worker thread, every
    /// chunk has a <see cref="ChunkBuild"/> of its own
    /// </summary>
    /// <example>
    /// A plugin's notes, every note of a chunk in its scenery's unused item 3: a chunk can have several, so its first note puts them all
    /// (a slot has one writer, a second <c>Put</c> of the slot fails the build):
    /// <code>
    /// public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
    /// {
    ///     if (factory.Chunk is not { Scenery: not null } chunk)
    ///     {
    ///         return;
    ///     }
    ///
    ///     var assets = AssetManager.Get();
    ///     var notes = chunk.Chunk.ChunkResources.Where(assets.DoesAssetExist).Select(assets.GetAsset).OfType&lt;Note&gt;().ToList();
    ///     if (notes[0] == this)
    ///     {
    ///         // Encode: the notes' texts as the plugin's bytes
    ///         ChunkSlots.Put(chunk, this, ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM), new BaseTwinItem(Encode(notes)));
    ///     }
    /// }
    /// </code>
    /// </example>
    /// <param name="chunk">The chunk being built, the factory's <see cref="ITwinItemFactory.Chunk"/></param>
    /// <param name="owner">The asset putting the item, named in the build's errors</param>
    /// <param name="slot">Where it goes</param>
    /// <param name="item">The item, an item of TwinTech or bytes of the plugin's own (<c>new BaseTwinItem(bytes)</c>)</param>
    /// <exception cref="Exception">The slot has a writer already (both named), it's a scenery slot of a default chunk, its sections aren't in
    /// the file, or it holds one of TT Lab's own items: the build fails, naming the owner and the chunk</exception>
    public static void Put(ChunkBuild chunk, IAsset owner, ChunkSlot slot, ITwinItem item)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(slot.Sections);
        if (slot.File == ChunkFile.Scenery && chunk.Scenery == null)
        {
            throw Refused(chunk, owner, $"the default chunk has no scenery file for {slot}");
        }

        lock (chunk.Writers)
        {
            if (chunk.Writers.TryGetValue(slot, out var writer))
            {
                throw Refused(chunk, owner, $"{writer.Name} puts {slot} already, a slot has one writer");
            }

            chunk.Writers[slot] = owner;
            if (chunk.Resolving)
            {
                chunk.Pending.Add((slot, owner, item));
                return;
            }

            Place(chunk, owner, slot, item);
        }
    }

    // Puts in what was put while the chunk's resources resolved, once they all have
    internal static void Apply(ChunkBuild chunk)
    {
        lock (chunk.Writers)
        {
            chunk.Resolving = false;
            foreach (var (slot, owner, item) in chunk.Pending)
            {
                Place(chunk, owner, slot, item);
            }

            chunk.Pending.Clear();
        }
    }

    private static void Place(ChunkBuild chunk, IAsset owner, ChunkSlot slot, ITwinItem item)
    {
        var root = (slot.File == ChunkFile.Scenery ? chunk.Scenery : chunk.Resources)!;
        var section = root;
        foreach (var id in slot.Sections)
        {
            section = section.GetItem<ITwinItem>(id) as ITwinSection ?? throw Refused(chunk, owner, $"{slot} goes into section {id:X}, which its file hasn't");
        }

        if (section is not BaseTwinSection items)
        {
            throw Refused(chunk, owner, $"{slot} goes into a section items can't be put into");
        }

        var placeholder = items.GetItem<ITwinItem>(slot.Item);
        if (placeholder != null && (placeholder.GetType() != typeof(BaseTwinItem) || placeholder.GetLength() != 0))
        {
            throw Refused(chunk, owner, $"{slot} is TT Lab's own {placeholder.GetType().Name}");
        }

        item.SetID(slot.Item);
        item.SetRoot(root);
        item.SetParent(section);
        var place = placeholder == null ? -1 : PlaceOf(items, slot.Item);
        items.RemoveItem<ITwinItem>(slot.Item);
        items.AddItem(item);
        if (place >= 0)
        {
            items.ChangeItemPosition(slot.Item, place);
        }
    }

    private static int PlaceOf(BaseTwinSection section, UInt32 id)
    {
        for (var i = 0; i < section.GetItemsAmount(); i++)
        {
            if (section.GetItem(i).GetID() == id)
            {
                return i;
            }
        }

        return -1;
    }

    private static BuildException Refused(ChunkBuild chunk, IAsset owner, string why) => new($"{owner.Name} of {chunk.Chunk.Alias}", new InvalidOperationException(why));
}
