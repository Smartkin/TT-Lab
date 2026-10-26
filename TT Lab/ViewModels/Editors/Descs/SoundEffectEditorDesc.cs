using TT_Lab.ViewModels.Editors.Code;

namespace TT_Lab.ViewModels.Editors.Descs;

internal record SoundEffectEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new SoundEffectViewModel(Document, Node);
}