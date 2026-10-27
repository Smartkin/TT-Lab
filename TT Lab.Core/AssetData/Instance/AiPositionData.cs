using Newtonsoft.Json;
using System;
using System.IO;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace TT_Lab.AssetData.Instance;

internal class AiPositionData : AbstractAssetData
{
    public AiPositionData(IAsset asset) : base(asset)
    {
        Coords = new Vector3(0, 0, 0);
    }

    public AiPositionData(IAsset asset, ITwinAIPosition aiPosition) : this(asset)
    {
        SetTwinItem(aiPosition);
    }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Where the position is: routes go from position to position along the chunk's AI paths, and the position nearest a point is found by these coordinates")]
    public Vector3 Coords { get; set; }
    
    // The game's nearest point search goes by the coordinates alone; the W of the position is only read by the
    // NearestPointEdgeDistanceSquared condition (FUN_00225be0) and GetShortRoute's distance limits, which take it off the
    // distance to the point: its radius
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "How far the position reaches: scripts' NearestPointEdgeDistanceSquared measures to its edge, and GetShortRoute gives up when its start or end is farther than its limits from the nearest positions' edges. The nearest position itself is picked by its coordinates")]
    public float Radius { get; set; }
        
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Route searches can ask for some flags and rule some out, scripts' conditions test them on a route's step. Blocked keeps every route out, SetFocusPositionToNearestPoint never takes a position with flag 4 and takes one with flag 2 however far it is (others within 30 units), SetNearestPointFlags switches Blocked, Airborne and flag 2")]
    public Enums.AiPositionFlags Flags { get; set; }

    protected override void Dispose(Boolean disposing)
    {
        return;
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var aiPosition = GetTwinItem<ITwinAIPosition>();
        Coords = new Vector3(aiPosition.Position.X, aiPosition.Position.Y, aiPosition.Position.Z);
        Radius = aiPosition.Position.W;
        Flags = aiPosition.Flags;
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        CheckAiLayouts(Owner, LayoutIndexes.Current);
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        Coords.Write(writer);
        writer.Write(Radius);
        writer.Write((UInt16)Flags);

        writer.Flush();
        ms.Position = 0;
        return factory.GenerateAIPosition(ms);
    }

    // A chunk has one table of AI positions and paths, which every layout with any of them makes anew (the decomp's
    // RegisterAiPosition): only the last layout's stayed, and paths in a layout without positions linked nothing
    internal static void CheckAiLayouts(IAsset owner, LayoutIndexes? indexes)
    {
        if (indexes is { AiLayouts.Count: > 1 })
        {
            throw new InvalidOperationException($"{owner.Alias}'s chunk has AI positions or paths in layouts {string.Join(", ", indexes.AiLayouts)}, the game keeps one layout's: put them all in one");
        }
    }
}