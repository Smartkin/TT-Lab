using TT_Lab.Attributes;
using TT_Lab.Plugins;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

// A plugin's change of a linked field (its linked field set's, or an [EditorLinkedField] of its type): what it throws is logged once
// (PluginCallbacks) and what it didn't do stays undone, the edit that set it off stands
internal sealed class PluginFieldChange : IFieldChange
{
    private readonly PluginInfo _owner;

    private PluginFieldChange(IFieldChange change, PluginInfo owner)
    {
        Change = change;
        _owner = owner;
    }

    public IFieldChange Change { get; }

    // TT Lab's change as it is
    public static IFieldChange Of(IFieldChange change, PluginInfo? owner) => owner == null || change is PluginFieldChange ? change : new PluginFieldChange(change, owner);

    public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode) =>
        PluginCallbacks.Run(_owner, $"{Change.GetType().Name}'s DataChanged", () => Change.DataChanged(listeningNode, changedNode));

    public void Linked(PropertyNode listeningNode, PropertyNode changedNode) =>
        PluginCallbacks.Run(_owner, $"{Change.GetType().Name}'s Linked", () => Change.Linked(listeningNode, changedNode));
}
