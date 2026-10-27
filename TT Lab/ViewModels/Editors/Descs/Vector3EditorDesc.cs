namespace TT_Lab.ViewModels.Editors.Descs;

internal record Vector3EditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new Vector3FieldViewModel(Document, Node);
}