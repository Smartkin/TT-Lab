using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM;

namespace TT_Lab.AssetData.Instance;

internal class ParticleData : AbstractAssetData
{
    // The game's tables of what the loaded chunks have (ReadMainParticleSection): systems past them are read and dropped, emitters
    // past them aren't read
    public const int MaxLoadedSystems = 300;
    public const int MaxLoadedEmitters = 0x300;

    public ParticleData(IAsset asset) : base(asset)
    {
        ParticleSystems = [];
        ParticleInstances = [];
    }

    public ParticleData(IAsset asset, ITwinParticle particleData) : this(asset)
    {
        SetTwinItem(particleData);
    }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The game keeps 300 particle systems at once, the default chunk's first (255 on the PS2) and then every loaded chunk's")]
    [EditorParam(EditorParams.ExplicitOrder, -10)]
    [EditorParam(EditorParams.MaxCount, MaxLoadedSystems)]
    public List<ParticleSystem> ParticleSystems { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorParam(EditorParams.ExplicitOrder, -10)]
    [EditorHiddenWhen(nameof(CannotHaveEmitters))]
    [EditorParam(EditorParams.MaxCount, MaxLoadedEmitters)]
    public List<ParticleSystemInstance> ParticleInstances { get; set; }

    // The default chunk's particles only hold the systems every chunk can use
    protected virtual bool CannotHaveEmitters => false;

    /// <summary>
    /// Systems the chunk's emitters can play, emitters name theirs. The chunk's own come before the default chunk's, a few names are in both
    /// </summary>
    public IEnumerable<(ParticleSystem System, bool IsDefault)> GetUsableSystems()
    {
        foreach (var system in ParticleSystems)
        {
            yield return (system, false);
        }

        if (this is DefaultParticleData)
        {
            yield break;
        }

        foreach (var defaults in AssetManager.Get().GetRelatedAssetsOf<DefaultParticles>(Owner.HomePackage()))
        {
            foreach (var system in ((IAsset)defaults).GetData<DefaultParticleData>().ParticleSystems)
            {
                yield return (system, true);
            }
        }
    }

    /// <summary>
    /// Textures of the pages particle systems take their pictures from, only the default chunk's particles have them
    /// </summary>
    public IReadOnlyList<LabURI> GetTexturePages()
    {
        if (this is DefaultParticleData defaultData)
        {
            return defaultData.TextureIDs;
        }

        var defaults = AssetManager.Get().GetRelatedAssetsOf<DefaultParticles>(Owner.HomePackage()).FirstOrDefault();
        return defaults == null ? [] : ((IAsset)defaults).GetData<DefaultParticleData>().TextureIDs;
    }

    /// <summary>
    /// The alpha blending of every page's material, the Page material blend mode draws the particles with it
    /// </summary>
    public IReadOnlyList<TwinShader.AlphaBlendPresets> GetPageBlends()
    {
        var defaults = this as DefaultParticleData;
        if (defaults == null)
        {
            var asset = AssetManager.Get().GetRelatedAssetsOf<DefaultParticles>(Owner.HomePackage()).FirstOrDefault();
            defaults = asset == null ? null : ((IAsset)asset).GetData<DefaultParticleData>();
        }

        if (defaults == null)
        {
            return [];
        }

        var assetManager = AssetManager.Get();
        return defaults.MaterialIDs.Select(uri => assetManager.DoesAssetExist(uri)
            ? assetManager.GetAssetData<MaterialData>(uri).Shaders.FirstOrDefault()?.AlphaRegSettingsIndex ?? TwinShader.AlphaBlendPresets.Mix
            : TwinShader.AlphaBlendPresets.Mix).ToList();
    }

    protected void CheckLoadedCounts()
    {
        CheckCount("particle systems", ParticleSystems.Count, MaxLoadedSystems);
        CheckCount("emitters", ParticleInstances.Count, MaxLoadedEmitters);
    }

    // Only a warning, a chunk's file doesn't depend on the default chunk's systems: editing one doesn't build every chunk again
    private int DefaultSystemCount()
    {
        var assets = AssetManager.Get();
        using (assets.Unrecorded())
        {
            return assets.GetRelatedAssetsOf<DefaultParticles>(Owner.HomePackage()).Select(defaults => ((IAsset)defaults).GetData<DefaultParticleData>().ParticleSystems.Count)
                .FirstOrDefault();
        }
    }

    public (ParticleSystem System, bool IsDefault)? FindSystem(string name)
    {
        return GetUsableSystems().Where(usable => usable.System.Name == name).Select(usable => ((ParticleSystem, bool)?)usable).FirstOrDefault();
    }

    protected override void Dispose(Boolean disposing)
    {
        ParticleSystems.Clear();
        ParticleInstances.Clear();
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var particleData = GetTwinItem<ITwinParticle>();
        foreach (var twinSys in particleData.ParticleSystems)
        {
            ParticleSystems.Add(new ParticleSystem(twinSys));
        }

        foreach (var twinInst in particleData.ParticleEmitters)
        {
            ParticleInstances.Add(new ParticleSystemInstance(twinInst));
        }
    }

    internal override void WorkOutBuiltValues()
    {
        foreach (var system in ParticleSystems)
        {
            system.WorkOutMaxParticleCount();
        }
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        CheckLoadedCounts();
        if (this is not DefaultParticleData && DefaultSystemCount() is var defaults and > 0 && defaults + ParticleSystems.Count > MaxLoadedSystems)
        {
            Log.WriteLine($"{Owner.Alias} has {ParticleSystems.Count} particle systems and the default chunk {defaults}, the game keeps {MaxLoadedSystems} at once and drops the rest",
                Log.LogType.Warning);
        }

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        WriteExport(writer);

        writer.Flush();
        ms.Position = 0;
        return factory.GenerateParticle(ms);
    }

    protected void WriteExport(BinaryWriter writer)
    {
        writer.Write(0x1E);
        writer.Write(ParticleSystems.Count);
        foreach (var system in ParticleSystems)
        {
            system.Write(writer);
        }

        writer.Write(ParticleInstances.Count);
        foreach (var emitter in ParticleInstances)
        {
            emitter.Write(writer);
        }
    }
}