using System;
using System.Linq;
using TT_Lab.Project.Build;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Factory;

public enum ChunkFile
{
    // The RM2/RMX, the default chunk's only file
    Resources,
    // The SM2/SMX
    Scenery,
}

// Where an item goes in a chunk's files: the file, the IDs of the sections down to the item's section (none for the file's root) and the
// item's ID. The scenery's items 1 to 3 are placeholders the game never reads
public readonly record struct ChunkSlot(ChunkFile File, UInt32[] Sections, UInt32 Item)
{
    public static ChunkSlot SceneryUnused(UInt32 item) => new(ChunkFile.Scenery, [], item);

    public bool Equals(ChunkSlot other) => File == other.File && Item == other.Item && Sections.AsSpan().SequenceEqual(other.Sections);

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

    public override string ToString() => $"{File} item {string.Concat(Sections.Select(section => $"{section:X}/"))}{Item:X}";
}

// What puts items into a chunk's files besides the factories (a plugin's assets, a build step): one writer a slot, which takes the place of
// the factory's placeholder there (an empty item of no type of its own, the scenery's unused items) or is added to the slot's section, never
// in place of TT Lab's own items. What's put while the chunk's resources resolve goes in once they all have, so TT Lab's items are there to be
// told apart whatever the order of the resources; what build steps put once the chunk resolved goes in at once
public static class ChunkSlots
{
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
