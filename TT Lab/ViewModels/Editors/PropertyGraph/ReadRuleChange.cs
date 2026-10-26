using TT_Lab.Attributes;
using TT_Lab.Plugins;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

// What a read rule of the data ([ReadWhen]) does in the inspector: the field is grayed out while the rule says the game doesn't read it, its
// node's target the owner and its parent's what the owner is in. A plugin's rule that throws leaves the field as it was, logged once
// (PluginCallbacks)
internal sealed class ReadRuleChange : IFieldChange
{
    private readonly PluginInfo? _owner;

    public ReadRuleChange(IReadRule rule) : this(rule, ExtensionLedger.PluginHolding(rule))
    {
    }

    internal ReadRuleChange(IReadRule rule, PluginInfo? owner)
    {
        Rule = rule;
        _owner = owner;
    }

    public IReadRule Rule { get; }

    public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
    {
        if (!Rule.OwnerType.IsInstanceOfType(listeningNode.Target))
        {
            return;
        }

        var owner = listeningNode.Target;
        var container = listeningNode.Parent?.Target;
        if (PluginCallbacks.Call<bool?>(_owner, $"the read rule {Rule.GetType().Name}", () => Rule.IsRead(owner, container), () => null) is { } isRead)
        {
            listeningNode.IsReadOnly = !isRead;
        }
    }

    public void Linked(PropertyNode listeningNode, PropertyNode changedNode) => DataChanged(listeningNode, changedNode);
}
