namespace TT_Lab.ViewModels.Editors.Descs;

internal record VectorCharacterDataEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new VectorCharacterDataViewModel(Document, Node);
}