namespace TT_Lab.Attributes.EditorParamWrappers;

/// <summary>
/// Another caption and hint for the property in the editors of what it means something else in, found like
/// <see cref="EditorHiddenInAttribute"/> finds them (a camera's trigger kind is its priority)
/// </summary>
/// <param name="editorName">The name of the node the property is under, matched in part</param>
/// <param name="caption">The caption there, the property's own when null</param>
/// <param name="hint">The hint there, the property's own when null</param>
public class EditorCaptionInAttribute(string editorName, string? caption = null, string? hint = null) : EditorParamWrapperBaseAttribute
{
    /// <summary>
    /// The name of the node the property is under, matched in part
    /// </summary>
    public string EditorName => editorName;

    /// <summary>
    /// The caption there, the property's own when null
    /// </summary>
    public string? Caption => caption;

    /// <summary>
    /// The hint there, the property's own when null
    /// </summary>
    public string? Hint => hint;
}
