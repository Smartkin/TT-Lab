using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets.Instance;
using TT_Lab.Extensions;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace TT_Lab.Tests.Assets;

// A boss camera's world to arena matrix is its arena to world matrix's inverse (the game uses each as the other's): the inspector and the
// geometry's derived values keep them so, values put together of layers (a mod turning the arena over another's move of it) are read as they
// are and needn't be, and the build writes the inverse next to the arena's matrix then, like a chunk link's object matrix
[Collection(ProjectCollection.Name)]
public sealed class BossCameraMatrixTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly TestAssets _assets;

    public BossCameraMatrixTests()
    {
        _assets = new TestAssets(_project);
    }

    public void Dispose() => _project.Dispose();

    private static bool AreInverse(Matrix4 first, mat4 second) => (first.ToGlm() * second - mat4.Identity).Values1D.All(value => MathF.Abs(value) < 1e-4f);

    [Fact]
    public void TheBuildWritesTheArenaMatricesInverse()
    {
        var camera = _project.Add(new Camera { Chunk = "default", LayoutID = 4 }, "Camera");
        var turned = mat4.Translate(10, 0, 5) * mat4.RotateY(0.5f);
        var boss = new BossCamera { Orbit = new Vector4(35, 65, 2, 0), ArenaToWorld = turned.ToTwin(), WorldToArena = turned.Inverse.ToTwin() };
        var layered = new CameraData(camera);
        layered.PopulateFrom(new CameraData(camera) { CameraPositioning = boss }.GetStringified());
        // One layer's turned arena with the world to arena matrix of another layer's move of it
        ((BossCamera)layered.CameraPositioning!).WorldToArena = mat4.Translate(-20, 0, 0).ToTwin();
        var read = new CameraData(camera);
        read.PopulateFrom(layered.GetStringified());
        camera.SetData(read);

        var written = (BossCamera)((ITwinCamera)read.Export(_assets.Factory)).CameraPositioning;

        Assert.True(AreInverse(written.WorldToArena, turned));
        // The data keeps what it was read with
        Assert.Equal(-20f, ((BossCamera)read.CameraPositioning!).WorldToArena.Column4.X);

        // The game's pairs are inverses but for rounding: theirs are written as they are
        var rounded = turned.Inverse;
        rounded.m30 += 2e-5f;
        ((BossCamera)read.CameraPositioning!).WorldToArena = rounded.ToTwin();
        written = (BossCamera)((ITwinCamera)read.Export(_assets.Factory)).CameraPositioning;
        Assert.Equal(rounded.m30, written.WorldToArena.Column4.X);
    }
}
