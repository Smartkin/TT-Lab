using System;
using System.Collections.Generic;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Blueprints;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Assets.Code;

public sealed class BehaviourGraph : Behaviour
{
    // The blueprint's layout next to the script
    private static readonly String[] Sidecars = [BlueprintLayoutFile.Extension];

    private int _starterId = -1;

    protected override String DataExt => ".lab";

    public override IReadOnlyList<String> SidecarExtensions => Sidecars;

    public BehaviourGraph() { }

    public BehaviourGraph(LabURI package, Boolean needVariant, String variant, UInt32 id, String name, ITwinBehaviourGraph script, TwinBehaviourStarter? starter = null) : base(package, needVariant, variant, id, name)
    {
        AssetData = new BehaviourGraphData(this, script, starter);
        if (starter != null)
        {
            _starterId = (int)starter.GetID();
        }
        RegenerateUri();
    }

    public int MapStarterIdToSelf(int starterId)
    {
        if (_starterId == starterId)
        {
            return (int)ID;
        }

        return -1;
    }

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData.Disposed)
        {
            AssetData = new BehaviourGraphData(this);
            AssetData.Load(DataLoadPath);
        }
        return AssetData;
    }
}