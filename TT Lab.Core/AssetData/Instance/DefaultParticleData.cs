using TT_Lab.Attributes.EditorParamWrappers;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Attributes;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM;

namespace TT_Lab.AssetData.Instance;

[ReferencesAssets]
internal class DefaultParticleData : ParticleData
{
    // One marker each, the file has 16
    public const int MaxDecalTypes = 16;


    public DefaultParticleData(IAsset asset) : base(asset)
    {
        DecalTypeMarkers = new Int32[16];
    }

    public DefaultParticleData(IAsset asset, ITwinDefaultParticle particle) : base(asset, particle) { }

    protected override bool CannotHaveEmitters => true;

    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorParam(EditorParams.IsCollectionEditable, false)]
    public List<LabURI> TextureIDs { get; set; } = new();
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorParam(EditorParams.IsCollectionEditable, false)]
    public List<LabURI> MaterialIDs { get; set; } = new();
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    public LabURI DecalTextureID { get; set; } = LabURI.Empty;
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    public LabURI DecalMaterialID { get; set; } = LabURI.Empty;
    
    // Read into a global the retail game never reads
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorHidden]
    public Int32 UnusedDecalInt { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable]
    public DecalUvPacket DecalUvPacket { get; set; } = new();

    // A decal type follows for every marker that isn't 0, the tools left their memory's addresses in them
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorParam(EditorParams.IsCollectionEditable, false)]
    [EditorHidden]
    public Int32[] DecalTypeMarkers { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorParam(EditorParams.MaxCount, MaxDecalTypes)]
    public List<DecalType> DecalTypes { get; set; } = new();

    internal override void WorkOutBuiltValues()
    {
        base.WorkOutBuiltValues();
        DecalTypeMarkers = WrittenMarkers();
    }

    // The markers tell the game which types follow, they have to agree with the list
    private Int32[] WrittenMarkers()
    {
        var markers = CloneUtils.CloneArray(DecalTypeMarkers);
        var typesWritten = 0;
        for (var i = 0; i < markers.Length; i++)
        {
            if (markers[i] != 0 && typesWritten++ >= DecalTypes.Count)
            {
                markers[i] = 0;
            }
        }

        for (var i = 0; i < markers.Length && typesWritten < DecalTypes.Count; i++)
        {
            if (markers[i] == 0)
            {
                markers[i] = -1;
                typesWritten++;
            }
        }

        return markers;
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        CheckCount("decal types", DecalTypes.Count, MaxDecalTypes);
        CheckLoadedCounts();
        var assetManager = AssetManager.Get();
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        for (Int32 i = 0; i < 3; i++)
        {
            writer.Write(assetManager.GetAsset(TextureIDs[i]).ExportTwinID);
            writer.Write(assetManager.GetAsset(MaterialIDs[i]).ExportTwinID);
        }

        WriteExport(writer);
        writer.Flush();
        ms.Position -= 4;

        writer.Write(assetManager.GetAsset(DecalTextureID).ExportTwinID);
        writer.Write(assetManager.GetAsset(DecalMaterialID).ExportTwinID);

        writer.Write(UnusedDecalInt);
        DecalUvPacket.ToTwin().Write(writer);
        foreach (var marker in WrittenMarkers())
        {
            writer.Write(marker);
        }

        foreach (var type in DecalTypes)
        {
            type.ToTwin().Write(writer);
        }
        writer.Flush();

        ms.Position = 0;
        return factory.GenerateDefaultParticle(ms);
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        base.Import(package, variant, layoutId);

        var assetManager = AssetManager.Get();
        ITwinDefaultParticle particle = GetTwinItem<ITwinDefaultParticle>();

        foreach (var texture in particle.TextureIDs)
        {
            TextureIDs.Add(assetManager.GetUriByTwinId<Texture>(Owner, texture));
        }

        foreach (var material in particle.MaterialIDs)
        {
            MaterialIDs.Add(assetManager.GetUriByTwinId<Material>(Owner, material));
        }

        DecalTextureID = assetManager.GetUriByTwinId<Texture>(Owner, particle.DecalTextureID);
        DecalMaterialID = assetManager.GetUriByTwinId<Material>(Owner, particle.DecalMaterialID);

        UnusedDecalInt = particle.UnusedDecalInt;
        DecalUvPacket = new DecalUvPacket(particle.DecalUvPacket);
        DecalTypeMarkers = CloneUtils.CloneArray(particle.DecalTypeMarkers);
        DecalTypes.Clear();
        foreach (var type in particle.DecalTypes)
        {
            DecalTypes.Add(new DecalType(type));
        }
    }

    internal override ITwinItem? ResolveChunkResources(ITwinItemFactory factory, ITwinSection section, uint id,
        int? layoutId = null)
    {
        var assetManager = AssetManager.Get();
        var graphicsSection = section.GetItem<ITwinSection>(Constants.LEVEL_GRAPHICS_SECTION);
        var texturesSection = graphicsSection.GetItem<ITwinSection>(Constants.GRAPHICS_TEXTURES_SECTION);
        var materialsSection = graphicsSection.GetItem<ITwinSection>(Constants.GRAPHICS_MATERIALS_SECTION);

        foreach (var texture in TextureIDs)
        {
            assetManager.GetAsset(texture).ResolveChunkResources(factory, texturesSection);
        }

        foreach (var material in MaterialIDs)
        {
            assetManager.GetAsset(material).ResolveChunkResources(factory, materialsSection);
        }

        assetManager.GetAsset(DecalTextureID).ResolveChunkResources(factory, texturesSection);
        assetManager.GetAsset(DecalMaterialID).ResolveChunkResources(factory, materialsSection);

        return base.ResolveChunkResources(factory, section, id);
    }

    protected override void Dispose(Boolean disposing)
    {
        TextureIDs.Clear();
        MaterialIDs.Clear();
        DecalTypes.Clear();

        base.Dispose(disposing);
    }
}