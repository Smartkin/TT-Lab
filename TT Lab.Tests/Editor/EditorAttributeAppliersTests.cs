using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.Tests.Editor;

// The wrapper attributes are data, what they do to the editors of the properties they're on is TT Lab's (EditorAttributeAppliers)
[Collection(ProjectCollection.Name)]
public sealed class EditorAttributeAppliersTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private static DocumentNodeViewModel Editor(IAsset asset, string path)
    {
        var document = new DocumentViewModel(asset);
        document.Initialize();
        return EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find(path)!).Construct();
    }

    [Fact]
    public void EveryWrapperDoesSomething()
    {
        var wrappers = typeof(LabURI).Assembly.GetTypes().Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(EditorParamWrapperBaseAttribute))).ToList();
        Assert.NotEmpty(wrappers);
        Assert.All(wrappers, wrapper => Assert.True(EditorAttributeAppliers.Applies(wrapper), $"Nothing applies {wrapper.Name}"));
    }

    [AvaloniaFact]
    public void TheWrappersDoWhatTheySay()
    {
        // EditorHiddenIn and EditorCaptionIn: a camera's trigger sends no messages and its kind is its priority
        var camera = _project.Add(new Camera { Chunk = "default", LayoutID = 4 }, "Camera");
        camera.SetData(new CameraData(camera));
        var trigger = _project.Add(new Trigger { Chunk = "default", LayoutID = 0 }, "Trigger");
        trigger.SetData(new TriggerData(trigger));
        Assert.False(Editor(camera, "Root.AssetData.Trigger.OnEnterOnce").IsVisible);
        Assert.True(Editor(trigger, "Root.AssetData.OnEnterOnce").IsVisible);
        Assert.Equal("Priority", Editor(camera, "Root.AssetData.Trigger.Kind").Caption);
        Assert.Equal("Kind", Editor(trigger, "Root.AssetData.Kind").Caption);

        // EditorHiddenWhen: the default chunk's particles have no emitters
        var defaults = _project.Add(new DefaultParticles(), "Global Particles", package: _project.Project.GlobalPackagePS2);
        defaults.SetData(new DefaultParticleData(defaults));
        var particles = _project.Add(new Particles(), "Particles");
        particles.SetData(new ParticleData(particles));
        Assert.False(Editor(defaults, "Root.AssetData.ParticleInstances").IsVisible);
        Assert.True(Editor(particles, "Root.AssetData.ParticleInstances").IsVisible);

        // EditorReadOnly, EditorCollectionItemPrefix and EditorHidden
        var links = _project.Add(new ChunkLinks { Chunk = "default" }, "Links");
        links.SetData(new ChunkLinksData(links) { Links = [new ChunkLink()] });
        Assert.True(Editor(links, "Root.AssetData.Links[0].ObjectMatrix").IsReadOnly);
        Assert.False(Editor(links, "Root.AssetData.Links[0].ChunkMatrix").IsReadOnly);
        Assert.Equal("Chunk Link", Editor(links, "Root.AssetData.Links").GetEditorParameter<string>(EditorParams.ItemCaptionPrefix));
        var path = _project.Add(new AiPath { Chunk = "default", LayoutID = 6 }, "AI Path");
        path.SetData(new AiPathData(path));
        Assert.False(Editor(path, "Root.AssetData.ChunkA").IsVisible);
        Assert.True(Editor(path, "Root.AssetData.Flags").IsVisible);
    }
}
