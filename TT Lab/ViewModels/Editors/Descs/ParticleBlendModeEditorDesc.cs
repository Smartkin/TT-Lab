using TT_Lab.AssetData.Instance.Particle;

namespace TT_Lab.ViewModels.Editors.Descs;

/// <summary>
/// A particle system's blend mode picked by what the game does with it
/// </summary>
internal record ParticleBlendModeEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new ChoiceFieldViewModel(Document, Node, ParticleBlendModes.Modes, ParticleBlendModes.FindMode);
}

/// <summary>
/// The list the game draws a particle system from
/// </summary>
internal record ParticleDrawListEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new ChoiceFieldViewModel(Document, Node, ParticleBlendModes.DrawLists, ParticleBlendModes.FindDrawList);
}
