namespace TT_Lab.ViewModels.Editors.Descs;

internal record CollectionEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new DocumentCollectionViewModel(Document, Node);
}