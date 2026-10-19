namespace TT_Lab.Attributes.EditorParamWrappers;

// Another caption and hint for the property in the editors of what it means something else in (found like EditorHiddenIn finds them)
public class EditorCaptionInAttribute(string editorName, string? caption = null, string? hint = null) : EditorParamWrapperBaseAttribute
{
    public string EditorName => editorName;
    public string? Caption => caption;
    public string? Hint => hint;
}
