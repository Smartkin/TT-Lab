using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using Twinsanity.TwinsanityInterchange.Interfaces;
using CollisionTriangle = TT_Lab.AssetData.Instance.Collision.CollisionTriangle;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using IndexedFace = TT_Lab.AssetData.Graphics.SubModels.IndexedFace;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Plugins;

// The test plugin's build step and its notes, which a chunk writes into the scenery's unused item 3 (the default chunk into an item 0x7F of its
// own), in builds of a project of a default chunk and level chunks, the way TT Lab, Play and the ModManager build
[Collection(PluginCollection.Name)]
public sealed class BuildStepsTests : IDisposable
{
    private readonly LoadedTestPlugin _plugin;
    private readonly TestProject _project = new();
    private readonly Dictionary<LabURI, CollisionSurface> _surfaces = new();

    public BuildStepsTests(LoadedTestPlugin plugin)
    {
        _plugin = plugin;
        Reset();
    }

    public void Dispose()
    {
        Reset();
        _project.Dispose();
    }

    private void Reset()
    {
        Calls.Clear();
        Contexts.Clear();
        ChunkFingerprints.Clear();
        SetStatic("FailIn", null);
        SetStatic("WritesInImage", null);
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private Type CoreType(string name) => _plugin.Core.CoreAssembly!.GetType($"TestPlugin.Core.{name}")!;

    private object? Static(string property) => CoreType("NotesStep").GetProperty(property)!.GetValue(null);

    private void SetStatic(string property, object? value) => CoreType("NotesStep").GetProperty(property)!.SetValue(null, value);

    private ConcurrentQueue<string> Calls => (ConcurrentQueue<string>)Static(nameof(Calls))!;

    private ConcurrentQueue<object> Contexts => (ConcurrentQueue<object>)Static(nameof(Contexts))!;

    private ConcurrentDictionary<string, string> ChunkFingerprints => (ConcurrentDictionary<string, string>)Static(nameof(ChunkFingerprints))!;

    private string FilesOf(GamePlatform platform) => Path.Combine(Project.ProjectPath, "build", platform == GamePlatform.PS2 ? "archives" : Path.Combine("xbox", "files"));

    // The version's default chunk and level chunks of the names, every chunk with the note of its text. Written like a project that was
    // saved, nothing loaded
    private Dictionary<string, LevelChunk> MakeProject(GamePlatform platform, string? defaultNote, params (string Name, string? Note)[] levels)
    {
        var (global, package) = platform == GamePlatform.PS2 ? (Project.GlobalPackagePS2, Project.Ps2Package) : (Project.GlobalPackageXbox, Project.XboxPackage);
        global.Enabled = true;
        package.Enabled = true;
        _project.BuildProjectTree([Path.Combine(global.Name, "Startup"), ..levels.Select(level => Path.Combine(package.Name, "levels", "earth", level.Name))]);
        var chunks = new Dictionary<string, LevelChunk>();
        var defaultChunk = _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: global);
        _project.GetFolder(global, "Startup").AddChild(defaultChunk);
        defaultChunk.ChunkResources.Add(AddParticles(global, "startup/default").URI);
        if (defaultNote != null)
        {
            defaultChunk.ChunkResources.Add(AddNote(global, "Default note", defaultNote).URI);
        }

        chunks["default"] = defaultChunk;
        foreach (var (name, note) in levels)
        {
            var path = $"levels/earth/{name}";
            var chunk = _project.Add(new LevelChunk { AdditionalPath = path }, name, package: package);
            _project.GetFolder(package, "levels", "earth", name).AddChild(chunk);
            chunk.ChunkResources.Add(AddScenery(package, global, path).URI);
            chunk.ChunkResources.Add(AddParticles(package, path).URI);
            if (note != null)
            {
                chunk.ChunkResources.Add(AddNote(package, $"{name} note", note).URI);
            }

            chunks[name] = chunk;
        }

        Project.Serialize();
        return chunks;
    }

    private Particles AddParticles(Package package, string chunk)
    {
        var particles = _project.Add(new Particles { Chunk = chunk }, "Particles", Constants.LEVEL_PARTICLES_ITEM, package);
        particles.SetData(new ParticleData(particles));
        return particles;
    }

