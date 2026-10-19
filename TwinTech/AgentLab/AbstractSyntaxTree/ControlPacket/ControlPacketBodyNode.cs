using System.Collections.Generic;

namespace Twinsanity.AgentLab.AbstractSyntaxTree.ControlPacket;

internal class ControlPacketBodyNode : AgentLabTreeNode
{
    public string ControlPacketOwner { get; }
    public IEnumerable<ControlPacketSettingNode> SettingsNodes { get; } // Can be null
    public IEnumerable<ControlPacketDataNode> DataNodes { get; } // Can be null
    // The settings { } and data { } blocks' keywords and braces, null for a block that isn't written
    public AgentLabToken? SettingsKeyword { get; init; }
    public AgentLabToken? SettingsOpenBrace { get; init; }
    public AgentLabToken? SettingsCloseBrace { get; init; }
    public AgentLabToken? DataKeyword { get; init; }
    public AgentLabToken? DataOpenBrace { get; init; }
    public AgentLabToken? DataCloseBrace { get; init; }
    
    public ControlPacketBodyNode(IEnumerable<ControlPacketSettingNode> settingsNodes, IEnumerable<ControlPacketDataNode> dataNodes, string controlPacketOwner)
    {
        DataNodes = dataNodes;
        SettingsNodes = settingsNodes;
        ControlPacketOwner = controlPacketOwner;
    }
}