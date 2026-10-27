namespace TT_Lab.Attributes;

/// <summary>
/// The side of its editor a property's caption goes on (<see cref="EditableAttribute.Orientation"/>)
/// </summary>
public enum EditorOrientation
{
    /// <summary>
    /// Left of the editor, the default
    /// </summary>
    Left,
    /// <summary>
    /// Above the editor, from the row's left (flags, curves)
    /// </summary>
    Top,
    /// <summary>
    /// Right of the editor
    /// </summary>
    Right,
    /// <summary>
    /// Under the editor
    /// </summary>
    Bottom
}
