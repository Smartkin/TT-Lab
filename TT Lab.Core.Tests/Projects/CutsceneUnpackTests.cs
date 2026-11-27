using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// A disc with recorded cutscenes (CutScene\_nnn_ppp.cts, the PS2 version's in its archive, the Xbox version's loose) unpacks into a cutscene
// of the version's global package per number: its tracks a key on every frame, its shots at its cuts, its actors' bodies clips of their
// OGIs' animations where baking those gives the files' joints, the queuing object and the music of the scripts queuing it, which name it.
// Unedited it builds back byte for byte, edited it's baked anew; a disc without cutscenes unpacks as it did
[Collection(ProjectCollection.Name)]
public sealed class CutsceneUnpackTests : IDisposable
{
    private const uint OgiId = 0x70;
    private const uint ObjectId = 0x60;
    private const uint GraphId = 0x63;
    private const uint WalkId = 0x10;
    private const uint WaveId = 0x11;
    private const int Frames = 200;
    private const int SecondShot = 100;
    private const int Hidden = 120;

    private readonly List<IDisposable> _disposables = [];
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
    private TestProject? _project;

    public void Dispose()
    {
        _project?.Dispose();
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }
    }

    public enum Queuing
    {
        ByName,
        ByNumber,
        BySequence,
        Nothing
    }

    // The cutscene the release's project bakes: 200 frames (two parts), an actor walking along X and hidden from frame 120, its body Walk
    // looping from the start (or two clips crossfading), and a second shot from frame 100 moving and wider
    private static CutsceneData Cutscene(Cutscene cutscene, GameObject queuer, OGI ogi, bool crossfades)
    {
        List<CutsceneClip> clips = crossfades
            ? [new CutsceneClip { Animation = WalkId, Start = 0, Length = 120 }, new CutsceneClip { Animation = WaveId, Start = 90, Length = 110 }]
            : [new CutsceneClip { Animation = WalkId, Start = 0, Length = Frames }];
        return new CutsceneData(cutscene)
        {
            Frames = Frames,
            QueuingObject = queuer.URI,
            Music = new CutsceneMusic { HasTrack = true, Track = 7, Loops = true },
            Actors =
            [
                new CutsceneActor
                {
                    Name = "Walker", Ogi = ogi.URI, ModelSlot = 0,
                    X = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 0, Interpolation = CutsceneInterpolation.Smooth }, new CutsceneKey { Frame = 199, Value = 10 }),
                    TurnY = CutsceneChannel.Of(30),
                    Visible = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 1 }, new CutsceneKey { Frame = Hidden, Value = 0 }),
                    Clips = clips
                }
            ],
            Camera = new CutsceneCamera
            {
                Shots =
                [
                    new CutsceneShot { Name = "Behind", Z = CutsceneChannel.Of(-4), FieldOfView = CutsceneChannel.Of(45) },
                    new CutsceneShot
                    {
                        Name = "Side", Start = SecondShot, X = new CutsceneChannel(new CutsceneKey { Frame = SecondShot, Value = 1, Interpolation = CutsceneInterpolation.Linear }, new CutsceneKey { Frame = 150, Value = 3 }),
                        TurnY = CutsceneChannel.Of(90), FieldOfView = CutsceneChannel.Of(60)
                    }
                ]
            }
        };
    }

    // A release whose beach has an instance of an object playing its graph, which queues the cutscene (by its name, its number as the retail
    // game would, through a pack of a command sequence the object lists, or not at all), the cutscene baked into the disc's files with the
    // rest. Of the global package, the instance in the default chunk
    private FakeRelease Release(GamePlatform platform, Queuing queuing = Queuing.ByName, bool crossfades = false, bool secondQueuer = false, bool global = false,
        bool bySpawnScript = false)
    {
        var release = FakeRelease.Make(platform, ["beach"], prepare: (project, chunks, levels) =>
        {
            var package = global ? chunks.Global : chunks.Package;
            var ogi = project.Add(new OGI(), "Walker", OgiId, package);
            ogi.SetData(new OGIData(ogi)
            {
                Joints = Enumerable.Range(0, 3).Select(index => new TwinJoint
                {
                    Index = (byte)index, ParentIndex = (byte)(index == 0 ? 255 : index - 1), Id = 255, ChildCount = (byte)(index < 2 ? 1 : 0),
                    LocalTranslation = new Vector4(0, index * 0.5f, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1), WorldTranslation = new Vector4(0, index * 0.5f, 0, 1),
                    AdditionalAnimationRotation = new Vector4(0, 0, 0, 1)
                }).ToList(),
                RigidModelIds = [],
                RigidModelJoints = [],
                Animations =
                [
                    new AnimationData { ID = WalkId, Name = "Walk", TotalFrames = 40, DefaultFPS = 25, MainAnimation = TestAnimations.CreateTwinAnimation(40, 3) },
                    new AnimationData { ID = WaveId, Name = "Wave", TotalFrames = 30, DefaultFPS = 25, MainAnimation = TestAnimations.CreateTwinAnimation(30, 3, variant: 1) }
                ]
            });
            var queue = queuing switch
            {
                Queuing.ByName => "QueueObjectVideo(INTRO);\n",
                Queuing.ByNumber => "QueueObjectVideo(0);\n",
                _ => string.Empty
            };
            var graph = project.Add(new BehaviourGraph(), "COM_PLAY_CUTSCENE", GraphId, package);
            graph.SetData(new BehaviourGraphData(graph)
            {
                Graph = "behaviour COM_PLAY_CUTSCENE {\n   starter {\n      assigner = {\n         AssignType = ME;\n      }\n   }\n   state S() {\n" +
                        $"      if CutsceneFinished() > 0.5 {{\n         {queue}         execute S;\n      }}\n   }}\n}}\n"
            });
            List<IAsset> saved = [];
            List<LabURI> slots = [graph.URI];
            if (queuing == Queuing.BySequence)
            {
                var library = project.Add(new BehaviourCommandsSequence(), "Library", 0x30, package);
                library.BehaviourGraphLinks[570] = new LabURI($"{package.URI}/{nameof(BehaviourGraph)}/570/{library.ID}");
                project.AssetManager.TryAddAsset(library.BehaviourGraphLinks[570], library);
                library.SetData(new BehaviourCommandsSequenceData(library)
                {
                    Code = "[InstanceType(Pickup)]\n[GlobalIndex(5)]\nlibrary L {\n   behaviour PUP_STATE_IDLE {\n         QueueObjectVideo(INTRO);\n   }\n   ClearTrail();\n}\n"
                });
                slots.Add(library.BehaviourGraphLinks[570]);
                saved.Add(library);
            }

            var queuer = project.Add(new GameObject(), "QUEUER", ObjectId, package);
            queuer.SetData(new GameObjectData(queuer)
            {
                Name = "QUEUER", ModelSlots = [new ModelSlot { Ogi = ogi.URI, Animation = (ushort)WalkId }], BehaviourSlots = bySpawnScript ? [] : slots, FloatProperties = [1],
                IntProperties = [0, 255]
            });
            var beach = global ? project.AssetManager.GetAllAssetsOf<LevelChunk>().Single(chunk => chunk.AdditionalPath == "startup/default") : levels["beach"];
            var instance = project.Add(new ObjectInstance { Chunk = beach.AdditionalPath!, LayoutID = 0 }, "Instance 0", 0, package);
            instance.SetData(new ObjectInstanceData(instance) { ObjectId = queuer.URI, IntProperties = [0, 255], SpawnScript = bySpawnScript ? graph.URI : LabURI.Empty,
                StateFlags = bySpawnScript ? CutsceneFiles.PlaysOnceFlags : 0 });
            beach.ChunkResources.Add(instance.URI);
            var cutscene = project.Add(new Cutscene(), "INTRO", 0, package);
            cutscene.SetData(Cutscene(cutscene, queuer, ogi, crossfades));
            saved.AddRange([ogi, graph, queuer, instance, cutscene]);
            if (secondQueuer)
            {
                var other = project.Add(new GameObject(), "OTHER", ObjectId + 1, package);
                other.SetData(new GameObjectData(other) { Name = "OTHER", BehaviourSlots = [graph.URI], FloatProperties = [1], IntProperties = [0, 255] });
                var otherInstance = project.Add(new ObjectInstance { Chunk = beach.AdditionalPath!, LayoutID = 0 }, "Instance 1", 1, package);
                otherInstance.SetData(new ObjectInstanceData(otherInstance) { ObjectId = other.URI, IntProperties = [0, 255] });
                beach.ChunkResources.Add(otherInstance.URI);
                saved.AddRange([other, otherInstance]);
            }

            foreach (var asset in saved)
            {
                asset.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
            }
        });
        _disposables.Add(release);
        return release;
    }

    private string Elsewhere(string name) => Path.Combine(_elsewhere, name);

    // The disc's parts of the cutscene, by their names
    private static SortedDictionary<string, byte[]> PartsOn(FakeDisc disc)
    {
        if (disc.Platform == GamePlatform.Xbox)
        {
            return new SortedDictionary<string, byte[]>(Directory.EnumerateFiles(Path.Combine(disc.Folder, TwinCutscene.Folder))
                .ToDictionary(file => Path.GetFileName(file), File.ReadAllBytes), StringComparer.Ordinal);
        }

        var header = Path.Combine(disc.Folder, "Crash6", "Crash.BH");
        return new SortedDictionary<string, byte[]>(PS2BD.ReadRecords(header).Where(record => record.Path.StartsWith(TwinCutscene.Folder + "\\", StringComparison.Ordinal))
            .ToDictionary(record => record.Path[(TwinCutscene.Folder.Length + 1)..], record => PS2BD.ReadFile(Path.Combine(disc.Folder, "Crash6", "Crash.BD"), record)), StringComparer.Ordinal);
    }

    // The game's packages unpacked of the disc into a folder of their own
    private string UnpackInto(string name, FakeDisc disc)
    {
        _project ??= new TestProject(legacy: false);
        var destination = Elsewhere(name);
        _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = destination, Versions = [disc.Platform], DiscFolders = new Dictionary<GamePlatform, string> { [disc.Platform] = disc.Folder }
        });
        return destination;
    }

    // ... put together as a project
    private TT_Lab.Project.Project Unpack(FakeDisc disc)
    {
        var retail = UnpackInto("Retail", disc);
        return (TT_Lab.Project.Project)_project!.Manager.OpenComposed(new ProjectComposition { Location = Elsewhere("Install"), RetailRoot = retail });
    }

    private static string CutsceneFolder(TT_Lab.Project.Project project, GamePlatform platform) => Path.Combine(project.GetBuildFilesPath(platform), TwinCutscene.Folder);

    private static SortedDictionary<string, byte[]> Built(TT_Lab.Project.Project project, GamePlatform platform) =>
        new(Directory.EnumerateFiles(CutsceneFolder(project, platform)).ToDictionary(file => Path.GetFileName(file), File.ReadAllBytes), StringComparer.Ordinal);

    private static void AssertSameValues(CutsceneChannel expected, CutsceneChannel actual, IEnumerable<int> frames, bool degrees = false)
    {
        foreach (var frame in frames)
        {
            var want = expected.ValueAt(frame, 0);
            var got = actual.ValueAt(frame, 0);
            if (degrees)
            {
                Assert.True(BitConverter.SingleToInt32Bits(CutsceneBaker.Radians(want)) == BitConverter.SingleToInt32Bits(CutsceneBaker.Radians(got)), $"{got} at frame {frame}, not {want}");
                continue;
            }

            Assert.True(BitConverter.SingleToInt32Bits(want) == BitConverter.SingleToInt32Bits(got), $"{got} at frame {frame}, not {want}");
        }
    }

    // A part's joints read as the animation they are
    private static AnimationData JointsOf(TwinCutsceneShorts block)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        block.Write(writer);
        var bytes = stream.ToArray();
        var animation = new AnimationData();
        animation.MainAnimation.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        return animation;
    }

    [Theory]
    [InlineData(GamePlatform.PS2)]
    [InlineData(GamePlatform.Xbox)]
    public void ACutsceneOfTheDiscIsMadeOfItsFilesAndTheScriptQueuingIt(GamePlatform platform)
    {
        var release = Release(platform);
        var disc = PartsOn(release.Disc);
        Assert.Equal(["_000_000.cts", "_000_001.cts"], disc.Keys);

        var project = Unpack(release.Disc);

        var assets = project.AssetManager;
        var cutscene = assets.GetAllAssetsOf<Cutscene>().Single();
        // The level package's, where its queuing object and OGIs are
        Assert.Equal(("CUTSCENE_000", 0, RetailPackages.UriOf(platform, false)), (cutscene.Name, cutscene.KeptNumber, cutscene.Package));
        Assert.Equal($"{RetailPackages.UriOf(platform, false)}/{TwinCutscene.Folder}/CUTSCENE_000", cutscene.URI.ToString());
        var data = ((IAsset)cutscene).GetData<CutsceneData>();
        var queuer = assets.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.ID == ObjectId);
        var ogi = assets.GetAllAssetsOf<OGI>().Single(model => model.ID == OgiId);
        Assert.Equal((Frames, queuer.URI), (data.Frames, data.QueuingObject));
        Assert.Equal((true, 7, true, false), (data.Music.HasTrack, data.Music.Track, data.Music.Loops, data.Music.PlaysOn));
        Assert.Equal(assets.GetAllAssetsOf<LevelChunk>().Single(chunk => chunk.Alias == "beach").URI, data.PreviewChunk);
        Assert.Equal(assets.GetAllAssetsOf<ObjectInstance>().Single(instance => instance.References.Contains(queuer.URI)).URI, data.PreviewInstance);

        // What the source had, a key on every frame
        var expected = Cutscene(new Cutscene(), queuer, ogi, false);
        var actor = Assert.Single(data.Actors);
        Assert.Equal((ogi.Alias, ogi.URI, 0), (actor.Name, actor.Ogi, actor.ModelSlot));
        Assert.Equal(Frames, actor.X.Keys.Count);
        Assert.All(actor.X.Keys, key => Assert.Equal(CutsceneInterpolation.Linear, key.Interpolation));
        AssertSameValues(expected.Actors[0].X, actor.X, Enumerable.Range(0, Frames + 1));
        Assert.Single(actor.TurnY.Keys);
        AssertSameValues(expected.Actors[0].TurnY, actor.TurnY, [0], degrees: true);
        Assert.Equal([(0, 1.0f), (Hidden, 0.0f)], actor.Visible.Keys.Select(key => (key.Frame, key.Value)));
        Assert.All(actor.Visible.Keys, key => Assert.Equal(CutsceneInterpolation.Constant, key.Interpolation));
        // Baking Walk from the start gives the files' joints: it's that clip
        var clip = Assert.Single(actor.Clips);
        Assert.Equal((WalkId, 0, Frames, 0, 0, (byte[]?)null), (clip.Animation, clip.Start, clip.Length, clip.TrimStart, clip.TrimEnd, clip.Kept));
        Assert.Equal([0, SecondShot], data.Camera.Shots.Select(shot => shot.Start));
        AssertSameValues(expected.Camera.Shots[1].X, data.Camera.Shots[1].X, Enumerable.Range(SecondShot - 1, Frames - SecondShot + 1));
        AssertSameValues(expected.Camera.Shots[1].FieldOfView, data.Camera.Shots[1].FieldOfView, [SecondShot], degrees: true);
        Assert.Equal(disc.Values, data.Kept!.Parts);
        // The script queuing it names it
        var graph = assets.GetAllAssetsOf<BehaviourGraph>().Single(script => script.ID == GraphId);
        Assert.Contains("QueueObjectVideo(CUTSCENE_000);", ((IAsset)graph).GetData<BehaviourGraphData>().Graph);

        // Built as it is, the disc's files, so is it with other music or names, which the files don't hold; an edit bakes it anew
        project.BuildFiles(platform, CancellationToken.None);
        Assert.Equal(disc, Built(project, platform));
        data.Music.Track = 3;
        data.Actors[0].Name = "Someone";
        project.BuildFiles(platform, CancellationToken.None);
        Assert.Equal(disc, Built(project, platform));
        data.Actors[0].X.Keys[50].Value += 1;
        project.BuildFiles(platform, CancellationToken.None);
        var edited = Built(project, platform);
        Assert.NotEqual(disc["_000_000.cts"], edited["_000_000.cts"]);
        Assert.Equal(CutsceneBaker.Bake(data, 0).Select(part => part.ToBytes()), edited.Values);
    }

    // The clip matched to Walk stands for it: Walk edited, the cutscene is baked again and so is the beach playing it
    [Fact]
    public void EditingTheAnimationAClipStandsForBakesTheCutsceneAgain()
    {
        var release = Release(GamePlatform.PS2);
        var disc = PartsOn(release.Disc);
        var project = Unpack(release.Disc);
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(disc, Built(project, GamePlatform.PS2));
        var beach = Path.Combine(project.GetBuildFilesPath(GamePlatform.PS2), "Levels", "earth", "beach.rm2");
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(beach, old);

        var ogi = project.AssetManager.GetAllAssetsOf<OGI>().Single(model => model.ID == OgiId);
        var walk = ((IAsset)ogi).GetData<OGIData>().Animations.Single(animation => animation.ID == WalkId);
        // Loaded edited, the build takes it for changed (the game's packages are never written)
        walk.MainAnimation.AnimatedTransformations[5].Transforms[0].PureValue += 100;
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        var data = ((IAsset)project.AssetManager.GetAllAssetsOf<Cutscene>().Single()).GetData<CutsceneData>();
        Assert.Null(CutsceneBaker.KeptParts(data, 0));
        Assert.NotEqual(disc["_000_000.cts"], Built(project, GamePlatform.PS2)["_000_000.cts"]);
        Assert.Equal(CutsceneBaker.Bake(data, 0).Select(part => part.ToBytes()), Built(project, GamePlatform.PS2).Values);
        Assert.NotEqual(old, File.GetLastWriteTimeUtc(beach));
    }

    // A word without TT Lab's bit is the retail game's: the whole word the number, track 1, faded out at the end
    [Fact]
    public void AScriptsRetailWordQueuesTheNumberWithTrack1()
    {
        var project = Unpack(Release(GamePlatform.PS2, Queuing.ByNumber).Disc);

        var data = ((IAsset)project.AssetManager.GetAllAssetsOf<Cutscene>().Single()).GetData<CutsceneData>();
        Assert.Equal((true, TwinCutsceneWord.RetailTrack, false, false), (data.Music.HasTrack, data.Music.Track, data.Music.Loops, data.Music.PlaysOn));
        Assert.Equal(project.AssetManager.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.ID == ObjectId).URI, data.QueuingObject);
        var graph = project.AssetManager.GetAllAssetsOf<BehaviourGraph>().Single(script => script.ID == GraphId);
        Assert.Contains("QueueObjectVideo(CUTSCENE_000);", ((IAsset)graph).GetData<BehaviourGraphData>().Graph);
    }

    // Joints no clip of the OGI's animations bakes into are kept in the cutscene, a clip of each part's own data played the game's way: baked
    // again (another value edited), the parts' joints come back as they were but at a part's very last frame, the next part's first
    [Fact]
    public void JointsNoAnimationBakesIntoAreKeptAClipAPart()
    {
        var release = Release(GamePlatform.PS2, crossfades: true);
        var disc = PartsOn(release.Disc);

        var project = Unpack(release.Disc);

        var data = ((IAsset)project.AssetManager.GetAllAssetsOf<Cutscene>().Single()).GetData<CutsceneData>();
        var clips = data.Actors[0].Clips;
        Assert.Equal([(0, 150), (150, 50)], clips.Select(clip => (clip.Start, clip.Length)));
        Assert.All(clips, clip => Assert.NotNull(clip.Kept));
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(disc, Built(project, GamePlatform.PS2));
        // Kept clips depend on no animation
        var ogi = project.AssetManager.GetAllAssetsOf<OGI>().Single(model => model.ID == OgiId);
        ((IAsset)ogi).GetData<OGIData>().Animations.Single(animation => animation.ID == WalkId).MainAnimation.AnimatedTransformations[5].Transforms[0].PureValue += 100;
        Assert.NotNull(CutsceneBaker.KeptParts(data, 0));

        data.Camera.Shots[0].Z = CutsceneChannel.Of(-5);
        var rebaked = CutsceneBaker.Bake(data, 0);
        var original = disc.Values.Select(TwinCutscene.FromBytes).ToList();
        for (var part = 0; part < original.Count; part++)
        {
            var was = original[part].InstanceTracks[0].Joints;
            var now = rebaked[part].InstanceTracks[0].Joints;
            var frames = part + 1 < original.Count ? TwinCutscene.AnimationFrames - 1 : (Frames - part * TwinCutscene.PartLength) * (TwinCutscene.AnimationFrames - 1) / TwinCutscene.PartLength;
            var (wasJoints, nowJoints) = (JointsOf(was), JointsOf(now));
            for (var frame = 0; frame < frames; frame++)
            {
                for (var joint = 0; joint < wasJoints.MainAnimation.JointSettings.Count; joint++)
                {
                    Assert.Equal(TlmAnimations.GetRawValues(wasJoints, joint, frame), TlmAnimations.GetRawValues(nowJoints, joint, frame));
                }
            }
        }
    }

    // Several scripts queuing a number: the first object's (by the chunks' order, then the objects' IDs) is its queuing object, which the log says
    [Fact]
    public void TheFirstOfSeveralScriptsQueuingANumberGivesItsObjectAndSaysSo()
    {
        var release = Release(GamePlatform.PS2, secondQueuer: true);
        var warnings = new List<string>();
        void Heard(string line, Log.LogType type)
        {
            if (type == Log.LogType.Warning)
            {
                lock (warnings)
                {
                    warnings.Add(line);
                }
            }
        }

        Log.LineWritten += Heard;
        TT_Lab.Project.Project project;
        try
        {
            project = Unpack(release.Disc);
        }
        finally
        {
            Log.LineWritten -= Heard;
        }

        var data = ((IAsset)project.AssetManager.GetAllAssetsOf<Cutscene>().Single()).GetData<CutsceneData>();
        Assert.Equal(project.AssetManager.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.ID == ObjectId).URI, data.QueuingObject);
        Assert.Contains(warnings, line => line.Contains("Cutscene 0 is queued by COM_PLAY_CUTSCENE of QUEUER", StringComparison.Ordinal) && line.Contains("of OTHER", StringComparison.Ordinal));
    }

    // No script queues it: no queuing object and its actors keep their slots. Unedited it's built as the disc has it, edited the build refuses
    // it until it has one
    [Fact]
    public void ACutsceneNoScriptQueuesHasNoQueuingObjectAndIsntBakedUntilItHasOne()
    {
        var release = Release(GamePlatform.PS2, Queuing.Nothing);
        var project = Unpack(release.Disc);

        var cutscene = project.AssetManager.GetAllAssetsOf<Cutscene>().Single();
        var data = ((IAsset)cutscene).GetData<CutsceneData>();
        Assert.Equal(LabURI.Empty, data.QueuingObject);
        var actor = Assert.Single(data.Actors);
        Assert.Equal((0, LabURI.Empty), (actor.ModelSlot, actor.Ogi));
        Assert.Equal(2, actor.Clips.Count(clip => clip.Kept != null));
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(PartsOn(release.Disc), Built(project, GamePlatform.PS2));
        data.Actors[0].Y = CutsceneChannel.Of(2);
        var refused = Assert.Throws<BuildException>(() => project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        Assert.Equal("CUTSCENE_000", refused.What);
        Assert.Contains("no queuing object", refused.Message);
    }

    // The disc's PS2 files with the cutscene's parts changed
    private FakeDisc Changed(FakeDisc disc, Func<TwinCutscene, TwinCutscene> change)
    {
        var copy = new FakeDisc(GamePlatform.PS2);
        _disposables.Add(copy);
        foreach (var record in PS2BD.ReadRecords(Path.Combine(disc.Folder, "Crash6", "Crash.BH")))
        {
            var bytes = PS2BD.ReadFile(Path.Combine(disc.Folder, "Crash6", "Crash.BD"), record);
            copy.Add(record.Path, record.Path.StartsWith(TwinCutscene.Folder + "\\", StringComparison.Ordinal) ? change(TwinCutscene.FromBytes(bytes)).ToBytes() : bytes);
        }

        return copy;
    }

    // Whatever an unedited cutscene holds it builds back byte for byte: a third shot cut to 2 frames after the second, which the game misses
    // and TT Lab's bake refuses, only refused once it's edited
    [Fact]
    public void AnUneditedCutsceneBuildsBackWhatTheBakeWouldRefuse()
    {
        var disc = Changed(Release(GamePlatform.PS2).Disc, part =>
        {
            part.Camera.Shots.Add(part.Camera.Shots[1]);
            if (part.Part == 0)
            {
                var cuts = Enumerable.Range(0, part.PartFrames + 1).Select(frame => new[] { frame is SecondShot or SecondShot + 2 ? (short)4096 : (short)0 }).ToList();
                part.Camera.Cuts = TwinCutsceneShorts.OfFrames(cuts);
            }

            return part;
        });

        var project = Unpack(disc);

        var data = ((IAsset)project.AssetManager.GetAllAssetsOf<Cutscene>().Single()).GetData<CutsceneData>();
        Assert.Equal([0, SecondShot, SecondShot + 2], data.Camera.Shots.Select(shot => shot.Start));
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(PartsOn(disc), Built(project, GamePlatform.PS2));
        data.Camera.Shots[0].Z = CutsceneChannel.Of(-6);
        var refused = Assert.Throws<BuildException>(() => project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        Assert.Contains("less than 3 frames", refused.Message);
    }

    private static CutsceneData DataOf(TT_Lab.Project.Project project) => ((IAsset)project.AssetManager.GetAllAssetsOf<Cutscene>().Single()).GetData<CutsceneData>();

    private static OGIData OgiOf(TT_Lab.Project.Project project) => ((IAsset)project.AssetManager.GetAllAssetsOf<OGI>().Single(model => model.ID == OgiId)).GetData<OGIData>();

    // A fourth joint under the third: the model replaced or retargeted
    private static void AddJoint(OGIData ogi)
    {
        ogi.Joints[2].ChildCount = 1;
        ogi.Joints.Add(new TwinJoint
        {
            Index = 3, ParentIndex = 2, Id = 255, LocalTranslation = new Vector4(0, 0.5f, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1),
            WorldTranslation = new Vector4(0, 1.5f, 0, 1), AdditionalAnimationRotation = new Vector4(0, 0, 0, 1)
        });
    }

    // The warnings logged while unpacking the disc into a project
    private (TT_Lab.Project.Project Project, List<string> Warnings) UnpackHearing(FakeDisc disc)
    {
        var warnings = new List<string>();
        void Heard(string line, Log.LogType type)
        {
            if (type == Log.LogType.Warning)
            {
                lock (warnings)
                {
                    warnings.Add(line);
                }
            }
        }

        Log.LineWritten += Heard;
        try
        {
            return (Unpack(disc), warnings);
        }
        finally
        {
            Log.LineWritten -= Heard;
        }
    }

    // What the bake reads of an actor's OGI is part of what the cutscene is: another skeleton bakes it again, the matched clip on the new joints
    [Fact]
    public void AnotherSkeletonOfTheActorsOgiBakesItAgain()
    {
        var release = Release(GamePlatform.PS2);
        var project = Unpack(release.Disc);
        var data = DataOf(project);

        AddJoint(OgiOf(project));

        Assert.Null(CutsceneBaker.KeptParts(data, 0));
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(4, TwinCutscene.FromBytes(Built(project, GamePlatform.PS2)["_000_000.cts"]).InstanceTracks[0].Joints.Joints.Count);
    }

    // A kept clip is of the disc's skeleton: on another one the game would read joints' settings past the track's, the bake refuses it
    [Fact]
    public void AKeptClipOnAnotherSkeletonIsRefused()
    {
        var release = Release(GamePlatform.PS2, crossfades: true);
        var project = Unpack(release.Disc);
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(PartsOn(release.Disc), Built(project, GamePlatform.PS2));

        AddJoint(OgiOf(project));

        Assert.Null(CutsceneBaker.KeptParts(DataOf(project), 0));
        var refused = Assert.Throws<BuildException>(() => project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        Assert.Contains("clip kept at frame 0 has 3 joints", refused.Message);
    }

    // The queuing object's slot is what the track plays: emptied, the cutscene is edited and the bake refuses it
    [Fact]
    public void EmptyingTheQueuingObjectsSlotIsAnEdit()
    {
        var project = Unpack(Release(GamePlatform.PS2).Disc);
        var queuer = project.AssetManager.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.ID == ObjectId);

        ((IAsset)queuer).GetData<GameObjectData>().ModelSlots[0].Ogi = LabURI.Empty;

        Assert.Null(CutsceneBaker.KeptParts(DataOf(project), 0));
        Assert.Contains("which is empty", Assert.Throws<BuildException>(() => project.BuildFiles(GamePlatform.PS2, CancellationToken.None)).Message);
    }

    // The game reads the next part after every part of 150 frames or more, whatever the cutscene's frames say: 300 frames in parts of 150, 150
    // and 1 are three parts
    [Fact]
    public void ThePartsTheGameReadsAreTheCutscenesWhateverItsFrames()
    {
        var project = Unpack(Release(GamePlatform.PS2).Disc);
        var data = DataOf(project);
        data.Frames = 300;
        data.Actors[0].Clips = [new CutsceneClip { Animation = WalkId, Start = 0, Length = 300 }];
        var parts = CutsceneBaker.Bake(data, 7);
        Assert.Equal([150, 150, 1], parts.Select(part => (int)part.PartFrames));
        var resolver = new TT_Lab.AssetResolvers.CutsceneResolver();
        foreach (var part in parts)
        {
            part.Frames = 300;
            var bytes = part.ToBytes();
            resolver.AddPart($"{TwinCutscene.Folder}\\{TwinCutscene.FileName(7, part.Part)}", () => bytes);
        }

        var unpacked = resolver.MakeAssets(project.GlobalPackagePS2, project.Ps2Package).Single().Unpacked!;

        Assert.Null(unpacked.Problem);
        Assert.Equal(parts.Select(part => part.ToBytes()), unpacked.ReadParts());
    }

    public enum Mismatch
    {
        HeadersPart,
        HeadersNumber,
        ModelSlots
    }

    // Parts the game wouldn't read as the cutscene they're named of (a header naming another next file, a track of another slot) are kept as
    // they are, built back as the disc has them, the file named in a warning
    [Theory]
    [InlineData(Mismatch.HeadersPart)]
    [InlineData(Mismatch.HeadersNumber)]
    [InlineData(Mismatch.ModelSlots)]
    public void PartsTheGameDoesntReadAsOneCutsceneAreKeptAsTheyAre(Mismatch mismatch)
    {
        var disc = Changed(Release(GamePlatform.PS2).Disc, part =>
        {
            if (part.Part == 1)
            {
                switch (mismatch)
                {
                    case Mismatch.HeadersPart:
                        part.Part = 5;
                        break;
                    case Mismatch.HeadersNumber:
                        part.Number = 9;
                        break;
                    default:
                        part.InstanceTracks[0].ModelSlot = 3;
                        break;
                }
            }

            return part;
        });

        var (project, warnings) = UnpackHearing(disc);

        var data = DataOf(project);
        Assert.Empty(data.Actors);
        Assert.Empty(data.Camera.Shots);
        Assert.Contains(warnings, line => line.Contains("_000_001.cts", StringComparison.Ordinal) && line.Contains("keeps the disc's parts as they are", StringComparison.Ordinal));
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(PartsOn(disc), Built(project, GamePlatform.PS2));
    }

    // Parts that don't read into a cutscene (a track's channels past its values) are never made half a cutscene: kept as they are, named
    [Fact]
    public void PartsThatDontReadIntoACutsceneAreKeptAsTheyAre()
    {
        var disc = Changed(Release(GamePlatform.PS2).Disc, part =>
        {
            if (part.Part == 0)
            {
                part.InstanceTracks[0].Values.Joints[0].FrameIndex = 1000;
            }

            return part;
        });

        var (project, warnings) = UnpackHearing(disc);

        var data = DataOf(project);
        Assert.Empty(data.Actors);
        Assert.NotEmpty(data.Kept!.DataHash);
        Assert.Contains(warnings, line => line.Contains("_000_000.cts doesn't read into a cutscene", StringComparison.Ordinal));
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(PartsOn(disc), Built(project, GamePlatform.PS2));
    }

    // A command sequence's pack an object lists queuing it gives it the object and its word's music
    [Fact]
    public void ACommandSequenceQueuingItGivesItsObjectAndMusic()
    {
        var project = Unpack(Release(GamePlatform.PS2, Queuing.BySequence).Disc);

        var data = DataOf(project);
        Assert.Equal(project.AssetManager.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.ID == ObjectId).URI, data.QueuingObject);
        Assert.Equal((true, 7, true), (data.Music.HasTrack, data.Music.Track, data.Music.Loops));
    }

    // Queued by the spawn script of an instance of the object, the cutscene editor's queuing instance started at the level's start: the object
    // queues it (no object listed the graph, and the cutscene had no queuing object), and the instance's persistent flag is Plays once
    [Fact]
    public void AnInstancesSpawnScriptQueuingItGivesItsObject()
    {
        var project = Unpack(Release(GamePlatform.PS2, bySpawnScript: true).Disc);

        var data = DataOf(project);
        var queuer = project.AssetManager.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.ID == ObjectId);
        Assert.Equal(queuer.URI, data.QueuingObject);
        Assert.Equal(project.AssetManager.GetAllAssetsOf<ObjectInstance>().Single(instance => instance.References.Contains(queuer.URI)).URI, data.PreviewInstance);
        Assert.Equal((true, 7, true), (data.Music.HasTrack, data.Music.Track, data.Music.Loops));
        Assert.True(data.PlaysOnce);
        Assert.False(DataOf(Unpack(Release(GamePlatform.PS2).Disc)).PlaysOnce);
    }

    // Queued by the default chunk's scripts alone, it's the global package's, which they name it in
    [Fact]
    public void ACutsceneOnlyTheDefaultChunksScriptsQueueIsTheGlobalPackages()
    {
        var release = Release(GamePlatform.PS2, global: true);
        var project = Unpack(release.Disc);

        var cutscene = project.AssetManager.GetAllAssetsOf<Cutscene>().Single();
        Assert.Equal(RetailPackages.UriOf(GamePlatform.PS2, true), cutscene.Package);
        var graph = project.AssetManager.GetAllAssetsOf<BehaviourGraph>().Single(script => script.ID == GraphId);
        Assert.Contains("QueueObjectVideo(CUTSCENE_000);", ((IAsset)graph).GetData<BehaviourGraphData>().Graph);
        project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(PartsOn(release.Disc), Built(project, GamePlatform.PS2));
    }

    // The same disc without its cutscene's files unpacks into the same files but the cutscene's and the script naming it, which writes its number
    [Fact]
    public void ADiscWithoutCutscenesUnpacksAsItDid()
    {
        var release = Release(GamePlatform.PS2);
        var without = new FakeDisc(GamePlatform.PS2);
        _disposables.Add(without);
        var header = Path.Combine(release.Folder, "Crash6", "Crash.BH");
        foreach (var record in PS2BD.ReadRecords(header).Where(record => !record.Path.StartsWith(TwinCutscene.Folder, StringComparison.OrdinalIgnoreCase)))
        {
            without.Add(record.Path, PS2BD.ReadFile(Path.Combine(release.Folder, "Crash6", "Crash.BD"), record));
        }

        var withCutscenes = UnpackInto("With", release.Disc);
        var withoutCutscenes = UnpackInto("Without", without);

        bool IsTheCutscenesOrNamesIt(string path) =>
            ("/" + path.Replace('\\', '/')).Contains($"/{TwinCutscene.Folder}/", StringComparison.Ordinal) || path.Contains("COM_PLAY_CUTSCENE", StringComparison.Ordinal);
        var withFiles = TestFolders.Files(Path.Combine(withCutscenes, "assets"));
        var withoutFiles = TestFolders.Files(Path.Combine(withoutCutscenes, "assets"));
        Assert.Contains(withFiles.Keys, path => path.Replace('\\', '/').Contains($"/{TwinCutscene.Folder}/CUTSCENE_000", StringComparison.Ordinal));
        Assert.DoesNotContain(withoutFiles.Keys, path => ("/" + path.Replace('\\', '/')).Contains($"/{TwinCutscene.Folder}/", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(withFiles.Where(file => !IsTheCutscenesOrNamesIt(file.Key) && !file.Key.EndsWith(RetailManifest.FileName, StringComparison.Ordinal)),
            withoutFiles.Where(file => !IsTheCutscenesOrNamesIt(file.Key) && !file.Key.EndsWith(RetailManifest.FileName, StringComparison.Ordinal)));
        foreach (var package in new[] { RetailPackages.GlobalPs2, RetailPackages.Ps2 })
        {
            var manifestWith = RetailManifest.Read(Path.Combine(withCutscenes, "assets", package, RetailManifest.FileName))!;
            var manifestWithout = RetailManifest.Read(Path.Combine(withoutCutscenes, "assets", package, RetailManifest.FileName))!;
            Assert.Equal(manifestWith.Where(entry => !IsTheCutscenesOrNamesIt(entry.Key)).OrderBy(entry => entry.Key, StringComparer.Ordinal),
                manifestWithout.Where(entry => !IsTheCutscenesOrNamesIt(entry.Key)).OrderBy(entry => entry.Key, StringComparer.Ordinal));
            Assert.DoesNotContain(manifestWithout.Keys, path => ("/" + path).Contains($"/{TwinCutscene.Folder}/", StringComparison.OrdinalIgnoreCase));
        }
    }
}
