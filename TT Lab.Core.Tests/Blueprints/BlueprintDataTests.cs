using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Overrides;
using TT_Lab.Blueprints;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Blueprints;

// A behaviour graph's blueprint layout is its data's .blab sidecar: unpacking writes every graph's laid out, a new graph gets the template's,
// a graph without one has none until its layout is edited, the file leaves out the states the script no longer has, a game's graph's
// layout edited is its override's Sidecars alone (its ID and fingerprint the game's), and a copy has the layout the layers make
[Collection(ProjectCollection.Name)]
public sealed class BlueprintDataTests : IDisposable
{
    private const string Walk = """
                                behaviour COM_WALK {
                                   state Idle() {
                                      if IsCollidable() > 0.5 {
                                         DestroyMe({mode = 1});
                                         execute Walk;
                                      }
                                   }


                                   state Walk() {
                                      if IsCollidable() < 0.5 {
                                         execute Idle;
                                      }
                                      if IsCollidable() > 0.25 {
                                         execute Fall;
                                      }
                                   }


                                   state Fall() {
                                   }
                                }
                                """;

    private const string Wait = """
                                behaviour COM_WAIT {
                                   state Waiting() {
                                      if IsCollidable() > 0.5 {
                                         execute Waiting;
                                      }
                                   }
                                }
                                """;

    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = AssetRelocation.Ask;
    private readonly Func<AssetRelocation.NameRequest, Task<AssetRelocation.NameAnswer?>> _askName = AssetRelocation.AskName;
    private readonly List<IDisposable> _disposables = [];
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
    private TestProject _project = new();

    public void Dispose()
    {
        AssetRelocation.Ask = _ask;
        AssetRelocation.AskName = _askName;
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }

