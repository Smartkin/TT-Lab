using TT_Lab.Attributes.EditorParamWrappers;
using Newtonsoft.Json;
using System;
using System.IO;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using AiPosition = TT_Lab.Assets.Instance.AiPosition;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace TT_Lab.AssetData.Instance;

[ReferencesAssets]
internal class AiPathData : AbstractAssetData
{
    public AiPathData(IAsset asset) : base(asset)
    {
        PathBegin = LabURI.Empty;
        PathEnd = LabURI.Empty;
    }

    public AiPathData(IAsset asset, ITwinAIPath aiPath) : this(asset)
    {
        SetTwinItem(aiPath);
    }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "One of the two AI positions the path joins, routes go along it both ways. The game finds it by its index among the chunk's AI positions")]
    [EditorParam(EditorParams.BrowseType, typeof(AiPosition))]
    [EditorParam(EditorParams.BrowseScope, LinkScope.Chunk)]
    public LabURI PathBegin { get; set; }
        
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The other AI position the path joins")]
    [EditorParam(EditorParams.BrowseType, typeof(AiPosition))]
    [EditorParam(EditorParams.BrowseScope, LinkScope.Chunk)]
    public LabURI PathEnd { get; set; }
        
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Which routes may take the path (a route request rules out the paths with some of them) and what the scripts' conditions find on it: the jumps or flying crossing it takes. Bits 0 and 1 are never read")]
    public Enums.AiPathFlags Flags { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The tools' chunk index of the first position, the game puts its own chunk's in when it links the navigation")]
    [EditorHidden]
    public UInt16 ChunkA { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The tools' chunk index of the second position, the game puts its own chunk's in when it links the navigation")]
    [EditorHidden]
    public UInt16 ChunkB { get; set; }

    protected override void Dispose(Boolean disposing)
    {
        return;
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var aiPath = GetTwinItem<ITwinAIPath>();
        PathBegin = AssetManager.Get().GetUriByTwinId<AiPosition>(Owner, aiPath.PositionA, layoutId);
        PathEnd = AssetManager.Get().GetUriByTwinId<AiPosition>(Owner, aiPath.PositionB, layoutId);
        Flags = aiPath.Flags;
        ChunkA = aiPath.ChunkA;
        ChunkB = aiPath.ChunkB;
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        var assetManager = AssetManager.Get();
        var indexes = LayoutIndexes.Current;
        AiPositionData.CheckAiLayouts(Owner, indexes);
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        var begin = assetManager.GetAsset(PathBegin);
        var end = assetManager.GetAsset(PathEnd);
        writer.Write((UInt16)(indexes?.InstanceReference(Owner.LayoutID ?? 0, begin) ?? begin.ExportTwinID));
        writer.Write((UInt16)(indexes?.InstanceReference(Owner.LayoutID ?? 0, end) ?? end.ExportTwinID));
        writer.Write((UInt16)Flags);
        writer.Write(ChunkA);
        writer.Write(ChunkB);

        writer.Flush();
        ms.Position = 0;
        return factory.GenerateAIPath(ms);
    }

    internal static AiPositionData? GetPosition(LabURI uri)
    {
        var assetManager = AssetManager.Get();
        if (uri == LabURI.Empty || !assetManager.DoesAssetExist(uri))
        {
            return null;
        }

        return assetManager.GetAssetData<AiPositionData>(uri);
    }
}