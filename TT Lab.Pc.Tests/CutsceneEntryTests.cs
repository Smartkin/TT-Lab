using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Extensions;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;

namespace TT_Lab.Pc.Tests;

// A cutscene is its parts' files at the game's paths of its number (CutScene/_nnn_ppp.cts), the bytes a build writes
[Collection(ProjectCollection.Name)]
public sealed class CutsceneEntryTests : IDisposable
{
    private readonly PackagedProject _project = new("beach");

    public void Dispose() => _project.Dispose();

    private Cutscene AddCutscene(string name, uint id, int frames, Action<CutsceneData>? change = null)
    {
        var ogi = _project.Test.Add(new OGI(), $"{name} Model", id, _project.Project.BasePackage);
        ogi.SetData(new OGIData(ogi)
        {
            Joints = Enumerable.Range(0, 2).Select(index => new TwinJoint
            {
                Index = (byte)index, ParentIndex = (byte)(index == 0 ? 255 : 0), Id = 255, LocalTranslation = new Vector4(0, index, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1),
                WorldTranslation = new Vector4(0, index, 0, 1), AdditionalAnimationRotation = new Vector4(0, 0, 0, 1)
            }).ToList(),
            Animations = [new AnimationData { ID = 1, Name = "Wave", TotalFrames = 20, DefaultFPS = 25, MainAnimation = TestAnimations.CreateTwinAnimation(20, 2) }]
        });
        var queuing = _project.AddObject($"{name}_QUEUER", id + 0x10, data => data.ModelSlots.Add(new ModelSlot { Ogi = ogi.URI }), _project.Project.BasePackage);
        var cutscene = _project.Test.Add(new Cutscene(), name, 0, _project.Project.BasePackage);
        var cutsceneData = new CutsceneData(cutscene)
        {
            Frames = frames,
            QueuingObject = queuing.URI,
            Actors = [new CutsceneActor { Ogi = ogi.URI, Clips = [new CutsceneClip { Animation = 1, Length = 20 }] }],
            Camera = new CutsceneCamera { Shots = [new CutsceneShot { Z = CutsceneChannel.Of(-4) }] }
        };
        change?.Invoke(cutsceneData);
        cutscene.SetData(cutsceneData);
        return cutscene;
    }

    [Fact]
    public void ACutscenesPartsAreAtTheGamesPathsOfItsNumber()
    {
        var intro = AddCutscene("INTRO", 0x50, 200);
        var outro = AddCutscene("OUTRO", 0x51, 40);

        var package = _project.Saved();

        Assert.Equal(["CutScene/_000_000.cts", "CutScene/_000_001.cts", "CutScene/_001_000.cts"], package.Entries.Keys.Where(path => path.StartsWith("CutScene/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        var parts = CutsceneBaker.PartFiles(((IAsset)intro).GetData<CutsceneData>(), 0);
        Assert.Equal(parts[0], package.Bytes("CutScene/_000_000.cts"));
        Assert.Equal(parts[1], package.Bytes("CutScene/_000_001.cts"));
        var read = TwinCutscene.FromBytes(package.Bytes("CutScene/_001_000.cts"));
        Assert.Equal((1, 40, 0), ((int)read.Number, (int)read.Frames, (int)read.Part));
        var entry = package.Index.Entries.Single(candidate => candidate.Path == "CutScene/_000_001.cts");
        Assert.Equal((PcKinds.Cutscene, 0u), (entry.Kind, entry.Ids.Single()));
        Assert.Equal([intro.URI.ToString()], entry.Uris.Keys);
        Assert.Equal(1u, package.Index.Entries.Single(candidate => candidate.Path == "CutScene/_001_000.cts").Ids.Single());
        Assert.Equal(3, package.Counts[PcKinds.Cutscene]);
        Assert.NotNull(outro);
    }

    [Fact]
    public void ACutsceneTheGameCantPlayIsAProblem()
    {
        var broken = AddCutscene("BROKEN", 0x52, 40, data => data.Camera.Shots.Clear());

        _project.Save();
        var package = _project.Make();

        Assert.Contains(package.Problems, problem => problem.Contains(broken.URI) && problem.Contains("no shot"));
        Assert.DoesNotContain(package.Entries.Keys, path => path.StartsWith("CutScene/", StringComparison.Ordinal));
    }
}
