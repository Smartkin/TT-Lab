using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// What scripts and command packs refer to is in the link index (Q35): a graph's or command sequence's script, a game object's command pack and a
// chunk's own values of objects' packs, each reference by what it names (a child, an object, a default chunk's collision surface, a default
// particle system by its name or index under the default particles), names found again when what they could find changes, a script that
// doesn't parse partial, and the definitions a script is read with a stamp of it
[Collection(ProjectCollection.Name)]
public sealed class ScriptLinkIndexTests : IDisposable
{
    private static readonly LinkIndexOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(20),
        MostDelay = TimeSpan.FromMilliseconds(200),
        PersistDelay = TimeSpan.FromMilliseconds(200),
    };

    private readonly TestProject _project = new();
    private LinkIndex? _index;
    private UInt32 _nextId = 0x100;
    private readonly GameObject _crate;
    private readonly CollisionSurface _water;
    private readonly DefaultParticles _particles;

    public ScriptLinkIndexTests()
    {
        var global = _project.Project.GlobalPackagePS2;
        _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: global).Serialize();
        Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_DEFAULT_0", 0, global);
        _water = Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_WATER_1", 1, global);
        _particles = Add(new DefaultParticles(), "Default Particles", package: global);
        var data = new DefaultParticleData(_particles);
        data.ParticleSystems.AddRange(new[] { "CRATE_BREAK", "XXX", "XXX", "WATER_SPLASH" }.Select(name => new ParticleSystem { Name = name }));
        _particles.SetData(data);
        _crate = Add(new GameObject(), "CRATE_12", 0x12);
    }

    public void Dispose()
    {
        _index?.Stop();
        _project.Dispose();
    }

    private Package Ps2 => _project.Project.Ps2Package;

    private T Add<T>(T asset, string name, UInt32? id = null, Package? package = null) where T : SerializableAsset
    {
        _project.Add(asset, name, id ?? _nextId++, package ?? Ps2);
        asset.Serialize();
        return asset;
    }

    private BehaviourGraph AddScript(string name, string script, Package? package = null)
    {
        var graph = Add(new BehaviourGraph(), name, null, package);
        File.WriteAllText(graph.FullDataPath, script);
        return graph;
    }

    private GameObject AddPack(string name, string pack, Package? package = null)
    {
        var gameObject = Add(new GameObject(), name, null, package);
        File.WriteAllText(gameObject.FullDataPath, JsonConvert.SerializeObject(new { Name = name, BehaviourPack = pack }, Formatting.Indented));
        return gameObject;
    }

    private async Task<LinkIndex> ReadyIndex()
    {
        _index?.Stop();
        _index = LinkIndex.Start(_project.Manager, _project.Project, Fast);
        await _index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        return _index;
    }

    private async Task<List<IndexedLink>> LinksTo(IAsset target) => (await _index!.HoldersOf([target.URI]).WaitAsync(TimeSpan.FromSeconds(30))).ToList();

    private async Task<List<LinkUsage>> UsagesOf(IAsset target) => (await _index!.UsagesOf([target.URI]).WaitAsync(TimeSpan.FromSeconds(30))).ToList();

    private static string Behaviour(string name, string child, string body) =>
        $"behaviour {name} {{\n   state S({child}) {{\n      if FocusActorEquals(CRATE_12) > 0.5 {{\n{body}         execute S;\n      }}\n   }}\n}}\n";

    private static string Message(string objectReference) => $"SendUserMessage({{}}, {{object = {objectReference}}}, 0, 0);";

    private static string Particle(string system) => $"DoParticle({{system = {system}}}, {{}}, 0.0, 0.0, 0.0, 0.0);";

    // Every holder and kind: a graph's child, objects of its conditions and commands by name and URI, a default chunk's surface, default
    // particle systems by name and index; a command sequence's and an object's pack's objects; a chunk's own value of an object's pack
    [Fact]
    public async Task EveryKindAScriptOrPackRefersToIsIndexed()
    {
        var child = Add(new BehaviourGraph(), "COM_CHILD");
        var script = AddScript("COM_SCRIPT", Behaviour("COM_SCRIPT", "COM_CHILD",
            $"         SetSurface({{surface = SURF_WATER_1}});\n         {Particle("WATER_SPLASH")}\n         {Particle("1")}\n         {Message($"\"{_crate.URI}\"")}\n"));
        var sequence = Add(new BehaviourCommandsSequence(), "Library");
        File.WriteAllText(sequence.FullDataPath, $"[InstanceType(Pickup)]\n[GlobalIndex(5)]\nlibrary L {{\n   {Message("CRATE_12")}\n}}\n");
        var pack = $"{Message("CRATE_12")}\n{Particle("WATER_SPLASH")}\n";
        var shell = AddPack("SHELL", pack);
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "levels/beach" }, "beach", package: Ps2);
        var chunkPack = Message("CRATE_12");
        chunk.Overrides.Add(new AssetOverride { Asset = shell.URI, Values = { [ScriptHolders.ChunkPackKey] = chunkPack } });
        chunk.Serialize();
        await ReadyIndex();

        Assert.Equal([(script.URI.ToString(), LinkExtractors.ScriptChild, LinkFlags.Name)], (await LinksTo(child)).Select(link => (link.Holder, link.Kind, link.Flags)));
        var objects = await LinksTo(_crate);
        Assert.Equal(new[] { chunk.URI, script.URI, sequence.URI, shell.URI }.Select(uri => uri.ToString()).Order(), objects.Select(link => link.Holder).Distinct().Order());
        Assert.All(objects, link => Assert.Equal(LinkExtractors.ScriptObject, link.Kind));
        Assert.Contains(objects, link => link.Holder == script.URI.ToString() && link.Flags == LinkFlags.None);
        Assert.Contains(objects, link => link.Holder == script.URI.ToString() && link.Flags == LinkFlags.Name);
        Assert.Equal([(script.URI.ToString(), LinkExtractors.ScriptSurface)], (await LinksTo(_water)).Select(link => (link.Holder, link.Kind)));
        var systems = await LinksTo(_particles);
        Assert.Equal(new[] { (script.URI.ToString(), "#1"), (script.URI.ToString(), "WATER_SPLASH"), (shell.URI.ToString(), "WATER_SPLASH") }.Order(),
            systems.Select(link => (link.Holder, link.Via!)).Order());
        Assert.All(systems, link => Assert.Equal(LinkExtractors.ScriptParticle, link.Kind));

        // Where: the script's text, an object's pack in its data's string, a chunk's own value in its metadata's string
        var text = File.ReadAllText(script.FullDataPath);
        var usages = await UsagesOf(_crate);
        Assert.Equal("CRATE_12", usages.Where(usage => usage.Holder == script.URI.ToString() && usage.Flags == LinkFlags.Name).Select(usage => text[usage.Location.Span!.Value.Start..usage.Location.Span.Value.End]).Single());
        var inPack = Assert.Single(usages, usage => usage.Holder == shell.URI.ToString());
        Assert.True(inPack.Location.InString);
        Assert.Equal(ScriptHolders.PackProperty, inPack.Location.Path);
        Assert.Equal("CRATE_12", pack[inPack.Location.Span!.Value.Start..inPack.Location.Span.Value.End]);
        var inChunk = Assert.Single(usages, usage => usage.Holder == chunk.URI.ToString());
        Assert.True(inChunk.Location.InString);
        Assert.Equal(chunkPack, (string?)JsonPaths.Find(JObject.Parse(File.ReadAllText(Path.Combine(_project.Project.ProjectPath, inChunk.Location.File!))), inChunk.Location.Path!));
        Assert.Equal("CRATE_12", chunkPack[inChunk.Location.Span!.Value.Start..inChunk.Location.Span.Value.End]);
        Assert.Equal(new[] { "#1", "WATER_SPLASH", "WATER_SPLASH" }.Order(), (await UsagesOf(_particles)).Select(usage => usage.Location.SubKey!).Order());
    }

    // A script that doesn't parse has the children and URIs the lexer finds and is partial: its commands' references aren't known; a URI of
    // no reference's place is a link of no kind
    [Fact]
    public async Task AScriptThatDoesntParseIsPartial()
    {
        var child = Add(new BehaviourGraph(), "COM_CHILD");
        var broken = AddScript("COM_BROKEN", $"behaviour COM_BROKEN {{\n   state S(COM_CHILD) {{\n      {Message($"\"{_crate.URI}\"")}\n      @\n   }}\n}}\n");
        var whole = AddScript("COM_WHOLE", Behaviour("COM_WHOLE", "COM_CHILD", string.Empty));
        await ReadyIndex();

        Assert.Equal(new[] { broken.URI.ToString(), whole.URI.ToString() }.Order(), (await LinksTo(child)).Select(link => link.Holder).Order());
        var uri = Assert.Single(await LinksTo(_crate), link => link.Holder == broken.URI.ToString());
        Assert.Equal(LinkExtractors.Script, uri.Kind);
        Assert.Equal([broken.URI.ToString()], await _index!.PartialHoldersAsync());
    }

    // A name is found again when what it could find changes: an object of another package once the script's package depends on it, a
    // default chunk's particle system's index once the particles are saved with fewer systems. A system's name links the particles whatever
    // system it finds, renamed and saved too (its scripts are renamed with it, ParticleSystemLinks)
    [Fact]
    public async Task NamesAreFoundAgainWhenWhatTheyCouldFindChanges()
    {
        var global = _project.Project.GlobalPackagePS2;
        var mine = new Package("Mine");
        mine.AddDependency(global.URI);
        mine.RegenerateUri();
        _project.AssetManager.AddAsset(mine);
        mine.Serialize();
        var theirs = new Package("Theirs");
        theirs.AddDependency(global.URI);
        theirs.RegenerateUri();
        _project.AssetManager.AddAsset(theirs);
        theirs.Serialize();
        var theirObject = Add(new GameObject(), "THEIR_OBJECT", null, theirs);
        var script = AddScript("COM_MINE", $"behaviour COM_MINE {{\n   state S() {{\n      if FocusActorEquals(THEIR_OBJECT) > 0.5 {{\n         {Particle("WATER_SPLASH")}\n" +
                                           $"         {Particle("3")}\n      }}\n   }}\n}}\n", mine);
        await ReadyIndex();
        Assert.Empty(await LinksTo(theirObject));
        Assert.Null(Assert.Single(await _index!.HoldersOfName("THEIR_OBJECT")).Target);

        mine.AddDependency(theirs.URI);
        mine.Serialize();
        Assert.Equal([(script.URI.ToString(), LinkFlags.Name)], (await LinksTo(theirObject)).Select(link => (link.Holder, link.Flags)));

        Assert.Equal(["#3", "WATER_SPLASH"], (await LinksTo(_particles)).Where(link => link.Holder == script.URI.ToString()).Select(link => link.Via!).Order(StringComparer.Ordinal));
        var systems = ((IAsset)_particles).GetData<DefaultParticleData>().ParticleSystems;
        systems[3].Name = "SPLASH";
        systems.RemoveAt(0);
        _particles.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        for (var wait = 0; wait < 300 && (await _index.HoldersOfName("#3")).Any(link => link.Target != null); wait++)
        {
            await Task.Delay(20);
        }

        Assert.Null(Assert.Single(await _index.HoldersOfName("#3")).Target);
        Assert.Equal(_particles.URI, Assert.Single(await _index.HoldersOfName("WATER_SPLASH")).Target);
        Assert.Equal([(script.URI.ToString(), "WATER_SPLASH")], (await LinksTo(_particles)).Select(link => (link.Holder, link.Via!)));
    }

    // A default particle system's reference links the default chunk's particles of its holder's version by its sub-key, the name it's written
    // by (a name only a document's unsaved data has finds no system in their file) or '#' and its number within the systems of their saved
    // file: past them it's a level's system. Find usages of a system looks for its keys among them
    [Fact]
    public async Task AParticleSystemsReferenceLinksItsDefaultParticlesByWhatItsWrittenAs()
    {
        var script = AddScript("COM_SPLASH", Behaviour("COM_SPLASH", string.Empty, $"         {Particle("SPLASH")}\n         {Particle("3")}\n         {Particle("4")}\n"));
        var data = ((IAsset)_particles).GetData<DefaultParticleData>();
        _particles.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        data.ParticleSystems[3].Name = "SPLASH";
        data.ParticleSystems.Add(new ParticleSystem { Name = "FIRE" });
        await ReadyIndex();

        Assert.Equal(["#3", "SPLASH"], (await UsagesOf(_particles)).Where(usage => usage.Holder == script.URI.ToString()).Select(usage => usage.Location.SubKey!)
            .Order(StringComparer.Ordinal));
        Assert.Null(Assert.Single(await _index!.HoldersOfName("#4")).Target);
    }

    // The definitions a script and a pack are read with are a stamp of theirs: other definitions read them again
    [Fact]
    public async Task TheDefinitionsAScriptIsReadWithAreAStampOfIt()
    {
        var script = AddScript("COM_SCRIPT", Behaviour("COM_SCRIPT", "COM_SCRIPT", string.Empty));
        var shell = AddPack("SHELL", Message("CRATE_12"));
        var index = await ReadyIndex();
        var holder = LinkHolder.Of(script, _project.Project.ProjectPath);
        var stamp = LinkStamp.OfValue(ScriptLinks.DefinitionsValue, TT_Lab.Project.Project.GetActionDefinitionsFile(script));
        Assert.True(stamp.Holds(holder));
        Assert.False(LinkStamp.OfValue(ScriptLinks.DefinitionsValue, "ActionDefinitionsPs2.lab#000000000000").Holds(holder));
        await index.SaveAsync();
        var kept = LinkIndexFile.Read(LinkIndexFile.PathOf(_project.Project.ProjectPath), LinkIndexFile.CoreFingerprint(), LinkExtractors.Fingerprint())!;
        Assert.Contains(stamp, kept[script.URI.ToString()].Stamps);
        Assert.Contains(stamp, kept[shell.URI.ToString()].Stamps);
    }
}
