namespace TT_Lab.Attributes.EditorParamWrappers;

// Hidden in the editors of what the property means nothing in: under a node whose name has the editor's name in it, or is it without a
// partial comparison
public class EditorHiddenInAttribute(string editorName, bool partialComparison = true) : EditorParamWrapperBaseAttribute
{
    public string EditorName => editorName;
    public bool PartialComparison => partialComparison;
}
