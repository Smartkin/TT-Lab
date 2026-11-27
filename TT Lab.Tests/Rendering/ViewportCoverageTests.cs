using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Rendering.Providers;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Tests.Rendering;

// What a viewport shows of a document model comes from the provider registered for its class or the nearest of its base classes, nothing
// otherwise: a kind TT Lab shows that lost its provider would show nothing without a word, and one whose provider is a base class's the
// base's objects
[Collection(ProjectCollection.Name)]
public sealed class ViewportCoverageTests
{
    // The tests' context is never read: the made-up kinds' objects are names
    private static readonly ViewportContext Context = new(null!, null!, null!);

    static ViewportCoverageTests()
    {
        // The registry is the process's, the made-up kinds are registered once
        ViewportObjectProviders.Register(new DrawnObjects());
        ViewportObjectProviders.Register(new RedrawnObjects());
    }

    // Everything TT Lab shows in a viewport and the provider of its own making its objects
    public static TheoryData<Type, Type> ShownTypes => new()
    {
        { typeof(SerializableAsset), typeof(SerializableAssetObjects) },
        { typeof(LevelChunk), typeof(LevelChunkObjects) },
        { typeof(ParticleData), typeof(ParticleDataObjects) },
        { typeof(DefaultParticleData), typeof(DefaultParticleDataObjects) },
        { typeof(ObjectInstanceData), typeof(ObjectInstanceDataObjects) },
        { typeof(SceneryData), typeof(SceneryDataObjects) },
        { typeof(CameraData), typeof(CameraDataObjects) },
        { typeof(TriggerData), typeof(TriggerDataObjects) },
        { typeof(AiPathData), typeof(AiPathDataObjects) },
        { typeof(AiPositionData), typeof(AiPositionDataObjects) },
        { typeof(ChunkLinksData), typeof(ChunkLinksDataObjects) },
        { typeof(PathData), typeof(PathDataObjects) },
        { typeof(PositionData), typeof(PositionDataObjects) },
        { typeof(OGIData), typeof(OGIDataObjects) },
        { typeof(SaveIconData), typeof(SaveIconDataObjects) },
        { typeof(MaterialData), typeof(MaterialDataObjects) },
        { typeof(SkydomeData), typeof(SkydomeDataObjects) },
        { typeof(TT_Lab.AssetData.Cutscenes.CutsceneData), typeof(CutsceneDataObjects) },
    };

    // The object's property is the node its provider was given
    private static ViewportObject Named(string name, PropertyNode property) => new(null!, name, property);

    private static List<string> Names(IEnumerable<ViewportObject> objects) => objects.Select(viewportObject => viewportObject.DocumentName).ToList();

    // The provider registered for the type itself, not one of its base classes' (the default chunk's particles have their own, not the
    // particles')
    [Theory]
    [MemberData(nameof(ShownTypes))]
    public void EveryShownTypeHasAProviderOfItsOwn(Type type, Type provider)
    {
        Assert.IsType(provider, ViewportObjectProviders.ProviderFor(type));
    }

    // A provider TT Lab has is for a kind it shows: one the list doesn't have is a kind no test asks for
    [Fact]
    public void EveryProviderOfTtLabIsOfAShownType()
    {
        var listed = ShownTypes.Select(row => (Type)row[1]).ToList();

        Assert.Equal(listed.Count, listed.Distinct().Count());
        // Both by name, the order the registry finds them in
        Assert.Equal(listed.OrderBy(type => type.FullName, StringComparer.Ordinal), RegistryEntries<IViewportObjectProvider>.TypesIn(typeof(ViewportObjectProviders).Assembly));
    }

    // Every provider class TT Lab has is registered: one the registry can't make or take (no constructor without parameters, a provider of an
    // interface, a second one of a model) is only logged, the static constructor throwing would leave every scene without objects
    [Fact]
    public void TtLabsProvidersAreFoundInItsAssemblyOnce()
    {
        var assembly = typeof(ViewportObjectProviders).Assembly;
        var registered = ViewportObjectProviders.Registered.ToList();

        ViewportObjectProviders.RegisterFrom(assembly);

        var found = RegistryEntries<IViewportObjectProvider>.TypesIn(assembly);
        Assert.Contains(typeof(SerializableAssetObjects), found);
        Assert.Contains(typeof(LevelChunkObjects), found);
        Assert.All(found, type => Assert.Contains(registered, provider => provider.GetType() == type));
        Assert.IsType<SerializableAssetObjects>(ViewportObjectProviders.ProviderFor(typeof(SerializableAsset)));
        Assert.IsType<LevelChunkObjects>(ViewportObjectProviders.ProviderFor(typeof(LevelChunk)));
        // Searched again, the assembly's providers are the ones it had
        Assert.All(registered, provider => Assert.Same(provider, ViewportObjectProviders.ProviderFor(provider.ModelType)));
    }

    [Fact]
    public void TheProviderOfTheNearestClassUpTheChainMakesTheObjects()
    {
        Assert.Equal(["drawn Plain"], Names(ViewportObjectProviders.Of(new Drawn(null!, "Plain"), Context, null!)));
        Assert.Equal(["drawn Kept"], Names(ViewportObjectProviders.Of(new KeptDrawn(null!, "Kept"), Context, null!)));
        Assert.Equal(["redrawn Own"], Names(ViewportObjectProviders.Of(new Redrawn(null!, "Own"), Context, null!)));
    }

    // The core's data has no viewport code: data of a kind without a provider, and a part of a document, show nothing
    [Fact]
    public void WhatHasNoProviderShowsNothing()
    {
        Assert.Empty(ViewportObjectProviders.Of(new Undrawn(null!, "Nothing"), Context, null!));
        Assert.Empty(ViewportObjectProviders.Of(new Part(), Context, null!));
    }

