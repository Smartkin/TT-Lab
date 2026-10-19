using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;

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

    // A list's item caption prefix is a parameter its editors get, never written into the metadata every editor of the list shares and the
    // cache keeps: the Replace links dialogue captioned a chunk link by the metadata's parameters, which only had the prefix once an editor
    // of the list had been made
    [AvaloniaFact]
    public void AnItemCaptionPrefixIsTheEditorsParameterNotTheMetadatas()
    {
        var links = _project.Add(new ChunkLinks { Chunk = "default" }, "Links");
        var data = new ChunkLinksData(links) { Links = [new ChunkLink()] };
        links.SetData(data);

        // Of metadata no editor was ever made of
        var fresh = new DocumentMetadata(typeof(ChunkLinksData)).Properties.Single(property => property.PropertyInfo.Name == nameof(ChunkLinksData.Links));
        var freshList = PropertyGraphBuilder.BuildNode(data, fresh, "Root.Links", new PropertyGraphTracker());
        Assert.Equal("Chunk Link 0", DocumentCollectionViewModel.CaptionOf(freshList, freshList.Children[0]));

        var document = new DocumentViewModel(links);
        document.Initialize();
        var list = document.PropertyGraph.Find("Root.AssetData.Links")!;
        Assert.Equal("Chunk Link", EditorDescRegistry.GetDesc(document, list).Construct().GetEditorParameter<string>(EditorParams.ItemCaptionPrefix));
        Assert.Equal("Chunk Link", EditorDescRegistry.GetDesc(document, list.Children[0]).Construct().GetEditorParameter<string>(EditorParams.ItemCaptionPrefix));
        Assert.DoesNotContain(EditorParams.ItemCaptionPrefix, list.Metadata!.EditorParams.Keys);
        Assert.DoesNotContain(EditorParams.ItemCaptionPrefix, list.Children[0].Metadata!.EditorParams.Keys);

        // The dialogue's tree has the link's element captioned like its list shows it
        var tree = LinkReplacement.Find(document, document.PropertyGraph.Root);
        var element = Assert.Single(Assert.Single(tree.Branches, branch => branch.Caption == "Links").Branches);
        Assert.Equal("Chunk Link 0", element.Caption);
        Assert.Equal("Path", Assert.Single(element.Links).Caption);
    }

    // A plugin's applier writing its editor's parameters gets a copy of them: the metadata's are every editor's of the property, and the
    // cache keeps them (an attribute giving a parameter is registered with RegisterParameter)
    [AvaloniaFact]
    public void APluginsApplierWritesItsEditorsParametersNotTheMetadatas()
    {
        var path = _project.Add(new AiPath { Chunk = "default", LayoutID = 6 }, "AI Path");
        path.SetData(new AiPathData(path));
        var editor = Editor(path, "Root.AssetData.Flags");
        var metadata = editor.Property.Metadata!.EditorParams;
        Assert.Same(metadata, editor.EditorParameters);
        var plugin = new PluginInfo("tests.applier", "Applier", "1.0.0", 1, string.Empty, PluginSource.Installed);
        using (ExtensionLedger.EnterScope(plugin))
        {
            EditorAttributeAppliers.Register<PluginWrapperAttribute>((_, node) => node.EditorParameters["tests.applier/written"] = true);
        }

        try
        {
            EditorAttributeAppliers.Apply(new PluginWrapperAttribute(), editor);

            Assert.True(editor.GetEditorParameter<bool>("tests.applier/written"));
            Assert.DoesNotContain("tests.applier/written", metadata.Keys);
            Assert.All(metadata, parameter => Assert.Equal(parameter.Value, editor.EditorParameters[parameter.Key]));
        }
        finally
        {
            ExtensionLedger.Revoke(plugin);
        }

        Assert.False(EditorAttributeAppliers.Applies(typeof(PluginWrapperAttribute)));
    }

    // What a desc gives its editor (a link opening in the inspector) stays under the property's own parameters, which were set over it whole
    [AvaloniaFact]
    public void ADescsOwnParametersStayUnderThePropertys()
    {
        var path = _project.Add(new AiPath { Chunk = "default", LayoutID = 6 }, "AI Path");
        path.SetData(new AiPathData(path));
        var document = new DocumentViewModel(path);
        document.Initialize();
        var node = document.PropertyGraph.Find("Root.AssetData.PathBegin")!;

        var editor = (Assert.IsType<UriLinkEditorDesc>(EditorDescRegistry.GetDesc(document, node)) with { OpenInInspector = true }).Construct();

        Assert.True(editor.GetEditorParameter(UriLinkViewModel.OpenInInspector, false));
        Assert.Equal(typeof(AiPosition), editor.GetEditorParameter<Type>(EditorParams.BrowseType));
        Assert.DoesNotContain(UriLinkViewModel.OpenInInspector, node.Metadata!.EditorParams.Keys);
    }

    private sealed class PluginWrapperAttribute : EditorParamWrapperBaseAttribute;
}
