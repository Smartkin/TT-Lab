using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// A project reads the game's assets with the layers of the mods it depends on, in their order, then its own: a mod's values over the game's,
// the project's over the mods', what it edits of a mod's assets its own overrides. The mods' files are checked before anything of them is
// read, what mods do to each other's values is listed and so are the IDs builds give the assets of one ID of a later mod
[Collection(ProjectCollection.Name)]
public sealed class ModLayersTests : IDisposable
{
    private const string Crabland = "levels/mods/crabland";

    private readonly TestProject _project = new(legacy: false);
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _project.Dispose();
        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }
    }

    private static OverrideDelta Values(params (string Path, object Value)[] values)
    {
        var delta = new OverrideDelta();
        foreach (var (path, value) in values)
        {
            delta.Set[path] = JToken.FromObject(value);
        }

        return delta;
    }

    private GameObject AddObject(string name, UInt32 id, Package package, Action<GameObjectData>? fill = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package);
        var data = new GameObjectData(gameObject) { Name = name.ToUpperInvariant(), ExitPointCount = 1, IntProperties = [0, 255] };
        fill?.Invoke(data);
        gameObject.SetData(data);
        return gameObject;
    }

    private BehaviourGraph AddGraph(string name, UInt32 id, Package package, string? variation = null)
    {
        var graph = new BehaviourGraph { Variation = variation ?? string.Empty };
        _project.Add(graph, name, id, package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = $"behaviour {name} {{}}" });
        return graph;
    }

    private OverrideLayer OwnLayer => _project.Project.Overrides.Layers.Single(layer => layer.IsWritable);

    private T Opened<T>(IAsset asset) where T : IAsset => _project.Project.AssetManager.GetAsset<T>(asset.URI);

    // A mod's values go over the game's, the project's over the mod's: what the project changes is its own override of what it changes
    // over the mod, in its own package, and every value says whose it is
    [Fact]
    public void AModsValuesGoOverTheGamesAndTheProjectsOverTheMods()
    {
        var rat = AddObject("Rat", 0x54, _project.Project.Ps2Package);
        var mod = new TestMod(_project, "a.b").Override(rat.URI, typeof(GameObject), Values(("Alias", "Mod rat"), ("AssetData.Name", "MOD RAT")));
        mod.Install();
        _project.Reopen();
        var modFiles = TestFolders.Files(mod.Root);

        var opened = Opened<GameObject>(rat);
        Assert.Equal(["a.b", "Test"], _project.Project.Overrides.Layers.Select(layer => layer.Name));
        Assert.Equal("Mod rat", opened.Alias);
        Assert.Equal("MOD RAT", ((IAsset)opened).GetData<GameObjectData>().Name);
        Assert.Equal("a.b", _project.Project.Overrides.SetterOf(opened, "AssetData.Name")?.Name);
        Assert.Null(_project.Project.Overrides.SetterOf(opened, "AssetData.ExitPointCount"));

        opened.Alias = "Project rat";
        opened.Serialize();

        var own = OverrideStore.PathOf(OwnLayer, rat.URI);
        Assert.StartsWith(Path.Combine(_project.AssetsPath, "Test") + Path.DirectorySeparatorChar, own);
        Assert.Equal(["Alias"], OverrideFile.Read(own).Delta.Set.Keys);
        Assert.Equal(modFiles, TestFolders.Files(mod.Root));
        _project.Reopen();
        opened = Opened<GameObject>(rat);
        Assert.Equal("Project rat", opened.Alias);
        Assert.Equal("MOD RAT", ((IAsset)opened).GetData<GameObjectData>().Name);
        Assert.Equal("Test", _project.Project.Overrides.SetterOf(opened, "Alias")?.Name);
        Assert.Equal("a.b", _project.Project.Overrides.SetterOf(opened, "AssetData.Name")?.Name);
        Assert.Equal("Mod rat", (string)_project.Project.Overrides.Baseline(opened, false)["Alias"]!);
    }

    // What the project edits of a mod's own asset is its override in its own package under the mod's package's name, and a mod's chunk's
    // instance is taken out of the chunk through the chunk's override: the mod's files stay as they are
    [Fact]
    public async Task EditingAModsAssetsWritesTheProjectsOverrides()
    {
        var mod = new TestMod(_project, "a.b");
        var crab = AddObject("Crab", 0x10, mod.Package());
        var instance = _project.Add(new ObjectInstance { Chunk = Crabland, AdditionalPath = Crabland, LayoutID = 0 }, "Crab 0", 0, mod.Package());
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = crab.URI });
        var chunk = _project.Add(new LevelChunk { AdditionalPath = Crabland, ChunkResources = [instance.URI] }, "crabland", 0, mod.Package());
        mod.Install();
        _project.Reopen();
        var modFiles = TestFolders.Files(mod.Root);

        var opened = Opened<GameObject>(crab);
        ((IAsset)opened).GetData<GameObjectData>().Name = "PROJECT CRAB";
        opened.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var openedInstance = Opened<ObjectInstance>(instance);
        Assert.True(ChunkTakeOut.TakesOut(openedInstance));
        Assert.True(await ChunkTakeOut.TakeOutAsync([openedInstance]));

        Assert.True(File.Exists(OverrideStore.PathOf(OwnLayer, crab.URI)));
        Assert.StartsWith(Path.Combine(_project.AssetsPath, "Test", "a.b") + Path.DirectorySeparatorChar, OverrideStore.PathOf(OwnLayer, chunk.URI));
        Assert.True(File.Exists(OverrideStore.PathOf(OwnLayer, chunk.URI)));
        Assert.Equal(modFiles, TestFolders.Files(mod.Root));
        _project.Reopen();
        Assert.Equal("PROJECT CRAB", ((IAsset)Opened<GameObject>(crab)).GetData<GameObjectData>().Name);
        Assert.DoesNotContain(instance.URI, Opened<LevelChunk>(chunk).ChunkResources);
        Assert.True(ChunkTakeOut.IsTakenOut(Opened<ObjectInstance>(instance)));
    }

    // A mod's own scripts name its graphs, even one of a game's graph's name, which the game's scripts still name; what a mod made counts as
    // having no variation by the variation its manifest records
    [Fact]
    public void AModsScriptNamesItsOwnGraphs()
    {
        var mod = new TestMod(_project, "a.b") { NewAssetVariation = "4242" };
        var games = AddGraph("COM_RAT", 0x21, _project.Project.Ps2Package);
        var gameUser = AddGraph("COM_GAME_USER", 0x23, _project.Project.Ps2Package);
        var mods = AddGraph("COM_RAT", 0x8001, mod.Package(), "4242");
        var mine = AddGraph("COM_MINE", 0x8003, mod.Package(), "4242");
        var user = AddGraph("COM_USER", 0x8005, mod.Package(), "4242");
        mod.Install();
        _project.Reopen();

        Assert.Same(Opened<BehaviourGraph>(mine), BehaviourReferences.Find(Opened<BehaviourGraph>(user), "COM_MINE"));
        Assert.Same(Opened<BehaviourGraph>(mods), BehaviourReferences.Find(Opened<BehaviourGraph>(user), "COM_RAT"));
        Assert.Same(Opened<BehaviourGraph>(games), BehaviourReferences.Find(Opened<BehaviourGraph>(gameUser), "COM_RAT"));
        Assert.Same(Opened<BehaviourGraph>(mine), BehaviourReferences.Find(null, "COM_MINE"));
        Assert.Equal(mine.URI, _project.Project.AssetManager.GetUriByTwinId<BehaviourGraph>(Opened<BehaviourGraph>(user), 0x8003));
    }

    // Values two mods set differently go to the last one with a conflict, values of the same asset that differ combine, what a mod changes
    // that isn't there after the mods before it is passed over, and data files two mods put in an asset's place are the last one's
    [Fact]
    public void WhatModsDoToEachOthersValuesIsListed()
    {
        var rat = AddObject("Rat", 0x54, _project.Project.Ps2Package);
        var text = new TextFile(_project.Project.GlobalPackagePS2.URI, false, string.Empty, "Strings", "The game's") { GlobalPath = "Text" };
        text.RegenerateUri();
        _project.AssetManager.AddAsset(text);
        var first = new TestMod(_project, "a.first")
            .Override(rat.URI, typeof(GameObject), Values(("AssetData.ExitPointCount", 3), ("AssetData.IntProperties", new[] { 7 })))
            .Override(text.URI, typeof(TextFile), new OverrideDelta(), "Strings.txt", "First's"u8.ToArray());
        var second = new TestMod(_project, "b.second")
            .Override(rat.URI, typeof(GameObject), Values(("AssetData.ExitPointCount", 5), ("AssetData.JointIdCount", 9), ("AssetData.IntProperties[1]", 100)))
            .Override(text.URI, typeof(TextFile), new OverrideDelta(), "Strings.txt", "Second's"u8.ToArray());
        TestMod.InstallAll(first, second);
        _project.Reopen();

        var data = ((IAsset)Opened<GameObject>(rat)).GetData<GameObjectData>();
        Assert.Equal((byte)5, data.ExitPointCount);
        Assert.Equal((byte)9, data.JointIdCount);
        Assert.Equal("Second's", ((IAsset)Opened<TextFile>(text)).GetData<TextFileData>().Text);
        var report = ModConflicts.Compute(_project.Project);
        var sameValue = Assert.Single(report.Conflicts, conflict => conflict.Kind == ModConflictKind.SameValue);
        Assert.Equal(("AssetData.ExitPointCount", "Mod b.second"), (sameValue.Path, sameValue.Winner));
        Assert.Equal(["Mod a.first", "Mod b.second"], sameValue.Mods);
        var skipped = Assert.Single(report.Conflicts, conflict => conflict.Kind == ModConflictKind.Skipped);
        Assert.Equal("AssetData.IntProperties[1]", skipped.Path);
        var replaced = Assert.Single(report.Conflicts, conflict => conflict.Kind == ModConflictKind.Replaced);
        Assert.Equal((text.URI, "Mod b.second"), (replaced.Asset, replaced.Winner));
        Assert.False(report.Blocks);
    }

    // Two mods made apart can give their new assets one ID, which the game finds them by: listed, the later mod's given another ID by builds
    // (ModIdsTests), nothing blocking them. What the project's own packages share with the game's is no mod's doing and builds as it did
    [Fact]
    public void AnIdTwoModsGiveTheirObjectsIsGivenAnotherByBuilds()
    {
        AddObject("Rat", 0x54, _project.Project.Ps2Package);
        AddObject("Own rat", 0x54, _project.Project.BasePackage);
        Assert.Empty(ModIds.FindCollisions(_project.Project));
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second");
        AddObject("Crab", 0x500, first.Package());
        AddObject("Lobster", 0x500, second.Package());
        AddObject("Shrimp", 0x501, second.Package());
        TestMod.InstallAll(first, second);
        _project.Reopen();

        var collision = Assert.Single(ModIds.FindCollisions(_project.Project));
        Assert.Equal(("object", GamePlatform.PS2, 0x500u), (collision.Kind, collision.Version, collision.Id));
        Assert.Equal(["Mod a.first", "Mod b.second"], collision.Assets.Select(asset => asset.Layer));
        var report = ModConflicts.Compute(_project.Project);
        Assert.Single(report.Ids);
        Assert.False(report.Blocks);
        var given = Assert.Single(report.NewIds);
        Assert.Equal(("Lobster", "Crab", 0x500u), (given.Asset.Name, given.Keeper.Name, given.Id));
        Assert.Equal("Mod b.second's object Lobster is built with the ID 1: Mod a.first's Crab has its ID 500", given.Description);
    }

    // Two mods' chunks of a version at one path: the build would write one of them, an install refuses them
    [Fact]
    public void ChunksOfTwoModsAtOnePathBlockThem()
    {
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second");
        _project.Add(new LevelChunk { AdditionalPath = Crabland }, "crabland", 0, first.Package());
        _project.Add(new LevelChunk { AdditionalPath = "levels\\MODS\\crabland" }, "crabland", 0, second.Package());
        TestMod.InstallAll(first, second);
        _project.Reopen();

        var report = ModConflicts.Compute(_project.Project);

        var collision = Assert.Single(report.ChunkPaths);
        Assert.Equal((GamePlatform.PS2, Crabland), (collision.Version, collision.Path));
        Assert.True(report.Blocks);
        Assert.Contains("are chunks of PS2 at levels/mods/crabland", Assert.Single(report.Blocking));
    }

    // A mod's files are checked before the project reads anything of them: the folder has to be the mod's and its packages its own, its
    // assets of its packages, what they extend and what it overrides the game's or its dependencies', its data files next to its overrides
    [Fact]
    public void AModsFilesAreCheckedBeforeTheyreRead()
    {
        var rat = AddObject("Rat", 0x54, _project.Project.Ps2Package);
        var mod = new TestMod(_project, "a.b", "Objects").Override(rat.URI, typeof(GameObject), Values(("AssetData.ExitPointCount", 3)));
        AddObject("Crab", 0x10, mod.Package("Objects"));
        mod.Install();
        var root = mod.Root;
        var manifest = mod.Manifest;
        IReadOnlyList<string> Validate(string? id = "a.b") => ModFiles.Validate(root, manifest, [], id);
        string AssetJson(string uri, string package, string? extends = null, string? type = null, string name = "Stray", string? additionalPath = null)
        {
            var json = new JObject
            {
                ["Type"] = type ?? TypeKeys.KeyOf(typeof(GameObject)),
                ["URI"] = new JObject { ["_uri"] = uri },
                ["Package"] = new JObject { ["_uri"] = package },
                ["InvariantName"] = name,
                ["Variation"] = ""
            };
            if (extends != null)
            {
                json["Extends"] = new JObject { ["_uri"] = extends };
            }

            if (additionalPath != null)
            {
                json["AdditionalPath"] = additionalPath;
            }

            return json.ToString(Formatting.None);
        }

        void Write(string relative, string content)
        {
            var file = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }

        Assert.Empty(Validate());
        Assert.Contains("Its manifest names it a.b, it's installed as x.y", Validate("x.y"));

        var objects = Path.Combine("assets", "a.b.Objects", "GameObject");
        Write(Path.Combine(objects, "Stray.json"), AssetJson("res://PS2/GameObject/Stray", "res://a.b.Objects"));
        Assert.Contains(Validate(), problem => problem.Contains("Stray.json is the asset res://PS2/GameObject/Stray, which isn't of its package a.b.Objects"));
        Write(Path.Combine(objects, "Stray.json"), AssetJson("res://a.b.Objects/GameObject/Stray", "res://a.b"));
        Assert.Contains(Validate(), problem => problem.Contains("says it's of the package res://a.b, it's in a.b.Objects"));
        Write(Path.Combine(objects, "Stray.json"), AssetJson("res://a.b.Objects/GameObject/Stray", "res://a.b.Objects", "res://c.d"));
        Assert.Contains(Validate(), problem => problem.Contains("extends res://c.d, which is neither one of the game's packages nor a package of a mod it depends on"));
        Assert.DoesNotContain(ModFiles.Validate(root, manifest, ["c.d"], "a.b"), problem => problem.Contains("extends"));
        Write(Path.Combine(objects, "Stray.json"), AssetJson("res://a.b.Objects/GameObject/Stray", "res://a.b.Objects", type: "System.Diagnostics.Process"));
        Assert.Contains(Validate(), problem => problem.Contains("names the asset type System.Diagnostics.Process, which isn't one TT Lab makes assets of"));
        // A type that isn't text is none, whatever is inside it
        Write(Path.Combine(objects, "Stray.json"), $"{{\"Type\":{{\"Type\":\"{TypeKeys.KeyOf(typeof(GameObject))}\"}},\"URI\":{{\"_uri\":\"res://a.b.Objects/GameObject/Stray\"}}," +
                                                   "\"Package\":{\"_uri\":\"res://a.b.Objects\"}}");
        Assert.Contains(Validate(), problem => problem.Contains("Stray.json names no asset type"));
        // Where its files are is made of its URI, its name and its paths: the URI names the file's place (its folders in another case too),
        // its name is the URI's last part and its paths are folders' names, so nothing of it leads out of the mod's folder or the project's
        Write(Path.Combine(objects, "Stray.json"), AssetJson("res://a.b.Objects/gameobject/Stray", "res://a.b.Objects"));
        Assert.DoesNotContain(Validate(), problem => problem.Contains("Stray.json"));
        const string climbing = "res://a.b.Objects/../../../../mods/a.b/assets/a.b.Objects/GameObject/Stray";
        Write(Path.Combine(objects, "Stray.json"), AssetJson(climbing, "res://a.b.Objects"));
        Assert.Contains(Validate(), problem => problem.Contains($"Stray.json is the asset {climbing}, which isn't where its file is: its URI would be res://a.b.Objects/GameObject/Stray"));
        // Its members are read the way reading the asset reads them: past a comment and by their names in any case, the last one in the file
        var plain = AssetJson("res://a.b.Objects/GameObject/Stray", "res://a.b.Objects");
        Write(Path.Combine(objects, "Stray.json"), $"{plain[..^1]},/* and again */\"uri\":{{\"_URI\":\"{climbing}\"}}}}");
        Assert.Contains(Validate(), problem => problem.Contains($"Stray.json is the asset {climbing}, which isn't where its file is"));
        Write(Path.Combine(objects, "Stray.json"), AssetJson("res://a.b.Objects/Other/Stray", "res://a.b.Objects"));
        Assert.Contains(Validate(), problem => problem.Contains("Stray.json is the asset res://a.b.Objects/Other/Stray, which isn't where its file is"));
        Write(Path.Combine(objects, "Stray.json"), AssetJson("res://a.b.Objects/GameObject/Stray", "res://a.b.Objects", name: "../../../Stray"));
        Assert.Contains(Validate(), problem => problem.Contains("Stray.json is named ../../../Stray, its URI names it Stray"));
        foreach (var path in new[] { "levels/../../../outside", "/levels/x", "levels\\C:\\x", "levels//x", "levels/x." })
        {
            Write(Path.Combine(objects, "Stray.json"), AssetJson("res://a.b.Objects/GameObject/Stray", "res://a.b.Objects", additionalPath: path));
            Assert.Contains(Validate(), problem => problem.Contains($"Stray.json has {path} as its AdditionalPath, which isn't a path of folders' names"));
        }

        Write(Path.Combine(objects, "Stray.json"), AssetJson("res://a.b.Objects/GameObject/Stray", "res://a.b.Objects", additionalPath: "levels\\mods/crabland"));
        Assert.DoesNotContain(Validate(), problem => problem.Contains("Stray.json"));
        File.Delete(Path.Combine(root, objects, "Stray.json"));

        var overrideFile = OverrideStore.PathOf(new OverrideLayer("a.b", new LabURI("res://a.b"), Path.Combine(root, "assets", "a.b"), false), rat.URI);
        var original = File.ReadAllText(overrideFile);
        var other = new OverrideFile { Asset = new LabURI("res://c.d/GameObject/Hermit"), Type = TypeKeys.KeyOf(typeof(GameObject)) };
        Directory.CreateDirectory(Path.Combine(root, "assets", "a.b", "c.d"));
        other.Write(Path.Combine(root, "assets", "a.b", "c.d", "Hermit.override"));
        Assert.Contains(Validate(), problem => problem.Contains("overrides res://c.d/GameObject/Hermit, which is neither the game's nor a mod's it depends on"));
        Directory.Delete(Path.Combine(root, "assets", "a.b", "c.d"), true);
        File.Copy(overrideFile, Path.Combine(root, "assets", "a.b.Objects", "Rat.override"));
        Assert.Contains(Validate(), problem => problem.Contains("its override goes under assets/a.b/PS2"));
        File.Delete(Path.Combine(root, "assets", "a.b.Objects", "Rat.override"));
        var withData = OverrideFile.Read(overrideFile);
        withData.Data = new OverrideReplacement("../Rat.data", "0");
        withData.Write(overrideFile);
        Assert.Contains(Validate(), problem => problem.Contains("names its data file ../Rat.data, which isn't a file next to it"));
        withData.Data = new OverrideReplacement("Rat.data", "0");
        withData.Write(overrideFile);
        Assert.Contains(Validate(), problem => problem.Contains("names its data file Rat.data, which isn't there"));
        File.WriteAllText(overrideFile, original);

        Directory.CreateDirectory(Path.Combine(root, "assets", "c.d"));
        Assert.Contains(Validate(), problem => problem.Contains("assets/c.d is the folder of a package its manifest doesn't have"));
        Directory.Delete(Path.Combine(root, "assets", "c.d"));
        File.Move(Path.Combine(root, "assets", "a.b.Objects", "a.b.Objects.json"), Path.Combine(root, "assets", "a.b.Objects", "a.b.Objects.moved"));
        Assert.Contains("Its package a.b.Objects has no a.b.Objects.json", Validate());

        // The project doesn't open with it, naming it
        var refusal = Assert.Throws<ProjectException>(() => _project.Reopen());
        Assert.Contains("Mod a.b: Its package a.b.Objects has no a.b.Objects.json", refusal.Message);
    }

    // A mod's asset whose URI climbs out of its folders and back to its files isn't read: editing it would have written its override out of
    // the project, wherever the URI led. Its file gives it the URI past a comment and in another case all the same
    [Fact]
    public void AModsAssetCantLeadOutOfTheProject()
    {
        var mod = new TestMod(_project, "a.b");
        AddObject("Crab", 0x10, mod.Package());
        mod.Install();
        var file = Directory.GetFiles(mod.Root, "Crab.json", SearchOption.AllDirectories).Single();
        var place = Path.GetRelativePath(Path.Combine(mod.Root, "assets", "a.b"), Path.GetDirectoryName(file)!).Replace('\\', '/');
        var climbing = $"res://a.b/../../../../mods/a.b/assets/a.b/{place}/Crab";
        var text = File.ReadAllText(file).TrimEnd();
        text = $"{text[..^1]},/* and again */\"uri\":{{\"_URI\":\"{climbing}\"}}}}";
        var read = new GameObject();
        JsonConvert.PopulateObject(text, read);
        Assert.Equal(climbing, read.URI.ToString());
        File.WriteAllText(file, text);

        var refusal = Assert.Throws<ProjectException>(() => _project.Reopen());

        Assert.Contains($"Mod a.b: assets/a.b/{place}/Crab.json is the asset {climbing}, which isn't where its file is", refusal.Message);
    }

    // The mods' layers apply in the project's order: a mod after one it depends on, of a version it takes, its packages its own
    [Fact]
    public void ModsOutOfTheirOrderDontOpen()
    {
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second") { Dependencies = [new ModDependency("a.first", "^2.0.0")] };
        TestMod.InstallAll(first, second);

        var refusal = Assert.Throws<ProjectException>(() => _project.Reopen());
        Assert.Contains("Mod b.second needs ^2.0.0 of Mod a.first, which is 1.0.0", refusal.Message);

        _project.Project.Mods = [_project.Project.Mods[1], _project.Project.Mods[0]];
        refusal = Assert.Throws<ProjectException>(() => _project.Reopen());
        Assert.Contains("Mod b.second depends on Mod a.first, which comes after it", refusal.Message);
        Assert.Contains(ModLayers.Problems([first.Manifest], ["a.first"]), problem => problem.Contains("has the package a.first, which the project has too"));
    }

    // A project missing a mod's folder asks for its package: declined it doesn't open, given it's extracted into the mods folder (another
    // version being the update the host confirmed, which the project's file then lists)
    [Fact]
    public async Task AMissingModIsAskedFor()
    {
        var mod = new TestMod(_project, "a.b");
        AddObject("Crab", 0x10, mod.Package());
        mod.Install();
        _project.Project.WriteProjectFile();
        mod.Version = "1.1.0";
        File.WriteAllBytes(Path.Combine(mod.Root, ModManifest.FileName), mod.Manifest.ToBytes());
        var package = mod.Pack(Path.Combine(_elsewhere, "a.b-1.1.0.ttmod"));
        Directory.Delete(mod.Root, true);
        var folder = _project.Project.ProjectPath;
        var manager = _project.Manager;
        var asked = new List<MissingModsRequest>();
        manager.CloseProject();
        manager.AskForMods = request =>
        {
            asked.Add(request);
            return Task.FromResult<IReadOnlyList<string>?>(null);
        };

        Assert.False(await manager.OpenProjectAsync(folder));
        Assert.Equal([new ProjectMod("a.b", "1.0.0", mod.Sha256)], Assert.Single(asked).Missing);

        manager.AskForMods = _ => Task.FromResult<IReadOnlyList<string>?>([package]);
        Assert.True(await manager.OpenProjectAsync(folder));

        var project = (TT_Lab.Project.Project)manager.OpenedProject!;
        Assert.Equal([new ProjectMod("a.b", "1.1.0", FileListing.Sha256OfFile(package))], project.Mods);
        Assert.True(File.Exists(Path.Combine(folder, "mods", "a.b", ModManifest.FileName)));
        Assert.Contains(project.AssetManager.GetAllAssetsOf<GameObject>(), crab => crab.Package == new LabURI("res://a.b"));
        Assert.Equal(["a.b"], Directory.GetFileSystemEntries(Path.Combine(folder, "mods")).Select(Path.GetFileName));
    }

    // Asset data names no types but TwinTech's camera subtypes, whoever wrote its file
    [Fact]
    public void AssetDataNamesNoOtherTypes()
    {
        var camera = _project.Add(new Camera { Chunk = Crabland, AdditionalPath = Crabland }, "Camera", 0, _project.Project.Ps2Package);
        var json = new CameraData(camera) { CameraLookAt = new CameraPoint() }.GetStringified();
        var type = $"{typeof(CameraPoint).FullName}, {typeof(CameraPoint).Assembly.GetName().Name}";
        Assert.Contains(type, json);

        var refusal = Assert.ThrowsAny<JsonException>(() => new CameraData(camera).PopulateFrom(json.Replace(type, "System.Diagnostics.Process, System.Diagnostics.Process")));
        // Newtonsoft says it couldn't resolve the type, the binder why
        Assert.Contains("can't have values of the type System.Diagnostics.Process", refusal.InnerException?.Message);
        refusal = Assert.ThrowsAny<JsonException>(() => new CameraData(camera).PopulateFrom(json.Replace(type, $"{typeof(Twinsanity.TwinsanityInterchange.Common.Vector4).FullName}, TwinTech")));
        Assert.Contains("only TwinTech's camera subtypes", refusal.InnerException?.Message);
        var read = new CameraData(camera);
        read.PopulateFrom(json.Replace(type, $"{typeof(CameraPoint).FullName}, Another Assembly"));

        Assert.IsType<CameraPoint>(read.CameraLookAt);
    }
}
