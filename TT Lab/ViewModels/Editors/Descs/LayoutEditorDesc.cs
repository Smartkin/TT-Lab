namespace TT_Lab.ViewModels.Editors.Descs;

internal record LayoutEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new LayoutFieldViewModel(Document, Node);
}
