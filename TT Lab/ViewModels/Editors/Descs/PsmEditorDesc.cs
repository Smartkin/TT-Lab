using TT_Lab.ViewModels.Editors.Global;

namespace TT_Lab.ViewModels.Editors.Descs;

internal record PsmEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new PsmEditorViewModel(Document, Node);
}
