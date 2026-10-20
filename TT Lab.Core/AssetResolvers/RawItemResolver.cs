using System;
using System.Collections.Generic;
using System.IO;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Raw;
using TT_Lab.Project;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.AssetResolvers;

// The items of a chunk's file TwinTech doesn't read, whatever section they're in: a plain BaseTwinItem or BaseTwinSection (what a section
// makes of an ID it doesn't map), each a RawItem of its slot with its bytes (TwinTech's Write of it), listed in its chunk's resources after the
// rest. Empty ones aren't kept: an item of no bytes or a section holding nothing, what TT Lab's builds write there anyway
public sealed class RawItemResolver(ChunkFile file)
{
    private readonly List<RawItem> _items = [];

    public IReadOnlyList<RawItem> Items => _items;

    public void CreateAssetsFromChunk(ITwinSection chunk, Package package, string chunkPath)
    {
        var platform = RetailPackages.Platform(package.URI) ?? GamePlatform.PS2;
        var slots = new HashSet<ChunkSlot>();
        Walk(chunk, [], slots, package.URI, chunkPath, platform);
    }

    // The raw items into the project and the end of the chunk's resources
    public void FinalizeResolve(LevelChunk chunk)
    {
        var assetManager = AssetManager.Get();
        foreach (var item in _items)
        {
            item.RegenerateLinks();
            assetManager.AddAsset(item);
            chunk.ChunkResources.Add(item.URI);
        }
    }

    private void Walk(ITwinSection section, List<UInt32> sections, HashSet<ChunkSlot> slots, LabURI package, string chunkPath, GamePlatform platform)
    {
        for (var i = 0; i < section.GetItemsAmount(); i++)
        {
            var item = section.GetItem(i);
            var type = item.GetType();
            if (type == typeof(BaseTwinItem) || type == typeof(BaseTwinSection))
            {
                var bytes = BytesOf(item);
                if (IsEmpty(item, bytes))
                {
                    continue;
                }

                var slot = new ChunkSlot(file, sections.ToArray(), item.GetID());
                // A section of two items of an ID (the game reads the first), the second has no slot of its own
                if (!slots.Add(slot))
                {
                    Log.WriteLine($"{chunkPath} has {slot} twice, its second one isn't kept", Log.LogType.Warning);
                    continue;
                }

                var rawItem = new RawItem(package, chunkPath, slot, platform, bytes);
                rawItem.RegenerateLinks();
                _items.Add(rawItem);
                continue;
            }

            if (item is ITwinSection child)
            {
                sections.Add(item.GetID());
                Walk(child, sections, slots, package, chunkPath, platform);
                sections.RemoveAt(sections.Count - 1);
            }
        }
    }

    private static Byte[] BytesOf(ITwinItem item)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        writer.Flush();
        return stream.ToArray();
    }

    // A section's header without items or what follows them is nothing of the game's either
    private const int SectionHeaderLength = 12;

    private static bool IsEmpty(ITwinItem item, Byte[] bytes)
    {
        return bytes.Length == 0 || item is BaseTwinSection section && section.GetItemsAmount() == 0 && bytes.Length <= SectionHeaderLength;
    }
}
