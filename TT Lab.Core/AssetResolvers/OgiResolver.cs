using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;

namespace TT_Lab.AssetResolvers;

internal class OgiResolver : AssetResolver<ITwinOGI>
{
    private readonly AnimationResolver _animationResolver;
    private readonly BlendSkinResolver _blendSkinResolver;
    private readonly SkinResolver _skinResolver;
    private readonly RigidModelResolver _rigidModelResolver;

    public OgiResolver(AnimationResolver animationResolver)
    {
        _animationResolver = animationResolver;
        var modelResolver = new ModelResolver(false);
        var textureResolver = new TextureResolver(false);
        var materialResolver = new MaterialResolver(textureResolver, false);
        _blendSkinResolver = new BlendSkinResolver(materialResolver);
        _skinResolver = new SkinResolver(materialResolver);
        _rigidModelResolver = new RigidModelResolver(modelResolver, materialResolver);
    }
    
    public override void CreateAssetsFromChunk(ITwinSection chunk, Package package)
    {
        throw new System.NotImplementedException();
    }

    protected override void ResolveParts(ITwinSection chunk, Package package, ITwinOGI item)
    {
        if (item.BlendSkinID != 0)
        {
            _blendSkinResolver.CreateAssetFromId(chunk, BlendSkinsOf(chunk), package, item.BlendSkinID);
        }

        if (item.SkinID != 0)
        {
            _skinResolver.CreateAssetFromId(chunk, SkinsOf(chunk), package, item.SkinID);
        }

        foreach (var itemRigidModelId in item.RigidModelIds)
        {
            _rigidModelResolver.CreateAssetFromId(chunk, RigidModelsOf(chunk), package, itemRigidModelId);
        }
    }

    // With its parts' content in the chunk: the game reuses their IDs for other geometry in other chunks, under OGIs of the same bytes. What
    // they're drawn with isn't part of it, chunks have values of their own of the materials they share
    public override string IdentityOf(ITwinSection chunk, ITwinOGI item)
    {
        var identity = new List<string> { base.IdentityOf(chunk, item) };
        identity.AddRange(item.RigidModelIds.Select(id => _rigidModelResolver.IdentityOf(chunk, RigidModelsOf(chunk).GetItem<ITwinRigidModel>(id))));
        if (item.SkinID != 0)
        {
            identity.Add(_skinResolver.IdentityOf(chunk, SkinsOf(chunk).GetItem<ITwinSkin>(item.SkinID)));
        }

        if (item.BlendSkinID != 0)
        {
            identity.Add(_blendSkinResolver.IdentityOf(chunk, BlendSkinsOf(chunk).GetItem<ITwinBlendSkin>(item.BlendSkinID)));
        }

        return string.Join(' ', identity);
    }

    protected override IAsset CreateAsset(ITwinSection chunk, Package package, ITwinOGI item, bool needVariant, string variant)
    {
        return new OGI(package.URI, needVariant, variant, item.GetID(), RetailNames.Of(DefaultHashes.Ogis, item.GetID(), item.GetName()), item)
        {
            UnpackedParts = PartsOf(chunk, item)
        };
    }

    // Its parts as they are in the chunk: by their IDs it would find the first chunk's
    private Dictionary<(Type, UInt32), LabURI> PartsOf(ITwinSection chunk, ITwinOGI item)
    {
        var parts = new Dictionary<(Type, UInt32), LabURI>();
        foreach (var id in item.RigidModelIds)
        {
            parts[(typeof(RigidModel), id)] = _rigidModelResolver.GetResolvedUri(chunk, RigidModelsOf(chunk).GetItem<ITwinRigidModel>(id))!;
        }

        if (item.SkinID != 0)
        {
            parts[(typeof(Skin), item.SkinID)] = _skinResolver.GetResolvedUri(chunk, SkinsOf(chunk).GetItem<ITwinSkin>(item.SkinID))!;
        }

        if (item.BlendSkinID != 0)
        {
            parts[(typeof(BlendSkin), item.BlendSkinID)] = _blendSkinResolver.GetResolvedUri(chunk, BlendSkinsOf(chunk).GetItem<ITwinBlendSkin>(item.BlendSkinID))!;
        }

        return parts;
    }

    private static ITwinSection RigidModelsOf(ITwinSection chunk) => GraphicsOf(chunk).GetItem<ITwinSection>(Constants.GRAPHICS_RIGID_MODELS_SECTION);

    private static ITwinSection SkinsOf(ITwinSection chunk) => GraphicsOf(chunk).GetItem<ITwinSection>(Constants.GRAPHICS_SKINS_SECTION);

    private static ITwinSection BlendSkinsOf(ITwinSection chunk) => GraphicsOf(chunk).GetItem<ITwinSection>(Constants.GRAPHICS_BLEND_SKINS_SECTION);

    private static ITwinSection GraphicsOf(ITwinSection chunk) => chunk.GetItem<ITwinSection>(Constants.LEVEL_GRAPHICS_SECTION);

    protected override void Resolved(IAsset asset)
    {
        ((OGI)asset).NoteUnpackedIn(ChunkPath);
    }

    /// <summary>
    /// The chunks whose OGI of an ID is a variant, by their paths
    /// </summary>
    public IEnumerable<(string ChunkPath, LabURI Ogi)> ChunkVersions => Assets.Select(meta => (OGI)meta.Asset).Where(ogi => !string.IsNullOrEmpty(ogi.Variation))
        .SelectMany(ogi => ogi.UnpackedIn.Select(chunkPath => (chunkPath, ogi.URI)));

    // Every OGI keeps the animations game objects play on it
    public void AddAnimations(Dictionary<ushort, List<ushort>> twinLinks)
    {
        foreach (var (ogiId, animations) in twinLinks)
        {
            foreach (var ogi in Assets.Where(meta => meta.Asset.ID == ogiId))
            {
                ((OGI)ogi.Asset).SetAnimationsToData(animations.Select(id => _animationResolver.Get(id)).OfType<ITwinAnimation>().Select(animation => new AnimationData(animation)).ToList());
            }
        }
    }

    public override void FinalizeResolve()
    {
        _rigidModelResolver.FinalizeResolve();
        _skinResolver.FinalizeResolve();
        _blendSkinResolver.FinalizeResolve();
        PreferWhatMostChunksHave();
        
        base.FinalizeResolve();
    }

    // Of an ID's OGIs the one most chunks have is the asset without a variation and the others are named after the first chunk each was found in,
    // whatever order the disc has its chunks in (the NTSC and Xbox discs have the 6 chunks with Nina's gibs before the 45 with Cortex's). Nothing
    // links to an OGI before every chunk is read. One of the default chunk stays the global package's
    private void PreferWhatMostChunksHave()
    {
        foreach (var ogis in Assets.Select(meta => (OGI)meta.Asset).GroupBy(ogi => ogi.ID).Where(group => group.Count() > 1))
        {
            var first = ogis.First();
            var most = ogis.Where(ogi => ogi.Package == first.Package).MaxBy(ogi => ogi.UnpackedIn.Count)!;
            if (most != first)
            {
                first.SetVariation(first.UnpackedIn[0]);
                most.SetVariation(string.Empty);
            }
        }
    }
}