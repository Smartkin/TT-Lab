using System.Text;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Code.Resolvers;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Factory;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Tests.Assets;

// Scripts queue a cutscene by its name (QueueObjectVideo(BEACH_INTRO), the `cutscene` reference): what the script's scope has of the name, of its
// version, compiling to the word of its number and music; the word decompiles back to its name, TT Lab's and the retail game's alike, and a chunk
// whose scripts queue one is built again once the word changes
[Collection(ProjectCollection.Name)]
public sealed class CutsceneReferenceTests : IDisposable
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private Cutscene AddCutscene(string name, Package? package = null, int? kept = null, int? track = null)
    {
        var cutscene = _project.Add(new Cutscene { KeptNumber = kept }, name, 0, package ?? Project.Ps2Package);
        cutscene.SetData(new CutsceneData(cutscene) { Music = new CutsceneMusic { HasTrack = track != null, Track = track ?? 0 } });
        return cutscene;
    }

    private GameObject AddObject(string name, uint id, Package? package = null) => _project.Add(new GameObject(), name, id, package ?? Project.Ps2Package);

    private static AgentLabCompiler.CompilerResult CompilePack(IAsset requester, string pack)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(pack));
        return new PS2ItemFactory().GenerateBehaviourCommandPack(stream, requester);
    }

    private static uint WordOf(Cutscene cutscene) => (uint)((IAsset)cutscene).GetData<CutsceneData>().WordOf(CutsceneNumbers.NumberOf(cutscene)!.Value);

    [Fact]
    public void ANameCompilesToTheCutscenesWord()
    {
        AddCutscene("A_FIRST");
        var intro = AddCutscene("BEACH_INTRO", track: 12);
        var queuer = AddObject("QUEUER", 0x10);

        var pack = CompilePack(queuer, "QueueObjectVideo(BEACH_INTRO);\nQueueObjectVideo(\"res://PS2/Cutscene/BEACH_INTRO\");\n");

        Assert.False(pack.CompilerStatus.IsError, pack.CompilerStatus.Message);
        var word = new TwinCutsceneWord { Number = 1, Track = 12 }.Pack();
        Assert.Equal([(uint)word, (uint)word], pack.Get<ITwinBehaviourCommandPack>().Commands.Select(command => command.Arguments[0]));
        Assert.Equal([intro], ScriptReferences.TargetsIn(Pack(queuer, "QueueObjectVideo(BEACH_INTRO);")).Select(target => target.Asset));
        Assert.Contains("NOTHING isn't a cutscene of PS2 or the packages it depends on",
            AgentLabCompiler.CheckCommands("QueueObjectVideo(NOTHING);", Definitions, new LabReferenceResolver(queuer)).Message);
        // A number is the retail game's: a warning when no cutscene has it
        var numbered = new LabReferenceResolver(queuer);
        Assert.Null(numbered.CheckNumber(AgentLabReferenceKind.Cutscene, 1));
        Assert.Equal("No cutscene of the PS2 version has the number 5", numbered.CheckNumber(AgentLabReferenceKind.Cutscene, 5));
        Assert.Null(numbered.CheckNumber(AgentLabReferenceKind.Cutscene, new TwinCutsceneWord { Number = 0 }.Pack()));
    }

    private GameObject Pack(GameObject gameObject, string pack)
    {
        gameObject.SetData(new AssetData.Code.GameObjectData(gameObject) { BehaviourPack = pack });
        return gameObject;
    }

    // Working the word out reads the cutscene's music without leaving its data loaded: loaded data no editor shows counts as changed, every
    // build would bake it again
    [Fact]
    public void TheWordIsReadWithoutKeepingTheDataLoaded()
    {
        var intro = AddCutscene("BEACH_INTRO", track: 3);
        intro.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        Assert.False(intro.IsLoaded);

        var lookup = ScriptReferences.Lookup(AddObject("QUEUER", 0x10), AgentLabReferenceKind.Cutscene, "BEACH_INTRO", true);

        Assert.Equal(new TwinCutsceneWord { Number = 0, Track = 3 }.Pack(), lookup.Target!.Value);
        Assert.Equal(lookup.Target.Value.ToString(), ScriptReferences.CurrentWordOf(intro.URI));
        Assert.False(intro.IsLoaded);
    }

    // A cutscene no build writes isn't queued, the game would ask for a file it hasn't got: one of a package that's off, or that the project's
    // package doesn't depend on
    [Fact]
    public void ACutsceneNoBuildWritesIsntQueued()
    {
        var off = AddPackage("Off");
        Project.BasePackage.AddDependency(off.URI);
        off.Enabled = false;
        var apart = AddPackage("Apart");
        AddCutscene("SHELVED", off);
        AddCutscene("LONELY", apart);

        Assert.Equal("SHELVED is of Off, which is off: no build writes it",
            ScriptReferences.Lookup(AddObject("OFF_QUEUER", 0x10, off), AgentLabReferenceKind.Cutscene, "SHELVED", true).Error);
        Assert.Equal("LONELY is of Apart, which the project's package doesn't depend on: no build writes it",
            ScriptReferences.Lookup(AddObject("APART_QUEUER", 0x11, apart), AgentLabReferenceKind.Cutscene, "LONELY", true).Error);
        off.Enabled = true;
        Assert.NotNull(ScriptReferences.Lookup(AddObject("ON_QUEUER", 0x12, off), AgentLabReferenceKind.Cutscene, "SHELVED", true).Target);
    }

    private Package AddPackage(string name)
    {
        var package = new Package(name);
        package.AddDependency(Project.Ps2Package.URI);
        package.RegenerateUri();
        _project.AssetManager.AddAsset(package);
        return package;
    }

    [Fact]
    public void TheOtherVersionsCutscenesArentQueued()
    {
        var xbox = AddCutscene("XBOX_INTRO", Project.XboxPackage);
        var queuer = AddObject("QUEUER", 0x10);

        Assert.Contains("XBOX_INTRO isn't a cutscene of PS2", ScriptReferences.Lookup(queuer, AgentLabReferenceKind.Cutscene, "XBOX_INTRO", true).Error);
        Assert.Contains("is a cutscene of the Xbox version, this script is the PS2 version's", ScriptReferences.Lookup(queuer, AgentLabReferenceKind.Cutscene, xbox.URI, false).Error);
        Assert.NotNull(AssetVersions.WhyNotUsableBy(Project.Ps2Package.URI, xbox));
    }

    [Fact]
    public void TheWordDecompilesToTheCutscenesName()
    {
        var first = AddCutscene("FIRST");
        var kept = AddCutscene("KEPT", kept: 3);
        var queuer = AddObject("QUEUER", 0x10);
        var pack = new PS2BehaviourCommandPack();
        foreach (var word in new[] { WordOf(first), WordOf(kept), 3u, 7u })
        {
            pack.Commands.Add(new PS2BehaviourCommand { CommandIndex = 180, Arguments = [word, 0] });
        }

        var script = ScriptDecompiler.Decompile(queuer, pack);

        Assert.Equal(["QueueObjectVideo(FIRST);", "QueueObjectVideo(KEPT);", "QueueObjectVideo(KEPT);", "QueueObjectVideo(7);"],
            script.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()));
        // Compiled back a name is TT Lab's word, whatever the word was
        var compiled = CompilePack(queuer, script);
        Assert.Equal([WordOf(first), WordOf(kept), WordOf(kept), 7u], compiled.Get<ITwinBehaviourCommandPack>().Commands.Select(command => command.Arguments[0]));
    }

    [Fact]
    public void HoversAndCompletionTellTheCutscene()
    {
        var intro = AddCutscene("BEACH_INTRO");
        AddCutscene("Spaced name");
        var queuer = AddObject("QUEUER", 0x10);
        const string pack = "QueueObjectVideo(BEACH_INTRO);";

        var hover = ScriptReferences.Describe(queuer, AgentLabCompletion.GetReference(pack, pack.IndexOf("BEACH", StringComparison.Ordinal) + 1, Definitions)!);

        Assert.StartsWith("cutscene BEACH_INTRO of PS2, number 0, the PS2 version's", hover);
        Assert.Contains(intro.URI, hover);
        Assert.Same(intro, ScriptReferences.Find(queuer, AgentLabCompletion.GetReference(pack, 18, Definitions)!)!.Asset);
        var items = ScriptReferences.GetCompletionItems(queuer, AgentLabReferenceKind.Cutscene);
        Assert.Equal([("BEACH_INTRO", "BEACH_INTRO"), ("Spaced name", "\"Spaced name\"")], items.Select(item => (item.Text, item.InsertText)));
        Assert.All(items, item => Assert.Equal(AgentLabCompletionKind.Cutscene, item.Kind));
        Assert.Equal(LinkExtractors.ScriptCutscene, LinkExtractors.KindOf(AgentLabReferenceKind.Cutscene));
        Assert.Equal(AgentLabReferenceKind.Cutscene, LinkExtractors.ReferenceKindOf(LinkExtractors.ScriptCutscene));
    }

    // A chunk is kept while the cutscenes its scripts queue have the words it was built with: another number or other music builds it again
    [Fact]
    public void AChunkIsKeptWhileTheCutscenesItsScriptsQueueHaveTheirWords()
    {
        var intro = AddCutscene("BEACH_INTRO");
        var graph = _project.Add(new BehaviourGraph(), "COM_PLAY", 0x21, Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph)
        {
            Graph = "behaviour COM_PLAY {\n   state S() {\n      if CutsceneFinished() > 0.5 {\n         QueueObjectVideo(BEACH_INTRO);\n         execute S;\n      }\n   }\n}\n"
        });
        var factory = new PS2ItemFactory { GlobalPackage = Project.GlobalPackagePS2 }.ForChunk();
        using (new AssetDataScope())
        {
            ((IAsset)graph).GetData<BehaviourGraphData>().GetReferences(factory);
        }

        var key = $"{ScriptReferences.CutsceneKeyPrefix}{intro.URI}";
        Assert.Equal(new Dictionary<string, string> { [key] = WordOf(intro).ToString() }, factory.Resolution.ReferenceValues());

        const string chunk = "chunk:beach";
        var output = Path.Combine(Project.ProjectPath, "build", "beach.rm2");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, "built");
        var cache = BuildCache.Load(Project.ProjectPath, _project.AssetManager);
        ScriptReferences.TrackValues(cache);
        cache.Record(chunk, [], [output], values: factory.Resolution.ReferenceValues());
        Assert.True(cache.IsUpToDate(chunk, [output]));

        var data = ((IAsset)intro).GetData<CutsceneData>();
        data.Frames = 400;
        Assert.True(cache.IsUpToDate(chunk, [output]));
        data.Music.HasTrack = true;
        Assert.False(cache.IsUpToDate(chunk, [output]));
        data.Music.HasTrack = false;
        Assert.True(cache.IsUpToDate(chunk, [output]));
        // A cutscene before it by its URI takes its number
        var earlier = AddCutscene("AN_EARLIER_ONE");
        Assert.False(cache.IsUpToDate(chunk, [output]));
        _project.AssetManager.RemoveAsset(earlier);
        Assert.True(cache.IsUpToDate(chunk, [output]));
        _project.AssetManager.RemoveAsset(intro);
        Assert.False(cache.IsUpToDate(chunk, [output]));
    }
}
