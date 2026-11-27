using GlmSharp;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Rendering;
using Vector3 = Twinsanity.TwinsanityInterchange.Common.Vector3;

namespace TT_Lab.Tests.Rendering;

// Looking through a cutscene's camera shows what the game shows: the camera looks along its turn's Z, its Y up, its X on the right of the
// frame shown (TT Lab's is mirrored), and the game's lens spans the 4:3 frame fitted in the viewport, however wide or tall
public sealed class CutsceneLensTests
{
    private static FrameCamera LookThrough(mat4 gameCamera, float fieldOfView, vec2 viewport)
    {
        var (fovY, _) = CutsceneView.LensOf(fieldOfView, viewport);
        return new FrameCamera(CutsceneView.ViewOf(gameCamera), mat4.Perspective(fovY, viewport.x / viewport.y, 0.05f, 1000.0f), viewport, fovY);
    }

    private static mat4 Camera(float yawDegrees, float pitchDegrees)
    {
        var origin = CutsceneView.OriginOf(new Vector3(4, 0, -2), new Vector3(0, 30, 0));
        return CutsceneView.PlaceOf(origin, new vec3(1, 2, 3), new vec3(glm.Radians(pitchDegrees), glm.Radians(yawDegrees), 0));
    }

    [Theory]
    [InlineData(1600, 900)]
    [InlineData(800, 1200)]
    public void TheCameraLooksAlongItsZWithItsXOnTheShownRight(int width, int height)
    {
        var viewport = new vec2(width, height);
        var camera = Camera(40, 10);
        var frame = LookThrough(camera, glm.Radians(45.0f), viewport);
        var eye = camera.Column3.xyz;
        var ahead = camera.Column2.xyz;

        Assert.True(frame.WorldToScreen(eye + ahead * 10, out var middle));
        Assert.Equal(width / 2.0f, middle.x, 2);
        Assert.Equal(height / 2.0f, middle.y, 2);
        Assert.True(frame.WorldToScreen(eye + ahead * 10 + camera.Column0.xyz, out var right));
        Assert.True(right.x > middle.x + 1);
        Assert.True(frame.WorldToScreen(eye + ahead * 10 + camera.Column1.xyz, out var up));
        Assert.True(up.y < middle.y - 1);
    }

    // The game's frustum edges land on the 4:3 frame's: its top at the field of view's half above the middle, its sides 4:3 wider
    [Theory]
    [InlineData(1600, 900, 45)]
    [InlineData(800, 1200, 45)]
    [InlineData(1024, 768, 60)]
    public void TheGamesLensSpansTheFrame(int width, int height, float fieldOfViewDegrees)
    {
        var viewport = new vec2(width, height);
        var fieldOfView = glm.Radians(fieldOfViewDegrees);
        var camera = Camera(-70, -5);
        var frame = LookThrough(camera, fieldOfView, viewport);
        var (_, box) = CutsceneView.LensOf(fieldOfView, viewport);
        var eye = camera.Column3.xyz;
        var ahead = camera.Column2.xyz * 10;
        var half = MathF.Tan(fieldOfView / 2) * 10;

        Assert.True(frame.WorldToScreen(eye + ahead + camera.Column1.xyz * half, out var top));
        Assert.Equal(box.y, top.y, 1);
        Assert.True(frame.WorldToScreen(eye + ahead + camera.Column0.xyz * half * CutsceneView.GameAspect, out var side));
        Assert.Equal(box.x + box.z, side.x, 1);
        Assert.Equal(4.0f / 3.0f, box.z / box.w, 4);
    }

    // What the fly camera sees keyed back as the shot that shows it
    [Fact]
    public void AViewIsTheShotThatShowsIt()
    {
        var origin = CutsceneView.OriginOf(new Vector3(4, 0, -2), new Vector3(0, 30, 0));
        var view = FlyCamera.Look(mat4.Translate(3, 1, 8), glm.Radians(25.0f), glm.Radians(-12.0f));

        var (position, turns) = CutsceneView.ValuesOf(origin, CutsceneView.GameCameraOf(view), vec3.Zero);
        var shown = CutsceneView.ViewOf(CutsceneView.PlaceOf(origin, position, turns * (MathF.PI / 180)));

        Assert.True((shown.Column0 - view.Column0).Length < 1e-4f, $"{shown.Column0} is not {view.Column0}");
        Assert.True((shown.Column1 - view.Column1).Length < 1e-4f, $"{shown.Column1} is not {view.Column1}");
        Assert.True((shown.Column2 - view.Column2).Length < 1e-4f, $"{shown.Column2} is not {view.Column2}");
        Assert.True((shown.Column3 - view.Column3).Length < 1e-4f, $"{shown.Column3} is not {view.Column3}");
    }
}
