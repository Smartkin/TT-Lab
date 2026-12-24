using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Assets.Raw;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Build;

// A chunk's listing is what a build of it puts into its files, found by the build's own resolution with nothing built: models, sounds,
// pictures and sceneries are in it without their data being read, and nothing of the project is written
[Collection(ProjectCollection.Name)]
public sealed class ChunkListingTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly SectionsStep _sections = new();
    private GamePlatform _platform = GamePlatform.PS2;

    public ChunkListingTests() => BuildSteps.Register(_sections);

    public void Dispose()
    {
        BuildSteps.Remove(_sections.Id);
        _project.Dispose();
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private Package Global => _platform == GamePlatform.PS2 ? Project.GlobalPackagePS2 : Project.GlobalPackageXbox;

    private Package Levels => _platform == GamePlatform.PS2 ? Project.Ps2Package : Project.XboxPackage;

    private static readonly int[] CodeSections =
    [
        Constants.CODE_GAME_OBJECTS_SECTION, Constants.CODE_OGIS_SECTION, Constants.CODE_BEHAVIOUR_COMMANDS_SEQUENCES_SECTION, Constants.CODE_SOUND_EFFECTS_SECTION,
        Constants.CODE_LANG_ENG_SECTION, Constants.CODE_LANG_FRE_SECTION, Constants.CODE_LANG_GER_SECTION, Constants.CODE_LANG_SPA_SECTION, Constants.CODE_LANG_ITA_SECTION,
        Constants.CODE_LANG_JPN_SECTION
    ];

    // The IDs of what a build put into a chunk's sections in the order it put them, which writing the files sorts
    private sealed class SectionsStep : BuildStep
    {
        public Dictionary<string, SortedDictionary<string, List<UInt32>>> Chunks { get; } = new();

        public override string Id => "tests/sections";

        public override string Name => "Sections";

        public override void ChunkResolved(ChunkBuild chunk)
        {
            var kinds = new SortedDictionary<string, List<UInt32>>(StringComparer.Ordinal);
            var code = chunk.Resources.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION);
            foreach (var section in CodeSections)
            {
                Add($"code {section}", InOrder(code.GetItem<ITwinSection>((UInt32)section)));
            }

            var behaviours = InOrder(code.GetItem<ITwinSection>(Constants.CODE_BEHAVIOURS_SECTION));
            Add("graphs", behaviours.Where(item => item is not TwinBehaviourStarter));
            Add("starters", behaviours.Where(item => item is TwinBehaviourStarter));
            for (var layout = 0u; layout < 8; layout++)
            {
                foreach (var kind in InOrder(chunk.Resources.GetItem<ITwinItem>(layout) as ITwinSection).OfType<ITwinSection>())
                {
                    Add($"layout {layout} {kind.GetID()}", InOrder(kind));
                }
            }

            Chunks[chunk.Chunk.Alias] = kinds;

            void Add(string kind, IEnumerable<ITwinItem> items)
            {
                var ids = items.Select(item => item.GetID()).ToList();
                if (ids.Count > 0)
                {
                    kinds[kind] = ids;
                }
            }
        }

        private static List<ITwinItem> InOrder(ITwinSection? section) =>
            section == null ? [] : Enumerable.Range(0, section.GetItemsAmount()).Select(section.GetItem).ToList();
    }

    // The same of a listing
    private static SortedDictionary<string, List<UInt32>> Kinds(ChunkListing listing)
    {
        var kinds = new SortedDictionary<string, List<UInt32>>(StringComparer.Ordinal);
        var assets = AssetManager.Get();
        // The IDs the layouts' elements are written with
        using var places = new LayoutIndexes(listing.Chunk.Alias, listing.Chunk.ChunkResources.Select(assets.GetAsset)).Use();
        foreach (var asset in listing.Assets)
        {
            var kind = asset switch
            {
                BehaviourGraph => "graphs",
                GameObject or OGI or BehaviourCommandsSequence or SoundEffect => $"code {asset.Section}",
                SerializableInstance { LayoutID: { } layout } => $"layout {layout} {asset.Section}",
                _ => null
            };
            if (kind != null)
            {
                kinds.TryAdd(kind, []);
                kinds[kind].Add(asset.ExportTwinID);
            }
        }

        if (listing.Starters.Count > 0)
        {
            kinds["starters"] = listing.Starters.Select(starter => starter.Id).ToList();
        }

        return kinds;
    }

    private static string Script(string name, string child, string commands) =>
        $"behaviour {name} {{\n   starter {{\n      assigner = {{\n         AssignType = ME;\n      }}\n   }}\n   state S({child}) {{\n" +
        $"      if IsCollidable() > 0.5 {{\n{commands}         execute S;\n      }}\n   }}\n}}\n";

    private static string Makes(string made) => $"         CreateCrateContents({{first = {made}}}, {{}});\n";

    private BehaviourGraph AddGraph(string name, UInt32 id, string child = "", string commands = "", Package? package = null, UInt32? starterId = null)
    {
        var graph = _project.Add(new BehaviourGraph { StarterId = starterId }, name, id, package ?? Levels);
        graph.SetData(new BehaviourGraphData(graph) { Graph = Script(name, child, commands) });
        return graph;
    }

    private GameObject AddObject(string name, UInt32 id, Action<GameObjectData>? fill = null, Package? package = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package ?? Levels);
        var data = new GameObjectData(gameObject) { Name = name, FloatProperties = [1], IntProperties = [0, 255] };
        fill?.Invoke(data);
        gameObject.SetData(data);
        return gameObject;
    }

    private const UInt16 Animation = 7;

    // A model of one joint and an animation
    private OGI AddModel(string name, UInt32 id, Package? package = null)
    {
        var ogi = _project.Add(new OGI(), name, id, package ?? Levels);
        ogi.SetData(new OGIData(ogi)
        {
            Joints =
            [
                new TwinJoint
                {
                    Index = 0, ParentIndex = 255, Id = 255, LocalTranslation = new Vector4(0, 0, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1),
                    AdditionalAnimationRotation = new Vector4(0, 0, 0, 1)
                }
            ],
            RigidModelIds = [],
            RigidModelJoints = [],
            Animations =
            [
                new AnimationData { ID = Animation, Name = $"{name} Idle", TotalFrames = 3, DefaultFPS = 25, MainAnimation = TestAnimations.CreateTwinAnimation(3, 1, (int)id) }
            ]
        });
        return ogi;
    }

    private static List<ModelSlot> Shows(OGI model) => [new ModelSlot { Ogi = model.URI, Animation = Animation }, new ModelSlot()];

    private T AddSound<T>(string name, UInt32 id, Package? package = null) where T : SoundEffect, new()
    {
        var sound = _project.Add(new T(), name, id, package ?? Levels);
        var wave = Path.Combine(_project.Root, $"{name}.wav");
        short channels = 1;
        uint rate = 22050;
        using (var writer = new BinaryWriter(File.Create(wave)))
        {
            Riff.SaveRiff(writer, new byte[56 * (id + 1)], ref channels, ref rate);
        }

        sound.SetData(new SoundEffectData(sound, wave));
        return sound;
    }

    private T AddElement<T>(LevelChunk chunk, string name, UInt32 id, Func<T, AbstractAssetData> data, int layout = 0) where T : SerializableInstance, new()
    {
        var element = _project.Add(new T { Chunk = chunk.AdditionalPath!, LayoutID = layout }, name, id, _project.AssetManager.GetAsset<Package>(chunk.Package));
        element.SetData(data(element));
        chunk.ChunkResources.Add(element.URI);
        return element;
    }

    private ObjectInstance Place(LevelChunk chunk, GameObject gameObject, UInt32 id = 0, BehaviourGraph? spawnScript = null)
    {
        return AddElement<ObjectInstance>(chunk, $"Instance {id}", id,
            instance => new ObjectInstanceData(instance) { ObjectId = gameObject.URI, SpawnScript = spawnScript?.URI ?? LabURI.Empty, IntProperties = [0, 255] });
    }

    private void AddRaw(LevelChunk chunk, ChunkSlot slot, bool writtenBack)
    {
        var item = new RawItem(chunk.Package, chunk.AdditionalPath!, slot, GamePlatform.PS2, "Under the palm"u8.ToArray()) { WrittenBack = writtenBack };
        item.RegenerateLinks();
        _project.AssetManager.AddAsset(item);
        chunk.ChunkResources.Add(item.URI);
    }

    // Level chunks of the names and the default chunk
    private (LevelChunk Default, Dictionary<string, LevelChunk> Levels) MakeChunks(params string[] names) => new TestChunks(_project, _platform).Make(names);

    // The beach has a sky, a hero spawned with a script of its own (the club in its slots with the club's model and sound, a model, sounds, one
    // of them spoken; a graph running another and making the rock, commands making the shell), a startup object's copy with an object in its
    // slots, and a pickup a command sequence drives, which makes the gem
    private void FillBeach(LevelChunk beach)
    {
        var sky = _project.Add(new Skydome(), "Sky", 0x9, Levels);
        sky.SetData(new SkydomeData(sky));
        beach.Skydome = sky.URI;
        var life = AddObject("LIFE", 0x2, data => data.ModelSlots = Shows(AddModel("Life Model", 0x10, Global)), Global);
        var wumpaGraph = AddGraph("COM_WUMPA", 0x3, package: Global);
        var wumpa = AddObject("WUMPA", 0x1, data =>
        {
            data.ModelSlots = Shows(AddModel("Wumpa Model", 0x11, Global));
            data.SoundSlots = [AddSound<SoundEffect>("Wumpa_Get", 0x21, Global).URI];
            data.BehaviourSlots = [wumpaGraph.URI];
            data.ObjectSlots = [life.URI];
        }, Global);
        var club = AddObject("CLUB", 0x41, data =>
        {
            data.ModelSlots = Shows(AddModel("Club Model", 0x13));
            data.SoundSlots = [AddSound<SoundEffect>("Club_Hit", 0x33).URI];
        });
        AddObject("SHELL", 0x42, data => data.ModelSlots = Shows(AddModel("Shell Model", 0x14)));
        AddObject("ROCK", 0x43);
        AddGraph("COM_CHILD", 0x23);
        var heroGraph = AddGraph("COM_HERO", 0x21, "COM_CHILD", Makes("ROCK"));
        var spoken = AddSound<SoundEffectEN>("Hero_Talk", 0x32);
        AddSound<SoundEffectFR>("Hero_Talk", 0x32);
        AddSound<SoundEffectGR>("Hero_Talk", 0x32);
        var hero = AddObject("HERO", 0x40, data =>
        {
            data.ModelSlots = Shows(AddModel("Hero Model", 0x12));
            data.SoundSlots = [AddSound<SoundEffect>("Hero_Step", 0x31).URI, LabURI.Empty, spoken.URI];
            data.BehaviourSlots = [heroGraph.URI];
            data.ObjectSlots = [club.URI];
            data.BehaviourPack = "Shoot(0.0, 0.0, 0.0, 1.0, {id = SHELL}, {}, 0.0);\n";
        });
        AddObject("GEM", 0x45);
        var library = _project.Add(new BehaviourCommandsSequence(), "Library", 0x30, Levels);
        library.BehaviourGraphLinks[570] = new LabURI($"{Levels.URI}/{nameof(BehaviourGraph)}/570/{library.ID}");
        _project.AssetManager.TryAddAsset(library.BehaviourGraphLinks[570], library);
        library.SetData(new BehaviourCommandsSequenceData(library)
        {
            Code = $"[InstanceType(Pickup)]\n[GlobalIndex(5)]\nlibrary L {{\n   behaviour PUP_STATE_IDLE {{\n   {Makes("GEM")}   }}\n   ClearTrail();\n}}\n"
        });
        var pickup = AddObject("PICKUP", 0x44, data => data.BehaviourSlots = [library.BehaviourGraphLinks[570]]);
        var first = Place(beach, hero, 0, AddGraph("COM_SPAWN", 0x25));
        Place(beach, wumpa, 1);
        Place(beach, pickup, 2);
        Place(beach, hero, 3);
        AddElement<Position>(beach, "Position 0", 0, position => new PositionData(position));
        // The elements' places are their IDs in the files
        AddElement<Trigger>(beach, "Trigger 4", 4, trigger => new TriggerData(trigger) { Instances = [first.URI] });
        AddElement<Trigger>(beach, "Trigger 2", 2, trigger => new TriggerData(trigger));
        AddElement<Position>(beach, "Position 1", 1, position => new PositionData(position), layout: 3);
    }

    // The default chunk has its particles with their pictures and materials, a surface with a sound, a template with a graph, a sound nothing
    // of it uses and a mesh of its own, and bytes nothing reads
    private void FillDefault(LevelChunk chunk)
    {
        var graphics = new TestAssets(_project);
        chunk.ChunkResources.Clear();
        var particles = _project.Add(new DefaultParticles { Chunk = chunk.AdditionalPath! }, "Default Particles", Constants.LEVEL_PARTICLES_ITEM, Global);
        var textures = Enumerable.Range(0, 4).Select(page => graphics.AddTexture($"Page {page}", 0xFF000000 + (uint)page * 0x40)).ToList();
        var materials = textures.Select(texture => graphics.AddMaterial($"{texture.Alias} Material", texture.URI)).ToList();
        particles.SetData(new DefaultParticleData(particles)
        {
            TextureIDs = textures.Take(3).Select(texture => texture.URI).ToList(), MaterialIDs = materials.Take(3).Select(material => material.URI).ToList(),
            DecalTextureID = textures[3].URI, DecalMaterialID = materials[3].URI
        });
        chunk.ChunkResources.Add(particles.URI);
        AddElement<CollisionSurface>(chunk, "SURF_DEFAULT_0", 0, surface => new CollisionSurfaceData(surface) { ImpactSoundId = AddSound<SoundEffect>("Thud", 0x51, Global).URI }, layout: 7);
        var outline = AddGraph("COM_OUTLINE", 0x29, "COM_OUTLINE_CHILD", package: Global);
        AddGraph("COM_OUTLINE_CHILD", 0x2B, package: Global);
        var crate = AddObject("CRATE", 0x3, data => data.ModelSlots = Shows(AddModel("Crate Model", 0x15, Global)), Global);
        AddElement<InstanceTemplate>(chunk, "CRATE Template", 1,
            template => new InstanceTemplateData(template) { TemplateName = "CRATE", ObjectId = crate.URI, BehaviourStarters = [outline.URI] });
        chunk.ChunkResources.Add(AddSound<SoundEffect>("Menu", 0x52, Global).URI);
        chunk.ChunkResources.Add(graphics.AddMesh("Shadow").URI);
        AddRaw(chunk, new ChunkSlot(ChunkFile.Resources, [], Constants.LEVEL_COLLISION_ITEM), writtenBack: false);
    }

    // The project written, its data let go of
    private void Save() => Project.Serialize();

    private ITwinItemFactory Factory() => Project.CreateFactory(_platform);

    private ChunkListing List(LevelChunk chunk) => Project.ListChunk(chunk, Factory());

    private static List<string> Names(ChunkListing listing) => listing.Assets.Select(asset => asset.Alias).ToList();

    private static T Find<T>(ChunkListing listing, string name) where T : IAsset => Assert.Single(listing.Assets.OfType<T>(), asset => asset.Alias == name);

    private static List<(UInt32, string)> Starters(ChunkListing listing) => listing.Starters.Select(starter => (starter.Id, AssetManager.Get().GetAsset(starter.Graph).Alias)).ToList();

    // What a build put into the chunk's sections
    private SortedDictionary<string, List<UInt32>> Built(LevelChunk chunk)
    {
        Project.PackChunk(chunk.URI);
        return _sections.Chunks[chunk.Alias];
    }

    // Every file of the project with its write time and contents
    private Dictionary<string, string> Files()
    {
        // What legacy mode records is written half a second after, which can come between two looks
        LegacyWrites.Flush();
        return Directory.EnumerateFiles(_project.Root, "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, file => $"{File.GetLastWriteTimeUtc(file).Ticks} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}");
    }

    // The data files of the models, sounds, pictures and sceneries deleted: reading one throws from then on
    private void DeleteDataNotRead()
    {
        foreach (var asset in _project.AssetManager.GetAssets().Where(asset => !asset.IsInternal && asset is OGI or SoundEffect or Texture or Material or Mesh or Skydome or Scenery))
        {
            Assert.True(File.Exists(asset.FullDataPath));
            File.Delete(asset.FullDataPath);
        }
    }

    [Theory]
    [InlineData(GamePlatform.PS2)]
    [InlineData(GamePlatform.Xbox)]
    public void AListingIsWhatABuildPutsIntoTheChunksSectionsInItsOrder(GamePlatform platform)
    {
        _platform = platform;
        var beach = MakeChunks("beach").Levels["beach"];
        FillBeach(beach);
        Save();
        var built = Built(beach);

        var listing = List(beach);

        Assert.Equal(built, Kinds(listing));
        Assert.Same(beach, listing.Chunk);
        // What an object's slots, graphs and commands bring comes before the object, the copy of a startup object brings no graphs
        Assert.Equal(
        [
            "Sky", "Scenery", "Chunk Links", "Particles",
            "Club Model", "Club_Hit", "CLUB", "COM_HERO", "COM_CHILD", "ROCK", "Shell Model", "SHELL", "Hero Model", "Hero_Step", "Hero_Talk", "Hero_Talk", "Hero_Talk", "HERO",
            "COM_SPAWN", "Instance 0",
            "Wumpa Model", "Wumpa_Get", "Life Model", "LIFE", "WUMPA", "Instance 1",
            "GEM", "Library", "PICKUP", "Instance 2",
            "Instance 3", "Position 0", "Trigger 4", "Trigger 2", "Position 1"
        ], Names(listing));
        Assert.Equal([typeof(SoundEffectEN), typeof(SoundEffectFR), typeof(SoundEffectGR)], listing.Assets.Where(asset => asset.Alias == "Hero_Talk").Select(asset => asset.GetType()));
        Assert.Equal([(0x20u, "COM_HERO"), (0x22u, "COM_CHILD"), (0x24u, "COM_SPAWN")], Starters(listing));
        // The project's own assets, none that's internal (the scenery's collision)
        Assert.All(listing.Assets, asset => Assert.Same(_project.AssetManager.GetAsset(asset.URI), asset));
        Assert.DoesNotContain(listing.Assets, asset => asset.IsInternal);
    }

    [Fact]
    public void TheDefaultChunkIsListedLikeItsBuilt()
    {
        var chunk = MakeChunks().Default;
        FillDefault(chunk);
        Save();
        Assert.True(chunk.IsGlobalDefaultChunk);
        var built = Built(chunk);

        var listing = List(chunk);

        Assert.Equal(built, Kinds(listing));
        // Pictures are told apart by what they're made of, so all of them are in it; the raw item isn't written back
        Assert.Equal(
        [
            "Page 0", "Page 1", "Page 2", "Page 0 Material", "Page 1 Material", "Page 2 Material", "Page 3", "Page 3 Material", "Default Particles",
            "Thud", "SURF_DEFAULT_0",
            "Crate Model", "CRATE", "COM_OUTLINE", "COM_OUTLINE_CHILD", "CRATE Template",
            "Menu", "Shadow"
        ], Names(listing));
        Assert.Equal([(0x28u, "COM_OUTLINE")], Starters(listing));
    }

    [Fact]
    public void ModelsSoundsPicturesAndSceneriesArentReadAndNothingIsWritten()
    {
        var (defaultChunk, levels) = MakeChunks("beach");
        FillBeach(levels["beach"]);
        FillDefault(defaultChunk);
        Save();
        var chunks = new[] { levels["beach"], defaultChunk };
        var names = chunks.Select(chunk => Names(List(chunk))).ToList();
        DeleteDataNotRead();
        var files = Files();

        Assert.Equal(names, chunks.Select(chunk => Names(List(chunk))));

        Assert.Equal(files, Files());
        Assert.DoesNotContain(_project.AssetManager.GetAssets(), asset => asset.IsLoaded);
    }

    // The chunk's own values of an object decide what it brings, its view is in the listing with them
    [Fact]
    public void WhatTheChunkHasValuesOfItsOwnOfIsItsView()
    {
        var beach = MakeChunks("beach").Levels["beach"];
        var sound = AddSound<SoundEffect>("Step", 0x31);
        var rock = AddObject("ROCK", 0x43);
        var gem = AddObject("GEM", 0x45);
        var hero = AddObject("HERO", 0x40, data =>
        {
            data.SoundSlots = [sound.URI];
            data.ObjectSlots = [rock.URI];
        });
        Place(beach, hero);
        beach.Overrides =
        [
            new AssetOverride { Asset = hero.URI, Values = { ["AssetData.ObjectSlots[0]"] = new JObject { ["_uri"] = gem.URI.ToString() }, ["AssetData.ExitPointCount"] = 7 } },
            new AssetOverride { Asset = sound.URI, Values = { ["Pitch"] = 1000 } }
        ];
        Save();
        var built = Built(beach);
        var wave = File.ReadAllBytes(sound.FullDataPath);
        File.Delete(sound.FullDataPath);

        var listing = List(beach);

        Assert.Equal(built, Kinds(listing));
        Assert.Equal(["Step", "HERO", "Instance 0"], Names(listing).Except(["Scenery", "Chunk Links", "Particles", "GEM"]));
        Assert.Contains(gem, listing.Assets);
        Assert.DoesNotContain(rock, listing.Assets);
        var view = Find<GameObject>(listing, "HERO");
        Assert.NotSame(hero, view);
        Assert.Same(hero, view.OverriddenAsset);
        // It's still the chunk's own once the listing is made
        Assert.Equal(7, ((IAsset)view).GetData<GameObjectData>().ExitPointCount);
        Assert.Equal(gem.URI, Assert.Single(((IAsset)view).GetData<GameObjectData>().ObjectSlots));
        Assert.Equal(0, ((IAsset)hero).GetData<GameObjectData>().ExitPointCount);
        // A sound's view is made without reading the sound, which it reads once it's asked for it
        var soundView = Find<SoundEffect>(listing, "Step");
        Assert.Same(sound, soundView.OverriddenAsset);
        Assert.Equal((1000, sound.URI), (soundView.Pitch, soundView.URI));
        Assert.False(soundView.IsLoaded);
        File.WriteAllBytes(sound.FullDataPath, wave);
        Assert.Equal(22050u, ((IAsset)soundView).GetData<SoundEffectData>().GetFrequency());
    }

    // What's kept as JSON is read for its view, which has the chunk's values in it
    [Fact]
    public void AMaterialsViewHasTheChunksValues()
    {
        var chunk = MakeChunks().Default;
        FillDefault(chunk);
        var material = _project.AssetManager.GetAllAssetsOf<Material>().Single(material => material.Alias == "Page 0 Material");
        chunk.Overrides = [new AssetOverride { Asset = material.URI, Values = { ["AssetData.RenderBucket"] = 5 } }];
        Save();

        var view = Find<Material>(List(chunk), "Page 0 Material");

        Assert.Same(material, view.OverriddenAsset);
        Assert.Equal(5u, ((IAsset)view).GetData<MaterialData>().RenderBucket);
        Assert.Equal(2u, ((IAsset)material).GetData<MaterialData>().RenderBucket);
    }

    // The chunk's own version of an item is in the place of the one its instance or its own list names, with what it refers to
    [Fact]
    public void TheChunksVersionsOfItemsAreInThePlaceOfOthers()
    {
        var levels = MakeChunks("beach", "cave").Levels;
        var rock = AddObject("ROCK", 0x43);
        var shared = AddObject("HERO", 0x40);
        var beachsOwn = AddObject("HERO_beach", 0x40, data => data.ObjectSlots = [rock.URI]);
        var sound = AddSound<SoundEffect>("Step", 0x31);
        var beachsSound = AddSound<SoundEffect>("Step_beach", 0x31);
        Place(levels["beach"], shared);
        Place(levels["cave"], shared);
        levels["beach"].ChunkResources.Add(sound.URI);
        levels["cave"].ChunkResources.Add(sound.URI);
        levels["beach"].ItemVersions = [beachsOwn.URI, beachsSound.URI];
        levels["cave"].ItemVersions = [shared.URI, sound.URI];
        Save();

        foreach (var (name, versions) in new[] { ("beach", new IAsset[] { rock, beachsOwn, beachsSound }), ("cave", [shared, sound]) })
        {
            var built = Built(levels[name]);
            var listing = List(levels[name]);

            Assert.Equal(built, Kinds(listing));
            Assert.Equal(versions, listing.Assets.Where(asset => asset is GameObject or SoundEffect));
        }
    }

    // The chunk's own version of a model is in the place of the one its objects link, and plays its own animation of a slot's ID
    [Fact]
    public void TheChunksVersionOfAModelIsInThePlaceOfTheSharedOne()
    {
        var levels = MakeChunks("beach", "cave").Levels;
        var shared = AddModel("Hero", 0x12);
        var beachsOwn = AddModel("Hero_beach", 0x12);
        ((OGIData)beachsOwn.GetData()).Animations[0].MainAnimation = TestAnimations.CreateTwinAnimation(3, 1, 0x99);
        var hero = AddObject("HERO", 0x40, data => data.ModelSlots = Shows(shared));
        Place(levels["beach"], hero);
        Place(levels["cave"], hero);
        levels["beach"].ItemVersions = [beachsOwn.URI];
        Save();
        var animations = new List<byte[]>();

        foreach (var (name, version) in new[] { ("beach", beachsOwn), ("cave", shared) })
        {
            var built = Built(levels[name]);
            var listing = List(levels[name]);

            Assert.Equal(built, Kinds(listing));
            Assert.Equal([version], listing.Assets.OfType<OGI>());
            var code = TestChunks.Read<PS2AnyTwinsanityRM2>(Path.Combine(Project.GetBuildFilesPath(_platform), "Levels", "earth", $"{name}.rm2")).GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION);
            var slot = code.GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION).GetItem<ITwinObject>(hero.ID).AnimationSlots[0];
            animations.Add(TestGeometry.Serialize(code.GetItem<ITwinSection>(Constants.CODE_ANIMATIONS_SECTION).GetItem<ITwinItem>(slot)));
        }

        Assert.NotEqual(animations[0], animations[1]);
    }

    // A build puts a surface's sounds in with the ones that aren't a language's, a spoken one too
    [Fact]
    public void AnAssetOfTwoSectionsIsListedOnce()
    {
        var chunk = MakeChunks().Default;
        var spoken = AddSound<SoundEffectEN>("Ouch", 0x53, Global);
        AddElement<CollisionSurface>(chunk, "SURF_DEFAULT_0", 0, surface => new CollisionSurfaceData(surface) { ImpactSoundId = spoken.URI }, layout: 7);
        chunk.ChunkResources.Add(spoken.URI);
        Save();
        var built = Built(chunk);

        var listing = List(chunk);

        Assert.Equal([spoken.ID], built[$"code {Constants.CODE_SOUND_EFFECTS_SECTION}"]);
        Assert.Equal([spoken.ID], built[$"code {Constants.CODE_LANG_ENG_SECTION}"]);
        Assert.Equal(["Particles", "Ouch", "SURF_DEFAULT_0"], Names(listing));
    }

    // What a build leaves out because the section has another item of the ID isn't listed: the first is (the game reuses behaviours' IDs),
    // and so is a starter's
    [Fact]
    public void AssetsOfOneIdInASectionAreTheFirstOneAlone()
    {
        var beach = MakeChunks("beach").Levels["beach"];
        var firstGraph = AddGraph("COM_FIRST", 0x21);
        var secondGraph = AddGraph("COM_SECOND", 0x21, starterId: 0x3E);
        var firstModel = AddModel("First Model", 0x12);
        var secondModel = AddModel("Second Model", 0x12);
        var firstSound = AddSound<SoundEffect>("First", 0x31);
        var secondSound = AddSound<SoundEffect>("Second", 0x31);
        Place(beach, AddObject("FIRST", 0x40, data =>
        {
            data.BehaviourSlots = [firstGraph.URI];
            data.ModelSlots = Shows(firstModel);
            data.SoundSlots = [firstSound.URI];
        }));
        Place(beach, AddObject("SECOND", 0x41, data =>
        {
            data.BehaviourSlots = [secondGraph.URI];
            // Nothing plays: the build puts the animations of a model that isn't in the chunk into it
            data.ModelSlots = [new ModelSlot { Ogi = secondModel.URI }];
            data.SoundSlots = [secondSound.URI];
        }), 1);
        Save();
        var built = Built(beach);

        var listing = List(beach);

        Assert.Equal(built, Kinds(listing));
        Assert.Equal([firstGraph], listing.Assets.OfType<BehaviourGraph>());
        Assert.Equal([firstModel], listing.Assets.OfType<OGI>());
        Assert.Equal([firstSound], listing.Assets.OfType<SoundEffect>());
        // The second graph's starter has an ID of its own, so the chunk has it
        Assert.Equal([(0x20u, "COM_FIRST"), (0x3Eu, "COM_SECOND")], Starters(listing));
    }

    // An object the disc had in a chunk makes nothing into it while the chunk is the game's as the disc had it, in a chunk the disc didn't
    // have it in what it makes comes along
    [Fact]
    public void WhatTheDiscsObjectsMakeStaysWhereTheGameArrangedIt()
    {
        var levels = MakeChunks("beach", "cave").Levels;
        AddObject("LOCK", 0x51);
        var graph = AddGraph("COM_DOOR", 0x37, commands: Makes("LOCK"));
        var door = AddObject("DOOR", 0x62, data => data.BehaviourSlots = [graph.URI]);
        Place(levels["beach"], door);
        Place(levels["cave"], door);
        levels["beach"].ItemVersions = [door.URI];
        _project.WriteRetail();
        Project.LegacyMode = false;

        foreach (var (name, objects) in new[] { ("beach", new[] { "DOOR" }), ("cave", new[] { "LOCK", "DOOR" }) })
        {
            var built = Built(levels[name]);
            var listing = List(levels[name]);

            Assert.Equal(built, Kinds(listing));
            Assert.Equal(objects, listing.Assets.OfType<GameObject>().Select(gameObject => gameObject.Alias));
        }
    }

    // A plugin's kind that's no item of a section: the first note of the chunk puts in what all of them say
    private sealed class Note : SerializableAsset
    {
        public override UInt32 Section => 0;

        public GameObject? Found { get; init; }

        public override AbstractAssetData GetData() => throw new InvalidOperationException("Not read");

        public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
        {
            var notes = factory.Chunk!.Chunk.ChunkResources.Select(AssetManager.Get().GetAsset).OfType<Note>().ToList();
            if (notes[0] == this)
            {
                ChunkSlots.Put(factory.Chunk, this, ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM), new BaseTwinItem(Encoding.UTF8.GetBytes("Notes")));
            }

            Found?.ResolveChunkResources(factory, section.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION));
        }
    }

    // One that's an item of the chunk's files
    private sealed class Marker : SerializableAsset
    {
        public override UInt32 Section => 0x7E;

        public override AbstractAssetData GetData() => (MarkerData)(AssetData ?? throw new InvalidOperationException("Not read"));
    }

    private sealed class MarkerData(IAsset owner) : AbstractAssetData(owner)
    {
        protected override void Dispose(bool disposing)
        {
        }

        public override void Import(LabURI package, string? variant, int? layoutId)
        {
        }

        public override ITwinItem Export(ITwinItemFactory factory) => new BaseTwinItem([1, 2, 3]);
    }

    // What's internal (a part of another asset, read of its file) isn't
    [Fact]
    public void PluginsKindsAndRawItemsWrittenBackAreListed()
    {
        var beach = MakeChunks("beach").Levels["beach"];
        var crab = AddObject("CRAB", 0x46);
        AddRaw(beach, ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_1_ITEM), writtenBack: true);
        AddRaw(beach, ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_2_ITEM), writtenBack: false);
        Save();
        var part = _project.Add(new Mesh { IsInternal = true, InternalOwner = crab }, "Part", package: Levels);
        var marker = _project.Add(new Marker(), "Marker", 0x7D, Levels);
        marker.SetData(new MarkerData(marker));
        var notes = new[] { new Note(), new Note { Found = crab }, new Note { Found = crab } }.Select((note, index) => _project.Add(note, $"Note {index}", (UInt32)index, Levels));
        beach.ChunkResources.AddRange([marker.URI, ..notes.Select(note => note.URI), part.URI]);

        var listing = List(beach);

        Assert.Equal(["Scenery", "Chunk Links", "Particles", "Scenery_Unused_1", "Marker", "Note 0", "CRAB", "Note 1", "Note 2"], Names(listing));
    }

    // Chunks list in parallel, each one's listing the same as on its own and the scripts compiled once for all of them
    [Fact]
    public void ChunksListInParallelSharingTheScriptsCompiles()
    {
        var chunks = MakeChunks(Enumerable.Range(0, 16).Select(index => $"cave{index}").ToArray()).Levels.Values.ToList();
        AddObject("ROCK", 0x43);
        AddGraph("COM_CHILD", 0x23);
        var graph = AddGraph("COM_HERO", 0x21, "COM_CHILD", Makes("ROCK"));
        var hero = AddObject("HERO", 0x40, data =>
        {
            data.BehaviourSlots = [graph.URI];
            data.ModelSlots = Shows(AddModel("Hero Model", 0x12));
        });
        foreach (var (chunk, index) in chunks.Select((chunk, index) => (chunk, index)))
        {
            Place(chunk, hero);
            chunk.Overrides = index % 2 == 0 ? [] : [new AssetOverride { Asset = hero.URI, Values = { ["AssetData.ExitPointCount"] = index } }];
        }

        Save();
        var alone = chunks.Select(List).ToList();
        var factory = Factory();

        var listings = new ChunkListing[chunks.Count];
        Parallel.For(0, chunks.Count, index => listings[index] = Project.ListChunk(chunks[index], factory));

        Assert.Equal(2, factory.CompiledBehaviours.Count);
        for (var index = 0; index < chunks.Count; index++)
        {
            Assert.Equal(Names(alone[index]), Names(listings[index]));
            Assert.Equal(Kinds(alone[index]), Kinds(listings[index]));
            var listed = Find<GameObject>(listings[index], "HERO");
            Assert.Equal(index % 2 == 0 ? null : hero, listed.OverriddenAsset);
            Assert.Equal(index % 2 == 0 ? 0 : index, ((IAsset)listed).GetData<GameObjectData>().ExitPointCount);
        }
    }

    // The game tells assets apart by their IDs: a later mod's object of an earlier one's is listed next to it like it's built, with the ID the
    // build gives it
    [Fact]
    public void ModsObjectsOfOneIdAreBothListed()
    {
        var beach = MakeChunks("beach").Levels["beach"];
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second");
        Place(beach, AddObject("Crab", 0x500, package: first.Package()));
        Place(beach, AddObject("Lobster", 0x500, package: second.Package()), 1);
        TestMod.InstallAll(first, second);
        var project = _project.Reopen();
        _project.Manager.BuildProjectTree(follows: false);
        beach = project.AssetManager.GetAsset<LevelChunk>(beach.URI);

        var listing = List(beach);

        Assert.Equal(["Crab", "Lobster"], listing.Assets.OfType<GameObject>().Select(gameObject => gameObject.Alias));
        using (TT_Lab.Mods.ModIds.Remap(project, GamePlatform.PS2).Use())
        {
            Assert.Equal(Built(beach), Kinds(listing));
            Assert.Equal(Names(listing), Names(List(beach)));
        }
    }

    // What the resolution of a chunk's resources refuses fails its listing like its build, nothing of it stays on the flow
    [Fact]
    public void WhatCantBeResolvedIsNamed()
    {
        var beach = MakeChunks("beach").Levels["beach"];
        var graph = AddGraph("COM_HERO", 0x21, commands: "         NoSuchCommand();\n");
        Place(beach, AddObject("HERO", 0x40, data => data.BehaviourSlots = [graph.URI]));
        Save();

        var refused = Assert.Throws<BuildException>(() => List(beach));

        Assert.Equal("Instance 0 of beach", refused.What);
        Assert.StartsWith("COM_HERO's script doesn't compile:", refused.InnerException!.Message);
        Assert.Equal(refused.Message, Assert.Throws<BuildException>(() => Project.PackChunk(beach.URI)).Message);
        Assert.Null(AssetDataScope.Current);
        Assert.Null(LayoutIndexes.Current);
        Assert.Null(ChunkOverrides.Current);
    }
}
