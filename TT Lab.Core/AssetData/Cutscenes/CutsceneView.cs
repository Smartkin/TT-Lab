using System;
using GlmSharp;
using TT_Lab.Extensions;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.AssetData.Cutscenes;

/// <summary>
/// Where a cutscene's tracks are in the world and what its camera shows (the decomp's <c>PlayInstanceTrackFrame</c> and
/// <c>PlayCameraTrackFrame</c>): a track's matrix is its turn (about X, then Y, then Z, <c>GetRotationXYZ</c>) and its place, times the queuing
/// instance's matrix; the camera looks along its turn's Z with its Y up and its X to the right of the game's frame, through the game's lens
/// (<c>RenderView::SetProjection</c>: the field of view from the frame's top to its bottom, on the PAL screen's 4:3). TT Lab draws the game's
/// space as it is and mirrors the frame it shows, its cameras look down their -Z: a game camera's view is its matrix turned half a turn
/// about its Y
/// </summary>
internal static class CutsceneView
{
    public const Single GameAspect = 4.0f / 3.0f;
    private static readonly mat4 HalfTurnAboutY = quat.FromAxisAngle(MathF.PI, vec3.UnitY).ToMat4;

    /// <summary>
    /// The queuing instance's matrix: where it stands, turned like it (degrees about X, then Y, then Z)
    /// </summary>
    public static mat4 OriginOf(Vector3 position, Vector3 rotationDegrees)
    {
        return mat4.Translate(position.X, position.Y, position.Z) * new quat(new vec3(glm.Radians(rotationDegrees.X), glm.Radians(rotationDegrees.Y), glm.Radians(rotationDegrees.Z))).ToMat4;
    }

    /// <summary>
    /// A track's matrix in the world: turned (radians about X, then Y, then Z) and placed in the queuing instance's space
    /// </summary>
    public static mat4 PlaceOf(mat4 origin, vec3 position, vec3 turns)
    {
        return origin * mat4.Translate(position) * new quat(turns).ToMat4;
    }

    /// <summary>
    /// The transform of TT Lab's camera (looking down its -Z, its X the mirrored frame's left) that shows what the game's camera of the matrix
    /// shows
    /// </summary>
    public static mat4 ViewOf(mat4 gameCamera) => gameCamera * HalfTurnAboutY;

    /// <summary>
    /// The game's camera matrix showing what TT Lab's camera of the transform shows
    /// </summary>
    public static mat4 GameCameraOf(mat4 view) => view * HalfTurnAboutY;

    /// <summary>
    /// What TT Lab's camera needs to show the game's lens in a viewport of the size: the field of view from the viewport's top to its bottom
    /// (radians) and the game's 4:3 frame in it (left, top, width, height in the viewport's pixels), the largest one that fits in the middle
    /// </summary>
    public static (Single FieldOfView, vec4 Frame) LensOf(Single fieldOfView, vec2 viewport)
    {
        var width = Math.Max(viewport.x, 1.0f);
        var height = Math.Max(viewport.y, 1.0f);
        if (width / height >= GameAspect)
        {
            var frameWidth = height * GameAspect;
            return (fieldOfView, new vec4((width - frameWidth) / 2, 0, frameWidth, height));
        }

        var frameHeight = width / GameAspect;
        var tall = 2.0f * MathF.Atan(MathF.Tan(fieldOfView / 2) * height / frameHeight);
        return (tall, new vec4(0, (height - frameHeight) / 2, width, frameHeight));
    }

    /// <summary>
    /// A track's values (its place and its turns in degrees) of where it is in the world: the matrix taken into the queuing instance's space,
    /// each turn the one of the two sets of angles closest to <paramref name="nearTurns"/> a whole number of turns from it
    /// </summary>
    public static (vec3 Position, vec3 Turns) ValuesOf(mat4 origin, mat4 world, vec3 nearTurns)
    {
        var local = origin.Inverse * world;
        var rotation = quat.FromMat3(new mat3(local)).Normalized;
        var angles = rotation.ToEulerDegrees();
        var other = new vec3(angles.x + 180.0f, 180.0f - angles.y, angles.z + 180.0f);
        var first = Near(angles, nearTurns);
        var second = Near(other, nearTurns);
        var turns = (first - nearTurns).Length <= (second - nearTurns).Length ? first : second;
        return (local.Column3.xyz, turns);
    }

    private static vec3 Near(vec3 angles, vec3 near) => new(NearAngle(angles.x, near.x), NearAngle(angles.y, near.y), NearAngle(angles.z, near.z));

    private static Single NearAngle(Single angle, Single near) => angle + 360.0f * MathF.Round((near - angle) / 360.0f);
}