    // A scenery of a triangle of collision and nothing placed
    private Scenery AddScenery(Package package, Package global, string chunk)
    {
        var scenery = _project.Add(new Scenery { Chunk = chunk }, "Scenery", package: package);
        var collision = new Collision { Package = package.URI, Chunk = chunk, InvariantName = "Collision", Alias = "Collision", IsInternal = true, InternalOwner = scenery };
        var collisionData = new CollisionData(collision);
        collisionData.Vertexes.AddRange([new Vector4(0, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(0, 0, 1, 1)]);
        collisionData.Triangles.Add(new CollisionTriangle { Face = new IndexedFace(0, 1, 2), Surface = SurfaceOf(global).URI });
        collision.SetData(collisionData);
        _project.AssetManager.AddAsset(collision);
        scenery.SetData(new SceneryData(scenery) { Collision = collision.URI });
        return scenery;
    }

    private CollisionSurface SurfaceOf(Package global)
    {
        if (!_surfaces.TryGetValue(global.URI, out var surface))
        {
            _surfaces[global.URI] = surface = _project.Add(new CollisionSurface { Chunk = "default" }, "Floor", 0, global);
            surface.SetData(new CollisionSurfaceData(surface));
        }

        return surface;
    }

    private SerializableAsset AddNote(Package package, string name, string text)
    {
        var note = _project.Add((SerializableAsset)Activator.CreateInstance(CoreType("TestNote"))!, name, package: package);
        var data = (AbstractAssetData)Activator.CreateInstance(CoreType("TestNoteData"), (IAsset)note)!;
        data.GetType().GetProperty("Text")!.SetValue(data, text);
        note.SetData(data);
        return note;
    }

    // A disc of the version's files the image is made of
    private string MakeDisc(GamePlatform platform)
    {
        var disc = Path.Combine(Project.ProjectPath, "disc", platform == GamePlatform.PS2 ? "ps2" : "xbox");
        Directory.CreateDirectory(Path.Combine(disc, "Crash6"));
        File.WriteAllBytes(Path.Combine(disc, platform == GamePlatform.PS2 ? "SYSTEM.CNF" : "default.xbe"), [1]);
        if (platform == GamePlatform.PS2)
        {
            using var header = new BinaryWriter(File.Create(Path.Combine(disc, "Crash6", "Crash.BH")));
            using var data = File.Create(Path.Combine(disc, "Crash6", "Crash.BD"));
            header.Write(0x501);
            new BHRecord { Path = "Startup\\Default.rm2", Offset = 0, Length = 1 }.Write(header);
            data.WriteByte(2);
        }

        return disc;
    }

    private static T Read<T>(string path) where T : ITwinSection, new()
    {
        var section = new T();
        using var reader = new BinaryReader(File.OpenRead(path));
        section.Read(reader, (int)reader.BaseStream.Length);
        return section;
    }

    private static byte[] BytesOf(ITwinItem item)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        return stream.ToArray();
    }

    private static List<UInt32> IdsOf(BaseTwinSection section) => Enumerable.Range(0, section.GetItemsAmount()).Select(i => section.GetItem(i).GetID()).ToList();

    // The calls of every chunk's ChunkResolved, the levels' in the order they finished
    private List<string> CallsInOrder(params string[] levels)
    {
        var calls = Calls.ToList();
        var resolved = calls.Where(call => call.StartsWith("ChunkResolved ") && call != "ChunkResolved default").ToList();
        Assert.Equal(levels.Select(level => $"ChunkResolved {level}").Order(), resolved.Order());
        return calls;
    }

