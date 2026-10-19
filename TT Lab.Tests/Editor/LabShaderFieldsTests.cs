using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.Tests.Editor;

// What the game reads of a shader's values is the core's, read rules of the shader ([ReadWhen]), what its integer and floats are for the
// editor's: TT Lab's LabShaderFields shows them for the shader's type (MaterialEditorTests shows the inspector following them)
public sealed class LabShaderFieldsTests
{
    private static PropertyGraph GraphOf(LabShader shader)
    {
        var tracker = new PropertyGraphTracker();
        return new PropertyGraph(PropertyGraphBuilder.BuildNode(shader, null, "Root", tracker), tracker);
    }

    private static NodePresentation? Shown(PropertyGraph graph, string path) => graph.Find(path)!.Presentation;

    private static bool Grayed(PropertyGraph graph, string path) => graph.Find(path)!.IsReadOnly;

    [Fact]
    public void TheParamsFollowTheShadersTypeThroughTheLinkedFields()
    {
        var properties = DocumentMetadataCache.Get<LabShader>().Properties;
        foreach (var name in new[] { nameof(LabShader.IntParam), nameof(LabShader.FloatParam) })
        {
            var reactor = Assert.Single(properties.Single(property => property.PropertyInfo.Name == name).FieldReactors[nameof(LabShader.ShaderType)]);
            Assert.Contains(LinkedFields.Of(typeof(LabShader).GetProperty(name)!), link => link.Change == reactor);
        }

        var graph = GraphOf(new LabShader { ShaderType = TwinShader.Type.StandardLit });
        Assert.True(Shown(graph, "Root.IntParam")!.IsHidden);
        Assert.True(Shown(graph, "Root.FloatParam")!.IsHidden);

        graph.Find("Root.ShaderType")!.SetValue(TwinShader.Type.WaveDeformation);
        Assert.True(Shown(graph, "Root.IntParam")!.IsHidden);
        Assert.Equal("Waves", Shown(graph, "Root.FloatParam")!.Caption);
        Assert.Equal("Amplitude", Shown(graph, "Root.FloatParam[1]")!.Caption);
        Assert.True(Shown(graph, "Root.FloatParam[2]")!.IsHidden);
    }

    // The animation's color track sets the shader color every frame while it drives the color, which only an animation can
    [Fact]
    public void TheShaderColorIsGrayedOutWhileTheAnimationDrivesIt()
    {
        var reactors = DocumentMetadataCache.Get<LabShader>().Properties.Single(property => property.PropertyInfo.Name == nameof(LabShader.ShaderColor)).FieldReactors;
        Assert.All(reactors.Values.SelectMany(changes => changes), reactor => Assert.IsAssignableFrom<ReadRule<LabShader>>(Assert.IsType<ReadRuleChange>(reactor).Rule));

        var graph = GraphOf(new LabShader());
        Assert.True(Grayed(graph, "Root.AnimationDrivesColor"));
        Assert.False(Grayed(graph, "Root.ShaderColor"));

        graph.Find("Root.Animation")!.SetValue(ShaderAnimationTracks.Create());
        Assert.False(Grayed(graph, "Root.AnimationDrivesColor"));
        Assert.False(Grayed(graph, "Root.ShaderColor"));

        graph.Find("Root.AnimationDrivesColor")!.SetValue(true);
        Assert.True(Grayed(graph, "Root.ShaderColor"));

        graph.Find("Root.Animation")!.SetValue(null);
        Assert.True(Grayed(graph, "Root.AnimationDrivesColor"));
        Assert.False(Grayed(graph, "Root.ShaderColor"));
    }
}
