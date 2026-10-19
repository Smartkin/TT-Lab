using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Assets;

// What a link takes, the one set of rules of link fields, their browsers, Replace links and pasted values: its field's kind of asset in
// its scope (the project, the chunk it's in), but for what the field leaves out and the other version's game objects, instances and
// behaviours, and the package keeping its value depending on the asset's, which adding the dependency fixes. Links kept elsewhere than
// in assets' data (scripts, model files, build profiles, pack aliases) have rules of their own
[Collection(ProjectCollection.Name)]
public sealed class LinkRulesTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private static FieldRule RuleOf<TOwner>(string property) => FieldRule.For(typeof(TOwner), typeof(TOwner).GetProperty(property)!);

    private ObjectInstance AddInstance(string chunk, string name, Package? package = null)
    {
        return _project.Add(new ObjectInstance { Chunk = chunk, LayoutID = 0 }, name, 0, package);
    }

    private LevelChunk AddChunk(string path, string name, Package package)
    {
        return _project.Add(new LevelChunk { AdditionalPath = path }, name, 0, package);
    }

    private Package AddPackage(string name, params Package[] dependencies)
    {
        var package = new Package(name);
        package.RegenerateLinks();
        foreach (var dependency in dependencies)
        {
            package.AddDependency(dependency.URI);
        }

        _project.AssetManager.AddAsset(package);
        return package;
    }

    // A command sequence is also known by a URI per behaviour pack, its pack aliases
    private BehaviourCommandsSequence AddSequence(string name, UInt32 id, params UInt32[] packs)
    {
        var sequence = _project.Add(new BehaviourCommandsSequence(), name, id, Project.Ps2Package);
        foreach (var pack in packs)
        {
            var alias = new LabURI($"{sequence.Package}/{nameof(BehaviourGraph)}/{pack}/{id}");
            sequence.BehaviourGraphLinks.Add(pack, alias);
            _project.AssetManager.TryAddAsset(alias, sequence);
        }

        return sequence;
    }

    [Fact]
    public void AFieldsRuleIsWhatItsDataGivesItsEditors()
    {
        var instances = RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.Instances));
        Assert.Equal(typeof(ObjectInstance), instances.Kind);
        Assert.Equal(LinkScope.Chunk, instances.Scope);
        Assert.False(instances.IncludesEmpty);
        Assert.Same(instances, RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.Instances)));

        var path = RuleOf<ChunkLink>(nameof(ChunkLink.Path));
        Assert.Equal(typeof(LevelChunk), path.Kind);
        Assert.Equal(nameof(LevelChunk.IsGlobalDefaultChunk), path.ExcludeWhen);
        Assert.True(path.ExcludesOwnerChunk);
        // An editor's parameters make the same rule
        Assert.Equal(path, FieldRule.Of(new Dictionary<string, object>
        {
            [EditorParams.BrowseType] = typeof(LevelChunk),
            [EditorParams.BrowseExcludeWhen] = nameof(LevelChunk.IsGlobalDefaultChunk),
            [EditorParams.BrowseExcludeOwnerChunk] = true,
            [EditorParams.ExplicitOrder] = -1
        }));

        // A field of no particular kind takes any asset, the kind of its value once it has one
        var objectId = RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.ObjectId));
        Assert.Same(FieldRule.Any, objectId);
        var crate = _project.Add(new GameObject(), "CRATE", 0x10, Project.Ps2Package);
        Assert.Equal(typeof(GameObject), objectId.KindFor(crate.URI));
        Assert.Equal(typeof(IAsset), objectId.KindFor(LabURI.Empty));
        Assert.Equal(typeof(ObjectInstance), instances.KindFor(crate.URI));
        Assert.Equal(typeof(GameObject), objectId.ForValue(crate.URI).Kind);
    }

    private class TextureHolder
    {
        [EditorParam(EditorParams.BrowseType, typeof(Texture))]
        [EditorParam(EditorParams.IncludeEmpty, true)]
        public virtual LabURI Link { get; set; } = LabURI.Empty;
    }

    private sealed class MaterialHolder : TextureHolder
    {
        [EditorParam(EditorParams.BrowseType, typeof(Material))]
        public override LabURI Link { get; set; } = LabURI.Empty;
    }

    // The rule of a property is the owner type's: a subclass declaring it again gives its own parameters over the ones it inherits
    [Fact]
    public void AFieldsRuleIsItsOwnersDeclarations()
    {
        var link = typeof(TextureHolder).GetProperty(nameof(TextureHolder.Link))!;
        Assert.Equal(typeof(Texture), FieldRule.For(typeof(TextureHolder), link).Kind);
        var overridden = FieldRule.For(typeof(MaterialHolder), link);
        Assert.Equal(typeof(Material), overridden.Kind);
        Assert.True(overridden.IncludesEmpty);
    }

    [Fact]
    public void ALinkTakesItsFieldsKindOfAsset()
    {
        var graph = _project.Add(new BehaviourGraph(), "COM_TEST", 5, Project.Ps2Package);
        var instance = AddInstance("levels/test", "Instance", Project.Ps2Package);
        var spawnScript = RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.SpawnScript));
        var context = HolderContext.Of(instance);

        var candidates = spawnScript.Candidates(context);
        Assert.Contains(graph.URI, candidates);
        Assert.DoesNotContain(instance.URI, candidates);
        Assert.Null(spawnScript.WhyNot(context, graph.URI));
        var refusal = spawnScript.WhyNot(context, instance.URI);
        Assert.Equal(LinkChecks.Kind, refusal?.Check);
        Assert.Equal("Instance (ObjectInstance) isn't one of the BehaviourGraph assets the link takes", refusal!.Reason);
    }

    // An instance's links to instances, positions and paths take its own chunk's, found by the chunk's package and path
    [Fact]
    public void LinksOfTheChunksScopeTakeTheirOwnChunks()
    {
        var own = AddInstance("levels/test", "Own");
        var neighbour = AddInstance("levels/test", "Neighbour");
        var elsewhere = AddInstance("levels/other", "Elsewhere");
        var position = _project.Add(new Position { Chunk = "levels/test", LayoutID = 0 }, "Position");
        var instances = RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.Instances));
        var context = HolderContext.Of(own);
        Assert.Equal("levels/test", context.ChunkPath);
        // The project has no chunk of the path, its instances are still found
        Assert.Equal(LabURI.Empty, context.OwnerChunk);

        var inChunk = instances.Candidates(context);
        Assert.Contains(own.URI, inChunk);
        Assert.Contains(neighbour.URI, inChunk);
        Assert.DoesNotContain(elsewhere.URI, inChunk);
        Assert.DoesNotContain(position.URI, inChunk);
        Assert.Equal([position.URI], RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.Positions)).Candidates(context));
        var refusal = instances.WhyNot(context, elsewhere.URI);
        Assert.Equal(LinkChecks.Scope, refusal?.Check);
        Assert.Equal("Elsewhere isn't in levels/test, the chunk the link is in", refusal!.Reason);

        Assert.Contains(elsewhere.URI, (instances with { Scope = LinkScope.Project }).Candidates(context));
        // A link kept in no chunk takes no chunk's
        Assert.Empty(instances.Candidates(HolderContext.None));
    }

    // The links the game takes none in: an object's slots (65535 in its file), a surface's sounds (0xFFFF), a shader's texture (0, NoTexture),
    // a chunk's sky and an instance's spawn script. What the build needs an asset for doesn't, like an instance's object
    [Fact]
    public void LinksTheGameTakesNoneInTakeEmpty()
    {
        FieldRule[] takingNone =
        [
            RuleOf<ModelSlot>(nameof(ModelSlot.Ogi)), RuleOf<GameObjectData>(nameof(GameObjectData.BehaviourSlots)),
            RuleOf<GameObjectData>(nameof(GameObjectData.ObjectSlots)), RuleOf<GameObjectData>(nameof(GameObjectData.SoundSlots)),
            RuleOf<CollisionSurfaceData>(nameof(CollisionSurfaceData.ImpactSoundId)), RuleOf<CollisionSurfaceData>(nameof(CollisionSurfaceData.StepSoundId1)),
            RuleOf<CollisionSurfaceData>(nameof(CollisionSurfaceData.StepSoundId2)), RuleOf<CollisionSurfaceData>(nameof(CollisionSurfaceData.LandSoundId)),
            RuleOf<CollisionSurfaceData>(nameof(CollisionSurfaceData.HardImpactSoundId)), RuleOf<CollisionSurfaceData>(nameof(CollisionSurfaceData.ScrapeSoundId)),
            RuleOf<LabShader>(nameof(LabShader.TextureId)), RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.SpawnScript)),
            RuleOf<LevelChunk>(nameof(LevelChunk.Skydome))
        ];
        foreach (var rule in takingNone)
        {
            Assert.True(rule.IncludesEmpty, $"{rule.Kind.Name} links don't take none");
            Assert.Equal(LabURI.Empty, rule.Candidates(HolderContext.None)[^1]);
            Assert.Null(rule.WhyNot(HolderContext.None, LabURI.Empty));
        }

        var objectId = RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.ObjectId));
        Assert.DoesNotContain(LabURI.Empty, objectId.Candidates(HolderContext.None));
        Assert.Equal(LinkChecks.Exists, objectId.WhyNot(HolderContext.None, LabURI.Empty)?.Check);
        var missing = objectId.WhyNot(HolderContext.None, new LabURI("res://PS2/GameObject/Nothing"));
        Assert.Equal(LinkChecks.Exists, missing?.Check);
        Assert.Equal("The project has no asset res://PS2/GameObject/Nothing", missing!.Reason);
    }

    // A chunk's links to other chunks: never the default chunk, nor the chunk itself
    [Fact]
    public void AChunksLinksTakeNeitherItselfNorTheDefaultChunk()
    {
        var hub = AddChunk("levels/hub", "hub", Project.Ps2Package);
        var beach = AddChunk("levels/beach", "beach", Project.Ps2Package);
        var startup = AddChunk("startup", "default", Project.GlobalPackagePS2);
        var links = _project.Add(new ChunkLinks { Chunk = "levels/hub" }, "Links", 0, Project.Ps2Package);
        var path = RuleOf<ChunkLink>(nameof(ChunkLink.Path));
        var context = HolderContext.Of(links);
        Assert.Equal(hub.URI, context.OwnerChunk);
        Assert.Equal(hub.URI, HolderContext.Of(hub).OwnerChunk);

        var candidates = path.Candidates(context);
        Assert.Contains(beach.URI, candidates);
        Assert.DoesNotContain(hub.URI, candidates);
        Assert.DoesNotContain(startup.URI, candidates);
        Assert.Equal(LinkChecks.OwnerChunk, path.WhyNot(context, hub.URI)?.Check);
        Assert.Equal(LinkChecks.Excluded, path.WhyNot(context, startup.URI)?.Check);
        Assert.Null(path.WhyNot(context, beach.URI));
    }

    // A package of one version can use the other version's assets, but for its game objects, their instances and behaviours
    [Fact]
    public void TheOtherVersionsObjectsArentTakenItsOtherAssetsAre()
    {
        var xboxMod = AddPackage("XboxMod", Project.XboxPackage, Project.Ps2Package);
        var ps2Object = _project.Add(new GameObject(), "CRATE", 0x10, Project.Ps2Package);
        var xboxObject = _project.Add(new GameObject(), "CRATE", 0x10, Project.XboxPackage);
        var ps2Texture = _project.Add(new Texture(), "Wood", 0x20, Project.Ps2Package);
        var xboxTexture = _project.Add(new Texture(), "Wood", 0x20, Project.XboxPackage);
        var instance = AddInstance("levels/mod", "Instance", xboxMod);
        var material = _project.Add(new Material(), "Mod material", 0x30, xboxMod);

        var objectId = RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.ObjectId)).ForValue(xboxObject.URI);
        var inInstance = HolderContext.Of(instance);
        var objects = objectId.Candidates(inInstance);
        Assert.Contains(xboxObject.URI, objects);
        Assert.DoesNotContain(ps2Object.URI, objects);
        var refusal = objectId.WhyNot(inInstance, ps2Object.URI);
        Assert.Equal(LinkChecks.Version, refusal?.Check);
        Assert.Contains("PS2 version's", refusal!.Reason);
        Assert.False(refusal.CanAddDependency);

        var textures = RuleOf<LabShader>(nameof(LabShader.TextureId)).Candidates(HolderContext.Of(material));
        Assert.Contains(ps2Texture.URI, textures);
        Assert.Contains(xboxTexture.URI, textures);
    }

    [Fact]
    public void ALinkToAPackageTheKeepingOneDoesntDependOnIsRefusedUntilItDoes()
    {
        var xboxMod = AddPackage("XboxMod", Project.XboxPackage);
        var ps2Texture = _project.Add(new Texture(), "Wood", 0x20, Project.Ps2Package);
        var material = _project.Add(new Material(), "Mod material", 0x30, xboxMod);
        var textureId = RuleOf<LabShader>(nameof(LabShader.TextureId));
        var context = HolderContext.Of(material);
        Assert.Same(xboxMod, context.KeepingPackage);

        // What the field takes leaves the dependency out, its browser offers the texture
        Assert.Null(textureId.WhyNot(context, ps2Texture.URI, LinkChecks.Takes));
        var refusal = textureId.WhyNot(context, ps2Texture.URI);
        Assert.Equal(LinkChecks.Dependency, refusal?.Check);
        Assert.Equal("XboxMod doesn't depend on PS2", refusal!.Reason);
        Assert.True(refusal.CanAddDependency);
        Assert.Same(xboxMod, refusal.Keeping);
        Assert.Same(Project.Ps2Package, refusal.Dependency);

        xboxMod.AddDependency(Project.Ps2Package.URI);
        Assert.Null(textureId.WhyNot(context, ps2Texture.URI));
    }

    // A chunk's own value of an asset it shares is kept in the chunk's package: the holder is the chunk's view, the first asset out from the
    // link, and the chunk the first chunk or instance of one
    [Fact]
    public void AChunksViewOfASharedAssetKeepsItsValuesInTheChunksPackage()
    {
        var hub = AddChunk("levels/hub", "hub", Project.Ps2Package);
        var crash = _project.Add(new GameObject(), "Crash", 0x0);
        crash.SetData(new GameObjectData(crash) { Name = "Crash" });
        var model = _project.Add(new OGI(), "Model", 0x30, Project.Ps2Package);
        var overrides = new ChunkOverrideSession(hub);
        var view = overrides.GetView(crash);
        var ogi = RuleOf<ModelSlot>(nameof(ModelSlot.Ogi));

        var inChunk = HolderContext.Of([new ModelSlot(), view, hub], overrides);
        Assert.Same(view, inChunk.Holder);
        Assert.Same(Project.Ps2Package, inChunk.KeepingPackage);
        Assert.Equal(hub.URI, inChunk.OwnerChunk);
        Assert.Null(ogi.WhyNot(inChunk, model.URI));

        // The object's own package is the global one, which depends on nothing
        Assert.Same(Project.GlobalPackagePS2, HolderContext.Of(crash).KeepingPackage);
        Assert.Same(Project.GlobalPackagePS2, LinkRules.PackageKeeping(view));
        Assert.Equal(LinkChecks.Dependency, ogi.WhyNot(HolderContext.Of(crash), model.URI)?.Check);
    }

    // A link field's warning sign only looks at the version and the dependency, a paste at what the field takes
    [Fact]
    public void OnlyTheChecksAskedForAreMade()
    {
        var xboxMod = AddPackage("XboxMod", Project.XboxPackage);
        var ps2Object = _project.Add(new GameObject(), "CRATE", 0x10, Project.Ps2Package);
        var instance = AddInstance("levels/mod", "Instance", xboxMod);
        var spawnScript = RuleOf<ObjectInstanceData>(nameof(ObjectInstanceData.SpawnScript));
        var context = HolderContext.Of(instance);
        var nothing = new LabURI("res://PS2/BehaviourGraph/Nothing");

        Assert.Equal(LinkChecks.Kind, spawnScript.WhyNot(context, ps2Object.URI)?.Check);
        Assert.Equal(LinkChecks.Version, spawnScript.WhyNot(context, ps2Object.URI, LinkChecks.Version | LinkChecks.Dependency)?.Check);
        Assert.Equal(LinkChecks.Dependency, spawnScript.WhyNot(context, ps2Object.URI, LinkChecks.Dependency)?.Check);
        Assert.Null(spawnScript.WhyNot(context, ps2Object.URI, LinkChecks.Scope | LinkChecks.Excluded));
        Assert.Null(spawnScript.WhyNot(context, nothing, LinkChecks.Version | LinkChecks.Dependency));
        Assert.Equal(LinkChecks.Exists, spawnScript.WhyNot(context, nothing)?.Check);
    }

    [Fact]
    public void ALinkOfTheDocumentsScopeTakesTheDocumentsAssetsOfItsKind()
    {
        var walk = _project.Add(new BehaviourGraph(), "COM_WALK", 0x101, Project.Ps2Package);
        var run = _project.Add(new BehaviourGraph(), "COM_RUN", 0x103, Project.Ps2Package);
        var crate = _project.Add(new GameObject(), "CRATE", 0x10, Project.Ps2Package);
        var rule = new FieldRule { Kind = typeof(BehaviourGraph), Scope = LinkScope.Document };
        var context = HolderContext.None.WithDocumentAssets([walk.URI, crate.URI]);

        Assert.Equal([walk.URI], rule.Candidates(context));
        Assert.Equal(LinkChecks.Scope, rule.WhyNot(context, run.URI)?.Check);
        Assert.Equal(LinkChecks.Kind, rule.WhyNot(context, crate.URI)?.Check);
    }

    // A script's child behaviour is a graph of the script's version, a model file's parts draw with materials and its collision is on
    // surfaces
    [Fact]
    public void ScriptsAndModelFilesLinkTheirKindsOfAssets()
    {
        var walk = _project.Add(new BehaviourGraph(), "COM_WALK", 0x101, Project.Ps2Package);
        var xboxWalk = _project.Add(new BehaviourGraph(), "COM_WALK", 0x101, Project.XboxPackage);
        var sequence = AddSequence("Sequence", 0x40, 1);
        var script = _project.Add(new BehaviourGraph(), "COM_SCRIPT", 0x103, Project.Ps2Package);
        var inScript = HolderContext.Of(script);
        Assert.Null(LinkRules.ScriptChild.WhyNot(inScript, walk.URI));
        Assert.Equal(LinkChecks.Kind, LinkRules.ScriptChild.WhyNot(inScript, sequence.URI)?.Check);
        Assert.Equal(LinkChecks.Version, LinkRules.ScriptChild.WhyNot(inScript, xboxWalk.URI)?.Check);

        var ogi = _project.Add(new OGI(), "Model", 0x30, Project.Ps2Package);
        var material = _project.Add(new Material(), "Ground", 0x50, Project.Ps2Package);
        var texture = _project.Add(new Texture(), "Grass", 0x51, Project.Ps2Package);
        var surface = _project.Add(new CollisionSurface { Chunk = "default", LayoutID = 7 }, "SURF_DEFAULT", 0x0);
        var inModel = HolderContext.Of(ogi);
        Assert.Null(LinkRules.ModelMaterial.WhyNot(inModel, material.URI));
        Assert.Equal(LinkChecks.Kind, LinkRules.ModelMaterial.WhyNot(inModel, texture.URI)?.Check);
        Assert.Null(LinkRules.ModelSurface.WhyNot(inModel, surface.URI));
        Assert.Equal(LinkChecks.Kind, LinkRules.ModelSurface.WhyNot(inModel, material.URI)?.Check);
    }

    // A build profile leaves out chunks of its version, never the default chunk, which every build has
    [Fact]
    public void AProfileLeavesOutChunksOfItsVersion()
    {
        var ps2Hub = AddChunk("levels/hub", "hub", Project.Ps2Package);
        var xboxHub = AddChunk("levels/hub", "hub", Project.XboxPackage);
        var startup = AddChunk("startup", "default", Project.GlobalPackagePS2);
        var ps2 = LinkRules.ProfileChunk(GamePlatform.PS2);

        Assert.Equal([ps2Hub.URI], ps2.Candidates(HolderContext.None));
        Assert.Equal([xboxHub.URI], LinkRules.ProfileChunk(GamePlatform.Xbox).Candidates(HolderContext.None));
        var refusal = ps2.WhyNot(HolderContext.None, xboxHub.URI);
        Assert.Equal(LinkChecks.Version, refusal?.Check);
        Assert.Equal("hub is the Xbox version's, the link takes the PS2 version's", refusal!.Reason);
        Assert.Equal(LinkChecks.Excluded, ps2.WhyNot(HolderContext.None, startup.URI)?.Check);
        Assert.Equal(LinkChecks.Kind, ps2.WhyNot(HolderContext.None, Project.Ps2Package.URI)?.Check);

        // Only the startup's default chunk is left out, a level of its name the build writes like any other
        var levelNamedDefault = AddChunk("levels/mod/default", "default", Project.Ps2Package);
        Assert.Null(ps2.WhyNot(HolderContext.None, levelNamedDefault.URI));
        Assert.Contains(levelNamedDefault.URI, ps2.Candidates(HolderContext.None));
    }

    // Objects' behaviour slots link a command sequence's packs by its pack aliases: what replaces the sequence needs a pack of the same key
    [Fact]
    public void APackAliasTakesASequenceWithAPackOfItsKey()
    {
        var first = AddSequence("First", 0x40, 1, 2);
        var second = AddSequence("Second", 0x42, 1);
        var graph = _project.Add(new BehaviourGraph(), "COM_WALK", 0x101, Project.Ps2Package);

        Assert.True(LinkRules.IsPackAlias(first.BehaviourGraphLinks[2], out var sequence, out var key));
        Assert.Same(first, sequence);
        Assert.Equal(2u, key);
        Assert.False(LinkRules.IsPackAlias(first.URI, out _, out _));
        Assert.False(LinkRules.IsPackAlias(graph.URI, out _, out _));
        Assert.False(LinkRules.IsPackAlias(LabURI.Empty, out _, out _));

        var packTwo = LinkRules.PackAlias(2);
        Assert.Null(packTwo.WhyNot(HolderContext.None, first.URI));
        var refusal = packTwo.WhyNot(HolderContext.None, second.URI);
        Assert.Equal(LinkChecks.Kind, refusal?.Check);
        Assert.Contains("no behaviour pack 2", refusal!.Reason);
        Assert.Equal(LinkChecks.Kind, packTwo.WhyNot(HolderContext.None, graph.URI)?.Check);
        Assert.Null(LinkRules.PackAlias(1).WhyNot(HolderContext.None, second.URI));
        Assert.Equal(second.BehaviourGraphLinks[1], LinkRules.PackAliasIn(second, 1));
        Assert.Equal(LabURI.Empty, LinkRules.PackAliasIn(second, 2));

        // A sequence is offered once, the project keeps it under its own URI and each of its aliases
        Assert.Equal([first.URI, second.URI], LinkRules.PackAlias(1).Candidates(HolderContext.None).Order().ToList());
        Assert.Equal([first.URI], packTwo.Candidates(HolderContext.None));
        Assert.Single(FieldRule.Any.Candidates(HolderContext.None), uri => uri == first.URI);
    }
}
