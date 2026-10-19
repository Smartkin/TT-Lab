using GlmSharp;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Providers;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;

namespace TT_Lab.Tests.Rendering;

// The viewport drags a camera zone's boxes as its volume cube, which goes from -1 to 1, while a zone box is a matrix of the unit cube
// from its corner
public sealed class CameraHandlesTests
{
    private static void AssertNear(vec3 expected, vec4 actual)
    {
        Assert.True((expected - actual.xyz).Length < 1e-4f, $"Expected {expected} but got {actual.xyz}");
    }

    [Fact]
    public void AZoneBoxIsDrawnOverItsUnitCubeAndDraggedBack()
    {
        // crgpa08's first camera box: across Z, along X, lying in the plane of normal Y
        var box = CameraZone.ToTransform([
            new Vector4(0, 1, 0, -0.613f), new Vector4(0, 0, 1, 1), new Vector4(1, 0, 0, 1), new Vector4(-5.598f, 0.613f, 5.599f, 1), new Vector4(16, 11.5f, 0, 0)
        ]);
        var converter = new CameraHandles.UnitBoxConverter();

        var transform = converter.ToTransform(box);

        var corner = box.ToGlm() * vec4.UnitW;
        var farCorner = box.ToGlm() * new vec4(1, 1, 1, 1);
        AssertNear(corner.xyz, transform * new vec4(-1, -1, -1, 1));
        AssertNear(farCorner.xyz, transform * new vec4(1, 1, 1, 1));

        // Moved up in the viewport, the box keeps its axes and sizes
        var moved = converter.ToData(mat4.Translate(0, 2, 0) * transform).ToGlm();
        AssertNear(corner.xyz + new vec3(0, 2, 0), moved * vec4.UnitW);
        AssertNear(farCorner.xyz + new vec3(0, 2, 0), moved * new vec4(1, 1, 1, 1));
        AssertNear(box.ToGlm().Column0.xyz, moved.Column0);
        AssertNear(box.ToGlm().Column2.xyz, moved.Column2);
    }
}
