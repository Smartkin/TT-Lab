using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Common.Particles;

namespace TT_Lab.ViewModels.Editors.PropertyGraph.Fields;

// An emitter's bounce values are grayed out by the generator of the system it plays. No read rule of the core: the system is found among
// the particles the emitter is in, which only the graph knows (a rule's container is the emitters' list)
internal sealed class ParticleSystemInstanceFields : LinkedFieldSet<ParticleSystemInstance>
{
    public ParticleSystemInstanceFields()
    {
        Link(nameof(ParticleSystemInstance.BouncePlaneAngle), nameof(ParticleSystemInstance.Name), new BounceRead());
        Link(nameof(ParticleSystemInstance.PlaneOffset), nameof(ParticleSystemInstance.Name), new BounceRead());
        Link(nameof(ParticleSystemInstance.BounceFactor), nameof(ParticleSystemInstance.Name), new BounceRead());
    }

    private sealed class BounceRead : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode changed) => FollowPlayedSystem(listener);

        public void Linked(PropertyNode listener, PropertyNode changed) => FollowPlayedSystem(listener);
    }

    // The bounce values are read while the system the emitter plays bounces (GenParticle_Bounce, GenParticle_BounceXZ), the angle only
    // by the vertical plane's; an emitter whose system isn't found has nothing grayed out
    internal static void FollowPlayedSystem(PropertyNode field)
    {
        if (field.Target is not ParticleSystemInstance emitter || field.Name is not (nameof(ParticleSystemInstance.BouncePlaneAngle)
                or nameof(ParticleSystemInstance.PlaneOffset) or nameof(ParticleSystemInstance.BounceFactor)))
        {
            return;
        }

        var sort = ParticlesOf(field)?.FindSystem(emitter.Name)?.System.GenSort;
        field.IsReadOnly = sort != null && (field.Name == nameof(ParticleSystemInstance.BouncePlaneAngle)
            ? sort != TwinParticleSystem.GenSortType.BounceXZ
            : sort is not (TwinParticleSystem.GenSortType.Bounce or TwinParticleSystem.GenSortType.BounceXZ));
    }

    private static ParticleData? ParticlesOf(PropertyNode node)
    {
        for (var parent = node.Parent; parent != null; parent = parent.Parent)
        {
            if (parent.Target is ParticleData particles)
            {
                return particles;
            }
        }

        return null;
    }
}
