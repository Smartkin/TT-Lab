namespace TT_Lab.Attributes.EditorParamWrappers;

// What the list's elements are captioned with before their index
public class EditorCollectionItemPrefixAttribute(string caption) : EditorParamWrapperBaseAttribute
{
    public string Caption => caption;
}
