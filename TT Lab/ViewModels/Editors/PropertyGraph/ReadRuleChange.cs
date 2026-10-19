using TT_Lab.Attributes;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

// What a read rule of the data ([ReadWhen]) does in the inspector: the field is grayed out while the rule says the game doesn't read it, its
// node's target the owner and its parent's what the owner is in
public sealed class ReadRuleChange : IFieldChange
{
    public ReadRuleChange(IReadRule rule)
    {
        Rule = rule;
    }

    public IReadRule Rule { get; }

    public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
    {
        if (Rule.OwnerType.IsInstanceOfType(listeningNode.Target))
        {
            listeningNode.IsReadOnly = !Rule.IsRead(listeningNode.Target, listeningNode.Parent?.Target);
        }
    }

    public void Linked(PropertyNode listeningNode, PropertyNode changedNode) => DataChanged(listeningNode, changedNode);
}
