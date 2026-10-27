namespace TT_Lab.ViewModels.Editors.Descs;

internal record Vector2EditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new Vector2FieldViewModel(Document, Node);
}