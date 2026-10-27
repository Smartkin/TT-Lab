namespace TT_Lab.ViewModels.Editors.Descs;

internal record RenderBucketEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new RenderBucketFieldViewModel(Document, Node);
}
