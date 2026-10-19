using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Tests.Editor;

// Fields following others that the data can't name itself, what their changes do being the editor's: a set of linked fields per owner type,
// TT Lab's found in its assembly, a plugin's registered
public sealed class LinkedFieldsTests
{
    // Once for the run: a set registered twice fails an assertion
    static LinkedFieldsTests()
    {
        LinkedFields.Register(new OwnerFields());
        LinkedFields.Register(new OwnFields());
    }

    public class Owner
    {
        [Editable] public int Source { get; set; }

        [Editable] public int Follower { get; set; }

        [Editable] public int Bystander { get; set; }
    }

    public sealed class DerivedOwner : Owner;

    public sealed class OwnLinksOwner : Owner;

    public sealed class LateOwner
    {
        [Editable] public int Source { get; set; }

        [Editable] public int Follower { get; set; }
    }

    private sealed class Copies : IFieldChange
    {
        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode) => listeningNode.SetValue(changedNode.GetValue());
    }

    private sealed class Doubles : IFieldChange
    {
        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode) => listeningNode.SetValue((int)changedNode.GetValue()! * 2);
    }

    private sealed class OwnerFields : LinkedFieldSet<Owner>
    {
        public OwnerFields()
        {
            Link(nameof(Owner.Follower), nameof(Owner.Source), new Copies());
        }
    }

    private sealed class OwnFields : LinkedFieldSet<OwnLinksOwner>
    {
        public OwnFields()
        {
            Link(nameof(Owner.Follower), nameof(Owner.Source), new Doubles());
        }
    }

    private sealed class LateFields : LinkedFieldSet<LateOwner>
    {
        public LateFields()
        {
            Link(nameof(LateOwner.Follower), nameof(LateOwner.Source), new Copies());
        }
    }

    private abstract class UnmadeFields : LinkedFieldSet<Owner>;

    private static PropertyMetadata Property(DocumentMetadata metadata, string name) => metadata.Properties.Single(property => property.PropertyInfo.Name == name);

    private static PropertyGraph GraphOf(object value)
    {
        var tracker = new PropertyGraphTracker();
        return new PropertyGraph(PropertyGraphBuilder.BuildNode(value, null, "Root", tracker), tracker);
    }

    [Fact]
    public void ASetLinksThePropertiesOfItsOwner()
    {
        var metadata = DocumentMetadataCache.Get<Owner>();
        Assert.IsType<Copies>(Assert.Single(Property(metadata, nameof(Owner.Follower)).FieldReactors[nameof(Owner.Source)]));
        Assert.Empty(Property(metadata, nameof(Owner.Source)).FieldReactors);
        Assert.Empty(Property(metadata, nameof(Owner.Bystander)).FieldReactors);

        var owner = new Owner();
        GraphOf(owner).Find("Root.Source")!.SetValue(5);
        Assert.Equal(5, owner.Follower);
        Assert.Equal(0, owner.Bystander);
    }

    [Fact]
    public void ASubclassHasItsBaseClassLinksUnlessItHasItsOwn()
    {
        Assert.IsType<Copies>(Assert.Single(Property(DocumentMetadataCache.Get<DerivedOwner>(), nameof(Owner.Follower)).FieldReactors[nameof(Owner.Source)]));
        Assert.IsType<Doubles>(Assert.Single(Property(DocumentMetadataCache.Get<OwnLinksOwner>(), nameof(Owner.Follower)).FieldReactors[nameof(Owner.Source)]));

        var owner = new OwnLinksOwner();
        GraphOf(owner).Find("Root.Source")!.SetValue(3);
        Assert.Equal(6, owner.Follower);
    }

    // A plugin's set registered once documents were opened: the metadata made before it is made again
    [Fact]
    public void ASetRegisteredLaterIsInTheMetadataMadeAfterIt()
    {
        var before = DocumentMetadataCache.Get<LateOwner>();
        Assert.Empty(Property(before, nameof(LateOwner.Follower)).FieldReactors);

        LinkedFields.Register(new LateFields());

        var after = DocumentMetadataCache.Get<LateOwner>();
        Assert.NotSame(before, after);
        Assert.IsType<Copies>(Assert.Single(Property(after, nameof(LateOwner.Follower)).FieldReactors[nameof(LateOwner.Source)]));
    }

    [Fact]
    public void EverySetOfAnAssemblyIsFoundAndTTLabsAreRegistered()
    {
        var found = LinkedFields.SetTypesIn(typeof(LinkedFieldsTests).Assembly);
        Assert.Contains(typeof(OwnerFields), found);
        Assert.Contains(typeof(OwnFields), found);
        Assert.Contains(typeof(LateFields), found);
        Assert.DoesNotContain(typeof(UnmadeFields), found);

        var registered = LinkedFields.Registered.Select(set => set.GetType()).ToList();
        Assert.All(LinkedFields.SetTypesIn(typeof(LinkedFields).Assembly), type => Assert.Contains(type, registered));
    }
}
