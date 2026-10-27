namespace TT_Lab.Attributes.EditorParamWrappers;

/// <summary>
/// Hidden in the editors of what the property means nothing in: under a node whose name has the editor's name in it, or is it without a
/// partial comparison
/// </summary>
/// <param name="editorName">The name of the node the property is under</param>
/// <param name="partialComparison">Whether the node's name only has to contain it</param>
public class EditorHiddenInAttribute(string editorName, bool partialComparison = true) : EditorParamWrapperBaseAttribute
{
    /// <summary>
    /// The name of the node the property is under
    /// </summary>
    public string EditorName => editorName;

    /// <summary>
    /// Whether the node's name only has to contain it
    /// </summary>
    public bool PartialComparison => partialComparison;
}
