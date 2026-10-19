using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;

namespace TT_Lab.Tests.Editor;

// What the game reads is the core's data, a ReadRule of the field's owner named by [ReadWhen] with the field it goes by, and the inspector
// grays the field out while its rule says the game doesn't read it (ReadRuleChange)
public sealed class ReadRuleTests
{
    public sealed class Switched
    {
        [Editable] public bool On { get; set; }

        [Editable] [ReadWhen(typeof(ReadWhileOn), nameof(On))] public int Value { get; set; }

        [Editable] [ReadWhen(typeof(ReadInHolder), nameof(On))] public int HeldValue { get; set; }

        [Editable] [ReadWhen(typeof(HoldersRule), nameof(On))] public int OtherOwnersValue { get; set; }
    }

    public sealed class Holder
    {
        [Editable] public Switched Inner { get; set; } = new();
    }

    private sealed class ReadWhileOn : ReadRule<Switched>
    {
        protected override bool IsRead(Switched owner) => owner.On;
    }

    // Read whatever the switch says while a holder has it
    private sealed class ReadInHolder : ReadRule<Switched>
    {
        protected override bool IsRead(Switched owner) => owner.On;

        protected override bool IsRead(Switched owner, object? container) => container is Holder || IsRead(owner);
    }

    // Of another owner: asked of a Switched, its cast would throw
    private sealed class HoldersRule : ReadRule<Holder>
    {
        protected override bool IsRead(Holder owner) => false;
    }

    private static PropertyGraph GraphOf(object value)
    {
        var tracker = new PropertyGraphTracker();
        return new PropertyGraph(PropertyGraphBuilder.BuildNode(value, null, "Root", tracker), tracker);
    }

    private static bool Grayed(PropertyGraph graph, string path) => graph.Find(path)!.IsReadOnly;

    [Fact]
    public void AFieldIsGrayedOutWhileItsRuleSaysTheGameDoesNotReadIt()
    {
        var reactor = Assert.Single(DocumentMetadataCache.Get<Switched>().Properties.Single(property => property.PropertyInfo.Name == nameof(Switched.Value))
            .FieldReactors[nameof(Switched.On)]);
        Assert.IsType<ReadWhileOn>(Assert.IsType<ReadRuleChange>(reactor).Rule);
        Assert.Equal(typeof(Switched), ((ReadRuleChange)reactor).Rule.OwnerType);

        var graph = GraphOf(new Switched());
        Assert.True(Grayed(graph, "Root.Value"));
        graph.Find("Root.On")!.SetValue(true);
        Assert.False(Grayed(graph, "Root.Value"));
        graph.Find("Root.On")!.SetValue(false);
        Assert.True(Grayed(graph, "Root.Value"));
        Assert.False(Grayed(graph, "Root.On"));
    }

    [Fact]
    public void ARuleKnowsWhatTheOwnerIsIn()
    {
        Assert.True(Grayed(GraphOf(new Switched()), "Root.HeldValue"));
        Assert.False(Grayed(GraphOf(new Holder()), "Root.Inner.HeldValue"));
        Assert.True(Grayed(GraphOf(new Holder()), "Root.Inner.Value"));
    }

    [Fact]
    public void ARuleOfAnotherOwnerLeavesTheFieldAsItIs()
    {
        var graph = GraphOf(new Switched());
        Assert.False(Grayed(graph, "Root.OtherOwnersValue"));
        graph.Find("Root.On")!.SetValue(true);
        Assert.False(Grayed(graph, "Root.OtherOwnersValue"));
    }

    // The camera subtypes' rules are the core's, the foreign types get them through ForeignPropertyAttributes
    [Fact]
    public void TheCameraSubtypesGrayOutWhatTheirSettingsLeaveUnread()
    {
        var boss = GraphOf(new BossCamera());
        string[] curves = [nameof(BossCamera.RadiusBlend), nameof(BossCamera.NearHeightOffset), nameof(BossCamera.FarHeightOffset), nameof(BossCamera.DistanceIncludesHeight)];
        Assert.All(curves, field => Assert.True(Grayed(boss, $"Root.{field}"), field));
        boss.Find("Root.UsesDistanceCurves")!.SetValue(true);
        Assert.All(curves, field => Assert.False(Grayed(boss, $"Root.{field}"), field));
        Assert.True(Grayed(boss, "Root.FollowRate"));

        var line = GraphOf(new CameraLine());
        Assert.True(Grayed(line, "Root.FollowRate"));
        line.Find("Root.Follow")!.SetValue(CameraSubBase.FollowMode.AtRate);
        Assert.False(Grayed(line, "Root.FollowRate"));

        var spline = GraphOf(new CameraSpline());
        Assert.True(Grayed(spline, "Root.Offset"));
        spline.Find("Root.SplineFlags.TakesOffset")!.SetValue(true);
        Assert.False(Grayed(spline, "Root.Offset"));
    }
}
