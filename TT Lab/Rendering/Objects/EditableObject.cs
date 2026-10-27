using System;
using GlmSharp;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Buffers;
using TT_Lab.Rendering.Objects.Gizmo;
using TT_Lab.Rendering.Scene;

namespace TT_Lab.Rendering.Objects;

/// <summary>
/// An object of a viewport's scene that can be picked, selected and moved with the gizmo: what a viewport object
/// (<see cref="ViewModels.Interfaces.ViewportObject"/>) renders. <see cref="Providers.ViewportVisuals"/> makes them for plugins, at the
/// origin for the provider to place
/// </summary>
public class EditableObject : Renderable
{
    // The box's least thickness: a ray never hits a box without volume, and flat models have one (the beach's butterflies have no height)
    private const float MinimumBoxSize = 0.01f;

    internal virtual bool IsSelectable { get; init; } = true;

    private protected vec3 Pos = new();
    private protected vec3 Rot = new();
    private protected vec3 Scl;
    internal vec3 Size;
    internal vec3 Offset;
    private protected bool Selected;
    private quat _orientation = quat.Identity;
    private readonly Renderable? _visual;
    /// <summary>
    /// Whether it's selected in its scene
    /// </summary>
    public bool IsSelected => Selected;
    internal vec4 SelectedColor { get; set; } = new(0.3f, 0.3f, 0.3f, 1.0f);
    internal vec4 UnselectedColor { get; set; } = new(1.0f, 1.0f, 1.0f, 1.0f);

    internal EditableObject(RenderContext context, Renderable? visual, string name, vec3 offset = new(), vec3 size = new()) : base(context, name)
    {
        if (size == vec3.Zero)
        {
            size = vec3.Ones;
        }
        Selected = false;
        Size = size;
        Offset = offset;
        Scl = vec3.Ones;
        _visual = visual;

        if (visual != null)
        {
            AddChild(visual);
        }
    }

    internal void Init()
    {
        InitSceneTransform();
        _orientation = new quat(Rot);
        SetInitialPosition(Pos);
        SetInitialRotation(_orientation);
        SetInitialScale(Scl);
        UpdateSceneTransform();
    }

    internal quat Orientation => _orientation;

    /// <summary>
    /// Whether the object's model turns to the camera, a placed model with a billboard's shader (<see cref="BillboardTurn"/>)
    /// </summary>
    internal bool TurnsToCamera => _visual switch
    {
        Mesh mesh => mesh.Turn == InstanceBuffer.BillboardTurn,
        LodVisual lod => lod.Turn == InstanceBuffer.BillboardTurn,
        _ => false,
    };

    /// <summary>
    /// Where the object's model is drawn seen from a place: its transform, turned to the place when the model turns to the camera
    /// </summary>
    internal mat4 DrawnTransformFrom(vec3 eye)
    {
        var world = WorldTransform;
        return TurnsToCamera ? world * new mat4(BillboardTurn.Of(world, eye)) : world;
    }

    /// <summary>
    /// Where the object's box used for picking and outlining its selection is, maps the cube from -1 to 1 onto it
    /// </summary>
    internal virtual mat4 GetBoundsTransform()
    {
        var halfSize = vec3.Max(vec3.Abs(Size), new vec3(MinimumBoxSize)) * 0.5f;
        // Turned the way the last frame drew it
        var drawn = TurnsToCamera ? DrawnTransformFrom(Context.FrameCamera.Position) : WorldTransform;
        return drawn * mat4.Translate(Offset + Size * 0.5f) * mat4.Scale(halfSize);
    }

    private protected virtual void InitSceneTransform()
    {
    }

    private protected virtual void UpdateSceneTransform()
    {
        ResetLocalTransform();
    }

    internal virtual void Select()
    {
        Selected = true;
        Diffuse = SelectedColor;
        HighlightBillboards(true);
    }

    internal virtual void Deselect()
    {
        Selected = false;
        Diffuse = UnselectedColor;
        HighlightBillboards(false);
    }

    // Billboards are drawn by their set in its own color, the tint doesn't reach them
    private void HighlightBillboards(bool highlight)
    {
        foreach (var child in Children)
        {
            if (child is Billboard billboard)
            {
                billboard.IsHighlighted = highlight;
            }
        }
    }

    /// <summary>
    /// Puts it at the position in the game's space, where the gizmo shows it
    /// </summary>
    public override void SetPosition(vec3 position)
    {
        Pos = position;
        SetInitialPosition(Pos);
        UpdateSceneTransform();
    }

    /// <summary>
    /// Scales it, its picking box with it
    /// </summary>
    public void SetScale(vec3 scale)
    {
        Scl = scale;
        SetInitialScale(Scl);
        UpdateSceneTransform();
    }

    /// <summary>
    /// Turns it
    /// </summary>
    public void SetRotation(quat rotation)
    {
        _orientation = rotation;
        Rot = (vec3)rotation.EulerAngles;
        SetInitialRotation(rotation);
        UpdateSceneTransform();
    }

    internal vec3 GetSize()
    {
        return Size;
    }

    internal vec3 GetOffset()
    {
        return Offset;
    }

    /// <summary>
    /// Where it is, as it was last placed
    /// </summary>
    public vec3 GetEditorPosition()
    {
        return Pos;
    }

    /// <summary>
    /// How it's turned, as Euler angles in radians
    /// </summary>
    public vec3 GetEditorRotation()
    {
        return Rot;
    }

    /// <summary>
    /// How it's scaled
    /// </summary>
    public vec3 GetEditorScale()
    {
        return Scl;
    }

    internal override void Translate(vec3 translation, bool inLocalSpace = false)
    {
        if (inLocalSpace)
        {
            Pos += (new quat(Rot)) * translation;
        }
        else
        {
            Pos += translation;
        }

        base.Translate(translation, inLocalSpace);
    }

    internal override void Rotate(quat rotation, bool inLocalSpace = false)
    {
        _orientation = inLocalSpace ? _orientation * rotation : rotation * _orientation;
        var eulerAngles = rotation.EulerAngles;
        Rot += new vec3((float)eulerAngles.x, (float)eulerAngles.y, (float)eulerAngles.z);
        Rot = (vec3.Degrees(Rot) % 360 + 360) % 360;
        Rot = vec3.Radians(Rot);
        
        base.Rotate(rotation, inLocalSpace);
    }

    internal override void Scale(vec3 scale, bool inLocalSpace = false)
    {
        Scl *= scale;
        
        base.Scale(scale, inLocalSpace);
    }

    /// <summary>
    /// What the viewport shows about the selection in its corner
    /// </summary>
    internal string Describe()
    {
        // GetRotation doesn't take out the scale first, which skews the angles of anything scaled unevenly
        var rotation = GetRotationQuat().ToEulerDegrees();
        var position = GetPosition();
        return $"{Name}\nPosition: {position}\nRotation: {rotation}\nScale: {GetScale()}\nBounding box size: {Size}";
    }
}