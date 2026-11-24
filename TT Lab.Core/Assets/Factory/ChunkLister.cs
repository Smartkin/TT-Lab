using System;
using System.Collections.Generic;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Raw;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// What a listing of a chunk (<see cref="Project.Project.ListChunk"/>) records while the build's resolution goes over the chunk's resources.
/// No item is made of them, an empty one of an asset's ID tells that a section has the asset
/// </summary>
/// <remarks>
/// Models, sounds, pictures and sceneries are leaves: they're in the chunk without their data being read or what they're made of looked at
/// </remarks>
internal sealed class ChunkLister
{
    private readonly List<IAsset> _assets = [];
    private readonly List<(UInt32 Id, LabURI Graph)> _starters = [];
    private readonly HashSet<IAsset> _put = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LabURI> _begun = [];

    /// <summary>
    /// What was put into the chunk's sections, each once in the order it was put
    /// </summary>
    public IReadOnlyList<IAsset> Assets => _assets;

    /// <summary>
    /// The starters put into the chunk's behaviours section by their IDs, each with the graph whose script has it
    /// </summary>
    public IReadOnlyList<(UInt32 Id, LabURI Graph)> Starters => _starters;

    public static bool IsLeaf(IAsset asset)
    {
        return asset is OGI or SoundEffect or Texture or Material or Model or RigidModel or Skin or BlendSkin or LodModel or Skydome
            or Scenery or Collision or DynamicScenery;
    }

    /// <summary>
    /// The asset's resolution into the section begins, a leaf's is over with it being there
    /// </summary>
    /// <returns>Whether the asset is a leaf</returns>
    public bool Begin(IAsset asset, ITwinSection section)
    {
        _begun.Add(asset.URI);
        if (!IsLeaf(asset))
        {
            return false;
        }

        // The IDs of the other leaves are made of their data
        UInt32? id = asset switch
        {
            OGI => asset.ExportTwinID,
            SoundEffect => asset.ID,
            _ => null
        };
        if (id == null)
        {
            Put(asset);
        }
        else if (!section.ContainsItem(id.Value))
        {
            section.AddItem(ItemOf(id.Value));
            Put(asset);
        }

        return true;
    }

    public void Put(IAsset asset)
    {
        if (!asset.IsInternal && _put.Add(asset))
        {
            _assets.Add(asset);
        }
    }

    public void PutStarter(UInt32 id, LabURI graph) => _starters.Add((id, graph));

    /// <summary>
    /// The resource of the chunk was resolved. One whose resolution never began is put into the chunk's files in a way of its own (a plugin's
    /// kind's, <see cref="ChunkSlots"/>), but for a raw item builds leave out
    /// </summary>
    public void Resolved(ITwinItemFactory factory, IAsset resource)
    {
        // What the chunk has a version of its own of began as its version
        var began = _begun.Contains(resource.URI) || factory.ChunkVersions?.ContainsKey((resource.GetType(), resource.ID)) == true;
        if (!began && resource is not RawItem { WrittenBack: false })
        {
            Put(resource);
        }
    }

    private static BaseTwinItem ItemOf(UInt32 id)
    {
        var item = new BaseTwinItem();
        item.SetID(id);
        return item;
    }
}