    [Fact]
    public void AWholePs2BuildCallsTheHooksInItsOrderWithItsContexts()
    {
        var chunks = MakeProject(GamePlatform.PS2, "Default's note", ("beach", "Under the palm"), ("crater", null));
        SetStatic("WritesInImage", "SYSTEM.CNF");
        var disc = MakeDisc(GamePlatform.PS2);
        var images = new List<string>();
        Project.MakePs2Image = (folder, image) =>
        {
            images.Add(folder);
            File.WriteAllBytes(image, []);
        };

        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Project.WritePs2Image(disc, files, Project.GetPs2StagingPath(), Path.Combine(Project.ProjectPath, "build", "image", "Test.iso"));

        var calls = CallsInOrder("beach", "crater");
        Assert.Equal(["Starting PS2", "ChunkResolved default", "FilesWritten", "Finished True", "ImageStaging PS2"], calls.Where(call => !call.StartsWith("ChunkResolved ") || call == "ChunkResolved default"));
        Assert.Equal("Starting PS2", calls[0]);
        Assert.Equal("ChunkResolved default", calls[3]);
        var contexts = Contexts.ToList();
        var run = Assert.IsType<BuildRun>(contexts[0]);
        Assert.Same(Project, run.Project);
        Assert.Equal(GamePlatform.PS2, run.Platform);
        Assert.Equal(files, run.FilesFolder);
        Assert.Null(run.Chunk);
        Assert.Same(run, contexts[4]);
        Assert.Same(run, contexts[5]);
        var levels = contexts.Skip(1).Take(2).Cast<ChunkBuild>().ToList();
        Assert.All(levels, level => Assert.False(level.IsDefault));
        Assert.All(levels, level => Assert.NotNull(level.Scenery));
        Assert.All(levels, level => Assert.Equal(GamePlatform.PS2, level.Platform));
        var defaultChunk = Assert.IsType<ChunkBuild>(contexts[3]);
        Assert.Same(chunks["default"], defaultChunk.Chunk);
        Assert.True(defaultChunk.IsDefault);
        Assert.Null(defaultChunk.Scenery);
        var image = Assert.IsType<ImageRun>(contexts[6]);
        Assert.Equal(Project.GetPs2StagingPath(), image.StagingFolder);
        Assert.Equal([Project.GetPs2StagingPath()], images);

        // The notes went into their slots, the scenery's placeholder in its place
        var beach = Read<PS2AnyTwinsanitySM2>(Path.Combine(files, "Levels", "earth", "beach.sm2"));
        var crater = Read<PS2AnyTwinsanitySM2>(Path.Combine(files, "Levels", "earth", "crater.sm2"));
        Assert.Equal("Under the palm"u8.ToArray(), BytesOf(beach.GetItem<ITwinItem>(Constants.SCENERY_UNUSED_3_ITEM)));
        Assert.Empty(BytesOf(crater.GetItem<ITwinItem>(Constants.SCENERY_UNUSED_3_ITEM)));
        Assert.Equal(IdsOf(crater), IdsOf(beach));
        // The default chunk's particles here are a level's, which the default chunk's reader doesn't take
        var @default = Read<BaseTwinSection>(Path.Combine(files, "Startup", "Default.rm2"));
        Assert.Equal("Default's note"u8.ToArray(), BytesOf(@default.GetItem<ITwinItem>(0x7F)));
        // What the step wrote into the image's tree is a file of its own, the disc's stays the game's
        Assert.Equal("note"u8.ToArray(), File.ReadAllBytes(Path.Combine(Project.GetPs2StagingPath(), "SYSTEM.CNF")));
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(disc, "SYSTEM.CNF")));
    }

    [Fact]
    public void AnXboxBuildCallsTheHooksToo()
    {
        MakeProject(GamePlatform.Xbox, "Default's note", ("beach", "Under the palm"));
        var disc = MakeDisc(GamePlatform.Xbox);

        var files = Project.BuildFiles(GamePlatform.Xbox, CancellationToken.None);
        Project.WriteXboxImage(disc, files, Project.GetXboxGamePath(), Path.Combine(Project.ProjectPath, "build", "image", "Test (Xbox).iso"));

        Assert.Equal(["Starting Xbox", "ChunkResolved beach", "ChunkResolved default", "FilesWritten", "Finished True", "ImageStaging Xbox"], Calls);
        Assert.All(Contexts.OfType<ChunkBuild>(), chunk => Assert.Equal(GamePlatform.Xbox, chunk.Platform));
        Assert.Equal(Project.GetXboxGamePath(), Assert.IsType<ImageRun>(Contexts.Last()).StagingFolder);
        Assert.Contains("Under the palm", File.ReadAllText(Path.Combine(files, "Levels", "earth", "beach.smx")));
        Assert.Contains("Default's note", File.ReadAllText(Path.Combine(files, "Startup", "Default.rmx")));
    }

    // Play builds its chunks one at a time, each a run of its own
    [Fact]
    public void PlaysBuildOfAChunkIsARunOfItsOwn()
    {
        var chunks = MakeProject(GamePlatform.PS2, null, ("beach", "Under the palm"));

        Project.PackChunk(chunks["beach"].URI);

        Assert.Equal(["Starting PS2", "ChunkResolved beach", "Finished True"], Calls);
        Assert.Same(chunks["beach"], Assert.IsType<BuildRun>(Contexts.First()).Chunk);
    }

    // The plugin is loaded, but no asset of the project is of its types
    [Fact]
    public void APluginTheProjectDoesntNeedRunsNoStep()
    {
        MakeProject(GamePlatform.PS2, null, ("beach", null));

        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        Assert.Empty(Calls);
        Assert.DoesNotContain(BuildSteps.For(Project), step => step.Id == "tests.core/notes");
        Assert.DoesNotContain(TestPlugins.CoreId, ToolFingerprint());
        Assert.Empty(PluginNeeds.Of(Project.AssetManager));
    }

    private string ToolFingerprint()
    {
        return (string)JObject.Parse(File.ReadAllText(Path.Combine(Project.ProjectPath, "build", "cache", "manifest.ttcache")))["ToolFingerprint"]!;
    }

    // A note's chunk is the same as without it but for the slot the note went into
    [Fact]
    public void ANoteChangesOnlyItsSlot()
    {
        var chunks = MakeProject(GamePlatform.PS2, null, ("beach", null));
        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var without = File.ReadAllBytes(Path.Combine(files, "Startup", "Default.rm2"));

        chunks["default"].ChunkResources.Add(AddNote(Project.GlobalPackagePS2, "Default note", "Wumpa").URI);
        Project.Serialize();
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        var with = Read<BaseTwinSection>(Path.Combine(files, "Startup", "Default.rm2"));
        Assert.Equal("Wumpa"u8.ToArray(), BytesOf(with.GetItem<ITwinItem>(0x7F)));
        with.RemoveItem<ITwinItem>(0x7F);
        Assert.Equal(without, BytesOf(with));
    }

    [Fact]
    public void AFailingStepFailsTheBuildNamingItsPlugin()
    {
        MakeProject(GamePlatform.PS2, "Default's note", ("beach", "Under the palm"));

        SetStatic("FailIn", "Starting");
        var starting = Assert.Throws<BuildException>(() => Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        Assert.Equal("Notes of Test plugin", starting.What);
        Assert.Equal("Starting PS2 failed on purpose", starting.InnerException!.Message);
        Assert.Equal(["Starting PS2", "Finished False"], Calls);
        Assert.False(File.Exists(Path.Combine(FilesOf(GamePlatform.PS2), "Startup", "Default.rm2")));

        Reset();
        SetStatic("FailIn", "ChunkResolved beach");
        var chunk = Assert.Throws<AggregateException>(() => Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        Assert.Equal("Notes of Test plugin for beach", Assert.IsType<BuildException>(Assert.Single(chunk.InnerExceptions)).What);
        Assert.Equal("Finished False", Calls.Last());

        Reset();
        SetStatic("FailIn", "Finished");
        Assert.Equal("Notes of Test plugin", Assert.Throws<BuildException>(() => Project.BuildFiles(GamePlatform.PS2, CancellationToken.None)).What);

        // After a build that failed, what fails the build is what it throws
        Reset();
        SetStatic("FailIn", string.Empty);
        Assert.Equal("Starting PS2 failed on purpose", Assert.Throws<BuildException>(() => Project.BuildFiles(GamePlatform.PS2, CancellationToken.None)).InnerException!.Message);
        Assert.Equal(["Starting PS2", "Finished False"], Calls);

        Reset();
        SetStatic("FailIn", "ImageStaging");
        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var made = false;
        Project.MakePs2Image = (_, _) => made = true;
        var image = Assert.Throws<BuildException>(() => Project.WritePs2Image(MakeDisc(GamePlatform.PS2), files, Project.GetPs2StagingPath(),
            Path.Combine(Project.ProjectPath, "build", "image", "Test.iso")));
        Assert.Equal("Notes of Test plugin for the image", image.What);
        Assert.False(made);
    }

    // The tool's fingerprint has the plugins the project needs, their versions and their core parts' builds: another one starts the cache over
    [Fact]
    public void ANeededPluginsVersionAndBuildAreTheCaches()
    {
        MakeProject(GamePlatform.PS2, "Default's note");
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var mvid = _plugin.Core.CoreAssembly!.ManifestModule.ModuleVersionId;
        var plugin = $"{TestPlugins.CoreId}@1.0.0@{mvid:N}";
        Assert.EndsWith($"+{plugin}", ToolFingerprint());
        Assert.Equal(plugin, PluginNeeds.Fingerprint(PluginNeeds.Of(Project.AssetManager)));
        Assert.False(BuildCache.Load(Project.ProjectPath, Project.AssetManager).IsReset);

        var manifest = Path.Combine(Project.ProjectPath, "build", "cache", "manifest.ttcache");
        var built = File.ReadAllText(manifest);
        File.WriteAllText(manifest, built.Replace($"@1.0.0@", "@0.9.0@"));
        Assert.True(BuildCache.Load(Project.ProjectPath, Project.AssetManager).IsReset);
        File.WriteAllText(manifest, built.Replace($"{mvid:N}", $"{Guid.NewGuid():N}"));
        Assert.True(BuildCache.Load(Project.ProjectPath, Project.AssetManager).IsReset);
    }

    // A chunk keeps what the steps said of it, and is built again when one of them says something else
    [Fact]
    public void AStepsFingerprintOfAChunkRebuildsThatChunkAlone()
    {
        MakeProject(GamePlatform.PS2, "Default's note", ("beach", "Under the palm"), ("crater", "In the crater"));
        ChunkFingerprints["beach"] = "1";
        ChunkFingerprints["crater"] = "1";
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        CallsInOrder("beach", "crater");

        Calls.Clear();
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.DoesNotContain(Calls, call => call.StartsWith("ChunkResolved"));

        ChunkFingerprints["beach"] = "2";
        Calls.Clear();
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(["ChunkResolved beach"], Calls.Where(call => call.StartsWith("ChunkResolved")));

        // A step saying nothing of a chunk it said something of builds it again too
        ChunkFingerprints.TryRemove("crater", out _);
        Calls.Clear();
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(["ChunkResolved crater"], Calls.Where(call => call.StartsWith("ChunkResolved")));

        // And the other way round: the chunk keeps that the step said nothing of it
        Calls.Clear();
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.DoesNotContain(Calls, call => call.StartsWith("ChunkResolved"));

        ChunkFingerprints["crater"] = "1";
        Calls.Clear();
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(["ChunkResolved crater"], Calls.Where(call => call.StartsWith("ChunkResolved")));
    }

    // Many chunks resolving at once each get their own note and their own call
    [Fact]
    public void ChunksResolveInParallelEachWithItsOwn()
    {
        var levels = Enumerable.Range(0, 12).Select(i => ($"level{i}", (string?)$"Note {i}")).ToArray();
        MakeProject(GamePlatform.PS2, null, levels);

        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        CallsInOrder(levels.Select(level => level.Item1).ToArray());
        foreach (var (name, note) in levels)
        {
            var scenery = Read<PS2AnyTwinsanitySM2>(Path.Combine(files, "Levels", "earth", $"{name}.sm2"));
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes(note!), BytesOf(scenery.GetItem<ITwinItem>(Constants.SCENERY_UNUSED_3_ITEM)));
        }
    }

    // TT Lab's steps run in every build, before a plugin's of their order
    [Fact]
    public void StepsRunInTheirOrderTtLabsInEveryBuild()
    {
        MakeProject(GamePlatform.PS2, null);
        string[] ids = ["tests/z", "tests/a", "tests/late"];
        BuildSteps.Register(new OrderedStep("tests/z", 0));
        BuildSteps.Register(new OrderedStep("tests/a", 0));
        BuildSteps.Register(new OrderedStep("tests/late", 1));
        try
        {
            Assert.Equal(["tests/a", "tests/z", "tests/late"], BuildSteps.For(Project).Select(step => step.Id));
            Assert.Empty(BuildSteps.PluginsOf(Project));

            AddNote(Project.GlobalPackagePS2, "Note", "Wumpa");
            Assert.Equal(["tests/a", "tests/z", "tests.core/notes", "tests/late"], BuildSteps.For(Project).Select(step => step.Id));
            Assert.Null(ExtensionLedger.OwnerOfKey(nameof(BuildSteps), "tests/a"));
            Assert.Same(_plugin.Core.Info, ExtensionLedger.OwnerOfKey(nameof(BuildSteps), "tests.core/notes"));
            Assert.Same(_plugin.Core.Info, Assert.Single(BuildSteps.PluginsOf(Project)));
        }
        finally
        {
            foreach (var id in ids)
            {
                BuildSteps.Remove(id);
            }
        }
    }

    private sealed class OrderedStep(string id, int order) : BuildStep
    {
        public override string Id => id;

        public override string Name => id;

        public override int Order => order;
    }
}
