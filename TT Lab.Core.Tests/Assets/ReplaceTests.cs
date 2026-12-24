using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Assets.Replace;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Project.Links;
using TT_Lab.Project.Prefabs;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// Replacing an asset with another everywhere: the links ticked get the replacement where they are and nothing else changes, the game's
// assets get it in the project's overrides of them, links whose fields don't take the replacement or whose holders have unsaved changes are
// left with the reason, a failure takes everything back, and the last replace can be undone while nothing changed its files
[Collection(ProjectCollection.Name)]
public sealed class ReplaceTests : IDisposable
{
    private static readonly LinkIndexOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(20),
        MostDelay = TimeSpan.FromMilliseconds(200),
        PersistDelay = TimeSpan.FromMilliseconds(200),
    };

    private TestProject _project = new();
    private LinkIndex? _index;
    private UInt32 _nextId = 0x100;

    public void Dispose()
    {
        ReplaceExecutor.BeforeWrite = null;
        _index?.Stop();
        _project.Manager.StopTreeWatcher();
        _project.Dispose();
    }

    private Package Ps2 => _project.Project.Ps2Package;

    private TestProject ReadOnly()
    {
        _project.Dispose();
        _project = new TestProject(legacy: false);
        return _project;
    }

    private async Task StartIndex()
    {
        // Replacing waits for nothing else working on the project
        _project.Manager.WorkableProject = true;
        _index?.Stop();
        _index = LinkIndex.Start(_project.Manager, _project.Project, Fast);
        await _index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
    }

    // Written the way unpacking writes the game's packages
    private T Write<T>(T asset) where T : SerializableAsset
    {
        using (RetailWrites.AllowAll())
        {
            asset.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
        }

        return asset;
    }

    private GameObject AddObject(string name, Package? package = null, params LabURI[] slots)
    {
        var gameObject = _project.Add(new GameObject(), name, _nextId++, package ?? Ps2);
        var data = new GameObjectData(gameObject) { Name = name };
        data.ObjectSlots.AddRange(slots);
        gameObject.SetData(data);
        return Write(gameObject);
    }

    private Package AddPackage(string name, params Package[] dependencies)
    {
        var package = new Package(name);
        foreach (var dependency in dependencies)
        {
            package.AddDependency(dependency.URI);
        }

        package.RegenerateUri();
        _project.AssetManager.AddAsset(package);
        package.Serialize();
        return package;
    }

    // Its JSON padded to 4 bytes with spaces, the way TT Lab writes model files
    private static byte[] ModelFile(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json + new string(' ', -Encoding.UTF8.GetByteCount(json) & 3));
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write("TLM\0"u8.ToArray());
            writer.Write(2);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        return stream.ToArray();
    }

    private static string ModelJson(byte[] bytes) => Encoding.UTF8.GetString(bytes, 12, BitConverter.ToInt32(bytes, 8));

    private static List<LabURI> SlotsIn(string dataPath) => JObject.Parse(File.ReadAllText(dataPath))["ObjectSlots"]!.Select(slot => new LabURI((string)slot["_uri"]!)).ToList();

    // Every file of the project but the build folder's and the project's own file (opening the project again writes it) by its path, with
    // its SHA-256
    private Dictionary<string, string> Files()
    {
        var build = Path.Combine(_project.Project.ProjectPath, "build") + Path.DirectorySeparatorChar;
        return Directory.GetFiles(_project.Project.ProjectPath, "*", SearchOption.AllDirectories)
            .Where(file => !file.StartsWith(build, StringComparison.Ordinal) && !file.EndsWith(".tson", StringComparison.Ordinal))
            // Legacy mode's record is written half a second after, which can come between two looks
            .Where(file => Path.GetFileName(file) != LegacyWrites.FileName)
            .ToDictionary(file => file, FileListing.Sha256OfFile);
    }

    private static async Task<ReplacePlan> Plan(IAsset target, IAsset replacement) => await ReplacePlan.MakeAsync(target.URI, replacement.URI).WaitAsync(TimeSpan.FromSeconds(30));

    // Only the ticked links of a file change, the rest of it stays as it was; the holder references the replacement and still the target
    [Fact]
    public async Task APartialReplaceChangesOnlyWhatsTicked()
    {
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var crate = AddObject("Crate", null, target.URI, target.URI, target.URI);
        var before = File.ReadAllText(crate.FullDataPath);
        await StartIndex();

        var plan = await Plan(target, replacement);
        Assert.Equal(3, plan.Usages.Count);
        Assert.All(plan.Usages, usage => Assert.True(usage.IsAllowed, usage.Reason));
        var ticked = plan.Usages.Where(usage => usage.Usage.Location.Path != "ObjectSlots[1]").ToList();
        var result = await ReplaceExecutor.RunAsync(plan, ticked);

        Assert.Equal(2, result.Replaced);
        // Only the strings of the links ticked changed
        var parts = before.Split($"\"{target.URI}\"");
        Assert.Equal(4, parts.Length);
        Assert.Equal($"{parts[0]}\"{replacement.URI}\"{parts[1]}\"{target.URI}\"{parts[2]}\"{replacement.URI}\"{parts[3]}", File.ReadAllText(crate.FullDataPath));
        Assert.Contains(replacement.URI, crate.References);
        Assert.Contains(target.URI, crate.References);
        Assert.Equal([crate.URI.ToString()], (await _index!.HoldersOf([replacement.URI])).Select(link => link.Holder));
    }

    // A game's asset gets the links in the project's override of it, its own files stay: JSON data as values of the override, a model file
    // and a script as the override's data file
    [Fact]
    public async Task AGamesAssetGetsTheReplacementInItsOverride()
    {
        ReadOnly();
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var crate = AddObject("Crate", null, target.URI);
        var material = Write(_project.Add(new Material(), "Hat", _nextId++, Ps2));
        var otherMaterial = Write(_project.Add(new Material(), "Cap", _nextId++, Ps2));
        var hat = _project.Add(new OGI(), "Hat Model", _nextId++, Ps2);
        using (RetailWrites.AllowAll())
        {
            hat.Serialize();
        }

        File.WriteAllBytes(hat.FullDataPath, ModelFile($$"""{"materials":[{"uri":"{{material.URI}}"}],"images":[]}"""));
        var child = Write(_project.Add(new BehaviourGraph(), "COM_CHILD", _nextId++, Ps2));
        var otherChild = Write(_project.Add(new BehaviourGraph(), "COM_OTHER", _nextId++, Ps2));
        var script = _project.Add(new BehaviourGraph(), "COM_SCRIPT", _nextId++, Ps2);
        using (RetailWrites.AllowAll())
        {
            script.Serialize();
        }

        File.WriteAllText(script.FullDataPath, "behaviour COM_SCRIPT\n{\n   state Start(COM_CHILD)\n   {\n   }\n}\n");
        var retail = Files().Where(file => file.Key.Contains(Path.Combine("assets", "PS2"))).ToDictionary();
        await StartIndex();

        var plan = await Plan(target, replacement);
        await ReplaceExecutor.RunAsync(plan, plan.Usages);
        var models = await Plan(material, otherMaterial);
        await ReplaceExecutor.RunAsync(models, models.Usages);
        var scripts = await Plan(child, otherChild);
        Assert.Equal("COM_OTHER", Assert.Single(scripts.Usages).Written);
        await ReplaceExecutor.RunAsync(scripts, scripts.Usages);

        Assert.Equal(retail, Files().Where(file => file.Key.Contains(Path.Combine("assets", "PS2"))).ToDictionary());
        var store = _project.Project.Overrides;
        var crateOverride = store.ProjectOverrideOf(crate)!;
        Assert.Equal(new JObject { ["_uri"] = replacement.URI.ToString() }.ToString(), crateOverride.Override.Delta.Set["AssetData.ObjectSlots[0]"].ToString());
        Assert.Equal([replacement.URI], ((IAsset)crate).GetData<GameObjectData>().ObjectSlots);
        var hatOverride = store.ProjectOverrideOf(hat)!;
        Assert.Contains(otherMaterial.URI.ToString(), ModelJson(File.ReadAllBytes(hatOverride.ReplacementPath!)));
        Assert.Equal(hatOverride.ReplacementPath, Path.GetFullPath(hat.FullDataPath));
        Assert.Contains("state Start(COM_OTHER)", File.ReadAllText(store.ProjectOverrideOf(script)!.ReplacementPath!));
    }

    private const string OwnSlot = "AssetData.ObjectSlots[0]";

    // A chunk of the project's own packages is written in place: its resources and its own values of what it shares get the replacement in
    // its metadata file, the rest of the file as it was, and the chunk reads it back; what isn't ticked keeps its link
    [Fact]
    public async Task AUsersChunkGetsTheReplacementInItsResourcesAndOwnValues()
    {
        var mod = AddPackage("Mod", Ps2);
        var wumpa = AddObject("Wumpa");
        var apple = AddObject("Apple");
        var crate = AddObject("Crate", null, wumpa.URI);
        var first = AddInstance("First", "levels/mod", mod);
        var second = AddInstance("Second", "levels/mod", mod);
        var chunk = new LevelChunk(mod.URI, "mod") { AdditionalPath = "levels/mod", ChunkResources = [first.URI] };
        chunk.Overrides.Add(new AssetOverride { Asset = crate.URI, Values = { [OwnSlot] = new JObject { ["_uri"] = wumpa.URI.ToString() } } });
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        chunk.Serialize();
        await StartIndex();

        var resources = await Plan(first, second);
        var resource = Assert.Single(resources.Usages);
        Assert.True(resource.IsAllowed, resource.Reason);
        await ReplaceExecutor.RunAsync(resources, resources.Usages);
        Assert.Equal([second.URI], chunk.ChunkResources);
        Assert.Equal([second.URI], ((LevelChunk)AssetFiles.ReadMetadata(chunk, null)).ChunkResources);

        var slots = await Plan(wumpa, apple);
        Assert.Equal(2, slots.Usages.Count);
        var own = slots.Usages.Single(usage => usage.Holder == chunk.URI.ToString());
        Assert.True(own.IsAllowed, own.Reason);
        await ReplaceExecutor.RunAsync(slots, [own]);

        Assert.Equal(apple.URI.ToString(), (string?)((LevelChunk)AssetFiles.ReadMetadata(chunk, null)).Overrides[0].Values[OwnSlot]["_uri"]);
        Assert.Equal(apple.URI.ToString(), (string?)chunk.Overrides[0].Values[OwnSlot]["_uri"]);
        Assert.Equal([wumpa.URI], SlotsIn(crate.FullDataPath));
        Assert.Contains(chunk.URI.ToString(), (await _index!.HoldersOf([apple.URI])).Select(link => link.Holder));
    }

    // A model file and a script of the project's own packages get the replacement where their links are, the rest of their bytes as they
    // were, and their references follow: what's written over goes once nothing else of the asset links to it, the replacement comes in
    [Fact]
    public async Task AUsersModelFileAndScriptGetTheReplacementInPlace()
    {
        var mod = AddPackage("Mod", Ps2);
        var hat = Write(_project.Add(new Material(), "Hat", _nextId++, Ps2));
        var cap = Write(_project.Add(new Material(), "Cap", _nextId++, Ps2));
        var model = _project.Add(new OGI(), "Hat Model", _nextId++, mod);
        model.References.Add(hat.URI);
        model.Serialize();
        string ModelJsonOf(LabURI first, LabURI second) => $$"""{"materials":[{"uri":"{{first}}","name":"Hat"},{"uri":"{{second}}","name":"Hat Again"}],"images":[]}""";
        File.WriteAllBytes(model.FullDataPath, ModelFile(ModelJsonOf(hat.URI, hat.URI)));
        var child = Write(_project.Add(new BehaviourGraph(), "COM_CHILD", _nextId++, Ps2));
        var other = Write(_project.Add(new BehaviourGraph(), "COM_OTHER", _nextId++, Ps2));
        var script = _project.Add(new BehaviourGraph(), "COM_SCRIPT", _nextId++, mod);
        script.References.Add(child.URI);
        script.Serialize();
        const string text = "behaviour COM_SCRIPT\n{\n   state Start(COM_CHILD)\n   {\n   }\n}\n";
        File.WriteAllText(script.FullDataPath, text);
        await StartIndex();

        // The model's first link alone: it still links to what's replaced through its second
        var materials = await Plan(hat, cap);
        var links = materials.Usages.Where(usage => usage.Holder == model.URI.ToString()).ToList();
        Assert.Equal(2, links.Count);
        Assert.All(links, link => Assert.True(link.IsAllowed, link.Reason));
        await ReplaceExecutor.RunAsync(materials, [links.MinBy(link => link.Usage.Location.Span!.Value.Start)!]);
        Assert.Equal(ModelFile(ModelJsonOf(cap.URI, hat.URI)), File.ReadAllBytes(model.FullDataPath));
        Assert.Equal([hat.URI, cap.URI], model.References);

        var rest = await Plan(hat, cap);
        await ReplaceExecutor.RunAsync(rest, rest.Usages);
        Assert.Equal(ModelFile(ModelJsonOf(cap.URI, cap.URI)), File.ReadAllBytes(model.FullDataPath));
        Assert.Equal([cap.URI], model.References);

        var scripts = await Plan(child, other);
        var named = Assert.Single(scripts.Usages);
        Assert.Equal("COM_OTHER", named.Written);
        await ReplaceExecutor.RunAsync(scripts, scripts.Usages);
        Assert.Equal(text.Replace("Start(COM_CHILD)", "Start(COM_OTHER)"), File.ReadAllText(script.FullDataPath));
        Assert.Equal([other.URI], script.References);
        Assert.Equal([script.URI.ToString()], (await _index!.HoldersOf([other.URI])).Select(link => link.Holder));
        Assert.Empty(await _index.HoldersOf([child.URI]));
    }

    private static string Message(string reference) => $"SendUserMessage({{}}, {{object = {reference}}}, 0, 0);";

    private static string Watching(string name, string watched, string messaged) =>
        $"behaviour {name} {{\n   state S() {{\n      if FocusActorEquals({watched}) > 0.5 {{\n         {Message(messaged)}\n         execute S;\n      }}\n   }}\n}}\n";

    private GameObject AddPackObject(string name, Package package, string pack)
    {
        var gameObject = _project.Add(new GameObject(), name, _nextId++, package);
        gameObject.SetData(new GameObjectData(gameObject) { Name = name, BehaviourPack = pack });
        return Write(gameObject);
    }

    // What scripts and command packs name (Q35) is replaced where it's written: a graph's condition by the name finding the replacement and
    // its message by its URI, an object's command pack in its data's string, a chunk's own value of a pack in its metadata, the rest of
    // every file as it was; undone, every byte is back
    [Fact]
    public async Task ScriptsAndCommandPacksGetTheReplacementWhereTheyNameIt()
    {
        var mod = AddPackage("Mod", Ps2);
        var wumpa = AddObject("WUMPA");
        var apple = AddObject("APPLE");
        var script = _project.Add(new BehaviourGraph(), "COM_WATCH", _nextId++, mod);
        script.Serialize();
        var text = Watching("COM_WATCH", "WUMPA", $"\"{wumpa.URI}\"");
        File.WriteAllText(script.FullDataPath, text);
        var pack = Message("WUMPA") + "\n";
        var shell = AddPackObject("SHELL", mod, pack);
        var chunk = new LevelChunk(mod.URI, "mod") { AdditionalPath = "levels/mod" };
        chunk.Overrides.Add(new AssetOverride { Asset = shell.URI, Values = { [ScriptHolders.ChunkPackKey] = Message("WUMPA") } });
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        chunk.Serialize();
        var shellData = File.ReadAllText(shell.FullDataPath);
        await StartIndex();
        var files = Files();

        var plan = await Plan(wumpa, apple);
        Assert.Equal(4, plan.Usages.Count);
        Assert.All(plan.Usages, usage => Assert.True(usage.IsAllowed, usage.Reason));
        Assert.Equal(new[] { "APPLE", "APPLE", "APPLE", apple.URI.ToString() }.Order(), plan.Usages.Select(usage => usage.Written!).Order());
        await ReplaceExecutor.RunAsync(plan, plan.Usages);

        Assert.Equal(Watching("COM_WATCH", "APPLE", $"\"{apple.URI}\""), File.ReadAllText(script.FullDataPath));
        Assert.Equal(shellData.Replace("object = WUMPA", "object = APPLE"), File.ReadAllText(shell.FullDataPath));
        Assert.Equal(Message("APPLE") + "\n", ((IAsset)shell).GetData<GameObjectData>().BehaviourPack);
        Assert.Equal(Message("APPLE"), (string?)chunk.Overrides[0].Values[ScriptHolders.ChunkPackKey]);
        Assert.Contains(Message("APPLE"), File.ReadAllText(Path.Combine(chunk.FullPath, $"{chunk.Name}.json")));
        Assert.Equal(new[] { chunk.URI.ToString(), script.URI.ToString(), shell.URI.ToString() }.Order(), (await _index!.HoldersOf([apple.URI])).Select(link => link.Holder).Distinct().Order());
        Assert.Empty(await _index.HoldersOf([wumpa.URI]));

        Assert.True(await ReplaceJournal.UndoAsync(_project.Project));
        Assert.Equal(files, Files());
        Assert.Equal(Message("WUMPA"), (string?)chunk.Overrides[0].Values[ScriptHolders.ChunkPackKey]);
    }

    // The game's script, object and chunk get what their scripts name in the project's overrides of them: a script as the override's data
    // file, a command pack and a chunk's own value of one as values of the overrides; their own files stay, and undone the overrides go
    [Fact]
    public async Task TheGamesScriptsAndPacksGetTheReplacementInTheirOverrides()
    {
        ReadOnly();
        var wumpa = AddObject("WUMPA");
        var apple = AddObject("APPLE");
        var script = _project.Add(new BehaviourGraph(), "COM_WATCH", _nextId++, Ps2);
        using (RetailWrites.AllowAll())
        {
            script.Serialize();
        }

        File.WriteAllText(script.FullDataPath, Watching("COM_WATCH", "WUMPA", "WUMPA"));
        var shell = AddPackObject("SHELL", Ps2, Message("WUMPA") + "\n");
        var chunk = new LevelChunk(Ps2.URI, "beach") { AdditionalPath = "levels/beach" };
        chunk.Overrides.Add(new AssetOverride { Asset = shell.URI, Values = { [ScriptHolders.ChunkPackKey] = Message("WUMPA") } });
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        Write(chunk);
        await StartIndex();
        var files = Files();
        var retail = files.Where(file => file.Key.Contains(Path.Combine("assets", "PS2"))).ToDictionary();

        var plan = await Plan(wumpa, apple);
        Assert.Equal(4, plan.Usages.Count);
        Assert.All(plan.Usages, usage => Assert.True(usage.IsAllowed, usage.Reason));
        await ReplaceExecutor.RunAsync(plan, plan.Usages);

        Assert.Equal(retail, Files().Where(file => file.Key.Contains(Path.Combine("assets", "PS2"))).ToDictionary());
        var store = _project.Project.Overrides;
        Assert.Equal(Watching("COM_WATCH", "APPLE", "APPLE"), File.ReadAllText(store.ProjectOverrideOf(script)!.ReplacementPath!));
        Assert.Equal(Message("APPLE") + "\n", (string?)store.ProjectOverrideOf(shell)!.Override.Delta.Set[$"{AssetOverrides.DataProperty}.{nameof(GameObjectData.BehaviourPack)}"]);
        Assert.Equal(Message("APPLE") + "\n", ((IAsset)shell).GetData<GameObjectData>().BehaviourPack);
        Assert.True(store.HasProjectOverride(chunk));
        Assert.Equal(Message("APPLE"), (string?)chunk.Overrides[0].Values[ScriptHolders.ChunkPackKey]);

        Assert.True(await ReplaceJournal.UndoAsync(_project.Project));
        Assert.Equal(files, Files());
        Assert.False(store.HasProjectOverride(chunk));
        Assert.Equal(Message("WUMPA"), (string?)chunk.Overrides[0].Values[ScriptHolders.ChunkPackKey]);
    }

    // A reference compiles to the ID the build gives what it names, which its place has to take as one: an object of the ID SendUserMessage
    // reads as none is left there with the reason, a condition taking it gets it. An object's data linking to the target and its command pack
    // naming it get the replacement in one go, the pack's string found again once the data's links are written
    [Fact]
    public async Task APlaceOfAScriptTakesOnlyTheIdsItReadsAsObjects()
    {
        var mod = AddPackage("Mod", Ps2);
        var wumpa = AddObject("WUMPA", mod);
        // Of a longer name: the pack gets longer, its links after it move
        var apple = AddObject("BIG_APPLE", mod);
        _nextId = 0xFF;
        var nothing = AddObject("NOTHING", mod);
        var script = _project.Add(new BehaviourGraph(), "COM_WATCH", _nextId++, mod);
        script.Serialize();
        File.WriteAllText(script.FullDataPath, Watching("COM_WATCH", "WUMPA", "WUMPA"));
        var shell = AddPackObject("SHELL", mod, Message("WUMPA") + "\n");
        // Its pack before its links: the pack's edit moves what comes after it
        File.WriteAllText(shell.FullDataPath, Newtonsoft.Json.JsonConvert.SerializeObject(new { Name = "SHELL", BehaviourPack = Message("WUMPA") + "\n",
            ObjectSlots = new[] { new { _uri = wumpa.URI.ToString() } } }, Newtonsoft.Json.Formatting.Indented));
        var shellData = File.ReadAllText(shell.FullDataPath);
        await StartIndex();

        var plan = await Plan(wumpa, nothing);
        var left = plan.Usages.Where(usage => !usage.IsAllowed).ToList();
        Assert.Equal(2, left.Count);
        Assert.All(left, usage => Assert.Contains("has the ID 0xFF, which the place reads as none", usage.Reason));
        Assert.Equal(new[] { "NOTHING", nothing.URI.ToString() }.Order(), plan.Usages.Where(usage => usage.IsAllowed).Select(usage => usage.Written!).Order());

        var toApple = await Plan(wumpa, apple);
        Assert.All(toApple.Usages, usage => Assert.True(usage.IsAllowed, usage.Reason));
        await ReplaceExecutor.RunAsync(toApple, toApple.Usages.Where(usage => usage.Holder == shell.URI.ToString()));

        Assert.Equal(shellData.Replace("object = WUMPA", "object = BIG_APPLE").Replace(wumpa.URI.ToString(), apple.URI.ToString()), File.ReadAllText(shell.FullDataPath));
    }

    // A reference nobody can tell the kind of (a URI in a script that doesn't parse) and a default chunk's particle system named by a script
    // are left: what replaces them can't be told, a renamed system takes its scripts along
    [Fact]
    public async Task ScriptReferencesOfNoKindAndParticleSystemsAreLeft()
    {
        var wumpa = AddObject("WUMPA");
        var apple = AddObject("APPLE");
        var global = _project.Project.GlobalPackagePS2;
        var particles = _project.Add(new DefaultParticles(), "Default Particles", _nextId++, global);
        var data = new DefaultParticleData(particles);
        data.ParticleSystems.Add(new TT_Lab.AssetData.Instance.Particle.ParticleSystem { Name = "SPLASH" });
        particles.SetData(data);
        Write(particles);
        var other = Write(_project.Add(new DefaultParticles(), "Other Particles", _nextId++, global));
        var broken = _project.Add(new BehaviourGraph(), "COM_BROKEN", _nextId++, Ps2);
        broken.Serialize();
        File.WriteAllText(broken.FullDataPath, $"behaviour COM_BROKEN {{\n   state S() {{\n      {Message($"\"{wumpa.URI}\"")}\n      @\n   }}\n}}\n");
        var splashing = _project.Add(new BehaviourGraph(), "COM_SPLASHING", _nextId++, Ps2);
        splashing.Serialize();
        File.WriteAllText(splashing.FullDataPath, "behaviour COM_SPLASHING {\n   state S() {\n      else {\n         DoParticle({system = SPLASH}, {}, 0.0, 0.0, 0.0, 0.0);\n      }\n   }\n}\n");
        await StartIndex();

        var unknown = Assert.Single((await Plan(wumpa, apple)).Usages);
        Assert.Equal(ReplaceSkip.Unsupported, unknown.Skip);
        Assert.Contains("can't be told", unknown.Reason);
        var system = Assert.Single((await Plan(particles, other)).Usages, usage => usage.Holder == splashing.URI.ToString());
        Assert.Equal(ReplaceSkip.Unsupported, system.Skip);
        Assert.Contains("renaming a system", system.Reason);
    }

    // The project's files that aren't assets get the replacement where their links are, the rest of their bytes as they were: a prefab's
    // JSON and the model file next to it, a build profile's chunks. Undoing the replace puts back what it wrote
    [Fact]
    public async Task PrefabsAndProfilesGetTheReplacementInTheirFiles()
    {
        var wumpa = AddObject("Wumpa");
        var apple = AddObject("Apple");
        var hat = Write(_project.Add(new Material(), "Hat", _nextId++, Ps2));
        var cap = Write(_project.Add(new Material(), "Cap", _nextId++, Ps2));
        var levelA = AddChunk("a");
        var levelB = AddChunk("b");
        string ModelJsonOf(LabURI material) => $$"""{"materials":[{"uri":"{{material}}","name":"Hat"}],"images":[]}""";
        new PrefabLibrary(_project.Project).Save(new Prefab
        {
            Name = "Wumpa",
            Kind = PrefabKind.Instance,
            Platform = "PS2",
            Package = Ps2.URI.ToString(),
            AssetType = typeof(ObjectInstance).FullName!,
            Folder = "Things",
            Data = JObject.Parse($$"""{"ObjectId":{"_uri":"{{wumpa.URI}}"},"Name":"Wumpa"}"""),
            Model = ModelFile(ModelJsonOf(hat.URI)),
        });
        new BuildProfileLibrary(_project.Project).Save(new BuildProfile { Name = "Small", ExcludedChunks = [levelA.URI.ToString()] });
        var prefab = Path.Combine(_project.Project.ProjectPath, "prefabs", "Things", "Wumpa.json");
        var prefabModel = Path.ChangeExtension(prefab, ".tlm");
        var profile = Path.Combine(_project.Project.ProjectPath, "profiles", "Small.json");
        var prefabText = File.ReadAllText(prefab);
        var profileText = File.ReadAllText(profile);
        await StartIndex();

        var objects = await Plan(wumpa, apple);
        var inPrefab = Assert.Single(objects.Usages);
        Assert.Equal(("file:prefabs/Things/Wumpa.json", true), (inPrefab.Holder, inPrefab.IsAllowed));
        await ReplaceExecutor.RunAsync(objects, objects.Usages);
        Assert.Equal(prefabText.Replace($"\"{wumpa.URI}\"", $"\"{apple.URI}\""), File.ReadAllText(prefab));
        Assert.Equal(["file:prefabs/Things/Wumpa.json"], (await _index!.HoldersOf([apple.URI])).Select(link => link.Holder));

        var materials = await Plan(hat, cap);
        var inModel = Assert.Single(materials.Usages);
        Assert.Equal(("prefabs/Things/Wumpa.tlm", true), (inModel.Usage.Location.File, inModel.IsAllowed));
        await ReplaceExecutor.RunAsync(materials, materials.Usages);
        Assert.Equal(ModelFile(ModelJsonOf(cap.URI)), File.ReadAllBytes(prefabModel));

        var files = Files();
        var chunks = await Plan(levelA, levelB);
        var inProfile = Assert.Single(chunks.Usages);
        Assert.Equal(("file:profiles/Small.json", true), (inProfile.Holder, inProfile.IsAllowed));
        await ReplaceExecutor.RunAsync(chunks, chunks.Usages);
        Assert.Equal(profileText.Replace($"\"{levelA.URI}\"", $"\"{levelB.URI}\""), File.ReadAllText(profile));

        Assert.True(await ReplaceJournal.UndoAsync(_project.Project));
        Assert.Equal(files, Files());
        Assert.Equal(["file:profiles/Small.json"], (await _index.HoldersOf([levelA.URI])).Select(link => link.Holder));
    }

    private LevelChunk AddChunk(string name)
    {
        var chunk = new LevelChunk(Ps2.URI, name) { AdditionalPath = $"levels/{name}" };
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        return Write(chunk);
    }

    // A command sequence's pack linked through its alias is replaced with the replacement's pack of the same key, a pack it hasn't got is left
    [Fact]
    public async Task PackAliasesGetThePackOfTheSameKey()
    {
        var sequence = AddSequence("Sequence", 5, 6);
        var replacement = AddSequence("Other", 5);
        var crate = _project.Add(new GameObject(), "Crate", _nextId++, Ps2);
        var data = new GameObjectData(crate) { Name = "Crate" };
        data.BehaviourSlots.AddRange([sequence.BehaviourGraphLinks[5], sequence.BehaviourGraphLinks[6]]);
        crate.SetData(data);
        Write(crate);
        await StartIndex();

        Assert.NotNull(ReplacePlan.WhyNotReplacement(sequence.URI, replacement.URI));
        var plan = await Plan(sequence, replacement);
        var five = plan.Usages.Single(usage => usage.Usage.Location.Path == "BehaviourSlots[0]");
        Assert.Equal(replacement.BehaviourGraphLinks[5].ToString(), five.Written);
        var six = plan.Usages.Single(usage => usage.Usage.Location.Path == "BehaviourSlots[1]");
        Assert.Equal((ReplaceSkip.Rule, LinkChecks.Kind), (six.Skip, six.Check));
        Assert.Contains("no behaviour pack 6", six.Reason);

        await ReplaceExecutor.RunAsync(plan, plan.Usages);
        Assert.Equal([replacement.BehaviourGraphLinks[5], sequence.BehaviourGraphLinks[6]], ((IAsset)crate).GetData<GameObjectData>().BehaviourSlots);
    }

    private BehaviourCommandsSequence AddSequence(string name, params UInt32[] packs)
    {
        var sequence = _project.Add(new BehaviourCommandsSequence(), name, _nextId++, Ps2);
        foreach (var key in packs)
        {
            sequence.BehaviourGraphLinks[key] = new LabURI($"{Ps2.URI}/{nameof(BehaviourGraph)}/{key}/{sequence.ID}");
            _project.AssetManager.TryAddAsset(sequence.BehaviourGraphLinks[key], sequence);
        }

        using (RetailWrites.AllowAll())
        {
            sequence.Serialize();
        }

        return sequence;
    }

    // A chunk's assets written alone was the whole file for each
    [Fact]
    public async Task ReplacingALinkOfManyOfAChunksAssetsWritesItsFileOnce()
    {
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var chunk = new LevelChunk(Ps2.URI, "a") { AdditionalPath = "levels/a" };
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        var instances = Enumerable.Range(0, 6).Select(index =>
        {
            var instance = AddInstance($"Instance {index}", "levels/a");
            ((IAsset)instance).GetData<ObjectInstanceData>().ObjectId = target.URI;
            return Write(instance);
        }).ToList();
        chunk.ChunkResources = [..instances.Select(instance => instance.URI)];
        Write(chunk);
        await StartIndex();
        var plan = await Plan(target, replacement);
        var writes = 0;
        AtomicFile.Written = written => writes += written == chunk.MetadataFile ? 1 : 0;

        try
        {
            await ReplaceExecutor.RunAsync(plan, plan.Usages);
        }
        finally
        {
            AtomicFile.Written = null;
        }

        Assert.Equal(1, writes);
        Assert.All(instances, instance => Assert.Equal(replacement.URI, ((IAsset)instance).GetData<ObjectInstanceData>().ObjectId));
        Assert.All(instances, instance => Assert.Contains(replacement.URI, instance.References));
    }

    // A link is left with the reason its field gives (another version's, out of its chunk, a package its holder doesn't depend on, what a
    // chunk lists already), and so is one whose holder has unsaved changes in an editor, a linked Blender's included, whose document isn't let
    // go of with them; a chunk's instance is replaced by its chunk's
    [Fact]
    public async Task LinksTheReplacementCantGoIntoAreLeftWithTheirReasons()
    {
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var xbox = AddObject("Xbox Crate", _project.Project.XboxPackage, target.URI);
        var mod = AddPackage("Mod", Ps2);
        var elsewhere = AddPackage("Elsewhere", Ps2);
        var modCrate = AddObject("Mod Crate", mod, target.URI);
        var distant = AddObject("Distant Apple", elsewhere);
        var chunk = new LevelChunk(Ps2.URI, "a") { AdditionalPath = "levels/a" };
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        var otherChunk = new LevelChunk(Ps2.URI, "b") { AdditionalPath = "levels/b" };
        otherChunk.RegenerateUri();
        _project.AssetManager.AddAsset(otherChunk);
        var instance = AddInstance("Instance", "levels/a");
        var otherInstance = AddInstance("Other Instance", "levels/b");
        var nearInstance = AddInstance("Near Instance", "levels/a");
        var strayInstance = AddInstance("Stray Instance", "levels/a");
        var trigger = _project.Add(new Trigger { Chunk = "levels/a", LayoutID = 0 }, "Box", _nextId++, Ps2);
        trigger.SetData(new TriggerData(trigger) { Instances = [instance.URI] });
        Write(trigger);
        chunk.ChunkResources = [instance.URI, nearInstance.URI, trigger.URI];
        Write(chunk);
        await StartIndex();

        var plan = await Plan(target, replacement);
        var version = plan.Usages.Single(usage => usage.Holder == xbox.URI.ToString());
        Assert.Equal((ReplaceSkip.Rule, LinkChecks.Version), (version.Skip, version.Check));
        Assert.True(plan.Usages.Single(usage => usage.Holder == modCrate.URI.ToString()).IsAllowed);

        var dependency = (await Plan(target, distant)).Usages.Single(usage => usage.Holder == modCrate.URI.ToString());
        Assert.Equal((ReplaceSkip.Rule, LinkChecks.Dependency), (dependency.Skip, dependency.Check));

        Assert.Equal([nearInstance.URI.ToString(), strayInstance.URI.ToString()], ReplacePlan.Candidates(instance.URI).Select(uri => uri.ToString()).Order(StringComparer.Ordinal));
        await Assert.ThrowsAsync<ArgumentException>(() => Plan(instance, otherInstance));
        // The trigger takes the chunk's resources, the chunk lists a resource once
        var stray = (await Plan(instance, strayInstance)).Usages;
        var scope = stray.Single(usage => usage.Holder == trigger.URI.ToString());
        Assert.Equal((ReplaceSkip.Rule, LinkChecks.Scope), (scope.Skip, scope.Check));
        Assert.True(stray.Single(usage => usage.Holder == chunk.URI.ToString()).IsAllowed);
        var near = (await Plan(instance, nearInstance)).Usages;
        Assert.True(near.Single(usage => usage.Holder == trigger.URI.ToString()).IsAllowed);
        Assert.Contains("already", near.Single(usage => usage.Holder == chunk.URI.ToString()).Reason);

        var before = EditorHost.Current;
        var editors = new FakeEditors();
        editors.Blender[modCrate.URI] = "Blender's changes of Mod Crate";
        EditorHost.Current = editors;
        try
        {
            var unsaved = (await Plan(target, replacement)).Usages.Single(usage => usage.Holder == modCrate.URI.ToString());
            Assert.Equal(ReplaceSkip.UnsavedChanges, unsaved.Skip);
            Assert.Contains("Mod Crate", unsaved.Reason);
            // What's skipped isn't written even when it's ticked, the plan it was ticked in made before Blender changed it
            await ReplaceExecutor.RunAsync(plan, plan.Usages);
            Assert.Equal([target.URI], SlotsIn(modCrate.FullDataPath));
            Assert.Equal([target.URI], SlotsIn(xbox.FullDataPath));
            Assert.DoesNotContain(modCrate.URI, editors.Released);
        }
        finally
        {
            EditorHost.Current = before;
        }
    }

    private ObjectInstance AddInstance(string name, string chunk, Package? package = null)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = chunk, AdditionalPath = chunk, LayoutID = 0 }, name, _nextId++, package ?? Ps2);
        instance.SetData(new ObjectInstanceData(instance));
        return Write(instance);
    }

    // A write failing takes back what was written before it, the files are what they were
    [Fact]
    public async Task AFailureTakesEverythingBack()
    {
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var first = AddObject("First", null, target.URI);
        var second = AddObject("Second", null, target.URI);
        await StartIndex();
        var files = Files();
        var plan = await Plan(target, replacement);
        ReplaceExecutor.BeforeWrite = holder =>
        {
            if (holder == second.URI.ToString())
            {
                throw new IOException("The disk is full");
            }
        };

        await Assert.ThrowsAsync<IOException>(() => ReplaceExecutor.RunAsync(plan, plan.Usages));

        Assert.Equal(files, Files());
        Assert.Equal([target.URI], ((IAsset)first).GetData<GameObjectData>().ObjectSlots);
        Assert.Null(ReplaceJournal.Load(_project.Project));
    }

    // The last replace is undone while nothing changed what it wrote, and kept with the project: undoing it puts back every byte
    [Fact]
    public async Task TheLastReplaceIsUndoneWhileItsFilesAreAsItLeftThem()
    {
        ReadOnly();
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var crate = AddObject("Crate", null, target.URI);
        var mine = AddPackage("Mine", Ps2);
        var own = AddObject("Own Crate", mine, target.URI);
        // What opening the project again reads
        using (RetailWrites.AllowAll())
        {
            foreach (var package in _project.AssetManager.GetAllAssetsOf<Package>())
            {
                package.Serialize();
            }
        }

        await StartIndex();
        var files = Files();

        var plan = await Plan(target, replacement);
        Assert.All(plan.Usages, usage => Assert.True(usage.IsAllowed, usage.Reason));
        await ReplaceExecutor.RunAsync(plan, plan.Usages);
        Assert.NotEqual(files, Files());
        Assert.Null(ReplaceJournal.WhyNotUndoable(_project.Project));

        // Kept with the project
        _index!.Stop();
        _project.Reopen();
        Assert.Null(ReplaceJournal.WhyNotUndoable(_project.Project));
        Assert.True(await ReplaceJournal.UndoAsync(_project.Project));

        Assert.Equal(files, Files());
        Assert.Equal("Nothing was replaced", ReplaceJournal.WhyNotUndoable(_project.Project));
        Assert.Equal([target.URI], ((IAsset)_project.AssetManager.GetAsset(crate.URI)).GetData<GameObjectData>().ObjectSlots);
        Assert.Equal([target.URI], ((IAsset)_project.AssetManager.GetAsset(own.URI)).GetData<GameObjectData>().ObjectSlots);
    }

    // Undoing is refused once a file the replace wrote changed, naming it
    [Fact]
    public async Task UndoingIsRefusedOnceAFileChanged()
    {
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var crate = AddObject("Crate", null, target.URI);
        await StartIndex();
        var plan = await Plan(target, replacement);
        await ReplaceExecutor.RunAsync(plan, plan.Usages);

        // The same bytes written again is no change
        File.WriteAllBytes(crate.FullDataPath, File.ReadAllBytes(crate.FullDataPath));
        Assert.Null(ReplaceJournal.WhyNotUndoable(_project.Project));
        File.AppendAllText(crate.FullDataPath, " ");

        var why = ReplaceJournal.WhyNotUndoable(_project.Project);
        Assert.Contains(Path.GetRelativePath(_project.Project.ProjectPath, crate.FullDataPath), why);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReplaceJournal.UndoAsync(_project.Project));
        Assert.EndsWith(" ", File.ReadAllText(crate.FullDataPath));
    }

    // Undoing closes the holders' editors first: one saved from the question closing it asks wrote past the replace, so the undo is refused
    // naming the file and the save stays; a linked Blender's changes of a holder not saved yet refuse it too, and its document is kept
    [Fact]
    public async Task AnUndoIsRefusedOnceClosingTheEditorsSavedAHolder()
    {
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var crate = AddObject("Crate", null, target.URI);
        await StartIndex();
        var plan = await Plan(target, replacement);
        await ReplaceExecutor.RunAsync(plan, plan.Usages);
        var replaced = File.ReadAllBytes(crate.FullDataPath);
        var before = EditorHost.Current;
        try
        {
            var blender = new FakeEditors();
            blender.Blender[crate.URI] = "Blender's changes of Crate";
            EditorHost.Current = blender;
            var unsaved = await Assert.ThrowsAsync<InvalidOperationException>(() => ReplaceJournal.UndoAsync(_project.Project));
            Assert.Contains("Blender's changes of Crate", unsaved.Message);
            Assert.Empty(blender.Released);
            Assert.Equal(replaced, File.ReadAllBytes(crate.FullDataPath));

            var tabs = new FakeEditors
            {
                Saving = _ =>
                {
                    ((IAsset)crate).GetData<GameObjectData>().Name = "Saved Crate";
                    Write(crate);
                },
            };
            tabs.Tabs[crate.URI] = "Crate";
            EditorHost.Current = tabs;
            Assert.Null(ReplaceJournal.WhyNotUndoable(_project.Project));
            var saved = await Assert.ThrowsAsync<InvalidOperationException>(() => ReplaceJournal.UndoAsync(_project.Project));
            Assert.Contains(Path.GetRelativePath(_project.Project.ProjectPath, crate.FullDataPath), saved.Message);
            Assert.Contains("Saved Crate", File.ReadAllText(crate.FullDataPath));
            Assert.Equal([replacement.URI], SlotsIn(crate.FullDataPath));
        }
        finally
        {
            EditorHost.Current = before;
        }
    }

    // Undoing is refused once what was replaced isn't in the project any more: deleting it touched none of what the replace wrote, which no
    // longer linked to it, and the links put back would lead nowhere
    [Fact]
    public async Task UndoingIsRefusedOnceTheReplacedAssetIsGone()
    {
        var target = AddObject("Wumpa");
        var replacement = AddObject("Apple");
        var crate = AddObject("Crate", null, target.URI);
        await StartIndex();
        var plan = await Plan(target, replacement);
        await ReplaceExecutor.RunAsync(plan, plan.Usages);

        Assert.True(await AssetDeletion.DeleteAsync(target));

        Assert.Empty(ReplaceJournal.Load(_project.Project)!.Files.ChangedSince());
        Assert.Contains(target.URI.ToString(), ReplaceJournal.WhyNotUndoable(_project.Project));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReplaceJournal.UndoAsync(_project.Project));
        Assert.Equal([replacement.URI], SlotsIn(crate.FullDataPath));
    }

    // A journal kept and read back puts back what it wrote, deletes what it made and tells what changed since
    [Fact]
    public void AJournalIsKeptAndTakenBack()
    {
        var root = _project.Project.ProjectPath;
        var written = Path.Combine(root, "assets", "Test", "Written.txt");
        var made = Path.Combine(root, "assets", "Test", "Made", "Made.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(written)!);
        File.WriteAllText(written, "before");
        var journal = new FileJournal();
        journal.WriteText(written, "after", false);
        journal.WriteText(made, "made", true);
        TestFiles.PutInOneTick(made);
        journal.Seal();
        var folder = Path.Combine(root, "build", "journal", "test");
        journal.Persist(folder, root);

        var read = FileJournal.Load(folder, root)!;
        Assert.Empty(read.ChangedSince());
        // As many bytes as "made" with its BOM, at the same time: only what's in it tells
        File.WriteAllText(made, "changed");
        TestFiles.PutInOneTick(made);
        Assert.Equal([Path.GetFullPath(made)], read.ChangedSince());
        read.Rollback();

        Assert.Equal("before", File.ReadAllText(written));
        Assert.False(File.Exists(made));
        Assert.False(Directory.Exists(Path.GetDirectoryName(made)));
        Assert.Null(FileJournal.Load(Path.Combine(root, "build", "journal", "none"), root));
    }

    // A journal takes its steps back the other way round whatever they are: a file written before its folder moved goes back where it was
    // written once the folder moved back, from a journal kept and read back too
    [Fact]
    public void AJournalTakesItsStepsBackTheOtherWayRound()
    {
        var root = _project.Project.ProjectPath;
        var moved = Path.Combine(root, "assets", "Test", "Moved");
        foreach (var kept in new[] { false, true })
        {
            var folder = Path.Combine(root, "assets", "Test", kept ? "Kept" : "Held");
            var written = Path.Combine(folder, "Written.txt");
            Directory.CreateDirectory(folder);
            File.WriteAllText(written, "before");
            var journal = new FileJournal();
            journal.WriteText(written, "after", false);
            journal.MoveDirectory(folder, moved);
            journal.WriteText(Path.Combine(moved, "Written.txt"), "moved", false);
            journal.Seal();
            if (kept)
            {
                var place = Path.Combine(root, "build", "journal", "steps");
                journal.Persist(place, root);
                journal = FileJournal.Load(place, root)!;
            }

            journal.Rollback();

            Assert.Equal("before", File.ReadAllText(written));
            Assert.False(Directory.Exists(moved));
        }
    }

    // Editors with unsaved changes: tabs, which closing asks about (Saving is answering Yes), and a linked Blender's documents of no tab, which
    // releasing lets go of with their changes
    private sealed class FakeEditors : IEditorHost
    {
        public Dictionary<LabURI, string> Tabs { get; } = new();

        public Dictionary<LabURI, string> Blender { get; } = new();

        public Action<LabURI>? Saving { get; init; }

        public List<LabURI> Released { get; } = [];

        public Task<bool> CloseEditorsReferencing(IReadOnlySet<LabURI> assets)
        {
            foreach (var asset in Tabs.Keys.Where(assets.Contains).ToList())
            {
                Saving?.Invoke(asset);
                Tabs.Remove(asset);
            }

            return Task.FromResult(true);
        }

        public void ReleaseLinkedDocuments(IReadOnlySet<LabURI> assets)
        {
            Released.AddRange(assets);
            foreach (var asset in assets)
            {
                Blender.Remove(asset);
            }
        }

        public void ForgetDeletedAssets(IReadOnlySet<LabURI> assets)
        {
        }

        public void FollowMovedAssets(IReadOnlyDictionary<LabURI, LabURI> moved)
        {
        }

        public IReadOnlyList<string> UnsavedEditorsReferencing(IReadOnlySet<LabURI> assets)
        {
            return Tabs.Concat(Blender).Where(editor => assets.Contains(editor.Key)).Select(editor => editor.Value).ToList();
        }

        public bool? TryEdit(LabURI asset, string nodePath, Func<object?, object?> change) => null;

        public bool TryAddDependency(LabURI package, LabURI dependency) => false;

        public bool IsShown(LabURI shown) => false;

        public Task ShowChangedAssets(IReadOnlyCollection<IAsset> assets) => Task.CompletedTask;

        public IReadOnlySet<string> LinksKeptByHistory(IReadOnlySet<string> links) => new HashSet<string>();
    }
}