    // An asset shows what its data shows while it has it loaded, through the data's provider
    [Fact]
    public void AnAssetShowsWhatItsLoadedDataShows()
    {
        Assert.Equal(["drawn Model"], Names(ViewportObjectProviders.Of(new ShownAsset(owner => new Drawn(owner, "Model")), Context, null!)));
        Assert.Equal(["drawn Kept"], Names(ViewportObjectProviders.Of(new ShownAsset(owner => new KeptDrawn(owner, "Kept")), Context, null!)));
        Assert.Empty(ViewportObjectProviders.Of(new ShownAsset(owner => new Undrawn(owner, "Picture")), Context, null!));
        Assert.Empty(ViewportObjectProviders.Of(new ShownAsset(), Context, null!));
    }

    // A chunk's scene is its sky's objects, then its scenery's and its links', then the rest of its resources', each through its own data's
    // provider with its node: the game draws the scenery and the linked chunks' before the instances, an Xbox chunk lists its instances first
    [Fact]
    public void AChunksSceneIsItsSkysObjectsThenItsScenerysAndLinksThenTheRest()
    {
        using var project = new TestProject();
        var chunk = project.Add(new LevelChunk { AdditionalPath = "levels/shown" }, "shown");
        // In the chunk's folder: a sky the chunk shares would be in its graph as the chunk's view of it, which the made-up kinds can't have
        var sky = project.Add(new ShownAsset(owner => new Drawn(owner, "Sky")) { AdditionalPath = chunk.AdditionalPath }, "Sky");
        var first = project.Add(new ShownAsset(owner => new Redrawn(owner, "First")), "First");
        var links = project.Add(WithData(new ChunkLinks { Chunk = chunk.AdditionalPath! }, owner => new Drawn(owner, "Links")), "Links");
        var second = project.Add(new ShownAsset(owner => new KeptDrawn(owner, "Second")), "Second");
        var scenery = project.Add(WithData(new Scenery { Chunk = chunk.AdditionalPath! }, owner => new Drawn(owner, "Scenery")), "Scenery");
        chunk.Skydome = sky.URI;
        chunk.ChunkResources.AddRange([first.URI, links.URI, second.URI, scenery.URI]);
        var graph = PropertyGraphBuilder.Build(chunk);
        var progress = new List<string>();

        var objects = ViewportObjectProviders.Of(chunk, Context with { Progress = (what, done, total) => progress.Add($"{what} ({done + 1} of {total})") },
            graph.Root);

        Assert.Equal(["drawn Sky", "drawn Scenery", "drawn Links", "redrawn First", "drawn Second"], Names(objects));
        Assert.Equal(["Root.Skydome", "Root.ChunkResources[3]", "Root.ChunkResources[1]", "Root.ChunkResources[0]", "Root.ChunkResources[2]"],
            objects.Select(viewportObject => viewportObject.Property.Path));
        Assert.Equal(["Skydome (1 of 5)", "Scenery: Scenery (2 of 5)", "Chunk Links: Links (3 of 5)", "Shown Asset: First (4 of 5)", "Shown Asset: Second (5 of 5)"],
            progress);
    }

    private static T WithData<T>(T asset, Func<IAsset, AbstractAssetData> data) where T : SerializableAsset
    {
        asset.AssetData = data(asset);
        return asset;
    }

    // Providers go by a model's class and its base classes, one of an interface would never be asked
    [Fact]
    public void AProviderOfAnInterfaceIsRefused()
    {
        Assert.Throws<ArgumentException>(() => ViewportObjectProviders.Register(new DocumentModelObjects()));
    }

    // A part of a document shown on its own, not data
    private sealed class Part : IDocumentModel
    {
        public string DocumentName => "Part";
    }

    // Data of made-up kinds, named to tell their objects apart
    private abstract class FakeData(IAsset owner, string name) : AbstractAssetData(owner)
    {
        public string Name => name;

        protected override void Dispose(bool disposing)
        {
        }

        public override void Import(LabURI package, string? variant, int? layoutId)
        {
        }

        public override ITwinItem Export(ITwinItemFactory factory) => throw new NotSupportedException();
    }

    private class Drawn(IAsset owner, string name) : FakeData(owner, name);

    private sealed class KeptDrawn(IAsset owner, string name) : Drawn(owner, name);

    private sealed class Redrawn(IAsset owner, string name) : Drawn(owner, name);

    private sealed class Undrawn(IAsset owner, string name) : FakeData(owner, name);

    private sealed class DrawnObjects : ViewportObjectProvider<Drawn>
    {
        public override List<ViewportObject> GetViewportObjects(Drawn data, ViewportContext viewportContext, PropertyNode property) => [Named($"drawn {data.Name}", property)];
    }

    private sealed class RedrawnObjects : ViewportObjectProvider<Redrawn>
    {
        public override List<ViewportObject> GetViewportObjects(Redrawn data, ViewportContext viewportContext, PropertyNode property) => [Named($"redrawn {data.Name}", property)];
    }

    private sealed class DocumentModelObjects : ViewportObjectProvider<IDocumentModel>
    {
        public override List<ViewportObject> GetViewportObjects(IDocumentModel model, ViewportContext viewportContext, PropertyNode property) => [];
    }

    private sealed class ShownAsset : SerializableAsset
    {
        public ShownAsset()
        {
        }

        public ShownAsset(Func<IAsset, AbstractAssetData> data)
        {
            AssetData = data(this);
        }

        public override uint Section => 0;

        public override AbstractAssetData GetData() => AssetData!;
    }
}
