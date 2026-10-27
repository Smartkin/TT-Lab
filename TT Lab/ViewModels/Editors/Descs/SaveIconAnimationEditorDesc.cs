using TT_Lab.ViewModels.Editors.Global;

namespace TT_Lab.ViewModels.Editors.Descs;

internal record SaveIconAnimationEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new SaveIconAnimationViewModel(Document, Node);
}
