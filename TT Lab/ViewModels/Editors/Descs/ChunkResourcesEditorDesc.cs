namespace TT_Lab.ViewModels.Editors.Descs;

internal record ChunkResourcesEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new ChunkResourcesTreeViewModel(Document, Node);
}
