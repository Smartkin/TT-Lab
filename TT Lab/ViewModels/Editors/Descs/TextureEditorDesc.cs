using TT_Lab.ViewModels.Editors.Graphics;

namespace TT_Lab.ViewModels.Editors.Descs;

internal record TextureEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new TextureViewModel(Document, Node);
}