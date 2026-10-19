using System.Linq;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Attributes;

namespace TT_Lab.ViewModels.Editors.PropertyGraph.Fields;

// A system's generator decides which bounce values of the emitters playing it the game reads
internal sealed class ParticleSystemFields : LinkedFieldSet<ParticleSystem>
{
    public ParticleSystemFields()
    {
        Link(nameof(ParticleSystem.GenSort), nameof(ParticleSystem.GenSort), new EmittersFollowGenerator());
    }

    // The emitters of the same particles gray out their bounce values by the generator of the system they play
    private sealed class EmittersFollowGenerator : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode changed)
        {
            var emitters = listener.Parent?.Parent?.Parent?.FindChild($".{nameof(ParticleData.ParticleInstances)}");
            if (emitters == null)
            {
                return;
            }

            foreach (var field in emitters.Children.SelectMany(emitter => emitter.Children))
            {
                ParticleSystemInstanceFields.FollowPlayedSystem(field);
            }
        }

        // The emitters follow on their own when they get linked, undo and redo replay the change
        public void Linked(PropertyNode listener, PropertyNode changed)
        {
            if (listener.Graph?.IsReplaying == true)
            {
                DataChanged(listener, changed);
            }
        }
    }
}
