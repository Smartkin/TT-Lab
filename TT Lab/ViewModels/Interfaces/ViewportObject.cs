using System;
using System.Collections.Generic;
using System.Linq;
using GlmSharp;
using TT_Lab.Assets;
using TT_Lab.Extensions;
using TT_Lab.Rendering;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.ViewModels.Interfaces;

/// <summary>
/// What the viewport can show or hide separately, the layers its toolbar ticks (<see cref="ViewportObject.Category"/>)
/// </summary>
public enum ViewportObjectCategory
{
    /// <summary>
    /// Everything else: a plugin's objects unless they're of a layer below
    /// </summary>
    Other,
    /// <summary>
    /// The scenery's placed meshes and LODs
    /// </summary>
    Scenery,
    /// <summary>
    /// The dynamic scenery's models
    /// </summary>
    DynamicScenery,
    /// <summary>
    /// The dynamic scenery's models' boxes
    /// </summary>
    DynamicSceneryBounds,
    /// <summary>
    /// The chunk's collision
    /// </summary>
    Collision,
    /// <summary>
    /// The chunk's sky
    /// </summary>
    Skydome,
    /// <summary>
    /// The sceneries of the chunks it links
    /// </summary>
    LinkedScenery,
    /// <summary>
    /// Object instances
    /// </summary>
    Instances,
    /// <summary>
    /// Triggers
    /// </summary>
    Triggers,
    /// <summary>
    /// Cameras
    /// </summary>
    Cameras,
    /// <summary>
    /// Cameras' points, paths, splines, boxes and arenas
    /// </summary>
    CameraPaths,
    /// <summary>
    /// Positions
    /// </summary>
    Positions,
    /// <summary>
    /// Paths
    /// </summary>
    Paths,
    /// <summary>
    /// AI positions
    /// </summary>
    AiPositions,
    /// <summary>
    /// AI paths
    /// </summary>
    AiPaths,
    /// <summary>
    /// Particle emitters
    /// </summary>
    Particles,
    /// <summary>
    /// Chunk links' load walls
    /// </summary>
    LoadWalls,
    /// <summary>
    /// Chunk links' hulls
    /// </summary>
    LinkHulls,
    /// <summary>
    /// The scenery's lights
    /// </summary>
    Lights,
    /// <summary>
    /// The scenery's root cell
    /// </summary>
    SceneryBounds,
}

/// <summary>
/// What a chunk's viewport edits: the instances and the resources' parts, or the scenery's placed meshes and its collision
/// </summary>
public enum ViewportEditMode
{
    /// <summary>
    /// The instances and the resources' parts, a plugin's objects among them
    /// </summary>
    Instances,
    /// <summary>
    /// The scenery's placed meshes and its collision
    /// </summary>
    Scenery
}

/// <summary>
/// Takes the gizmo's drags of an object itself, for what isn't a transform in the data (the selected triangles of a collision)
/// (<see cref="ViewportObject.TransformTarget"/>). Called on the UI thread
/// </summary>
public interface IViewportTransformTarget
{
    /// <summary>
    /// Where the drag has got to, the transform from where it started
    /// </summary>
    void Preview(mat4 transform);

    /// <summary>
    /// The drag ended where it got to
    /// </summary>
    void Commit();

    /// <summary>
    /// The drag was given up on, nothing of it stays
    /// </summary>
    void Cancel();
}

/// <summary>
/// Turns data kept in a matrix that isn't a transform, like the corners of a load wall, into its object's transform and back
/// (<see cref="ViewportObject.TransformConverter"/>)
/// </summary>
public interface ITransformConverter
{
    /// <summary>
    /// The object's transform of the node's matrix
    /// </summary>
    mat4 ToTransform(Matrix4 data);

    /// <summary>
    /// The node's matrix of the object's transform, what a drag sets
    /// </summary>
    Matrix4 ToData(mat4 transform);
}

/// <summary>
/// Turns a value kept in a position node that isn't the object's position, like the radius a handle's distance stands for, into where
/// the object is and back (<see cref="ViewportObject.PositionConverter"/>)
/// </summary>
public interface IPositionConverter
{
    /// <summary>
    /// Where the object is of the node's value
    /// </summary>
    vec3 ToPosition(object? data);

