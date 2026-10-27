using TT_Lab.ViewModels.Editors.Instance;

namespace TT_Lab.ViewModels.Editors.Descs;

internal record ParticleCurveEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new ParticleCurveViewModel(Document, Node);
}

internal record ParticleGradientEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new ParticleGradientViewModel(Document, Node);
}

internal record ParticleTextureEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new ParticleTextureViewModel(Document, Node);
}
