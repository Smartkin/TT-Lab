using Splat;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.ViewModels.Editors.Instance;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.AgentLab;

namespace TT_Lab.AgentLab;

/// <summary>
/// Opens what a script's reference found (Ctrl+click or F12 in the code editor, a blueprint's fields and its cards' lines): a default
/// particle system in the default chunk's inspector, anything else in its editor
/// </summary>
internal static class ScriptTargets
{
    /// <param name="owner">The asset whose script names the target, which tells a particle system's version</param>
    /// <param name="target">What the reference found</param>
    public static void Open(IAsset? owner, ScriptTarget target)
    {
        if (target.Kind == AgentLabReferenceKind.ParticleSystem)
        {
            if (target.Asset is DefaultParticles defaults && owner != null && target.SystemIndex is { } index)
            {
                ParticleSystemFieldViewModel.ShowDefaultSystem(owner, defaults, index);
            }

            return;
        }

        Locator.Current.GetService<ILabManager>()?.OpenEditor(target.Asset);
    }
}
