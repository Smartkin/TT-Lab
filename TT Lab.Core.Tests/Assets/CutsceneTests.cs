using Newtonsoft.Json;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Factory;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Assets;

// The cutscene asset: its data as JSON, its keys' channels, its default for a new one, the word QueueObjectVideo gets of it and the numbers
// the cutscenes of a version get
[Collection(ProjectCollection.Name)]
public sealed class CutsceneTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private Cutscene AddCutscene(string name, Package? package = null, int? kept = null)
    {
        var cutscene = _project.Add(new Cutscene { KeptNumber = kept }, name, 0, package ?? Project.Ps2Package);
        cutscene.SetData(new CutsceneData(cutscene));
        return cutscene;
    }

    private Package AddPackage(string name, Package dependency)
    {
        var package = new Package(name);
        package.AddDependency(dependency.URI);
        package.RegenerateUri();
        _project.AssetManager.AddAsset(package);
        return package;
    }

    [Fact]
    public void ACutscenesIdIsItsUrisHash()
    {
        var cutscene = AddCutscene("BEACH_INTRO");

        Assert.Equal("res://PS2/Cutscene/BEACH_INTRO", cutscene.URI.ToString());
        Assert.Equal(SerializableAsset.HashOf(cutscene.URI.ToString()), cutscene.ID);
    }

    [Fact]
    public void TheDataComesBackFromItsJson()
    {
        var cutscene = AddCutscene("BEACH_INTRO");
        var data = new CutsceneData(cutscene)
        {
            Frames = 321,
            QueuingObject = new LabURI("res://PS2/GameObject/QUEUER"),
            PlaysOnce = true,
            Music = new CutsceneMusic { HasTrack = true, Track = 12, Loops = true, LevelMusic = CutsceneLevelMusic.Paused },
            Actors =
            [
                new CutsceneActor
                {
                    Name = "Crash", Ogi = new LabURI("res://PS2/OGI/Crash"), ModelSlot = 1,
                    X = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 1 }, new CutsceneKey { Frame = 10, Value = 2, Interpolation = CutsceneInterpolation.Constant }),
                    Clips = [new CutsceneClip { Animation = 0x4DF, Start = 5, Length = 60, TrimStart = 2, TrimEnd = 3, Kept = [1, 2, 3] }]
                }
            ],
            Camera = new CutsceneCamera { Shots = [new CutsceneShot { Name = "Wide", Start = 0, FieldOfView = CutsceneChannel.Of(50) }] },
            Kept = new CutsceneKeptFile { Parts = [[9, 8]], BakedHash = "AB" }
        };

        var json = JsonConvert.SerializeObject(data, Formatting.Indented);
        var read = new CutsceneData(cutscene);
        read.PopulateFrom(json);

        Assert.Equal(json, JsonConvert.SerializeObject(read, Formatting.Indented));
        Assert.Equal((321, true, 12, CutsceneLevelMusic.Paused), (read.Frames, read.PlaysOnce, read.Music.Track, read.Music.LevelMusic));
        Assert.Equal(CutsceneInterpolation.Constant, read.Actors[0].X.Keys[1].Interpolation);
        Assert.Equal(new byte[] { 1, 2, 3 }, read.Actors[0].Clips[0].Kept);
        Assert.Equal(new byte[] { 9, 8 }, read.Kept!.Parts[0]);
        // Without an unpacked file there's nothing of it in the JSON
        Assert.DoesNotContain("Kept", JsonConvert.SerializeObject(new CutsceneData(cutscene)));
    }

    // Deleting an actor's OGI takes the actor out, the queuing object and the preview's links are emptied
    [Fact]
    public void DeletingWhatACutsceneLinksFixesItsLinks()
    {
        var cutscene = AddCutscene("BEACH_INTRO");
        var crash = new LabURI("res://PS2/OGI/Crash");
        var data = new CutsceneData(cutscene)
        {
            QueuingObject = new LabURI("res://PS2/GameObject/QUEUER"),
            PreviewChunk = new LabURI("res://PS2/levels/earth/beach/beach"),
            Actors = [new CutsceneActor { Ogi = crash }, new CutsceneActor { Ogi = new LabURI("res://PS2/OGI/Aku") }]
        };
        var deleted = new HashSet<LabURI> { crash, data.QueuingObject, data.PreviewChunk };

        new DeletedReferenceFixer(deleted, new Dictionary<LabURI, LabURI>()).FixObject(data);

        Assert.Equal(["res://PS2/OGI/Aku"], data.Actors.Select(actor => actor.Ogi.ToString()));
        Assert.Equal((LabURI.Empty, LabURI.Empty), (data.QueuingObject, data.PreviewChunk));
    }

    [Fact]
    public void ChannelsHoldTheirEndsAndGoFromKeyToKey()
    {
        var channel = new CutsceneChannel(new CutsceneKey { Frame = 10, Value = 1, Interpolation = CutsceneInterpolation.Linear },
            new CutsceneKey { Frame = 20, Value = 3, Interpolation = CutsceneInterpolation.Constant }, new CutsceneKey { Frame = 30, Value = 5 });

        Assert.Equal(7, new CutsceneChannel().ValueAt(4, 7));
        Assert.Equal(1, channel.ValueAt(0, 7));
        Assert.Equal(2, channel.ValueAt(15, 7));
        Assert.Equal(3, channel.ValueAt(29, 7));
        Assert.Equal(5, channel.ValueAt(30, 7));
        Assert.Equal(5, channel.ValueAt(400, 7));
        // Visibility steps whatever the keys say
        Assert.Equal(1, channel.ValueAt(19, 7, steps: true));
        // A key of a frame another has: the last one written
        Assert.Equal(9, new CutsceneChannel(new CutsceneKey { Frame = 3, Value = 2 }, new CutsceneKey { Frame = 3, Value = 9 }).ValueAt(3, 0));
    }

    [Fact]
    public void SmoothKeysEaseThroughEveryKeyWithoutGoingPastOne()
    {
        var channel = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 0 }, new CutsceneKey { Frame = 10, Value = 10 }, new CutsceneKey { Frame = 20, Value = 10 },
            new CutsceneKey { Frame = 30, Value = 0 }, new CutsceneKey { Frame = 32, Value = 40 }, new CutsceneKey { Frame = 60, Value = 41 });

        var values = Enumerable.Range(0, 61).Select(frame => channel.ValueAt(frame, 0)).ToList();

        Assert.Equal([0f, 10f, 10f, 0f, 40f, 41f], new[] { 0, 10, 20, 30, 32, 60 }.Select(frame => values[frame]));
        // Flat at the ends, so it eases out of the first key
        Assert.True(values[1] < 1);
        // A key where the channel turns holds it: nothing over 10 between 10 and 20, nothing below 0 around 30
        Assert.All(values.Skip(10).Take(11), value => Assert.InRange(value, 9.999f, 10.0001f));
        Assert.All(values.Skip(20).Take(12), value => Assert.InRange(value, -0.0001f, 40));
        // A steep rise into a slow one doesn't go past the slow one's end
        Assert.All(values.Skip(32), value => Assert.InRange(value, 40, 41.0001f));
        Assert.True(values.Zip(values.Skip(1)).Skip(32).All(pair => pair.Second >= pair.First - 1e-4f));
    }

    [Fact]
    public void TheWordHasTheNumberAndTheMusic()
    {
        var data = new CutsceneData(AddCutscene("A"));
        Assert.Equal(new TwinCutsceneWord { Number = 4, Track = null }.Pack(), data.WordOf(4));

        data.Music = new CutsceneMusic { HasTrack = true, Track = 7, Loops = true, PlaysOn = true, LevelMusic = CutsceneLevelMusic.Paused };
        var word = TwinCutsceneWord.Decode(data.WordOf(9));

        Assert.Equal((9, (int?)7, true, true, true, true), (word.Number, word.Track, word.Loops, word.PlaysOn, word.PausesLevelMusic, word.IsTtLabs));
        // Without a track nothing loops or plays on
        data.Music.HasTrack = false;
        var silent = TwinCutsceneWord.Decode(data.WordOf(9));
        Assert.Equal(((int?)null, false, false, true), (silent.Track, silent.Loops, silent.PlaysOn, silent.PausesLevelMusic));
    }

    [Fact]
    public void ANewCutsceneHasAShotAndGoesIntoTheProjectsOrAModsPackage()
    {
        var mod = AddPackage("Mod", Project.Ps2Package);
        var cutscene = _project.Add(new Cutscene(), "NEW", 0, mod);

        Assert.Equal(AssetCreationStatus.Success, AssetDataFactory.CreateCutsceneData(cutscene));
        var data = ((IAsset)cutscene).GetData<CutsceneData>();
        Assert.Equal((125, 0, 1), (data.Frames, data.Actors.Count, data.Camera.Shots.Count));
        Assert.Equal(45, data.Camera.Shots[0].FieldOfView.ValueAt(0, 0));
        Assert.NotEmpty(CutsceneBaker.Bake(data, 0));

        var retail = _project.Add(new Cutscene(), "NOT_HERE", 0, Project.Ps2Package);
        Assert.Equal(AssetCreationStatus.Failed, AssetDataFactory.CreateCutsceneData(retail));
    }

    // Kept numbers first by the URIs' order, then the lowest numbers left by the same order, every version on its own
    [Fact]
    public void EveryCutsceneOfAVersionGetsTheLowestFreeNumber()
    {
        var c = AddCutscene("C", kept: 0);
        var a = AddCutscene("A");
        var b = AddCutscene("B", kept: 2);
        var d = AddCutscene("D", kept: 2);
        var e = AddCutscene("E", kept: 1000);
        var xbox = AddCutscene("X", Project.XboxPackage);

        var numbers = CutsceneNumbers.Of(GamePlatform.PS2);

        Assert.Equal(new int?[] { 1, 2, 0, 3, 4 }, new[] { a, b, c, d, e }.Select(cutscene => numbers[cutscene]));
        Assert.False(numbers.ContainsKey(xbox));
        Assert.Equal(0, CutsceneNumbers.NumberOf(xbox));
        Assert.Same(d, CutsceneNumbers.WithNumber(GamePlatform.PS2, 3));
        Assert.Null(CutsceneNumbers.WithNumber(GamePlatform.PS2, 5));
        Assert.Equal([a, b, c, d, e], CutsceneNumbers.CutscenesOf(GamePlatform.PS2));
    }

    private Cutscene MakeCutscene(string name, Package package)
    {
        var cutscene = _project.Add(new Cutscene(), name, 0, package);
        Assert.Equal(AssetCreationStatus.Success, AssetDataFactory.CreateCutsceneData(cutscene));
        return cutscene;
    }

    // A new cutscene keeps the lowest number free as it's made: making, renaming or deleting another never renumbers it, a chunk a build left
    // out still queues the cutscene it named
    [Fact]
    public void ANewCutsceneKeepsTheNumberItsGiven()
    {
        var mod = AddPackage("Mod", Project.Ps2Package);
        var first = MakeCutscene("M_FIRST", mod);
        var second = MakeCutscene("N_SECOND", mod);
        var earlier = MakeCutscene("A_EARLIER", mod);

        Assert.Equal(new int?[] { 0, 1, 2 }, new[] { first, second, earlier }.Select(CutsceneNumbers.NumberOf));
        _project.AssetManager.RemoveAsset(first);
        Assert.Equal(new int?[] { 1, 2 }, new[] { second, earlier }.Select(CutsceneNumbers.NumberOf));
        Assert.Equal(0, CutsceneNumbers.NumberOf(MakeCutscene("Z_LATER", mod)));
        Assert.Equal(3, CutsceneNumbers.Free(GamePlatform.PS2));
        Assert.Equal(4, CutsceneNumbers.Free(GamePlatform.PS2, taken: [3]));
        Assert.Equal(1, CutsceneNumbers.Free(GamePlatform.PS2, second));
    }

    // A copy of a cutscene is given a number of its own, its original keeps its own
    [Fact]
    public async Task ADuplicateGetsANumberOfItsOwn()
    {
        var ask = AssetRelocation.Ask;
        var askName = AssetRelocation.AskName;
        AssetRelocation.Ask = (_, _, answers) => Task.FromResult<int?>(answers.Count == 0 ? null : answers.Count - 1);
        AssetRelocation.AskName = request => Task.FromResult<AssetRelocation.NameAnswer?>(new AssetRelocation.NameAnswer(request.Suggested, true));
        try
        {
            _project.Manager.WorkableProject = true;
            var original = AddCutscene("INTRO", kept: 4);
            original.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
            _project.BuildProjectTree();

            var copy = Assert.IsType<Cutscene>(await AssetRelocation.DuplicateAsync(original));

            Assert.Equal((4, 0), (original.KeptNumber, copy.KeptNumber));
            Assert.Equal(new int?[] { 4, 0 }, new[] { original, copy }.Select(CutsceneNumbers.NumberOf));
        }
        finally
        {
            AssetRelocation.Ask = ask;
            AssetRelocation.AskName = askName;
            TT_Lab.Project.Links.LinkIndex.Current?.Stop();
        }
    }

    [Fact]
    public void AVersionNumbersAThousandCutscenes()
    {
        var cutscenes = Enumerable.Range(0, TwinCutsceneWord.MostCutscenes + 1).Select(index => AddCutscene($"C{index:D4}")).ToList();

        var numbers = CutsceneNumbers.Of(GamePlatform.PS2);

        Assert.Equal(Enumerable.Range(0, TwinCutsceneWord.MostCutscenes).Select(number => (int?)number), cutscenes.Take(TwinCutsceneWord.MostCutscenes).Select(cutscene => numbers[cutscene]));
        Assert.Null(numbers[cutscenes[^1]]);
    }
}
