using System;
using System.Collections.Generic;
using System.Linq;
using GlmSharp;
using TT_Lab.Extensions;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;

namespace TT_Lab.AssetData.Instance;

/// <summary>
/// What a camera's subtypes derive from their geometry (TT Lab's CameraHandles make the viewport handles that edit it)
/// </summary>
internal static class CameraGeometry
{
    /// <summary>
    /// The geometry the derived values and handles depend on: the points, the boxes or the matrices, with the kind of camera
    /// </summary>
    internal sealed record Shape(Type? Kind, float[] Values, int Count);

    public static Shape Snapshot(CameraSubBase? camera)
    {
        return camera switch
        {
            null => new Shape(null, [], 0),
            CameraPath path => new Shape(typeof(CameraPath), Flatten(path.PathPoints), path.PathPoints.Count),
            CameraSpline spline => new Shape(typeof(CameraSpline), Flatten(spline.Samples), spline.Samples.Count),
            BossCamera boss => new Shape(typeof(BossCamera), Flatten(Columns(boss.WorldToArena).Concat(Columns(boss.ArenaToWorld))), 1),
            CameraZone zone => new Shape(typeof(CameraZone), Flatten(zone.CameraBox.Concat(zone.TargetBox)), 2),
            CameraLine line => new Shape(typeof(CameraLine), Flatten([line.LineStart, line.LineEnd]), 2),
            CameraLine2 line => new Shape(typeof(CameraLine2), Flatten([line.LineStart, line.LineEnd]), 2),
            CameraPoint point => new Shape(typeof(CameraPoint), Flatten([point.Point]), 1),
            CameraPoint2 point => new Shape(typeof(CameraPoint2), Flatten([point.Point]), 1),
            _ => new Shape(camera.GetType(), [], 0),
        };
    }

    public static bool SameSnapshot(Shape a, Shape b) => a.Kind == b.Kind && a.Values.AsSpan().SequenceEqual(b.Values);

    public static bool SameLayout(Shape a, Shape b) => a.Kind == b.Kind && a.Count == b.Count;

    /// <summary>
    /// Works out what the game stores next to the geometry: a path's parameters, a spline's tangents, step and parameters, the boss
    /// camera's other matrix from the one that changed
    /// </summary>
    public static void UpdateDerived(CameraSubBase camera, Shape? previous)
    {
        switch (camera)
        {
            case CameraPath path:
            {
                var points = path.PathPoints.Select(point => new vec3(point.X, point.Y, point.Z)).ToArray();
                var stepLength = PathParameters.FindStepLength(path.ArcLengths, path.InverseSteps, path.ArcLengths.Count) ?? PathParameters.DefaultStepLength;
                (path.ArcLengths, path.InverseSteps) = PathParameters.Create(points, stepLength);
                break;
            }
            case CameraSpline spline:
                UpdateSpline(spline);
                break;
            case BossCamera boss:
            {
                // The game uses each matrix as the other's inverse, the arena's own matrix is the one edited (World To Arena follows it
                // in the inspector too, ForeignPropertyAttributes)
                var arenaToWorld = boss.ArenaToWorld.ToGlm();
                var previousArenaToWorld = previous?.Values.Length >= 32 ? Matrix(previous.Values.AsSpan(16, 16)) : (mat4?)null;
                if ((previousArenaToWorld == null || !Same(previousArenaToWorld.Value, arenaToWorld)) && MathF.Abs(arenaToWorld.Determinant) > 1e-12f)
                {
                    boss.WorldToArena = arenaToWorld.Inverse.ToTwin();
                }

                break;
            }
        }
    }

    // A sample's W is a word of values (the decomp's CameraSplineCamera::SampleWord): bit 24 passes over the sample, else bits 8-23
    // are an offset along the curve and bits 0-7 a share of the way toward the target, taken between the samples that have them.
    // A W of 0 reads an offset of -50 units and a share of -5, and an end passing over reads the same past it
    public const UInt32 InBetweenSample = SplineSampleWord.Passes;
    public const UInt32 NeutralKeySample = SplineSampleWord.NeutralKey;

    // The samples stay where they were put, the tangents point along the curve through them, the segments' lengths are the chords
    // (the game's lengths are, its samples lie a step apart) and every segment keeps taking the steps it took
    private static void UpdateSpline(CameraSpline spline)
    {
        KeepSampleWords(spline);
        var points = spline.Samples.Select(point => new vec3(point.X, point.Y, point.Z)).ToArray();
        var segments = Math.Max(points.Length - 1, 0);
        var tangents = new List<Vector4>(points.Length);
        for (var i = 0; i < points.Length; i++)
        {
            var from = points[Math.Max(i - 1, 0)];
            var to = points[Math.Min(i + 1, points.Length - 1)];
            var tangent = (to - from).LengthSqr > 1e-12f ? (to - from).Normalized : vec3.UnitZ;
            tangents.Add(new Vector4(tangent.x, tangent.y, tangent.z, 1));
        }

        var lengths = new float[segments];
        var total = 0.0f;
        for (var i = 0; i < segments; i++)
        {
            total += (points[i + 1] - points[i]).Length;
            lengths[i] = total;
        }

        var stepLength = PathParameters.FindStepLength(spline.ArcLengths, spline.InverseSteps, spline.ArcLengths.Count) ?? PathParameters.DefaultStepLength;
        var inverseSteps = new List<Single>(segments);
        for (var i = 0; i < segments; i++)
        {
            var length = lengths[i] - (i > 0 ? lengths[i - 1] : 0.0f);
            inverseSteps.Add(1.0f / PathParameters.GetSteps(length, stepLength));
        }

        spline.Tangents = tangents;
        spline.ArcLengths = [..lengths];
        spline.InverseSteps = inverseSteps;
        spline.StepLength = segments > 0 ? total / segments : spline.StepLength;
    }

    // New samples (W 0) pass over, the ends have values like on every spline of the game
    private static void KeepSampleWords(CameraSpline spline)
    {
        var samples = spline.Samples;
        for (var i = 0; i < samples.Count; i++)
        {
            var isEnd = i == 0 || i == samples.Count - 1;
            var word = BitConverter.SingleToUInt32Bits(samples[i].W);
            if (word == 0 || (isEnd && (word & InBetweenSample) != 0))
            {
                samples[i].W = BitConverter.UInt32BitsToSingle(isEnd ? NeutralKeySample : InBetweenSample);
            }
        }
    }

    private static float[] Flatten(IEnumerable<Vector4> vectors) => vectors.SelectMany(vector => new[] { vector.X, vector.Y, vector.Z, vector.W }).ToArray();

    private static IEnumerable<Vector4> Columns(Matrix4 matrix) => [matrix.Column1, matrix.Column2, matrix.Column3, matrix.Column4];

    private static mat4 Matrix(ReadOnlySpan<float> values)
    {
        return new mat4(new vec4(values[0], values[1], values[2], values[3]), new vec4(values[4], values[5], values[6], values[7]),
            new vec4(values[8], values[9], values[10], values[11]), new vec4(values[12], values[13], values[14], values[15]));
    }

    private static bool Same(mat4 a, mat4 b)
    {
        for (var i = 0; i < 16; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }
}
