namespace TT_Lab.Attributes.EditorParamWrappers;

/// <summary>
/// The value is shown but can't be edited (nor pasted into, dragged in the viewport or set by a linked field's change)
/// </summary>
public class EditorReadOnlyAttribute : EditorParamWrapperBaseAttribute
{
    /// <summary>
    /// The value can't be edited
    /// </summary>
    public EditorReadOnlyAttribute()
    {
    }
}
