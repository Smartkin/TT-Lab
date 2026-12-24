using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Mods;
using TT_Lab.Tests.Support;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Mods;

// The game tells objects, behaviours, command sequences, models, sounds and collision surfaces apart by their IDs, which mods made apart give
// their new assets alike: a build gives a later layer's asset of an earlier layer's ID the lowest ID free of its kind and version (M12), in
// memory, what refers to it following (slots, instances, scripts' names); the same every time, the mods' load order deciding which
[Collection(ProjectCollection.Name)]
public sealed class ModIdsTests : IDisposable
{
    private const UInt32 SharedId = 0x500;

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private GameObject AddObject(string name, UInt32 id, Package package, Action<GameObjectData>? fill = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package);
        var data = new GameObjectData(gameObject) { Name = name.ToUpperInvariant() };
        fill?.Invoke(data);
        gameObject.SetData(data);
        return gameObject;
    }

    private void Place(LevelChunk chunk, GameObject gameObject, UInt32 id)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = chunk.AdditionalPath!, LayoutID = 0 }, $"Instance {id}", id, Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = gameObject.URI });
        chunk.ChunkResources.Add(instance.URI);
    }

    private ITwinSection BuiltObjects(string files)
    {
        var rm2 = TestChunks.Read<PS2AnyTwinsanityRM2>(Path.Combine(files, "Levels", "earth", "beach.rm2"));
        return rm2.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION);
    }

    private static List<UInt32> Ids(ITwinSection section) => Enumerable.Range(0, section.GetItemsAmount()).Select(i => section.GetItem(i).GetID()).Order().ToList();

    // Two mods' objects of one ID build with IDs of their own: the earlier mod's keeps it, the later one's the lowest free, which its other
    // object's slot and command pack (a name) are written with. A chunk built with it is built again once the ID it's given is another
    [Fact]
    public void TwoModsObjectsOfOneIdBuildWithIdsOfTheirOwn()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (_, levels) = chunks.Make("beach");
        var beach = levels["beach"];
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second");
        var crab = AddObject("Crab", SharedId, first.Package());
        var lobster = AddObject("Lobster", SharedId, second.Package());
        var shell = AddObject("Shell", SharedId + 1, second.Package(), data =>
        {
            data.ObjectSlots = [lobster.URI];
            data.BehaviourPack = "SendUserMessage({}, {object = Lobster}, 0, 0);\n";
        });
        Place(beach, crab, 0);
        Place(beach, shell, 1);
        TestMod.InstallAll(first, second);
        _project.Reopen();
        // The build finds the levels through the packages' folders, which opening a project makes
        _project.Manager.BuildProjectTree(follows: false);

        var objects = BuiltObjects(Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));

        Assert.Equal([1, SharedId, SharedId + 1], Ids(objects));
        Assert.Equal("CRAB", objects.GetItem<ITwinObject>(SharedId).Name);
        Assert.Equal("LOBSTER", objects.GetItem<ITwinObject>(1).Name);
        var built = objects.GetItem<ITwinObject>(SharedId + 1);
        Assert.Equal(new UInt16[] { 1 }, built.ObjectSlots);
        Assert.Contains("{object = 1}", AgentLabDecompiler.Decompile(built.BehaviourPack, new DefaultGraphResolver(new DefaultStarterResolver(null, null))));
        // Nothing of the project changed: the asset keeps its own ID
        Assert.Equal(SharedId, Project.AssetManager.GetAsset(lobster.URI).ID);

        // An object of the game's taking the ID: the lobster gets the next one, the beach is built again with it
        AddObject("Clam", 1, Project.Ps2Package).Serialize(SerializationFlags.SaveData);
        objects = BuiltObjects(Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));

        Assert.Equal("LOBSTER", objects.GetItem<ITwinObject>(2).Name);
        Assert.Equal(new UInt16[] { 2 }, objects.GetItem<ITwinObject>(SharedId + 1).ObjectSlots);
    }

    // A chunk listing a mod's object as its own of the ID (Replace Everywhere put it in a game's place) has another mod's object of it besides
    [Fact]
    public void AChunksOwnObjectIsNoOtherModsOfItsId()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (_, levels) = chunks.Make("beach");
        var beach = levels["beach"];
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second");
        var crab = AddObject("Crab", SharedId, first.Package());
        var lobster = AddObject("Lobster", SharedId, second.Package());
        Place(beach, crab, 0);
        Place(beach, lobster, 1);
        beach.ItemVersions.Add(crab.URI);
        TestMod.InstallAll(first, second);
        _project.Reopen();
        _project.Manager.BuildProjectTree(follows: false);

        var objects = BuiltObjects(Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));

        Assert.Equal([1, SharedId], Ids(objects));
        Assert.Equal(("LOBSTER", "CRAB"), (objects.GetItem<ITwinObject>(1).Name, objects.GetItem<ITwinObject>(SharedId).Name));
    }

    private SoundEffect AddSound(string name, UInt32 id, Package package, byte sample)
    {
        var sound = _project.Add(new SoundEffect(), name, id, package);
        var wave = Path.Combine(_project.Root, $"{name}.wav");
        Directory.CreateDirectory(_project.Root);
        short channels = 1;
        uint rate = 22050;
        using (var writer = new BinaryWriter(File.Create(wave)))
        {
            Riff.SaveRiff(writer, Enumerable.Repeat(sample, 280 * 2).ToArray(), ref channels, ref rate);
        }

        sound.SetData(new SoundEffectData(sound, wave));
        return sound;
    }

    // Sounds too: the chunk has both, and each object's slot names its own. The later one was left out of the chunk, its own ID taken in it
    [Fact]
    public void TwoModsSoundsOfOneIdBuildWithIdsOfTheirOwn()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var beach = chunks.Make("beach").Levels["beach"];
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second");
        var snap = AddSound("Snap", SharedId, first.Package(), 0x11);
        var click = AddSound("Click", SharedId, second.Package(), 0x22);
        Place(beach, AddObject("Crab", SharedId, first.Package(), data => data.SoundSlots = [snap.URI]), 0);
        Place(beach, AddObject("Lobster", SharedId + 1, second.Package(), data => data.SoundSlots = [click.URI]), 1);
        TestMod.InstallAll(first, second);
        _project.Reopen();
        _project.Manager.BuildProjectTree(follows: false);

        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        var objects = BuiltObjects(files);
        Assert.Equal(new UInt16[] { (UInt16)SharedId }, objects.GetItem<ITwinObject>(SharedId).SoundSlots);
        Assert.Equal(new UInt16[] { 1 }, objects.GetItem<ITwinObject>(SharedId + 1).SoundSlots);
        var rm2 = TestChunks.Read<PS2AnyTwinsanityRM2>(Path.Combine(files, "Levels", "earth", "beach.rm2"));
        var sounds = rm2.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>(Constants.CODE_SOUND_EFFECTS_SECTION);
        Assert.Equal([1, SharedId], Ids(sounds));
        Assert.NotEqual(sounds.GetItem<ITwinSound>(1).Sound, sounds.GetItem<ITwinSound>(SharedId).Sound);
    }

    // Two mods of one name are two layers, told apart by their IDs the way builds rank them: their objects of one ID collide and the later
    // mod's is given another ID
    [Fact]
    public void ModsOfOneNameAreLayersOfTheirOwn()
    {
        var first = new TestMod(_project, "a.crates");
        var second = new TestMod(_project, "b.crates");
        AddObject("Box", SharedId, first.Package());
        AddObject("Crate", SharedId, second.Package());
        TestMod.InstallAll(first, second);
        foreach (var mod in new[] { first, second })
        {
            var manifest = Path.Combine(mod.Root, ModManifest.FileName);
            var json = JObject.Parse(File.ReadAllText(manifest));
            json["Name"] = "Crates";
            File.WriteAllText(manifest, json.ToString());
        }

        _project.Reopen();

        var collision = Assert.Single(ModIds.FindCollisions(Project));
        Assert.Equal(["Crates", "Crates"], collision.Assets.Select(asset => asset.Layer));
        var given = Assert.Single(ModIds.NewIds(Project));
        Assert.Equal(("Crate", "b.crates", 1u), (given.Asset.Name, given.Asset.Mod, given.NewId));
    }

    // The IDs given are the same every time whatever order the assets came in: collisions by kind and ID, each one's layers in load order
    // (the game's keep theirs, then the mods' as their layers apply, the project's last), the lowest IDs free of the kind (a behaviour's odd,
    // its starter's and the command sequences' packs' taken too)
    [Fact]
    public void TheIdsGivenAreTheSameEveryTimeInLoadOrder()
    {
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second");
        var third = new TestMod(_project, "c.third");
        AddObject("Mine", SharedId, Project.BasePackage);
        AddObject("Thirds", SharedId, third.Package());
        AddObject("Seconds", SharedId, second.Package());
        AddObject("Firsts", SharedId, first.Package());
        AddObject("Taken", 1, Project.Ps2Package);
        foreach (var (package, name, id) in new[] { (third.Package(), "COM_THIRD", 0x31u), (first.Package(), "COM_FIRST", 0x31u), (Project.Ps2Package, "COM_GAME", 1u) })
        {
            var graph = _project.Add(new BehaviourGraph(), name, id, package);
            graph.SetData(new BehaviourGraphData(graph) { Graph = $"behaviour {name} {{}}" });
        }

        TestMod.InstallAll(first, second, third);
        _project.Reopen();

        var given = ModIds.NewIds(Project);

        Assert.Equal(given, ModIds.NewIds(Project));
        // The objects first: 1 is the game's; then the behaviours: 1 and its starter 0 taken, the first's 0x31 and 0x30
        Assert.Equal([("Seconds", 2u), ("Thirds", 3u), ("Mine", 4u), ("COM_THIRD", 3u)], given.Select(id => (id.Asset.Name, id.NewId)).ToList());
        Assert.All(given, id => Assert.Contains(id.Keeper.Name, new[] { "Firsts", "COM_FIRST" }));
        var mine = Project.AssetManager.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.Name == "Mine");
        using (ModIds.Remap(Project, GamePlatform.PS2).Use())
        {
            Assert.Equal(4u, mine.ExportTwinID);
            Assert.Equal(SharedId, Project.AssetManager.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.Name == "Firsts").ExportTwinID);
        }

        Assert.Equal(SharedId, mine.ExportTwinID);
        Assert.Empty(ModIds.Remap(Project, GamePlatform.Xbox).Given);
    }
}
