using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Blueprints;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Project.Links;
using TT_Lab.Project.Prefabs;
using TT_Lab.Tools.Blender;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// Moving and deleting go by the project's link index: what links to what moves gets the new URIs wherever it keeps them (a script naming
// another graph of a moved graph's name, a Blender material's model, the keys of a chunk's own values), a move failing on the way is taken
// back whole, and deleting fixes exactly what links to what goes (a model file's materials, a command sequence's pack aliases, build
// profiles) and says first what it can't fix
[Collection(ProjectCollection.Name)]
public sealed class MoveAndDeleteLinksTests : IDisposable
{
    private TestProject _project = new();
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = AssetRelocation.Ask;
    // What the dialogues asked, the first answer unless one is set, null cancels
    private readonly List<string> _asked = [];
    private int? _answer = 0;
    private UInt32 _nextId = 0x100;

    public MoveAndDeleteLinksTests()
    {
        AssetRelocation.Ask = (title, message, answers) =>
        {
            _asked.Add($"{title}: {message}");
            return Task.FromResult(answers.Count == 0 ? null : _answer);
        };
        _project.Manager.WorkableProject = true;
    }

    public void Dispose()
    {
        AssetRelocation.Ask = _ask;
        AssetRelocation.BeforeRewrite = null;
        LinkIndex.Current?.Stop();
        _project.Dispose();
    }

    private string Said => string.Join("\n", _asked);

    private Package Global => _project.Project.GlobalPackagePS2;

    private TestProject ReadOnly()
    {
        LinkIndex.Current?.Stop();
        _project.Dispose();
        _project = new TestProject(legacy: false);
        _project.Manager.WorkableProject = true;
        return _project;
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
        _project.Project.BasePackage.AddDependency(package.URI);
        package.Serialize();
        return package;
    }

    private T Save<T>(T asset) where T : SerializableAsset
    {
        using (PackageAccess.IsRetail(asset.Package) ? RetailWrites.AllowAll() : null)
        {
            asset.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
        }

        return asset;
    }

    private GameObject AddObject(string name, Package package, Action<GameObjectData>? fill = null)
    {
        var gameObject = _project.Add(new GameObject(), name, _nextId++, package);
        var data = new GameObjectData(gameObject) { Name = name };
        fill?.Invoke(data);
        gameObject.SetData(data);
        return Save(gameObject);
    }

    private BehaviourGraph AddGraph(string name, Package package, params string[] children)
    {
        var graph = _project.Add(new BehaviourGraph(), name, _nextId++, package);
        var states = string.Concat(children.Select((child, i) => $"   state State{i}({child})\n   {{\n   }}\n"));
        graph.SetData(new BehaviourGraphData(graph) { Graph = $"behaviour {name}\n{{\n{states}}}\n" });
        return Save(graph);
    }

    private OGI AddModel(string name, Package package, params (IAsset Material, string? BlenderId)[] materials)
    {
        var model = _project.Add(new OGI(), name, _nextId++, package);
        using (PackageAccess.IsRetail(package.URI) ? RetailWrites.AllowAll() : null)
        {
            model.Serialize();
            var file = new TlmFile(OGIData.TlmAssetType, name);
            foreach (var (material, blenderId) in materials)
            {
                var entry = new JsonObject { ["uri"] = material.URI.ToString(), ["name"] = material.Alias };
                if (blenderId != null)
                {
                    entry["blender_id"] = blenderId;
                    entry["images"] = new JsonArray(new JsonObject { ["blender_id"] = "picture", ["uri"] = "res://Mine/Texture/Picture" });
                }

                file.Materials.Add(entry);
            }

            file.Save(model.FullDataPath);
        }

        return model;
    }

    private static List<JsonObject> MaterialsIn(string path) => TlmFile.ReadJson(path)["materials"]!.AsArray().Select(material => material!.AsObject()).ToList();

    private static List<LabURI> SlotsOf(IAsset asset, string list) => JObject.Parse(File.ReadAllText(asset.FullDataPath))[list]!.Select(slot => new LabURI((string)slot["_uri"]!)).ToList();

