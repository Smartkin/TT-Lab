using System;
using System.Linq;
using System.Runtime.CompilerServices;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Object;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;

namespace TT_Lab.ViewModels.Editors.PropertyGraph.Fields;

// An instance linked to another object is fitted for it
internal sealed class ObjectInstanceDataFields : LinkedFieldSet<ObjectInstanceData>
{
    public ObjectInstanceDataFields()
    {
        Link(nameof(ObjectInstanceData.ObjectId), nameof(ObjectInstanceData.ObjectId), new ObjectChange());
    }

    /// <summary>
    /// What an instance of another object needs: its properties filled up to what the new object's type keeps with the object's template
    /// values (all of them and its state for an instance without any), a character's first integer a playable character, the positions and
    /// paths taken out for a type that follows none. Part of the link's step
    /// </summary>
    private sealed class ObjectChange : IFieldChange
    {
        // The object each instance's node had: a node's Changed also comes when a value above it gets replaced, nothing changes then
        private static readonly ConditionalWeakTable<PropertyNode, LabURI> Objects = new();

        public void Linked(PropertyNode listeningNode, PropertyNode changedNode)
        {
            Objects.AddOrUpdate(listeningNode, changedNode.GetValue<LabURI>() ?? LabURI.Empty);
        }

        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
        {
            var linked = changedNode.GetValue<LabURI>() ?? LabURI.Empty;
            var previous = Objects.TryGetValue(listeningNode, out var known) ? known : null;
            Objects.AddOrUpdate(listeningNode, linked);
            if (previous == linked || listeningNode.Target is not ObjectInstanceData data || data.ObjectId == LabURI.Empty || listeningNode.Parent is not { } owner)
            {
                return;
            }

            // A chunk's document links its own version of an object it shares with other chunks
            var objectAsset = listeningNode.Find("[data]")?.Target as IAsset ?? AssetManager.Get().GetAsset(data.ObjectId);
            if (objectAsset?.GetData<GameObjectData>() is not { } gameObject || ObjectTypes.Of(gameObject.Type) is not { } rules)
            {
                return;
            }

            PropertyNode? Node(string name) => owner.Children.FirstOrDefault(child => child.Name == name);
            var hadNone = data.TaggedProperties.Count == 0 && data.FloatProperties.Count == 0 && data.IntProperties.Count == 0;
            var template = gameObject.TaggedProperties.Select(value => value.Bits).ToList();
            var (tagged, floats, ints) = ObjectTypes.Fit(gameObject.Type, data.TaggedProperties.Select(value => value.Bits).ToList(), data.FloatProperties,
                data.IntProperties, template, gameObject.FloatProperties, gameObject.IntProperties);
            if (gameObject.Type == ITwinObject.ObjectType.Character && !ObjectTypes.IsPlayableCharacter(ints[ObjectTypes.CharacterKindProperty]))
            {
                var kind = gameObject.IntProperties.Count > ObjectTypes.CharacterKindProperty ? gameObject.IntProperties[ObjectTypes.CharacterKindProperty] : -1;
                ints[ObjectTypes.CharacterKindProperty] = ObjectTypes.IsPlayableCharacter(kind) ? kind : ObjectTypes.CharacterNone;
            }

            PropertyNodeLists.SetElements(Node(nameof(ObjectInstanceData.TaggedProperties)), tagged.Select(bits => new TaggedProperty(bits)).ToList());
            PropertyNodeLists.SetElements(Node(nameof(ObjectInstanceData.FloatProperties)), floats);
            PropertyNodeLists.SetElements(Node(nameof(ObjectInstanceData.IntProperties)), ints);
            if (hadNone)
            {
                var hasTemplate = template.Count > 0 || gameObject.FloatProperties.Count > 0 || gameObject.IntProperties.Count > 0;
                Node(nameof(ObjectInstanceData.StateFlags))?.SetValue(hasTemplate ? gameObject.InstanceStateFlags : rules.State);
            }

            if (!rules.HasWaypoints)
            {
                PropertyNodeLists.SetElements(Node(nameof(ObjectInstanceData.Positions)), Array.Empty<LabURI>());
                PropertyNodeLists.SetElements(Node(nameof(ObjectInstanceData.Paths)), Array.Empty<LabURI>());
            }
        }
    }
}
