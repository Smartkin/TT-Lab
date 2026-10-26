using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// The game's packages read-only past saving their assets: what writes, deletes or makes their files and folders some other way is refused
// naming the file and the package (WriteGuard), the direct writers go through the project's overrides instead (a model read with what Blender
// made, a move of what the project made that a game's asset links to, a copy of a game's asset), and in legacy mode the writes are done and
// recorded
[Collection(ProjectCollection.Name)]
public sealed class WriteGuardTests : IDisposable
{
    private TestProject? _project;

    public void Dispose() => _project?.Dispose();

    private TestProject Open(bool legacy)
    {
        _project?.Dispose();
        _project = new TestProject(legacy);
        return _project;
    }

    private TestProject Project => _project!;

    private string OverridePath(LabURI asset) => OverrideStore.PathOf(Project.Project.Overrides.Layers.Single(layer => layer.IsWritable), asset);

    private GameObject AddCrab(params LabURI[] behaviours)
    {
        var crab = Project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2, BehaviourSlots = [..behaviours] });
        return crab;
    }

    private BehaviourGraph AddGraph(string name, UInt32 id, Package? package = null)
    {
        var graph = Project.Add(new BehaviourGraph(), name, id, package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = $"behaviour {name} {{}}" });
        return graph;
    }

    // A package of the user's own, made on the PS2 version's, that the project's own package depends on
    private Package AddUsersPackage(string name)
    {
        var package = new Package(name);
        package.RegenerateLinks();
        package.Package = package.URI;
        package.AddDependency(Project.Project.Ps2Package.URI);
        Project.AssetManager.AddAsset(package);
        Project.Project.BasePackage.AddDependency(package.URI);
        return package;
    }

    // An OGI whose exit point has another ID than its place: reading its file numbers it and writes the file back
    private OGI AddRenumberedOgi()
    {
        var ogi = new TestAssets(Project).AddOgi();
        ((IAsset)ogi).GetData<OGIData>().ExitPoints[0].ID = 4;
        return ogi;
    }

    private Dictionary<string, string> RetailFiles()
    {
        return RetailPackages.Names.Select(name => Path.Combine(Project.AssetsPath, name)).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            .ToDictionary(Path.GetFullPath, FileListing.Sha256OfFile);
    }

    private static List<(string Line, Log.LogType Type)> Logged(Action action)
    {
        var lines = new ConcurrentQueue<(string, Log.LogType)>();
        void Listener(string line, Log.LogType type) => lines.Enqueue((line, type));
        Log.LineWritten += Listener;
        try
        {
            action();
        }
        finally
        {
            Log.LineWritten -= Listener;
        }

        return lines.ToList();
    }

    // Every writer past saving an asset is refused under a read-only package, naming the file and the package, and changes nothing there;
    // unpacking the game writes its packages
    [Fact]
    public void EveryWriterIsRefusedUnderAReadOnlyPackage()
    {
        Open(legacy: false);
        var graph = AddGraph("COM_CRAB", 0x11);
        var crab = AddCrab(graph.URI);
        var ogi = new TestAssets(Project).AddOgi();
        Project.WriteRetail();
        Project.BuildProjectTree(Path.Combine(RetailPackages.GlobalPs2, "Empty"));
        var retail = RetailFiles();
        var objects = Project.GetFolder(Project.Project.GlobalPackagePS2, "GameObject");
        var internalModel = Project.Add(new Model { IsInternal = true }, "Part", 0x20);
        var map = new Dictionary<string, string> { [graph.URI.ToString()] = "res://Test/BehaviourGraph/COM_MOVED" };

        void Refused(Action write, string path)
        {
            var refusal = Assert.Throws<ReadOnlyPackageException>(write);
            Assert.Contains(path, refusal.Message);
            Assert.Equal(Project.Project.GlobalPackagePS2.URI, refusal.Package);
        }

        var crabData = ((IAsset)crab).GetData<GameObjectData>();
        Refused(() => crabData.Save(crab.FullDataPath), crab.FullDataPath);
        Refused(() => crabData.SaveTo(crab.FullDataPath), crab.FullDataPath);
        Refused(() => TlmFile.Load(ogi.FullDataPath).Save(ogi.FullDataPath), ogi.FullDataPath);
        Refused(() => AssetLinks.WriteText(graph.FullDataPath, "behaviour COM_CRAB { state Walk {} }", false), graph.FullDataPath);
        Refused(() => AssetLinks.RemapJsonFile(crab.FullDataPath, map), crab.FullDataPath);
        var copy = Path.Combine(Path.GetDirectoryName(crab.FullDataPath)!, "Copy.data");
        Refused(() => AssetLinks.RemapJsonFile(crab.FullDataPath, new Dictionary<string, string>(), copy), copy);
        var materials = AssetLinks.UrisInModelFile(ogi.FullDataPath);
        Refused(() => AssetLinks.RemapModelFile(ogi.FullDataPath, new Dictionary<string, string> { [materials[0]] = "res://Test/Material/Moved" }), ogi.FullDataPath);
        Refused(() => RetailIds.WriteInto(crab, nameof(IAsset.RetailFingerprints), new List<UInt32> { 1 }), Path.Combine(crab.FullPath, "Crab.json"));
        var newDirectory = Path.Combine(Project.AssetsPath, RetailPackages.GlobalPs2, "Made");
        Refused(() => DirectoryCase.Create(newDirectory), newDirectory);
        Refused(() => AssetDataFactory.CreateFolderData(objects, new Folder("Made")), Path.Combine("GameObject", "Made"));
        Refused(() => Project.GetFolder(Project.Project.GlobalPackagePS2, "Empty").Delete(), "Empty");
        Refused(() => internalModel.Serialize(), internalModel.FullPath);
        Assert.True(Project.AssetManager.DoesAssetExist(Project.GetFolder(Project.Project.GlobalPackagePS2, "Empty").URI));
        var mine = AddUsersPackage("Mine");
        Assert.Throws<ReadOnlyPackageException>(() => PackageDependencies.Add(Project.Project.GlobalPackagePS2, mine));
        Assert.DoesNotContain(mine.URI, Project.Project.GlobalPackagePS2.Dependencies);
        // The project written again leaves the game's empty folders as they are
        Project.Project.Serialize();

        Assert.Equal(retail, RetailFiles());
        Assert.False(File.Exists(copy));
        Assert.True(Directory.Exists(Path.Combine(Project.AssetsPath, RetailPackages.GlobalPs2, "Empty")));
        Assert.False(Directory.Exists(newDirectory));
        Assert.False(WriteGuard.CanWrite(crab.FullDataPath));
        Assert.True(WriteGuard.CanWrite(OverridePath(crab.URI)));
        // Unpacking writes them
        using (RetailWrites.AllowAll())
        {
            Assert.True(WriteGuard.CanWrite(crab.FullDataPath));
            AssetLinks.WriteText(graph.FullDataPath, "behaviour COM_CRAB { state Walk {} }", false);
        }

        Assert.Equal("behaviour COM_CRAB { state Walk {} }", File.ReadAllText(graph.FullDataPath));
    }

    // A user's picture isn't moved into a game's folder: the move offers none of them, and what moves the files is refused there too, the
    // picture's own write as well
    [Fact]
    public async Task NothingMovesIntoAReadOnlyPackage()
    {
        Open(legacy: false);
        var retailTexture = new TestAssets(Project).AddTexture("Grass", 0xFF00FF00);
        var mine = AddUsersPackage("Mine");
        var sky = Project.Add(new Texture(), "Sky", 0x1, mine);
        sky.SetData(TextureData.CreateSolidColor(sky, 16, 0xFF0000FF));
        Project.WriteRetail();
        Project.BuildProjectTree();
        var retail = RetailFiles();
        var textures = Project.GetFolder(Project.Project.GlobalPackagePS2, "Texture");
        var skyPicture = sky.FullDataPath;

        void Refused(Action write, string path)
        {
            var refusal = Assert.Throws<ReadOnlyPackageException>(write);
            Assert.Contains(path, refusal.Message);
            Assert.Equal(Project.Project.GlobalPackagePS2.URI, refusal.Package);
        }

        Assert.Contains("read-only", AssetRelocation.WhyNotInto(sky, textures));
        var asked = new List<string>();
        var askedBefore = AssetRelocation.Ask;
        AssetRelocation.Ask = (title, message, _) =>
        {
            asked.Add($"{title}: {message}");
            return Task.FromResult<int?>(null);
        };
        Project.Manager.WorkableProject = true;
        try
        {
            Assert.False(await AssetRelocation.MoveAsync(sky, textures));
        }
        finally
        {
            AssetRelocation.Ask = askedBefore;
        }

        Assert.Contains("read-only", string.Join("\n", asked));
        Assert.Equal(mine.URI, sky.Package);
        Assert.True(File.Exists(skyPicture));

        // What the move moves files with refuses them under the game's folders, whatever offered them
        var journal = new FileJournal();
        var moved = Path.Combine(Path.GetDirectoryName(retailTexture.FullDataPath)!, "Sky.png");
        Refused(() => journal.MoveFile(skyPicture, moved), moved);
        var madeFolder = Path.Combine(Path.GetDirectoryName(retailTexture.FullDataPath)!, "Made", "Deeper");
        Refused(() => journal.CreateDirectory(madeFolder), "Made");
        Refused(() => journal.MoveDirectory(Path.GetDirectoryName(skyPicture)!, madeFolder), madeFolder);
        // A picture's PNG isn't written over the game's either
        var grass = ((IAsset)retailTexture).GetData<TextureData>();
        Refused(() => grass.SaveTo(retailTexture.FullDataPath), retailTexture.FullDataPath);
        Refused(() => grass.Save(Path.GetRelativePath(Project.AssetsPath, retailTexture.FullDataPath)), retailTexture.FullDataPath);

        Assert.Equal(retail, RetailFiles());
        Assert.True(File.Exists(skyPicture));
        Assert.False(File.Exists(moved));
        Assert.False(Directory.Exists(Path.GetDirectoryName(madeFolder)));
    }

    // In legacy mode the writes are done, and the game's assets whose files they changed are recorded: what's written the same isn't
    [Fact]
    public void LegacyModeWritesTheGamesFilesAndRecordsWhatChanged()
    {
        Open(legacy: true);
        var graph = AddGraph("COM_CRAB", 0x11);
        var crab = AddCrab(graph.URI);
        Project.WriteRetail();
        Project.BuildProjectTree(Path.Combine(RetailPackages.GlobalPs2, "Empty"));

        AssetLinks.WriteText(graph.FullDataPath, File.ReadAllText(graph.FullDataPath), false);
        Assert.Empty(LegacyWrites.Of(Project.Project));

        AssetLinks.WriteText(graph.FullDataPath, "behaviour COM_CRAB { state Walk {} }", false);
        RetailIds.WriteInto(crab, nameof(IAsset.RetailFingerprints), new List<UInt32> { 1 });
        Project.GetFolder(Project.Project.GlobalPackagePS2, "Empty").Delete();
        DirectoryCase.Create(Path.Combine(Project.AssetsPath, RetailPackages.GlobalPs2, "Made"));

        Assert.Equal([graph.URI, crab.URI], LegacyWrites.Of(Project.Project));
        Assert.Equal("behaviour COM_CRAB { state Walk {} }", File.ReadAllText(graph.FullDataPath));
        Assert.False(Directory.Exists(Path.Combine(Project.AssetsPath, RetailPackages.GlobalPs2, "Empty")));
        Assert.True(Directory.Exists(Path.Combine(Project.AssetsPath, RetailPackages.GlobalPs2, "Made")));
    }

    // Reading a game's model file with what Blender made in it (an exit point's ID that isn't its place) doesn't write it back while it's
    // read-only, which is said once; in legacy mode it's written back and recorded
    [Fact]
    public void AGamesModelIsntWrittenBackWhileItsReadOnly()
    {
        Open(legacy: false);
        var ogi = AddRenumberedOgi();
        Project.WriteRetail();
        var retail = RetailFiles();
        Assert.False(ogi.IsLoaded);

        var lines = Logged(() =>
        {
            Assert.Equal(0U, ((IAsset)ogi).GetData<OGIData>().ExitPoints[0].ID);
            ogi.UnloadData();
            ((IAsset)ogi).GetData<OGIData>();
        });

        Assert.Equal(retail, RetailFiles());
        var warning = Assert.Single(lines, line => line.Line.Contains("not written back"));
        Assert.Equal(Log.LogType.Warning, warning.Type);
        Assert.Contains("Crash", warning.Line);
        Assert.Empty(Directory.GetFiles(Path.Combine(Project.AssetsPath, "Test"), "*.override", SearchOption.AllDirectories));

        Project.Project.LegacyMode = true;
        ogi.UnloadData();
        ((IAsset)ogi).GetData<OGIData>();

        Assert.NotEqual(retail[Path.GetFullPath(ogi.FullDataPath)], FileListing.Sha256OfFile(ogi.FullDataPath));
        Assert.Equal([ogi.URI], LegacyWrites.Of(Project.Project));
    }

    // The project's override of a game's asset goes where its URI puts it in the project's overrides, never out of them: one whose URI climbs
    // out of its folders and back to its files (what a mod's could, ModFiles refuses those) isn't saved, nothing is written or deleted
    [Fact]
    public void AnOverrideNeverGoesOutOfTheProjectsOverrides()
    {
        Open(legacy: false);
        var crab = AddCrab();
        Project.WriteRetail();
        var package = crab.Package.GetPackageName();
        crab.URI = new LabURI($"res://{package}/../../assets/{package}/GameObject/Crab");
        Assert.True(File.Exists(Path.Combine(crab.FullPath, "Crab.json")));
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;

        var refusal = Assert.Throws<ProjectException>(() => crab.Save());

        Assert.Contains("outside the project's overrides", refusal.Message);
        Assert.False(Directory.Exists(Path.Combine(Project.AssetsPath, "assets")));
    }

    // Moving what the project made, that a game's asset links to in the project's override of it, gives the override the new link: the game's
    // files stay as they were, and so do the game's packages' dependencies, the project's own package keeps the link
    [Fact]
    public async Task MovingWhatAGamesOverrideLinksToGivesTheOverrideTheNewLink()
    {
        Open(legacy: false);
        var crab = AddCrab();
        var mine = AddUsersPackage("Mine");
        var graph = AddGraph("COM_MINE", 0x31, mine);
        Project.WriteRetail();
        Project.BuildProjectTree(Path.Combine("Mine", "Scripts"));
        var retail = RetailFiles();
        ((IAsset)crab).GetData<GameObjectData>().BehaviourSlots = [graph.URI];
        crab.Save();
        Assert.Contains(graph.URI.ToString(), File.ReadAllText(OverridePath(crab.URI)));
        var oldUri = graph.URI;
        var askedBefore = AssetRelocation.Ask;
        var asked = new List<string>();
        AssetRelocation.Ask = (title, message, answers) =>
        {
            asked.Add($"{title}: {message}");
            return Task.FromResult<int?>(answers.Count == 0 ? null : 0);
        };
        Project.Manager.WorkableProject = true;
        try
        {
            Assert.True(await AssetRelocation.MoveAsync(graph, Project.GetFolder(mine, "Scripts")), string.Join("\n", asked));
        }
        finally
        {
            AssetRelocation.Ask = askedBefore;
        }

        Assert.NotEqual(oldUri, graph.URI);
        Assert.Equal(retail, RetailFiles());
        var text = File.ReadAllText(OverridePath(crab.URI));
        Assert.Contains(graph.URI.ToString(), text);
        Assert.DoesNotContain(oldUri.ToString(), text);
        Assert.Equal([graph.URI], ((IAsset)crab).GetData<GameObjectData>().BehaviourSlots);
        Assert.Empty(Project.Project.GlobalPackagePS2.Dependencies);
        Assert.DoesNotContain("Package dependencies", string.Join("\n", asked));

        var opened = Project.Reopen();
        Assert.Equal([graph.URI], opened.AssetManager.GetAssetData<GameObjectData>(crab.URI).BehaviourSlots);
    }

    // A copy of the game's package is made of its assets as the project has them: the values of the project's overrides of them in the copies'
    // own files. Their own assets of the game's package can't be moved, and nothing is copied into the read-only package
    [Fact]
    public async Task ACopyOfAGamesPackageHasTheValuesOfTheProjectsOverrides()
    {
        Open(legacy: false);
        var rat = Project.Add(new GameObject(), "Rat", 0x12, Project.Project.Ps2Package);
        rat.SetData(new GameObjectData(rat) { Name = "RAT", ExitPointCount = 2 });
        Project.WriteRetail();
        Project.BuildProjectTree();
        var retail = RetailFiles();
        ((IAsset)rat).GetData<GameObjectData>().ExitPointCount = 5;
        rat.Parameters["Kept"] = "by the project";
        rat.Save();
        Assert.NotNull(AssetRelocation.WhyNotMovable(rat));
        Assert.NotNull(AssetRelocation.WhyNotDuplicable(rat));
        var asked = (AssetRelocation.Ask, AssetRelocation.AskName);
        AssetRelocation.Ask = (_, _, answers) => Task.FromResult<int?>(answers.Count == 0 ? null : answers.Count - 1);
        AssetRelocation.AskName = request => Task.FromResult<AssetRelocation.NameAnswer?>(new AssetRelocation.NameAnswer(request.Suggested, true));
        try
        {
            var copyFolder = Assert.IsType<Folder>(await AssetRelocation.DuplicateAsync(Project.Project.Ps2Package.GetPackageFolder()));
            var copy = Assert.Single(Project.AssetManager.GetAllAssetsOf<GameObject>(), asset => asset.Package == copyFolder.Package);

            Assert.Equal(retail, RetailFiles());
            Assert.Equal("by the project", copy.Parameters["Kept"]);
            Assert.Contains("\"ExitPointCount\": 5", File.ReadAllText(copy.FullDataPath));
            copy.UnloadData();
            Assert.Equal((byte)5, ((IAsset)copy).GetData<GameObjectData>().ExitPointCount);
        }
        finally
        {
            (AssetRelocation.Ask, AssetRelocation.AskName) = asked;
        }
    }

    // Override files are anyone's text: a value that isn't a link where the asset has a link (a plain string LabURI would be made of) is
    // left out and told, never read into the asset
    [Fact]
    public void AValueThatIsntALinkWhereTheAssetHasOneIsLeftOut()
    {
        Open(legacy: true);
        var graph = AddGraph("COM_CRAB", 0x11);
        var crab = AddCrab(graph.URI);
        var chunk = new LevelChunk(Project.Project.Ps2Package.URI, "beach") { AdditionalPath = "levels/beach" };
        chunk.RegenerateUri();
        Project.AssetManager.AddAsset(chunk);
        Project.WriteRetail();
        var chunkValues = new OverrideDelta();
        chunkValues.Set["Alias"] = "The project's beach";
        chunkValues.Set["Skydome"] = "not a link";
        var resources = new ListDelta();
        resources.Add.Add("res://PS2/levels/beach/Plain");
        chunkValues.Lists["ChunkResources"] = resources;
        var crabValues = new OverrideDelta();
        crabValues.Set["AssetData.BehaviourSlots"] = new JArray("res://Global PS2/BehaviourGraph/Plain");
        crabValues.Set["AssetData.Name"] = "HERMIT";
        foreach (var (asset, delta) in new (IAsset, OverrideDelta)[] { (chunk, chunkValues), (crab, crabValues) })
        {
            var path = OverridePath(asset.URI);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            new OverrideFile { Asset = asset.URI, Type = TypeKeys.KeyOf(asset.GetType()), Delta = delta }.Write(path);
        }

        TT_Lab.Project.Project? opened = null;
        var lines = Logged(() => opened = Project.Reopen());

        var openedChunk = opened!.AssetManager.GetAsset<LevelChunk>(chunk.URI);
        Assert.Equal("The project's beach", openedChunk.Alias);
        Assert.Equal(LabURI.Empty, openedChunk.Skydome);
        Assert.Empty(openedChunk.ChunkResources);
        var crabData = opened.AssetManager.GetAssetData<GameObjectData>(crab.URI);
        Assert.Equal("HERMIT", crabData.Name);
        Assert.Equal([graph.URI], crabData.BehaviourSlots);
        Assert.Contains(lines, line => line.Line.Contains("left out") && line.Line.Contains("Skydome") && line.Line.Contains("an element added to ChunkResources"));
        Assert.Contains(lines, line => line.Line.Contains("left out") && line.Line.Contains("AssetData.BehaviourSlots") && !line.Line.Contains("AssetData.Name"));
    }

    // A chunk's own values of what it shares are anyone's text too (a mod's layer of the chunk, the chunk's file), nested in the chunk's: what
    // isn't a link where the asset has one is left out of the chunk's view of it and told once, the chunk's other values kept
    [Fact]
    public void AChunksValueThatIsntALinkWhereTheAssetHasOneIsLeftOutOfItsView()
    {
        Open(legacy: true);
        var graph = AddGraph("COM_CRAB", 0x11);
        var crab = AddCrab(graph.URI);
        var values = new Dictionary<string, JToken>(StringComparer.Ordinal)
        {
            ["AssetData.BehaviourSlots[0]"] = "not a link",
            ["AssetData.ObjectSlots"] = new JArray("res://Global PS2/GameObject/Plain"),
            ["AssetData.Name"] = "HERMIT",
        };

        SerializableAsset? view = null;
        var lines = Logged(() => view = AssetOverrides.CreateView(crab, values));

        var viewData = ((IAsset)view!).GetData<GameObjectData>();
        Assert.Equal("HERMIT", viewData.Name);
        Assert.Equal([graph.URI], viewData.BehaviourSlots);
        Assert.Empty(viewData.ObjectSlots);
        Assert.Contains(lines, line => line is { Type: Log.LogType.Warning } && line.Line.Contains("AssetData.BehaviourSlots[0]") && line.Line.Contains("left out"));
        Assert.Contains(lines, line => line.Line.Contains("AssetData.ObjectSlots") && line.Line.Contains("left out"));
        Assert.DoesNotContain(lines, line => line.Line.Contains("AssetData.Name"));
        Assert.Empty(Logged(() => AssetOverrides.CreateView(crab, values)));
    }
}
