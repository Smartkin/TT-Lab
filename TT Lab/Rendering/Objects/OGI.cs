using System;
using System.Collections.Generic;
using System.Linq;
using GlmSharp;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Buffers;
using TT_Lab.Rendering.Lighting;
using TT_Lab.Rendering.Services;

namespace TT_Lab.Rendering.Objects;

// Its parts are lit by the lights where it is, as the game gathers them per object instance
internal class OGI : Renderable, IPrimitiveRenderable, ILightAnchor
{
    private static readonly vec4 HullColor = new(0.25f, 0.9f, 0.7f, 0.85f);
    private static readonly vec4 BoneColor = new(1.0f, 0.82f, 0.25f, 1.0f);
    private static readonly vec4 JointColor = new(1.0f, 1.0f, 1.0f, 1.0f);
    private static readonly vec4 RootColor = new(1.0f, 0.4f, 0.2f, 1.0f);

    private SkinnedMesh? skinBuffer;
    private BlendSkinnedMesh? blendSkinBuffer;
    private TwinSkeleton defaultSkeleton = new();
    // The collision hulls' edges and the joint each is on, drawn where the joints are
    private readonly List<(int Joint, vec3[] Vertexes, (int, int)[] Edges)> _hulls = [];
    // Every hull's lines as they were drawn last, made again when the transform they're drawn with changes: every object draws its hulls
    // every frame, and they rarely move
    private HullLines[] _hullLines = [];

    private sealed class HullLines(int edges)
    {
        public readonly float[] Records = new float[edges * PrimitiveRenderer.LineRecordFloats];
        public mat4 Transform;
        public bool IsMade;
    }
    
    public OGI(RenderContext context, TwinSkeletonManager skeletonManager, MeshService meshService, OGIData ogiData, string name = "") : base(context, name)
    {
        BuildSkeleton(skeletonManager, meshService, ogiData);
        for (var i = 0; i < ogiData.CollisionHulls.Count; i++)
        {
            var hull = ogiData.CollisionHulls[i];
            _hulls.Add((i < ogiData.CollisionHullJoints.Count ? ogiData.CollisionHullJoints[i] : OGIData.NoJoint,
                hull.Vertexes.Select(vertex => new vec3(vertex.X, vertex.Y, vertex.Z)).ToArray(),
                hull.Edges.Where(edge => edge.Count == 2 && edge[0] < hull.Vertexes.Count && edge[1] < hull.Vertexes.Count).Select(edge => ((int)edge[0], (int)edge[1])).ToArray()));
        }
    }

    public bool ShowHulls { get; set; } = true;

    public void DrawPrimitives(PrimitiveRenderer renderer, FrameCamera camera)
    {
        if (Context.ShowsSkeletons)
        {
            DrawSkeleton(renderer, camera);
        }

        if (!ShowHulls)
        {
            return;
        }

        if (_hullLines.Length != _hulls.Count)
        {
            _hullLines = _hulls.Select(hull => new HullLines(hull.Edges.Length)).ToArray();
        }

        for (var i = 0; i < _hulls.Count; i++)
        {
            var (joint, vertexes, edges) = _hulls[i];
            var transform = joint != OGIData.NoJoint && defaultSkeleton.Bones.TryGetValue(joint, out var bone) ? bone.WorldTransform : WorldTransform;
            var lines = _hullLines[i];
            if (!lines.IsMade || lines.Transform != transform)
            {
                for (var edge = 0; edge < edges.Length; edge++)
                {
                    var (from, to) = edges[edge];
                    PrimitiveRenderer.LineRecord(lines.Records.AsSpan(edge * PrimitiveRenderer.LineRecordFloats, PrimitiveRenderer.LineRecordFloats),
                        (transform * new vec4(vertexes[from], 1.0f)).xyz, (transform * new vec4(vertexes[to], 1.0f)).xyz, HullColor, HullColor, 1.5f);
                }

                lines.Transform = transform;
                lines.IsMade = true;
            }

            renderer.DrawLines(lines.Records, PrimitiveLayer.WorldXRay);
        }
    }

