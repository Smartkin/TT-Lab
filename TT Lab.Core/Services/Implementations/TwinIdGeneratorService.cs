using System;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.Services.Implementations;

internal class TwinIdGeneratorService<T> : ITwinIdGeneratorService where T : IAsset
{
    public virtual UInt32 GenerateTwinId()
    {
        var currentlyRegistered = AssetManager.Get().GetAllAssetsOf<T>();
        var id = 1U;
        while (currentlyRegistered.Any(a => a.ID == id))
        {
            id++;
        }
        return id;
    }
}

// The lowest ID free among a kind's elements of a layout of one version's chunk: the PS2 and Xbox chunks of a path are numbered
// apart, an ID past the other version's elements left a gap in this one's (the default chunk's surfaces are found by their ID). The
// chunk's package is its home package, what the project added to one of the game's chunks is numbered with the game's, and what the
// project took out of it keeps its ID (it's still an asset of the chunk's path)
internal class TwinIdGeneratorServiceInstance(Type type, Enums.Layouts layout, string chunk, LabURI package) : ITwinIdGeneratorService
{
    public UInt32 GenerateTwinId()
    {
        var taken = AssetManager.Get().GetAllAssetsOf(type).OfType<SerializableInstance>()
            .Where(a => a.LayoutID == (int)layout && a.Chunk == chunk && a.HomePackage() == package)
            .Select(a => a.ID).ToHashSet();
        var id = 0U;
        while (taken.Contains(id))
        {
            id++;
        }
        
        return id;
    }
}

internal class TwinIdGeneratorServiceFolder : TwinIdGeneratorService<Folder>
{
    public override UInt32 GenerateTwinId()
    {
        return (UInt32)Guid.NewGuid().GetHashCode();
    }
}

internal class TwinIdGeneratorServiceBehaviour : TwinIdGeneratorService<BehaviourGraph>
{
    public override UInt32 GenerateTwinId()
    {
        var currentlyRegistered = AssetManager.Get().GetAllAssetsOf<BehaviourGraph>();
        var id = 1U;
        while (currentlyRegistered.Any(a => a.ID == id))
        {
            id += 2;
        }
        
        return id;
    }
}