    private Dictionary<string, string> Files()
    {
        var build = Path.Combine(_project.Project.ProjectPath, "build") + Path.DirectorySeparatorChar;
        return Directory.GetFiles(_project.Project.ProjectPath, "*", SearchOption.AllDirectories)
            .Where(file => !file.StartsWith(build, StringComparison.Ordinal) && !file.EndsWith(".tson", StringComparison.Ordinal))
            // Legacy mode's record is written half a second after, which can come between two looks
            .Where(file => Path.GetFileName(file) != LegacyWrites.FileName)
            .ToDictionary(file => file, FileListing.Sha256OfFile);
    }

    // The index finds every kind of holder: JSON data, a prefab, a build profile, and a script naming another graph of the moved graph's name
    // which would find the moved one from where it goes, so its reference is written as the URI of what it found
    [Fact]
    public async Task AMoveFindsWhatLinksToItThroughTheIndex()
    {
        var mine = AddPackage("Mine", Global);
        var other = AddPackage("Other", Global);
        var neighbour = AddGraph("COM_WALK", Global);
        var walk = AddGraph("COM_WALK", other);
        var user = AddGraph("COM_USER", mine, "COM_WALK");
        var crate = AddObject("Crate", other, data => data.BehaviourSlots = [walk.URI]);
        var library = new PrefabLibrary(_project.Project);
        library.Save(new Prefab
        {
            Name = "Walker", Kind = PrefabKind.Instance, Platform = "PS2", Package = other.URI.ToString(), AssetType = typeof(ObjectInstance).FullName!,
            DataType = typeof(ObjectInstanceData).FullName!, LayoutID = 0, Data = new JObject { ["SpawnScript"] = new JObject { ["_uri"] = walk.URI.ToString() } }
        });
        var profiles = new BuildProfileLibrary(_project.Project);
        profiles.Save(new BuildProfile { Name = "Walking", ExcludedChunks = [walk.URI.ToString()] });
        _project.BuildProjectTree(Path.Combine(mine.Name, "Scripts"));
        Assert.Same(neighbour, BehaviourReferences.Find(user, "COM_WALK"));
        var oldUri = walk.URI;

        var plan = await AssetRelocation.PlanMoveAsync(walk, _project.GetFolder(mine, "Scripts"));

        Assert.Empty(plan.Errors);
        Assert.Equal(new IAsset[] { crate }, plan.Linking.Metadata);
        Assert.Equal(2, plan.LinkingFiles.Count);
        Assert.Contains(plan.LinkingFiles, file => file.Contains(PrefabLibrary.FolderName));
        Assert.Contains(plan.LinkingFiles, file => file.Contains(BuildProfileLibrary.FolderName));
        // It doesn't link to the graph that moves, its name does once that's in its package
        Assert.Contains(plan.Scripts, script => script.Holder == user);
        Assert.DoesNotContain(user, plan.Linking.All);

        Assert.True(await AssetRelocation.MoveAsync(walk, _project.GetFolder(mine, "Scripts")), Said);

        Assert.NotEqual(oldUri, walk.URI);
        Assert.Equal([walk.URI], SlotsOf(crate, nameof(GameObjectData.BehaviourSlots)));
        Assert.Equal(walk.URI.ToString(), (string)Assert.Single(library.Load()).Data["SpawnScript"]!["_uri"]!);
        Assert.Equal([walk.URI.ToString()], Assert.Single(profiles.Load()).ExcludedChunks);
        Assert.Contains($"state State0(\"{neighbour.URI}\")", File.ReadAllText(user.FullDataPath));
        Assert.Same(neighbour, BehaviourReferences.Find(user, $"{neighbour.URI}"));
    }

