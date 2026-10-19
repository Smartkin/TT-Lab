using System;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Attributes;

/// <summary>
/// Grays a field out while the game doesn't read it: the field's owner (its node's target) says, the fields it goes by are linked to it,
/// one <see cref="EditorLinkedFieldAttribute"/> each. The data's rules until they're <see cref="ReadRule{TOwner}"/>s with
/// <see cref="ReadWhenAttribute"/>, which the core keeps
/// </summary>
public abstract class ReadWhen<TOwner> : IFieldChange where TOwner : class
{
    protected abstract Boolean IsRead(TOwner owner);

    // What the owner is in can matter too
    protected virtual Boolean IsRead(TOwner owner, PropertyNode node) => IsRead(owner);

    public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
    {
        if (listeningNode.Target is TOwner owner)
        {
            listeningNode.IsReadOnly = !IsRead(owner, listeningNode);
        }
    }

    public void Linked(PropertyNode listeningNode, PropertyNode changedNode) => DataChanged(listeningNode, changedNode);
}
