namespace TT_Lab.Attributes.EditorParamWrappers;

/// <summary>
/// The value has no editor of its own: the game never reads it, or another editor next to it edits it (a particle's texture rectangle,
/// edited with its page). The value is still copied, pasted and kept in overrides
/// </summary>
public class EditorHiddenAttribute : EditorParamWrapperBaseAttribute
{
    /// <summary>
    /// The value has no editor of its own
    /// </summary>
    public EditorHiddenAttribute()
    {
    }
}
