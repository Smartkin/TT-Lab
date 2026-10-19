using System;
using System.Linq;
using System.Runtime.CompilerServices;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Object;
using TT_Lab.AssetData.Instance;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;

namespace TT_Lab.ViewModels.Editors.PropertyGraph.Fields;

// An object of another type gets what the type needs, its behaviour slots are captioned by what the game starts them with for its type
internal sealed class GameObjectDataFields : LinkedFieldSet<GameObjectData>
{
    public GameObjectDataFields()
    {
        Link(nameof(GameObjectData.Type), nameof(GameObjectData.Type), new TypeChange());
        Link(nameof(GameObjectData.BehaviourSlots), nameof(GameObjectData.Type), new SlotCaptions());
        Link(nameof(GameObjectData.BehaviourSlots), nameof(GameObjectData.BehaviourSlots), new SlotCaptions());
    }

    /// <summary>
    /// What an object of the type needs: its sub type the type's own when the old type's or one it can't have, the template values filled
    /// up to the class's share (the type's state with them when it had none), a model slot, a character's exit points and joint IDs, a
    /// graple's two joint IDs. Part of the type's step, undone with it
    /// </summary>
    private sealed class TypeChange : IFieldChange
    {
        // The type each object's node had: a node's Changed also comes when a value above it gets replaced, nothing changes then
        private static readonly ConditionalWeakTable<PropertyNode, StrongBox<ITwinObject.ObjectType>> Types = new();

        public void Linked(PropertyNode listeningNode, PropertyNode changedNode)
        {
            Types.AddOrUpdate(listeningNode, new StrongBox<ITwinObject.ObjectType>(changedNode.GetValue<ITwinObject.ObjectType>()));
        }

        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
        {
            var type = changedNode.GetValue<ITwinObject.ObjectType>();
            ITwinObject.ObjectType? previous = Types.TryGetValue(listeningNode, out var known) ? known.Value : null;
            Types.AddOrUpdate(listeningNode, new StrongBox<ITwinObject.ObjectType>(type));
            if (previous == type || listeningNode.Target is not GameObjectData data || listeningNode.Parent is not { } owner)
            {
                return;
            }

            PropertyNode? Node(string name) => owner.Children.FirstOrDefault(child => child.Name == name);
            if (!ObjectTypes.AllowsSubType(type, data.SubType) || previous is { } old && data.SubType == ObjectTypes.DefaultSubTypeOf(old))
            {
                Node(nameof(GameObjectData.SubType))?.SetValue(ObjectTypes.DefaultSubTypeOf(type));
            }

            if (data.ModelSlots.Count == 0)
            {
                Node(nameof(GameObjectData.ModelSlots))?.InsertElement(0, new ModelSlot());
            }

            if (ObjectTypes.Of(type) is not { } rules)
            {
                return;
            }

            var hadNone = data.TaggedProperties.Count == 0 && data.FloatProperties.Count == 0 && data.IntProperties.Count == 0;
            var (tagged, floats, ints) = ObjectTypes.Fit(type, data.TaggedProperties.Select(value => value.Bits).ToList(), data.FloatProperties, data.IntProperties);
            // Another object made a character would be the playable character its integer happens to be, standing in for Crash's
            if (type == ITwinObject.ObjectType.Character)
            {
                ints[ObjectTypes.CharacterKindProperty] = ObjectTypes.CharacterNone;
            }

            PropertyNodeLists.SetElements(Node(nameof(GameObjectData.TaggedProperties)), tagged.Select(bits => new TaggedProperty(bits)).ToList());
            PropertyNodeLists.SetElements(Node(nameof(GameObjectData.FloatProperties)), floats);
            PropertyNodeLists.SetElements(Node(nameof(GameObjectData.IntProperties)), ints);
            if (hadNone)
            {
                Node(nameof(GameObjectData.InstanceStateFlags))?.SetValue(rules.State);
            }

            if (type == ITwinObject.ObjectType.Character)
            {
                var (exitPoints, jointIds) = ObjectTypes.CharacterCounts(ObjectTypes.CharacterNone);
                Node(nameof(GameObjectData.ExitPointCount))?.SetValue(Math.Max(data.ExitPointCount, exitPoints));
                Node(nameof(GameObjectData.JointIdCount))?.SetValue(Math.Max(data.JointIdCount, jointIds));
            }
            else if (type == ITwinObject.ObjectType.Graple)
            {
                Node(nameof(GameObjectData.JointIdCount))?.SetValue(Math.Max(data.JointIdCount, (Byte)2));
            }
        }
    }

    /// <summary>
    /// Every slot captioned by what the game starts it with for the object's type (<see cref="BehaviourSlotEvents"/>), the ones only
    /// scripts start keep the list's caption. Follows the type and the list, a slot put in or taken out moves the ones after it
    /// </summary>
    private sealed class SlotCaptions : IFieldChange
    {
        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
        {
            if (listeningNode.Target is not GameObjectData data)
            {
                return;
            }

            foreach (var slot in listeningNode.Children)
            {
                slot.Presentation = BehaviourSlotEvents.Of(data.Type, slot.Index ?? 0) is { } slotEvent
                    ? new NodePresentation(false, $"{DocumentCollectionViewModel.CaptionOf(listeningNode, slot)} · {slotEvent.Name}", slotEvent.Hint)
                    : null;
            }
        }

        public void Linked(PropertyNode listeningNode, PropertyNode changedNode) => DataChanged(listeningNode, changedNode);
    }
}
