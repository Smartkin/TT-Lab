using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.TwinsanityInterchange.Enumerations;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Build;

// Builds write every cutscene of the version as its parts (CutScene\_nnn_ppp.cts in the build folder, which the PS2 archive is made of and
// the Xbox disc gets as it is): the whole build, BuildFiles and Play's, keeping what didn't change and taking out the parts nothing writes
[Collection(ProjectCollection.Name)]
public sealed class CutsceneBuildTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly OGI _ogi;
    private readonly GameObject _queuing;

    public CutsceneBuildTests()
    {
        var global = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(global.Name, "Startup"), Path.Combine(global.Name, "Language", "Code"));
        var defaultChunk = _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default");
        _project.GetFolder(global, "Startup").AddChild(defaultChunk);
        var particles = _project.Add(new Particles { Chunk = "startup/default" }, "Global Particles", Constants.LEVEL_PARTICLES_ITEM);
        particles.SetData(new ParticleData(particles));
        particles.Serialize(SerializationFlags.SaveData);
        defaultChunk.ChunkResources.Add(particles.URI);
        var english = _project.Add(new TextFile { GlobalPath = "Language/Code" }, "English");
        english.SetData(new TextFileData(english, "Hello"));
        _project.GetFolder(global, "Language", "Code").AddChild(english);

        _ogi = _project.Add(new OGI(), "Actor", 0x5, Project.Ps2Package);
        _ogi.SetData(new OGIData(_ogi)
        {
            Joints = Enumerable.Range(0, 2).Select(index => new TwinJoint
            {
                Index = (byte)index, ParentIndex = (byte)(index == 0 ? 255 : 0), Id = 255, LocalTranslation = new Vector4(0, index, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1),
                WorldTranslation = new Vector4(0, index, 0, 1), AdditionalAnimationRotation = new Vector4(0, 0, 0, 1)
            }).ToList(),
            Animations = [new AnimationData { ID = 1, Name = "Wave", TotalFrames = 20, DefaultFPS = 25, MainAnimation = TestAnimations.CreateTwinAnimation(20, 2) }]
        });
        Save(_ogi);
        _queuing = _project.Add(new GameObject(), "QUEUER", 0x10, Project.Ps2Package);
        _queuing.SetData(new GameObjectData(_queuing) { ModelSlots = [new ModelSlot { Ogi = _ogi.URI }] });
        Save(_queuing);
    }

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private string Folder(GamePlatform platform = GamePlatform.PS2) => Path.Combine(Project.GetBuildFilesPath(platform), TwinCutscene.Folder);

    // Building lets go of the data it read and reads it again from the files: what's built is what's saved
    private static void Save(IAsset asset) => asset.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);

    private Cutscene AddCutscene(string name, int frames, Package? package = null, bool save = true)
    {
        var cutscene = _project.Add(new Cutscene(), name, 0, package ?? Project.Ps2Package);
        cutscene.SetData(new CutsceneData(cutscene)
        {
            Frames = frames,
            QueuingObject = _queuing.URI,
            Actors = [new CutsceneActor { Ogi = _ogi.URI, Clips = [new CutsceneClip { Animation = 1, Length = 20 }] }],
            Camera = new CutsceneCamera { Shots = [new CutsceneShot { Z = CutsceneChannel.Of(-4) }] }
        });
        if (save)
        {
            Save(cutscene);
        }

        return cutscene;
    }

    private static void Change(Cutscene cutscene, Action<CutsceneData> change)
    {
        change(((IAsset)cutscene).GetData<CutsceneData>());
        Save(cutscene);
    }

    private List<string> Parts(GamePlatform platform = GamePlatform.PS2) =>
        Directory.Exists(Folder(platform)) ? Directory.EnumerateFiles(Folder(platform)).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList() : [];

    [Fact]
    public void ABuildWritesEveryCutscenesParts()
    {
        var intro = AddCutscene("INTRO", 200);
        AddCutscene("OUTRO", 40);

        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        Assert.Equal(["_000_000.cts", "_000_001.cts", "_001_000.cts"], Parts());
        Assert.StartsWith(files, Folder());
        var expected = CutsceneBaker.PartFiles(((IAsset)intro).GetData<CutsceneData>(), 0);
        Assert.Equal(expected[1], File.ReadAllBytes(Path.Combine(Folder(), "_000_001.cts")));
        Assert.Equal((0, 200, 1), ((int)TwinCutscene.FromBytes(expected[1]).Number, (int)TwinCutscene.FromBytes(expected[1]).Frames, (int)TwinCutscene.FromBytes(expected[1]).Part));
    }

    [Fact]
    public void PartsAreKeptWhileNothingTheyreMadeOfChangesAndTakenOutOnceNothingWritesThem()
    {
        var intro = AddCutscene("INTRO", 200);
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var part = Path.Combine(Folder(), "_000_000.cts");
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(part, old);

        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(old, File.GetLastWriteTimeUtc(part));

        // The OGI it plays is what it's made of too
        var ogi = ((IAsset)_ogi).GetData<OGIData>();
        ogi.Animations[0].DefaultFPS = 30;
        Save(_ogi);
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.NotEqual(old, File.GetLastWriteTimeUtc(part));

        // Shorter, its second part goes; a cutscene before it by its URI takes its number
        Change(intro, data => data.Frames = 100);
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(["_000_000.cts"], Parts());
        AddCutscene("AN_EARLIER_ONE", 10);
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(["_000_000.cts", "_001_000.cts"], Parts());
        Assert.Equal(100, TwinCutscene.FromBytes(File.ReadAllBytes(Path.Combine(Folder(), "_001_000.cts"))).Frames);

        // Gone, so are its parts, and the folder with the last of them
        _project.AssetManager.RemoveAsset(intro);
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(["_000_000.cts"], Parts());
        _project.AssetManager.RemoveAsset(_project.AssetManager.GetAllAssetsOf<Cutscene>().Single());
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.False(Directory.Exists(Folder()));
    }

    // Play builds the chunks it plays with the startup's and the language's files, the cutscenes with them
    [Fact]
    public void PlaysBuildWritesTheCutscenes()
    {
        AddCutscene("INTRO", 40);

        Project.PackStartupAndLanguage(GamePlatform.PS2, Project.CreateFactory(GamePlatform.PS2));

        Assert.Equal(["_000_000.cts"], Parts());
    }

    [Fact]
    public void TheXboxVersionsCutscenesGoIntoItsFiles()
    {
        AddCutscene("PS2_ONE", 40);
        var xbox = AddCutscene("XBOX_ONE", 40, Project.XboxPackage, save: false);
        Project.XboxPackage.Enabled = true;
        var factory = Project.CreateFactory(GamePlatform.Xbox);
        var cache = BuildCache.Load(Project.ProjectPath, _project.AssetManager);

        CutsceneFiles.Write(Project, GamePlatform.Xbox, factory, cache, Project.GetBuildFilesPath(GamePlatform.Xbox));

        Assert.Equal(["_000_000.cts"], Parts(GamePlatform.Xbox));
        Assert.Equal([(xbox, (int?)0)], CutsceneFiles.Built(Project, GamePlatform.Xbox));
        // A version's disabled package builds none
        Project.XboxPackage.Enabled = false;
        Assert.Empty(CutsceneFiles.Built(Project, GamePlatform.Xbox));
    }

    [Fact]
    public void ACutsceneTheGameCantPlayFailsTheBuildNamingIt()
    {
        AddCutscene("BROKEN", 40);
        Change(_project.AssetManager.GetAllAssetsOf<Cutscene>().Single(), data => data.Actors[0].ModelSlot = 3);

        var failure = Assert.Throws<BuildException>(() => Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));

        Assert.Equal("BROKEN", failure.What);
        Assert.Contains("model slot 3 of QUEUER, which has 1 model slots", failure.Message);
    }

    // NTSC 1.00 stops when a cutscene's camera plays, the unmodified game too: every build of a project of it refuses its PS2 cutscenes (the
    // whole build, BuildFiles and the ModManager's installs through it, Play's), and its scripts are told why one can't be queued
    [Fact]
    public void ProjectsOfNtscOneHundredBuildNoCutscenes()
    {
        var intro = AddCutscene("INTRO", 40);
        var xbox = AddCutscene("XBOX_ONE", 40, Project.XboxPackage, save: false);
        Project.XboxPackage.Enabled = true;
        Project.RecordRelease(new ReleaseRecord("PS2", DiscRelease.Ps2Ntsc100, "PS2 NTSC 1.00", "SLUS_209.09", new string('e', 64), new string('f', 64)));
        const string why = "the project's PS2 version is NTSC 1.00, which stops when a cutscene's camera plays (the unmodified game too): cutscenes need PAL 1.01 or NTSC 2.00";

        var whole = Assert.Throws<BuildException>(() => Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        var play = Assert.Throws<BuildException>(() => Project.PackStartupAndLanguage(GamePlatform.PS2, Project.CreateFactory(GamePlatform.PS2)));

        Assert.All([whole, play], failure => Assert.Equal("INTRO", failure.What));
        Assert.All([whole, play], failure => Assert.EndsWith(why, failure.Message));
        Assert.Empty(Parts());
        Assert.Equal($"INTRO can't be built: {why}", CutsceneFiles.WhyNotBuilt(Project, intro));
        // The Xbox version's are built, and without cutscenes the PS2 version builds
        Assert.Null(CutsceneFiles.WhyNotBuilt(Project, xbox));
        var cache = BuildCache.Load(Project.ProjectPath, _project.AssetManager);
        CutsceneFiles.Write(Project, GamePlatform.Xbox, Project.CreateFactory(GamePlatform.Xbox), cache, Project.GetBuildFilesPath(GamePlatform.Xbox));
        Assert.Equal(["_000_000.cts"], Parts(GamePlatform.Xbox));
        _project.AssetManager.RemoveAsset(intro);
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
    }

    [Theory]
    [InlineData(DiscRelease.Ps2Pal101)]
    [InlineData(DiscRelease.Ps2Ntsc200)]
    public void TheOtherReleasesBuildCutscenes(string release)
    {
        var intro = AddCutscene("INTRO", 40);
        Project.RecordRelease(new ReleaseRecord("PS2", release, release, "SLUS_209.09", new string('e', 64), new string('f', 64)));

        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        Assert.Equal(["_000_000.cts"], Parts());
        Assert.Null(CutsceneFiles.WhyNotBuilt(Project, intro));
    }

    // Play gives the retail executable the cutscenes' fixes when the project's builds write cutscenes, whatever its folder keeps of earlier
    // builds and archives
    [Fact]
    public void PlayDecidesOnTheFixesByTheProjectsCutscenes()
    {
        Assert.False(TT_Lab.Tools.Pcsx2.Pcsx2Service.HasCutscenes(Project));
        Directory.CreateDirectory(Folder());
        File.WriteAllBytes(Path.Combine(Folder(), "_000_000.cts"), [1]);
        Assert.False(TT_Lab.Tools.Pcsx2.Pcsx2Service.HasCutscenes(Project));

        var intro = AddCutscene("INTRO", 40);
        Assert.True(TT_Lab.Tools.Pcsx2.Pcsx2Service.HasCutscenes(Project));
        // Of a package no build takes, it's none
        Project.Ps2Package.Enabled = false;
        Assert.False(TT_Lab.Tools.Pcsx2.Pcsx2Service.HasCutscenes(Project));
        Project.Ps2Package.Enabled = true;
        _project.AssetManager.RemoveAsset(intro);
        Assert.False(TT_Lab.Tools.Pcsx2.Pcsx2Service.HasCutscenes(Project));
    }

    [Fact]
    public void AVersionBuildsAThousandCutscenesAtMost()
    {
        for (var index = 0; index <= TwinCutsceneWord.MostCutscenes; index++)
        {
            var cutscene = _project.Add(new Cutscene(), $"C{index:D4}", 0, Project.Ps2Package);
            var data = new CutsceneData(cutscene) { Frames = 1 };
            data.Camera.Shots.Add(new CutsceneShot());
            cutscene.SetData(data);
        }

        var cache = BuildCache.Load(Project.ProjectPath, _project.AssetManager);
        var failure = Assert.Throws<BuildException>(() => CutsceneFiles.Write(Project, GamePlatform.PS2, Project.CreateFactory(GamePlatform.PS2), cache, Project.GetBuildFilesPath(GamePlatform.PS2)));

        Assert.Equal("C1000", failure.What);
        Assert.Contains("numbers for 1000 cutscenes", failure.Message);
        Assert.Equal(TwinCutsceneWord.MostCutscenes, Parts().Count);
    }
}
