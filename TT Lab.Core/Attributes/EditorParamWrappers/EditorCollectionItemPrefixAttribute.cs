namespace TT_Lab.Attributes.EditorParamWrappers;

/// <summary>
/// What the list's elements are captioned with before their index (<c>Slot 3</c>): the list editor's
/// <see cref="EditorParams.ItemCaptionPrefix"/>
/// </summary>
/// <param name="caption">The text before the index</param>
public class EditorCollectionItemPrefixAttribute(string caption) : EditorParamWrapperBaseAttribute
{
    /// <summary>
    /// The text before the index
    /// </summary>
    public string Caption => caption;
}