    private BehaviourGraph AddScript(string name, Package package, string script)
    {
        var graph = _project.Add(new BehaviourGraph(), name, _nextId++, package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script });
        return Save(graph);
    }

    private static string Message(string reference) => $"SendUserMessage({{}}, {{object = {reference}}}, 0, 0);";

    private static string Watching(string name, string watched, string messaged) =>
        $"behaviour {name} {{\n   state S() {{\n      if FocusActorEquals({watched}) > 0.5 {{\n         {Message(messaged)}\n         execute S;\n      }}\n   }}\n}}\n";

    // An object's name in scripts and command packs that would find the moved one from where it goes names what it found by its URI, a
    // graph's, an object's pack and a chunk's own value of one alike; a URI of the moved object gets its new one
    [Fact]
    public async Task ScriptsAndPacksNamingAnObjectKeepWhatTheyFound()
    {
        var mine = AddPackage("Mine", Global);
        var other = AddPackage("Other", Global);
        var neighbour = AddObject("WUMPA", Global);
        var wumpa = AddObject("WUMPA", other);
        var user = AddScript("COM_USER", mine, Watching("COM_USER", "WUMPA", $"\"{wumpa.URI}\""));
        var shell = AddObject("SHELL", mine, data => data.BehaviourPack = Message("WUMPA") + "\n");
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "levels/a" }, "a", 0, mine);
        chunk.Overrides.Add(new AssetOverride { Asset = shell.URI, Values = { [ScriptHolders.ChunkPackKey] = Message("WUMPA") } });
        chunk.Serialize();
        _project.BuildProjectTree(Path.Combine(mine.Name, "Objects"));
        Assert.Same(neighbour, ScriptReferences.Lookup(user, Twinsanity.AgentLab.AgentLabReferenceKind.Object, "WUMPA", true).Target?.Asset);

        Assert.True(await AssetRelocation.MoveAsync(wumpa, _project.GetFolder(mine, "Objects")), Said);

        var found = $"\"{neighbour.URI}\"";
        Assert.Equal(Watching("COM_USER", found, $"\"{wumpa.URI}\""), File.ReadAllText(user.FullDataPath));
        Assert.Equal(Message(found) + "\n", ((IAsset)shell).GetData<GameObjectData>().BehaviourPack);
        Assert.Equal(Message(found), (string?)Assert.Single(chunk.Overrides).Values[ScriptHolders.ChunkPackKey]);
        Assert.Contains(Message(found).Replace("\"", "\\\""), File.ReadAllText(Path.Combine(chunk.FullPath, $"{chunk.Name}.json")));
        Assert.Same(neighbour, ScriptReferences.Lookup(user, Twinsanity.AgentLab.AgentLabReferenceKind.Object, neighbour.URI.ToString(), false).Target?.Asset);
    }

    // A move within its package adds no dependencies: what links to it from a package that doesn't depend on it did before. In legacy mode
    // the global package's scripts name a game object of the version's package by its URI, which refused moving the object into a folder of
    // its package (Global PS2 is a root package), and they name it by its new URI
    [Fact]
    public async Task AMoveWithinItsPackageAddsNoDependencies()
    {
        var ps2 = _project.Project.Ps2Package;
        var cortex = AddObject("CORTEX", ps2);
        var watching = AddScript("COM_WATCHING", Global, Watching("COM_WATCHING", $"\"{cortex.URI}\"", $"\"{cortex.URI}\""));
        _project.BuildProjectTree(Path.Combine(ps2.Name, "Moved"));
        var moved = _project.GetFolder(ps2, "Moved");
        var oldUri = cortex.URI;

        var plan = await AssetRelocation.PlanMoveAsync(cortex, moved);

        Assert.Empty(plan.Errors);
        Assert.Contains(watching, plan.Linking.All);
        Assert.Empty(plan.NewDependencies);

        Assert.True(await AssetRelocation.MoveAsync(cortex, moved), Said);

        Assert.NotEqual(oldUri, cortex.URI);
        Assert.DoesNotContain("Package dependencies", Said);
        Assert.Empty(Global.Dependencies);
        Assert.Equal(Watching("COM_WATCHING", $"\"{cortex.URI}\"", $"\"{cortex.URI}\""), File.ReadAllText(watching.FullDataPath));
    }

    // A Blender material keeps the model it was made for in its parameters: it follows the model, and its package needn't depend on the
    // model's for it
    [Fact]
    public async Task AMovedModelsBlenderMaterialsFollowIt()
    {
        var mine = AddPackage("Mine", Global);
        var other = AddPackage("Other", Global);
        var model = AddModel("Hat Model", mine);
        var material = _project.Add(new Material(), "Hat", _nextId++, mine);
        material.Parameters[BlenderAssets.OwnerParameter] = model.URI.ToString();
        material.SetData(new MaterialData(material));
        Save(material);
        _project.BuildProjectTree(Path.Combine(other.Name, "Models"));

        Assert.True(await AssetRelocation.MoveAsync(model, _project.GetFolder(other, "Models")), Said);

        Assert.Equal(model.URI.ToString(), material.Parameters[BlenderAssets.OwnerParameter]?.ToString());
        Assert.Equal(model.URI.ToString(), (string)JObject.Parse(File.ReadAllText(Path.Combine(material.FullPath, $"{material.Name}.json")))["Parameters"]![BlenderAssets.OwnerParameter]!);
        Assert.DoesNotContain(other.URI, mine.Dependencies);
        Assert.DoesNotContain("Package dependencies", Said);
    }

    // A chunk's own values follow what moves: the links in them and the keys that are URIs
    [Fact]
    public async Task TheKeysOfAChunksOwnValuesFollowWhatMoves()
    {
        var mine = AddPackage("Mine", Global);
        var crate = AddObject("Crate", mine);
        var spawner = AddObject("Spawner", mine);
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "levels/a" }, "a", 0, mine);
        chunk.Overrides.Add(new AssetOverride
        {
            Asset = spawner.URI,
            Values =
            {
                ["AssetData.ObjectSlots"] = JToken.FromObject(new List<LabURI> { crate.URI }),
                ["Parameters.Keyed"] = new JObject { [crate.URI.ToString()] = "kept", ["plain"] = 1 },
            },
        });
        chunk.Serialize();
        _project.BuildProjectTree(Path.Combine(mine.Name, "Crates"));

        Assert.True(await AssetRelocation.MoveAsync(crate, _project.GetFolder(mine, "Crates")), Said);

        var values = Assert.Single(chunk.Overrides).Values;
        Assert.Equal(crate.URI.ToString(), (string)values["AssetData.ObjectSlots"][0]!["_uri"]!);
        Assert.True(JToken.DeepEquals(new JObject { [crate.URI.ToString()] = "kept", ["plain"] = 1 }, values["Parameters.Keyed"]), values["Parameters.Keyed"].ToString());
        var written = File.ReadAllText(Path.Combine(chunk.FullPath, $"{chunk.Name}.json"));
        Assert.Contains($"\"{crate.URI}\": \"kept\"", written);
        Assert.DoesNotContain("res://Mine/GameObject/Crate", written);
    }

    // A rewrite failing on the way takes the move back whole: the files, the URIs and what the assets in memory link to are as they were
    [Fact]
    public async Task AMoveFailingOnTheWayIsTakenBack()
    {
        var mine = AddPackage("Mine", Global);
        var crate = AddObject("Crate", mine);
        var first = AddObject("First", mine, data => data.ObjectSlots = [crate.URI]);
        var second = AddObject("Second", mine, data => data.ObjectSlots = [crate.URI]);
        _project.BuildProjectTree(Path.Combine(mine.Name, "Crates"));
        var objects = _project.GetFolder(mine, nameof(GameObject));
        var crates = _project.GetFolder(mine, "Crates");
        var files = Files();
        var oldUri = crate.URI;
        AssetRelocation.BeforeRewrite = rewritten =>
        {
            if (rewritten == second.URI.ToString())
            {
                throw new IOException("The disk is full");
            }
        };

        Assert.False(await AssetRelocation.MoveAsync(crate, crates));

        Assert.Contains("The disk is full", Said);
        Assert.Equal(files, Files());
        Assert.Equal(oldUri, crate.URI);
        Assert.Same(crate, _project.AssetManager.GetAsset(oldUri));
        Assert.False(_project.AssetManager.DoesAssetExist(new LabURI($"res://{mine.Name}/Crates/Crate")));
        Assert.Equal([oldUri], ((IAsset)first).GetData<GameObjectData>().ObjectSlots);
        Assert.Contains(oldUri, first.References);
        Assert.Contains(oldUri, objects.Children);
        Assert.DoesNotContain(crate.URI, crates.Children);

        // Nothing in the way, it moves
        AssetRelocation.BeforeRewrite = null;
        Assert.True(await AssetRelocation.MoveAsync(crate, crates), Said);
        Assert.Equal([crate.URI], SlotsOf(first, nameof(GameObjectData.ObjectSlots)));
        Assert.Equal([crate.URI], SlotsOf(second, nameof(GameObjectData.ObjectSlots)));
    }

    // Whichever of its rewrites fails, the move is taken back whole: the files it moved and every file it wrote before the failure. A graph
    // that a game object's metadata and data, another graph's script, the project's override of a game's object, a prefab and a build profile
    // link to
    [Theory]
    [InlineData("metadata")]
    [InlineData("data")]
    [InlineData("script")]
    [InlineData("override")]
    [InlineData("prefab")]
    [InlineData("profile")]
    public async Task AMoveIsTakenBackWhicheverRewriteFails(string failing)
    {
        ReadOnly();
        var mine = AddPackage("Mine", Global);
        var walk = AddGraph("COM_WALK", mine);
        // Its blueprint's layout moves with it, and back
        ((IAsset)walk).GetData<BehaviourGraphData>().Blueprint = BlueprintLayout.Empty.WithState("Waiting", new BlueprintPoint(0, 0));
        Save(walk);
        var layout = Path.ChangeExtension(walk.FullDataPath, BlueprintLayoutFile.Extension);
        Assert.True(File.Exists(layout));
        var crate = AddObject("Crate", mine, data => data.BehaviourSlots = [walk.URI]);
        var user = AddGraph("COM_USER", mine, $"\"{walk.URI}\"");
        var crab = AddObject("Crab", Global);
        _project.WriteRetail();
        ((IAsset)crab).GetData<GameObjectData>().BehaviourSlots = [walk.URI];
        crab.Save();
        var overridePath = OverrideStore.PathOf(_project.Project.Overrides.Layers.Single(layer => layer.IsWritable), crab.URI);
        Assert.Contains(walk.URI.ToString(), File.ReadAllText(overridePath));
        var prefabs = new PrefabLibrary(_project.Project);
        prefabs.Save(new Prefab
        {
            Name = "Walker", Kind = PrefabKind.Instance, Platform = "PS2", Package = mine.URI.ToString(), AssetType = typeof(ObjectInstance).FullName!,
            DataType = typeof(ObjectInstanceData).FullName!, LayoutID = 0, Data = new JObject { ["SpawnScript"] = new JObject { ["_uri"] = walk.URI.ToString() } }
        });
        var profiles = new BuildProfileLibrary(_project.Project);
        profiles.Save(new BuildProfile { Name = "Walking", ExcludedChunks = [walk.URI.ToString()] });
        _project.BuildProjectTree(Path.Combine(mine.Name, "Scripts"));
        var scripts = _project.GetFolder(mine, "Scripts");
        var files = Files();
        var oldUri = walk.URI;
        bool Fails(string rewritten) => failing switch
        {
            "metadata" => rewritten == crate.URI.ToString(),
            "data" => rewritten == crate.FullDataPath,
            "script" => rewritten == user.FullDataPath,
            "override" => rewritten.EndsWith(OverrideFile.Extension, StringComparison.Ordinal) && Path.GetFullPath(rewritten) == Path.GetFullPath(overridePath),
            "prefab" => rewritten.Replace('\\', '/').Contains($"/{PrefabLibrary.FolderName}/"),
            "profile" => rewritten.Replace('\\', '/').Contains($"/{BuildProfileLibrary.FolderName}/"),
            _ => throw new ArgumentOutOfRangeException(nameof(failing))
        };
        var reached = false;
        AssetRelocation.BeforeRewrite = rewritten =>
        {
            if (Fails(rewritten))
            {
                reached = true;
                throw new IOException("The disk is full");
            }
        };

        Assert.False(await AssetRelocation.MoveAsync(walk, scripts));

        Assert.True(reached, Said);
        Assert.Contains("The disk is full", Said);
        Assert.Equal(files, Files());
        Assert.Equal(oldUri, walk.URI);
        Assert.Same(walk, _project.AssetManager.GetAsset(oldUri));
        Assert.Equal([oldUri], ((IAsset)crate).GetData<GameObjectData>().BehaviourSlots);
        Assert.Equal([oldUri], ((IAsset)crab).GetData<GameObjectData>().BehaviourSlots);
        Assert.DoesNotContain(walk.URI, scripts.Children);

        // Nothing in the way, everything gets the new link
        AssetRelocation.BeforeRewrite = null;
        Assert.True(await AssetRelocation.MoveAsync(walk, scripts), Said);
        Assert.False(File.Exists(layout));
        Assert.True(File.Exists(Path.ChangeExtension(walk.FullDataPath, BlueprintLayoutFile.Extension)));
        Assert.Equal([walk.URI], SlotsOf(crate, nameof(GameObjectData.BehaviourSlots)));
        Assert.Contains(walk.URI.ToString(), File.ReadAllText(user.FullDataPath));
        Assert.Contains(walk.URI.ToString(), File.ReadAllText(overridePath));
        Assert.Equal(walk.URI.ToString(), (string)Assert.Single(prefabs.Load()).Data["SpawnScript"]!["_uri"]!);
        Assert.Equal([walk.URI.ToString()], Assert.Single(profiles.Load()).ExcludedChunks);
    }

    // A model file naming a deleted material names the placeholder material, without what Blender made of the deleted one
    [Fact]
    public async Task ADeletedMaterialsModelFilesGetThePlaceholder()
    {
        var mine = AddPackage("Mine", Global);
        var paint = _project.Add(new Material(), "Paint", _nextId++, mine);
        paint.SetData(new MaterialData(paint));
        Save(paint);
        var varnish = _project.Add(new Material(), "Varnish", _nextId++, mine);
        varnish.SetData(new MaterialData(varnish));
        Save(varnish);
        var model = AddModel("Chair", mine, (paint, "blender-paint"), (varnish, null));
        _project.BuildProjectTree();

        Assert.True(await AssetDeletion.DeleteAsync(paint), Said);

        var placeholder = _project.AssetManager.GetAllAssetsOf<Material>().Single(material => material.Name == PlaceholderAssets.PlaceholderName);
        var materials = MaterialsIn(model.FullDataPath);
        Assert.Equal(new JsonObject { ["uri"] = placeholder.URI.ToString(), ["name"] = "Paint" }.ToJsonString(), materials[0].ToJsonString());
        Assert.Equal(varnish.URI.ToString(), materials[1]["uri"]!.GetValue<string>());
        Assert.Empty(_asked);
    }

    // A game's model file gets the placeholder in the project's override of it, its own file stays
    [Fact]
    public async Task AGamesModelFileGetsThePlaceholderInItsOverride()
    {
        ReadOnly();
        var mine = AddPackage("Mine", _project.Project.Ps2Package);
        var paint = _project.Add(new Material(), "Paint", _nextId++, mine);
        paint.SetData(new MaterialData(paint));
        Save(paint);
        var model = AddModel("Chair", _project.Project.Ps2Package, (paint, null));
        _project.WriteRetail();
        _project.Manager.BuildProjectTree(follows: false);
        var retail = File.ReadAllBytes(model.FullDataPath);

        Assert.True(await AssetDeletion.DeleteAsync(paint), Said);

        var own = _project.Project.Overrides.ProjectOverrideOf(model);
        Assert.NotNull(own?.ReplacementPath);
        Assert.Equal(Path.GetFullPath(own!.ReplacementPath!), Path.GetFullPath(model.FullDataPath));
        Assert.Equal(retail, File.ReadAllBytes(Path.Combine(_project.Project.ProjectPath, model.RetailDataLoadPath)));
        var placeholder = MaterialsIn(model.FullDataPath)[0]["uri"]!.GetValue<string>();
        Assert.Equal(_project.Project.Ps2Package.URI, _project.AssetManager.GetAsset(new LabURI(placeholder)).Extends);
    }

    // What deleting can't fix is said first and left as it is: a script naming a deleted graph, a command sequence's script with its URI
    // (no member of the sequence's data keeps it) and a prefab linking to it. Declined, nothing goes; a build profile leaving it out leaves it
    // out no more
    [Fact]
    public async Task DeletingSaysWhatItLeavesAsItIs()
    {
        var mine = AddPackage("Mine", Global);
        var gone = AddGraph("COM_GONE", mine);
        var user = AddGraph("COM_USER", mine, "COM_GONE");
        var crate = AddObject("Crate", mine, data => data.BehaviourSlots = [gone.URI]);
        var sequence = _project.Add(new BehaviourCommandsSequence(), "Sequence", _nextId++, mine);
        sequence.SetData(new BehaviourCommandsSequenceData(sequence) { Code = $"\"{gone.URI}\"\n" });
        Save(sequence);
        var sequenceScript = File.ReadAllText(sequence.FullDataPath);
        Assert.Contains(gone.URI.ToString(), sequenceScript);
        var library = new PrefabLibrary(_project.Project);
        library.Save(new Prefab
        {
            Name = "Spawning", Kind = PrefabKind.Instance, Platform = "PS2", Package = mine.URI.ToString(), AssetType = typeof(ObjectInstance).FullName!,
            DataType = typeof(ObjectInstanceData).FullName!, LayoutID = 0, Data = new JObject { ["SpawnScript"] = new JObject { ["_uri"] = gone.URI.ToString() } }
        });
        var profiles = new BuildProfileLibrary(_project.Project);
        profiles.Save(new BuildProfile { Name = "Leaving", ExcludedChunks = [gone.URI.ToString(), "res://Mine/levels/kept/kept"] });
        _project.BuildProjectTree();
        var script = File.ReadAllText(user.FullDataPath);

        _answer = null;
        Assert.False(await AssetDeletion.DeleteAsync(gone));
        var asked = Assert.Single(_asked);
        Assert.Contains("COM_USER's script", asked);
        Assert.Contains("Sequence's script", asked);
        Assert.Contains("the prefab Spawning", asked);
        Assert.DoesNotContain("Crate", asked);
        Assert.True(_project.AssetManager.DoesAssetExist(gone.URI));
        Assert.Equal([gone.URI], SlotsOf(crate, nameof(GameObjectData.BehaviourSlots)));

        _answer = 0;
        Assert.True(await AssetDeletion.DeleteAsync(gone));
        Assert.False(_project.AssetManager.DoesAssetExist(gone.URI));
        Assert.Equal(script, File.ReadAllText(user.FullDataPath));
        Assert.Equal(sequenceScript, File.ReadAllText(sequence.FullDataPath));
        Assert.Equal(gone.URI.ToString(), (string)Assert.Single(library.Load()).Data["SpawnScript"]!["_uri"]!);
        Assert.Equal([LabURI.Empty], SlotsOf(crate, nameof(GameObjectData.BehaviourSlots)));
        Assert.Equal(["res://Mine/levels/kept/kept"], Assert.Single(profiles.Load()).ExcludedChunks);
    }

    // Deleting an object or a default chunk's collision surface says first which scripts and command packs name it, a chunk's own values of
    // packs too, and leaves them as they are
    [Fact]
    public async Task DeletingSaysTheScriptsAndPacksNamingWhatGoes()
    {
        var mine = AddPackage("Mine", Global);
        Save(_project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: Global));
        var surface = _project.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_WATER_0", 0, Global);
        surface.SetData(new CollisionSurfaceData(surface));
        Save(surface);
        var wumpa = AddObject("WUMPA", mine);
        var watching = Watching("COM_USER", "WUMPA", "WUMPA").Replace("execute S;", "SetSurface({surface = SURF_WATER_0});\n         execute S;");
        var user = AddScript("COM_USER", mine, watching);
        var shell = AddObject("SHELL", mine, data => data.BehaviourPack = Message("WUMPA") + "\n");
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "levels/a" }, "a", 0, mine);
        chunk.Overrides.Add(new AssetOverride { Asset = shell.URI, Values = { [ScriptHolders.ChunkPackKey] = Message("WUMPA") } });
        chunk.Serialize();
        _project.BuildProjectTree();

        _answer = null;
        Assert.False(await AssetDeletion.DeleteAsync(wumpa));
        var asked = Assert.Single(_asked);
        Assert.Contains("COM_USER's script", asked);
        Assert.Contains("SHELL's command pack", asked);
        Assert.Contains("a's own command packs", asked);
        Assert.True(_project.AssetManager.DoesAssetExist(wumpa.URI));

        _asked.Clear();
        Assert.False(await AssetDeletion.DeleteAsync(surface));
        Assert.Contains("COM_USER's script", Assert.Single(_asked));

        _answer = 0;
        Assert.True(await AssetDeletion.DeleteAsync(wumpa));
        Assert.Equal(watching, File.ReadAllText(user.FullDataPath));
        Assert.Equal(Message("WUMPA") + "\n", ((IAsset)shell).GetData<GameObjectData>().BehaviourPack);
        Assert.Equal(Message("WUMPA"), (string?)Assert.Single(chunk.Overrides).Values[ScriptHolders.ChunkPackKey]);
    }

    // A command sequence goes with its behaviour packs' URIs, and the slots linking to them are emptied
    [Fact]
    public async Task ADeletedSequenceTakesItsPackAliasesAlong()
    {
        var mine = AddPackage("Mine", Global);
        var sequence = _project.Add(new BehaviourCommandsSequence(), "Sequence", _nextId++, mine);
        foreach (UInt32 key in new[] { 5, 6 })
        {
            sequence.BehaviourGraphLinks[key] = new LabURI($"{mine.URI}/{nameof(BehaviourGraph)}/{key}/{sequence.ID}");
            _project.AssetManager.TryAddAsset(sequence.BehaviourGraphLinks[key], sequence);
        }

        sequence.SetData(new BehaviourCommandsSequenceData(sequence));
        Save(sequence);
        var aliases = sequence.BehaviourGraphLinks.Values.ToList();
        var crate = AddObject("Crate", mine, data => data.BehaviourSlots = [..aliases]);
        _project.BuildProjectTree();

        Assert.True(await AssetDeletion.DeleteAsync(sequence), Said);

        Assert.All(aliases, alias => Assert.False(_project.AssetManager.DoesAssetExist(alias)));
        Assert.Equal([LabURI.Empty, LabURI.Empty], SlotsOf(crate, nameof(GameObjectData.BehaviourSlots)));
        Assert.Equal([LabURI.Empty, LabURI.Empty], ((IAsset)crate).GetData<GameObjectData>().BehaviourSlots);
        Assert.DoesNotContain(crate.References, aliases.Contains);
    }

    // What a scenery's data links to is in its references: its sky, which the build gives it of its chunk's
    [Fact]
    public void ASceneryReferencesItsSky()
    {
        var mine = AddPackage("Mine", Global);
        var sky = _project.Add(new Skydome(), "Sky", _nextId++, mine);
        sky.Serialize();
        var scenery = _project.Add(new Scenery { Chunk = "levels/a", AdditionalPath = "levels/a", LayoutID = null }, "Scenery", _nextId++, mine);
        scenery.SetData(new SceneryData(scenery) { SkydomeID = sky.URI });

        scenery.Serialize(SerializationFlags.FixReferences);

        Assert.Contains(sky.URI, scenery.References);
    }
}