    /// <summary>
    /// The node's value of where the object is, what a drag sets
    /// </summary>
    object ToData(vec3 position);
}

/// <summary>
/// Turns a value kept in a rotation node that isn't Euler angles, like the direction a light shines along, into the object's rotation and
/// back (<see cref="ViewportObject.RotationConverter"/>)
/// </summary>
public interface IRotationConverter
{
    /// <summary>
    /// The object's rotation of the node's value
    /// </summary>
    quat ToRotation(object? data);

    /// <summary>
    /// The node's value of the object's rotation, what a drag sets
    /// </summary>
    object ToData(quat rotation);
}

/// <summary>
/// What a viewport shows of a model, made by its provider (<see cref="Rendering.Providers.ViewportObjectProvider{TModel}"/>): the rendered
/// object, the document's nodes the gizmo edits (<see cref="Position"/>, <see cref="Rotation"/>, <see cref="Scale"/> or <see cref="Transform"/>),
/// the layer it's in, and what else its visuals use (<see cref="RenderDependencies"/>, <see cref="Refresh"/>)
/// </summary>
/// <remarks>
/// A drag sets the nodes, a step of the document's history, and a node changed anywhere else (the inspector, undo) moves the object again.
/// Values are in the game's space: a position node holds a <c>Vector3</c> (a <c>Vector4</c> keeps its W), a rotation node Euler angles in
/// degrees as a <c>Vector3</c>, a transform node a <c>Matrix4</c>, unless a converter says otherwise.
/// </remarks>
/// <param name="Render">The rendered object, a <see cref="Rendering.Providers.ViewportVisuals"/> one</param>
/// <param name="DocumentName">A name unique in the scene, the property's path is one</param>
/// <param name="Property">The node of the model it's of (the provider's), what's inspected when it's selected</param>
/// <param name="UserData">Anything of the provider's own</param>
public sealed record ViewportObject(EditableObject Render, string DocumentName, PropertyNode Property, object? UserData = null)
{
    /// <summary>
    /// The node of where the object stands, which moving it with the gizmo sets; none when it isn't moved
    /// </summary>
    public PropertyNode? Position { get; init; }

    /// <summary>
    /// Set when the Position node holds something else than the object's position. Such objects are handles of something the object
    /// they belong to has, they're picked on their own and never moved to the cursor with it
    /// </summary>
    public IPositionConverter? PositionConverter { get; init; }

    /// <summary>
    /// The node of how the object is turned, which turning it with the gizmo sets; none when it isn't turned
    /// </summary>
    public PropertyNode? Rotation { get; init; }

    /// <summary>
    /// Set when the Rotation node holds something else than Euler angles in degrees
    /// </summary>
    public IRotationConverter? RotationConverter { get; init; }

    /// <summary>
    /// The node of how the object is scaled, which scaling it with the gizmo sets; none when it isn't scaled
    /// </summary>
    public PropertyNode? Scale { get; init; }

    /// <summary>
    /// The node of the object's whole transform, a matrix, in place of the three above
    /// </summary>
    public PropertyNode? Transform { get; init; }

    /// <summary>
    /// Set when the Transform node's matrix is something else than the object's transform
    /// </summary>
    public ITransformConverter? TransformConverter { get; init; }

    /// <summary>
    /// The layer it's shown and hidden with, <see cref="ViewportObjectCategory.Other"/> by default
    /// </summary>
    public ViewportObjectCategory Category { get; init; }

    /// <summary>
    /// The edit mode it's picked in, objects of the other mode aren't
    /// </summary>
    public ViewportEditMode Mode { get; init; } = ViewportEditMode.Instances;

    /// <summary>
    /// What the inspector shows when it gets selected instead of the resource it belongs to, a placed mesh shows only itself
    /// </summary>
    public PropertyNode? InspectorRoot { get; init; }

    /// <summary>
    /// Takes the gizmo's drags itself instead of the transform nodes
    /// </summary>
    public IViewportTransformTarget? TransformTarget { get; init; }

