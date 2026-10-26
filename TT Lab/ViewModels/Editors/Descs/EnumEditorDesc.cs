namespace TT_Lab.ViewModels.Editors.Descs;

internal record EnumEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new EnumFieldViewModel(Document, Node);
}