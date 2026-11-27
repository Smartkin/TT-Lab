using System.Runtime.CompilerServices;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.Cutscenes;
using Enums = Twinsanity.TwinsanityInterchange.Enumerations.Enums;

namespace TT_Lab.ViewModels.Editors.PropertyGraph.Fields;

// What a cutscene's queuing object and Plays once give its actors and its queuing instance, part of the edit's step
internal sealed class CutsceneDataFields : LinkedFieldSet<CutsceneData>
{
    public CutsceneDataFields()
    {
        Link(nameof(CutsceneData.PreviewInstance), nameof(CutsceneData.PlaysOnce), new PlaysOnceChange());
        Link(nameof(CutsceneData.Actors), nameof(CutsceneData.QueuingObject), new QueuingObjectChange());
    }

    /// <summary>
    /// The queuing instance's flags follow Plays once (<see cref="CutsceneFiles.PlaysOnceFlags"/>): the template tests the flag, the game sets it
    /// at the cutscene's end. It was a step of its own after the one of Plays once
    /// </summary>
    private sealed class PlaysOnceChange : IFieldChange
    {
        // What each document's Plays once was: a node's Changed also comes when a value above it gets replaced, nothing changes then
        private static readonly ConditionalWeakTable<PropertyNode, StrongBox<bool>> Values = new();

        public void Linked(PropertyNode listeningNode, PropertyNode changedNode)
        {
            Values.AddOrUpdate(listeningNode, new StrongBox<bool>(changedNode.GetValue() is true));
        }

        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
        {
            var playsOnce = changedNode.GetValue() is true;
            var had = Values.TryGetValue(listeningNode, out var known) ? known.Value : (bool?)null;
            Values.AddOrUpdate(listeningNode, new StrongBox<bool>(playsOnce));
            if (had == playsOnce)
            {
                return;
            }

            var flags = listeningNode.FindChild("[data]")?.FindChild($".{nameof(SerializableAsset.AssetData)}")?.FindChild($".{nameof(ObjectInstanceData.StateFlags)}");
            if (flags?.GetValue() is not Enums.InstanceState state)
            {
                return;
            }

            var wanted = playsOnce ? state | CutsceneFiles.PlaysOnceFlags : state & ~CutsceneFiles.PlaysOnceFlags;
            if (wanted != state)
            {
                flags.SetValue(wanted);
            }

            if (playsOnce && listeningNode.Target is CutsceneData data && listeningNode.Parent?.Target is Cutscene cutscene)
            {
                CutsceneQueuing.WarnFlagSlots(cutscene, data);
            }
        }
    }

    /// <summary>
    /// A cutscene given its queuing object (or another one) gives it every actor's model in its model slots and the actors their slots: actors
    /// added before it had one have none (-1), and the build refused every one of them
    /// </summary>
    private sealed class QueuingObjectChange : IFieldChange
    {
        private static readonly ConditionalWeakTable<PropertyNode, LabURI> Objects = new();

        public void Linked(PropertyNode listeningNode, PropertyNode changedNode)
        {
            Objects.AddOrUpdate(listeningNode, changedNode.GetValue<LabURI>() ?? LabURI.Empty);
        }

        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
        {
            var queuing = changedNode.GetValue<LabURI>() ?? LabURI.Empty;
            var had = Objects.TryGetValue(listeningNode, out var known) ? known : null;
            Objects.AddOrUpdate(listeningNode, queuing);
            if (had == queuing || changedNode.FindChild("[data]")?.FindChild($".{nameof(SerializableAsset.AssetData)}") is not { } queuingData ||
                queuingData.GetValue() is not GameObjectData)
            {
                return;
            }

            foreach (var actorNode in listeningNode.Children)
            {
                if (actorNode.GetValue() is not CutsceneActor actor || actor.Ogi == LabURI.Empty)
                {
                    continue;
                }

                var slot = CutsceneEdits.SlotFor(queuingData, actor.Ogi);
                if (actor.ModelSlot != slot)
                {
                    actorNode.FindChild($".{nameof(CutsceneActor.ModelSlot)}")?.SetValue(slot);
                }
            }
        }
    }
}
