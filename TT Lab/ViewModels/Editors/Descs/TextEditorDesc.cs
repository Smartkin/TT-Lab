namespace TT_Lab.ViewModels.Editors.Descs;

internal record TextEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new TextFieldViewModel(Document, Node);
}