        LinkIndex.Current?.Stop();
        _project.Dispose();
    }

    private void ReadOnly()
    {
        LinkIndex.Current?.Stop();
        _project.Dispose();
        _project = new TestProject(legacy: false);
        _project.Manager.WorkableProject = true;
    }

    private string OverridePath(IAsset asset) => OverrideStore.PathOf(_project.Project.Overrides.Layers.Single(layer => layer.IsWritable), asset.URI);

    private static BehaviourGraphData Data(IAsset graph) => graph.GetData<BehaviourGraphData>();

    private static string BlabOf(IAsset graph) => Path.ChangeExtension(graph.FullDataPath, BlueprintLayoutFile.Extension);

    private BehaviourGraph AddGraph(string name, UInt32 id, string script, BlueprintLayout? layout, Package? package = null)
    {
        var graph = _project.Add(new BehaviourGraph(), name, id, package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script, Blueprint = layout });
        return graph;
    }

    private static List<string> StatesOf(string script) => AgentLabScript.Parse(script).Behaviour!.States.Select(state => state.Name).ToList();

    // The keys' text of every node of the script but its states, in order
    internal static List<string> NodeKeysOf(string script) => BlueprintGraph.Of(AgentLabScript.Parse(script, "ActionDefinitionsPs2.lab")).Nodes
        .Where(node => node.Kind != BlueprintNodeKind.State).Select(node => node.Key.ToString()).Order(StringComparer.Ordinal).ToList();

    // A graph of the game as the PS2 version's chunks have it, compiled from its script
    private static ITwinBehaviourGraph Compiled(string name, UInt32 id, string script)
    {
        var graphs = new DefaultGraphResolver();
        graphs.AddNewGraphRef(name, (short)id);
        var options = new AgentLabCompiler.CompilerOptions
        {
            Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), State = new PS2StateDesc(), StateBody = new PS2StateBodyDesc(), Graph = new PS2GraphDesc(),
            ActionDefinitionsFile = "ActionDefinitionsPs2.lab", Resolver = new DefaultCompilerResolver(graphs)
        };
        var result = AgentLabCompiler.Compile(script, options);
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var graph = result.Get<ITwinBehaviourGraph>();
        graph.SetID(id);
        return graph;
    }

    // A level chunk of the PS2 version with the graphs, the collision and particles every chunk has, and nothing else
    private static ITwinSection ChunkOf(params ITwinBehaviourGraph[] graphs)
    {
        var chunk = new PS2ItemFactory().GenerateRM();
        var behaviours = chunk.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>(Constants.CODE_BEHAVIOURS_SECTION);
        foreach (var graph in graphs)
        {
            behaviours.AddItem(graph);
        }

        var collision = new PS2AnyCollisionData { Version = PS2AnyCollisionData.GameVersion };
        collision.SetID(Constants.LEVEL_COLLISION_ITEM);
        chunk.AddItem(collision);
        var particles = new PS2AnyParticleData();
        particles.SetID(Constants.LEVEL_PARTICLES_ITEM);
        chunk.AddItem(particles);
        return chunk;
    }

    private RetailUnpacked Unpack(string destination)
    {
        var disc = new FakeDisc(GamePlatform.PS2)
            .AddText("Startup\\LevelSelect.txt", "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n")
            .Add("Levels\\Earth\\Hub\\Beach.rm2", ChunkOf(Compiled("COM_WALK", 0x11, Walk), Compiled("COM_WAIT", 0x13, Wait)));
        _disposables.Add(disc);
        return _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = destination, Versions = [GamePlatform.PS2], DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = disc.Folder }
        });
    }

    // Every graph's .blab is next to its .lab, its states the script's laid out from nothing, the same bytes unpacked again; the game's
    // manifest lists them like its other files
    [Fact]
    public void UnpackingWritesEveryGraphsLayout()
    {
        var first = Path.Combine(_elsewhere, "First");
        var second = Path.Combine(_elsewhere, "Second");

        Unpack(first);
        Unpack(second);

        var scripts = Directory.GetFiles(Path.Combine(first, "assets"), "*.lab", SearchOption.AllDirectories);
        Assert.Equal(2, scripts.Length);
        foreach (var script in scripts)
        {
            var text = File.ReadAllText(script);
            var blab = Path.ChangeExtension(script, BlueprintLayoutFile.Extension);
            var layout = BlueprintLayoutFile.Read(blab);
            Assert.Equal(StatesOf(text).Order(StringComparer.Ordinal), layout.States.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(BlueprintLayoutFile.ToText(BehaviourGraphData.LayoutOf(text)), File.ReadAllText(blab));
            Assert.Equal(File.ReadAllBytes(blab), File.ReadAllBytes(Path.Combine(second, Path.GetRelativePath(first, blab))));
            var package = Path.GetRelativePath(Path.Combine(first, "assets"), script).Split(Path.DirectorySeparatorChar)[0];
            var listed = RetailManifest.Read(Path.Combine(first, "assets", package, RetailManifest.FileName))!;
            Assert.Contains(Path.GetRelativePath(Path.Combine(first, "assets", package), blab).Replace(Path.DirectorySeparatorChar, '/'), listed.Keys);
        }

        // The walk's nodes, the behaviour's at (0, 0), its states right of it, the start leftmost
        var walk = BlueprintLayoutFile.Read(Assert.Single(Directory.GetFiles(Path.Combine(first, "assets"), "COM_WALK.blab", SearchOption.AllDirectories)));
        Assert.Equal(new BlueprintPoint(0, 0), walk.PositionOf(BlueprintNodeKey.Behaviour));
        Assert.All(walk.States.Values, position => Assert.True(position.X > 0));
        Assert.Equal(walk.States.Values.Min(position => position.X), walk.PositionOf("State_0")!.Value.X);
        Assert.Contains("command:State_0/0/0", walk.Nodes.Keys);
    }

    // Made of the template, a graph has the template's states laid out, which its first save writes
    [Fact]
    public void ANewGraphGetsTheTemplatesLayout()
    {
        var graph = _project.Add(new BehaviourGraph(), "COM_NEW", 0x21, _project.Project.Ps2Package);

        Assert.Equal(AssetCreationStatus.Success, AssetDataFactory.CreateBehaviourData(graph));

        var layout = Data(graph).Blueprint!;
        Assert.Same(BehaviourGraphData.TemplateBlueprint, layout);
        Assert.Equal(["NextState", "StartingState"], layout.States.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new BlueprintPoint(0, 0), layout.PositionOf(BlueprintNodeKey.Behaviour));
        Assert.True(layout.PositionOf("StartingState")!.Value.X < layout.PositionOf("NextState")!.Value.X);
        Assert.Equal(BlueprintDataTests.NodeKeysOf(BehaviourGraphData.Template), layout.Nodes.Keys.Order(StringComparer.Ordinal));
        graph.Serialize(SerializationFlags.SaveData);
        Assert.Equal(BlueprintLayoutFile.ToText(layout), File.ReadAllText(BlabOf(graph)));
    }

    // A graph without a .blab has no layout, the blueprint places its states, and nothing is written until the layout is edited. Read back
    // into the same data, a layout deleted meanwhile is gone
    [Fact]
    public void AGraphWithoutALayoutWritesNone()
    {
        var graph = AddGraph("COM_WAIT", 0x13, Wait, null, _project.Project.Ps2Package);
        graph.Serialize(SerializationFlags.SaveData);
        Assert.False(File.Exists(BlabOf(graph)));

        Assert.Null(Data(graph).Blueprint);
        graph.Save();
        Assert.False(File.Exists(BlabOf(graph)));

        Data(graph).Blueprint = BlueprintLayout.Empty.WithState("Waiting", new BlueprintPoint(10, 20));
        graph.Save();
        Assert.True(File.Exists(BlabOf(graph)));

        File.Delete(BlabOf(graph));
        Data(graph).Load(Path.GetRelativePath(_project.Project.ProjectPath, graph.FullDataPath));
        Assert.Null(Data(graph).Blueprint);
    }

    // The file leaves out the places of states the script hasn't got while it parses, the value in memory keeps them; a script that doesn't
    // parse keeps them all
    [Fact]
    public void TheFileLeavesOutStatesTheScriptHasntGot()
    {
        var layout = BehaviourGraphData.LayoutOf(Walk).WithState("Gone", new BlueprintPoint(900, 900));
        var graph = AddGraph("COM_WALK", 0x11, Walk, layout, _project.Project.Ps2Package);

        graph.Save();

        Assert.Equal(["Fall", "Idle", "Walk"], BlueprintLayoutFile.Read(BlabOf(graph)).States.Keys.Order(StringComparer.Ordinal));
        Assert.Same(layout, Data(graph).Blueprint);

        Data(graph).Graph = "behaviour COM_WALK { state Idle( {";
        graph.Save();
        Assert.Contains("Gone", BlueprintLayoutFile.Read(BlabOf(graph)).States.Keys);
    }

    // Moving a node of a game's graph writes only the override's Sidecars: the script is the game's, so is the graph's ID and its data's
    // fingerprint, and the game's files stay as they were. Opened again, the graph has the layout moved
    [Fact]
    public void ALayoutOnlyEditOfAGamesGraphIsItsOverridesSidecars()
    {
        ReadOnly();
        var graph = AddGraph("COM_WALK", 0x11, Walk, BehaviourGraphData.LayoutOf(Walk));
        _project.WriteRetail();
        var retailBlab = File.ReadAllText(BlabOf(graph));
        var retailScript = File.ReadAllText(graph.FullDataPath);
        var fingerprint = Data(graph).GetFingerprint();
        var id = graph.ExportTwinID;
        var moved = Data(graph).Blueprint!.WithState("Fall", new BlueprintPoint(1200, 600));

        Data(graph).Blueprint = moved;
        graph.Save();

        var written = OverrideFile.Read(OverridePath(graph));
        Assert.True(written.Delta.IsEmpty);
        Assert.Null(written.Data);
        var (extension, delta) = Assert.Single(written.Sidecars);
        Assert.Equal(BlueprintLayoutFile.Extension, extension);
        Assert.NotEmpty(delta.Set);
        Assert.All(delta.Set.Keys, key => Assert.StartsWith("States.Fall.", key));
        Assert.Empty(delta.Unset);
        Assert.Empty(delta.Lists);
        Assert.Equal(retailBlab, File.ReadAllText(BlabOf(graph)));
        Assert.Equal(retailScript, File.ReadAllText(graph.FullDataPath));
        Assert.Equal(fingerprint, Data(graph).GetFingerprint());
        Assert.Equal(id, graph.ExportTwinID);
        Assert.Equal(OverrideKinds.Layout, OverrideMarks.Of(graph));

        var opened = _project.Reopen().AssetManager.GetAsset(graph.URI);
        Assert.Equal(moved, Data(opened).Blueprint);
        Assert.Equal(retailScript, Data(opened).Graph);
    }

    // A copy of the game's package has its graph's layout as the project's override makes it, in a .blab of its own
    [Fact]
    public async Task ACopyOfAGamesGraphHasItsEffectiveLayout()
    {
        ReadOnly();
        var graph = AddGraph("COM_WALK", 0x11, Walk, BehaviourGraphData.LayoutOf(Walk), _project.Project.Ps2Package);
        _project.WriteRetail();
        _project.BuildProjectTree();
        var moved = Data(graph).Blueprint!.WithState("Idle", new BlueprintPoint(-400, 80));
        Data(graph).Blueprint = moved;
        graph.Save();
        AssetRelocation.Ask = (_, _, answers) => Task.FromResult<int?>(answers.Count == 0 ? null : answers.Count - 1);
        AssetRelocation.AskName = request => Task.FromResult<AssetRelocation.NameAnswer?>(new AssetRelocation.NameAnswer(request.Suggested, true));

        var copyFolder = Assert.IsType<Folder>(await AssetRelocation.DuplicateAsync(_project.Project.Ps2Package.GetPackageFolder()));

        var copy = Assert.Single(_project.AssetManager.GetAllAssetsOf<BehaviourGraph>(), asset => asset.Package == copyFolder.Package);
        Assert.Equal(BlueprintLayoutFile.ToText(moved), File.ReadAllText(BlabOf(copy)));
        Assert.Equal(moved, Data(copy).Blueprint);
    }

    // The layout is a hidden value of the graph's data, out of the data's JSON: copied values carry it whole
    [Fact]
    public void TheLayoutIsntInTheDatasJson()
    {
        var graph = AddGraph("COM_WALK", 0x11, Walk, BehaviourGraphData.LayoutOf(Walk), _project.Project.Ps2Package);

        Assert.DoesNotContain("States", Newtonsoft.Json.JsonConvert.SerializeObject(Data(graph)));
        Assert.Equal("Blueprint layout (3 states)", Data(graph).Blueprint!.ToString());
        var whole = Newtonsoft.Json.JsonConvert.SerializeObject(Data(graph).Blueprint);
        Assert.Equal(Data(graph).Blueprint, Newtonsoft.Json.JsonConvert.DeserializeObject<BlueprintLayout>(whole));
        Assert.Contains("\"States\"", JObject.Parse(whole).ToString());
    }
}