    /// <summary>
    /// Part of what the object belongs to that the inspector brings into view when it gets selected, a point of a path for example
    /// </summary>
    public PropertyNode? InspectorFocus { get; init; }

    /// <summary>
    /// Element of a list the object stands for (an emitter of the chunk's particles, a point of a path, a link to another chunk),
    /// duplicating the object puts a copy of it right after it. Objects without one are duplicated as the whole resource
    /// </summary>
    public PropertyNode? DuplicatedElement { get; init; }

    /// <summary>
    /// Kept up to date by the editor that made it (a cutscene's actors and camera): changes of the document neither move nor rebuild it
    /// </summary>
    internal bool IsKeptByItsEditor { get; init; }

    /// <summary>
    /// What a drag of it is named in the history, its asset's name or the document name without one
    /// </summary>
    internal string? StepName { get; init; }

    /// <summary>
    /// Anything the visuals depend on besides the transform. A link stands for what it links as well, wherever that gets changed (an
    /// instance's object through another instance's link or in its own editor)
    /// </summary>
    public IReadOnlyList<PropertyNode> RenderDependencies { get; init; } = [];

    /// <summary>
    /// Whether one of the render dependencies links the asset
    /// </summary>
    internal bool Links(LabURI? asset)
    {
        return asset != null && asset != LabURI.Empty && RenderDependencies.Any(dependency => dependency.PropertyType == typeof(LabURI) && dependency.GetValue() is LabURI link && link == asset);
    }

    /// <summary>
    /// Updates the visuals after any of the render dependencies changed. Gets called on the UI thread, returns false when the objects of
    /// the resource have to be created from scratch instead
    /// </summary>
    public Func<bool>? Refresh { get; init; }

    /// <summary>
    /// Whether its visuals are made of the asset's data (an instance's model, the sky, a linked chunk's scenery): that data replaced whole
    /// in another document (a model Blender wrote), it's made again
    /// </summary>
    public Func<LabURI, bool>? Draws { get; init; }

    // What the inspector doesn't let be edited can't be dragged either, like the load wall of a link that doesn't use it
    internal bool IsTransformSupported(TransformMode mode)
    {
        if (TransformTarget != null)
        {
            return true;
        }

        if (Transform != null)
        {
            return !Transform.IsReadOnly;
        }

        var node = mode switch
        {
            TransformMode.TRANSLATE => Position,
            TransformMode.ROTATE => Rotation,
            TransformMode.SCALE => Scale,
            _ => null,
        };
        return node is { IsReadOnly: false };
    }

    internal mat4 GetTransformFromData(Matrix4 data)
    {
        return TransformConverter?.ToTransform(data) ?? data.ToGlm();
    }

    /// <summary>
    /// The value a position node takes for a point: its own kind of vector, a Vector4 keeping its W (a camera's points)
    /// </summary>
    internal static object PositionValue(PropertyNode node, vec3 position)
    {
        if (node.GetValue() is Twinsanity.TwinsanityInterchange.Common.Vector4 previous)
        {
            return new Twinsanity.TwinsanityInterchange.Common.Vector4(position.x, position.y, position.z, previous.W);
        }

        return new Twinsanity.TwinsanityInterchange.Common.Vector3(position.x, position.y, position.z);
    }

    /// <summary>
    /// The value the position node takes for the object standing at a point
    /// </summary>
    internal object PositionData(vec3 position)
    {
        return PositionConverter?.ToData(position) ?? PositionValue(Position!, position);
    }

    /// <summary>
    /// The value the rotation node takes for the object turned so
    /// </summary>
    internal object RotationData(quat rotation)
    {
        if (RotationConverter != null)
        {
            return RotationConverter.ToData(rotation);
        }

        var degrees = rotation.ToEulerDegrees();
        return new Twinsanity.TwinsanityInterchange.Common.Vector3(degrees.x, degrees.y, degrees.z);
    }

    internal Matrix4 GetDataFromTransform(mat4 transform)
    {
        return TransformConverter?.ToData(transform) ?? transform.ToTwin();
    }
}
