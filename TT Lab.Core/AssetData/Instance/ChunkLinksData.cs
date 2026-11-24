using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using GlmSharp;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Extensions;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.SM;

namespace TT_Lab.AssetData.Instance;

[ReferencesAssets]
internal class ChunkLinksData : AbstractAssetData
{
    public ChunkLinksData(IAsset asset) : base(asset)
    {
    }

    public ChunkLinksData(IAsset asset, ITwinLink link) : this(asset)
    {
        SetTwinItem(link);
    }

    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorCollectionItemPrefix("Chunk Link")]
    [OnReferenceDeleted(DeletedReferenceAction.Remove)]
    [OverrideList(ListOverride.ByKey, Key = nameof(ChunkLink.Path))]
    public List<ChunkLink> Links { get; set; } = new();

    protected override void Dispose(Boolean disposing)
    {
        Links.Clear();
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var link = GetTwinItem<ITwinLink>();
        foreach (var l in link.LinksList)
        {
            Links.Add(new ChunkLink(l, Owner.Package));
        }
    }

    internal override void WorkOutBuiltValues()
    {
        foreach (var link in Links)
        {
            link.ObjectMatrix = link.WrittenObjectMatrix(out _);
            foreach (var hull in link.Hulls)
            {
                hull.Source = hull.ToTwin().Hull;
            }
        }
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        var assetManager = AssetManager.Get();
        // Links to the chunks the build profile leaves out stay in the asset and go out of the file
        var written = new List<ChunkLink>();
        foreach (var link in Links)
        {
            factory.LinkedChunks.Add(link.Path);
            if (factory.ExcludedChunks.Contains(link.Path))
            {
                Log.WriteLine($"Dropped the link of {Owner.Name} to {link.Path}, the build profile leaves the chunk out", Log.LogType.Debug);
                continue;
            }

            written.Add(link);
        }

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        writer.Write(written.Count);
        foreach (var link in written)
        {
            writer.Write(link.LoadsWithoutPlayer);
            writer.Write(assetManager.GetAsset<LevelChunk>(link.Path).GetChunkPath().ToLowerInvariant());
            writer.Write((Byte)link.Visibility);
            writer.Write(link.Keep);
            link.WrittenObjectMatrix(out var isOwn).Write(writer);
            if (!isOwn)
            {
                Log.WriteLine($"The link of {Owner.Name} to {link.Path} has an object matrix that isn't its chunk matrix's inverse, the inverse is written", Log.LogType.Warning);
            }

            link.ChunkMatrix.Write(writer);
            
            var hasValidLoadWall = link.LoadingWall.ToGlm() != mat4.Zero;
            writer.Write(hasValidLoadWall);
            if (hasValidLoadWall)
            {
                link.LoadingWall.Write(writer);
            }

            writer.Write(link.Hulls.Count);
            foreach (var hull in link.Hulls)
            {
                hull.ToTwin().Write(writer);
            }
        }

        writer.Flush();
        ms.Position = 0;
        return factory.GenerateLink(ms);
    }
}