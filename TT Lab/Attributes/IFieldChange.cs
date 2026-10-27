using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Attributes;

/// <summary>
/// What a property does when a field it follows changes (a linked field: <c>LinkedFieldSet</c>, <see cref="EditorLinkedFieldAttribute"/>).
/// One instance is shared by every document: it keeps no node's state in its own fields
/// </summary>
/// <remarks>
/// Both run on the UI thread. What a plugin's change throws is logged once, naming the plugin, and leaves the property as it was.
/// </remarks>
/// <example>
/// The test plugin's change, a stamp following its label's length:
/// <code>
/// public sealed class StampChange : IFieldChange
/// {
///     public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
///     {
///         listeningNode.SetValue(((string?)changedNode.GetValue() ?? string.Empty).Length);
///     }
/// }
/// </code>
/// </example>
public interface IFieldChange
{
    /// <summary>
    /// The followed field changed by an edit: set the property's value from it (<see cref="PropertyNode.SetValue"/>), which is a
    /// consequence of the edit, undone and redone with it. Not run while undo and redo put values back, they come back as they were
    /// </summary>
    /// <param name="listeningNode">The property following the field</param>
    /// <param name="changedNode">The field that changed</param>
    void DataChanged(PropertyNode listeningNode, PropertyNode changedNode);

    /// <summary>
    /// The fields got linked: a document opened, or nodes came into it (an element put in, undo bringing one back). The values are the
    /// asset's own then, so set up only what editors show of them (a field made read-only), never a value: values written here changed
    /// assets just by opening them. Nothing by default
    /// </summary>
    /// <param name="listeningNode">The property following the field</param>
    /// <param name="changedNode">The field it follows</param>
    // Runs when a document links the fields. The values are the asset's own then, so only what editors show about them (a field made
    // read-only) gets set up: reactors writing values changed assets just by opening them (a camera trigger's kind, a link's matrix)
    void Linked(PropertyNode listeningNode, PropertyNode changedNode)
    {
    }
}