    // Over the model like the gizmos, it's inside it: the joints where the pose puts them, the root's apart, and the bones from their parents
    private void DrawSkeleton(PrimitiveRenderer renderer, FrameCamera camera)
    {
        foreach (var (_, position, parent) in defaultSkeleton.Pose())
        {
            if (parent is { } from && (position - from).Length > 1e-5f)
            {
                renderer.DrawLine(from, position, BoneColor, 2.0f, PrimitiveLayer.Overlay);
            }

            renderer.DrawSphere(position, camera.WorldUnitsPerPixel(position) * (parent == null ? 5.0f : 3.5f), parent == null ? RootColor : JointColor, PrimitiveLayer.Overlay);
        }
    }

    public void ApplyTransformToJoint(int jointIndex, vec3 position, vec3 scale, quat rotation)
    {
        if (!defaultSkeleton.Bones.TryGetValue(jointIndex, out var jointNode))
        {
            return;
        }

        jointNode.SetPose(position, rotation, scale);
        var boneMatrix = ModelBoneMatrix(defaultSkeleton.Bones[jointIndex]);
        skinBuffer?.SetBoneMatrix(jointIndex, boneMatrix);
        blendSkinBuffer?.SetBoneMatrix(jointIndex, boneMatrix);
    }

    // The skins are drawn with the model's matrix after their bones': a bone's matrix is of the model's space, else a model placed anywhere but
    // the origin (a cutscene's actor) was drawn placed twice
    private mat4 ModelBoneMatrix(TwinBone bone) => WorldTransform.Inverse * bone.GetBoneMatrix();

    public void SetInheritScaleForJoint(int jointIndex, bool inherit)
    {
        if (defaultSkeleton.Bones.TryGetValue(jointIndex, out var value))
        {
            value.SetInheritScale(inherit);
        }
    }

    public void ResetPose()
    {
        foreach (var bone in defaultSkeleton.Bones.Values)
        {
            bone.ResetPose();
        }

        foreach (var (jointIndex, bone) in defaultSkeleton.Bones)
        {
            var boneMatrix = ModelBoneMatrix(bone);
            skinBuffer?.SetBoneMatrix(jointIndex, boneMatrix);
            blendSkinBuffer?.SetBoneMatrix(jointIndex, boneMatrix);
        }

        blendSkinBuffer?.ResetShapeWeights();
    }

    public void ApplyWeightsToBlendSkin(float[] weights)
    {
        if (blendSkinBuffer == null)
        {
            return;
        }

        var idx = 0;
        foreach (var weight in weights)
        {
            blendSkinBuffer.SetShapeWeight(idx++, weight);
        }
    }

    private void BuildSkeleton(TwinSkeletonManager skeletonManager, MeshService meshService, OGIData ogiData)
    {
        defaultSkeleton = skeletonManager.CreateSceneNodeSkeleton(this, ogiData);
        var jointIndex = 0;
        foreach (var rigidModelUri in ogiData.RigidModelIds)
        {
            var node = defaultSkeleton.Bones[ogiData.RigidModelJoints[jointIndex++]];
            if (rigidModelUri == LabURI.Empty)
            {
                continue;
            }

            var mesh = meshService.GetMesh(rigidModelUri, true);
            if (mesh.Model == null)
            {
                continue;
            }
            node.AddChild(mesh.Model);
        }

        if (ogiData.Skin != LabURI.Empty)
        {
            var skin = meshService.GetMesh(ogiData.Skin, true);
            if (skin.Model != null)
            {
                skinBuffer = (SkinnedMesh)skin.Model;
                AddChild(skinBuffer);
            }
        }

        if (ogiData.BlendSkin != LabURI.Empty)
        {
            var blendSkin = meshService.GetMesh(ogiData.BlendSkin, true);
            if (blendSkin.Model != null)
            {
                blendSkinBuffer = (BlendSkinnedMesh)blendSkin.Model;
                AddChild(blendSkinBuffer);
            }
        }
    }
    
}