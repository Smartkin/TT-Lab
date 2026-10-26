using Avalonia.Headless.XUnit;
using System.Numerics;
using System.Text.Json.Nodes;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Extensions;
using TT_Lab.Project.Prefabs;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Blender;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;
using TwinShader = Twinsanity.TwinsanityInterchange.Common.TwinShader;

namespace TT_Lab.Tests.Assets;

// Assets saved to their TT Lab model file and loaded back from it export to the same bytes as before
[Collection(ProjectCollection.Name)]
public sealed class TlmAssetTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly TestAssets _assets;

    public TlmAssetTests()
    {
        _assets = new TestAssets(_project);
    }

    public void Dispose() => _project.Dispose();

    [Fact]
    public void ModelsComeBackTheSame()
    {
        var model = _assets.AddModel("Model");
        var before = _assets.Export(model);

        _assets.Reload<ModelData>(model);

        Assert.Equal(before, _assets.Export(model));
    }

    // Parts refer to the project's materials, which Blender shows from the project's files
    [AvaloniaFact]
    public void RigidModelsReferToTheProjectsMaterials()
    {
        var material = _assets.AddMaterial("Varnish", _assets.AddTexture("Wood", 0xFF8040C0).URI);
        var other = _assets.AddMaterial("Paint");
        var rigidModel = _assets.AddRigidModel("Chair", material.URI, other.URI);
        var before = _assets.Export(rigidModel);
        var assetsBefore = _project.AssetManager.GetAssets().Count;

        var data = _assets.Reload<RigidModelData>(rigidModel);

        Assert.Equal(before, _assets.Export(rigidModel));
        Assert.Equal([material.URI, other.URI], data.Materials);
        var file = TlmFile.Load(rigidModel.FullDataPath);
        Assert.Equal([material.URI.ToString(), other.URI.ToString()], file.Materials.OfType<JsonObject>().Select(json => json.GetString("uri")));
        // Only the model the file holds is made again
        Assert.Equal(assetsBefore + 1, _project.AssetManager.GetAssets().Count);
    }

    [Fact]
    public void SkinsComeBackTheSame()
    {
        var skin = _assets.AddSkin(_assets.AddSkinMaterial("Fur").URI);
        var before = _assets.Export(skin);

        _assets.Reload<SkinData>(skin);

        Assert.Equal(before, _assets.Export(skin));
    }

    [Fact]
    public void BlendSkinsComeBackTheSame()
    {
        var blendSkin = _assets.AddBlendSkin(_assets.AddSkinMaterial("Fur").URI);
        var before = _assets.Export(blendSkin);

        _assets.Reload<BlendSkinData>(blendSkin);

        Assert.Equal(before, _assets.Export(blendSkin));
    }

    [Fact]
    public void OgisKeepTheirSkeletonAndModels()
    {
        var ogi = _assets.AddOgi();
        var data = ((IAsset)ogi).GetData<OGIData>();
        var before = _assets.Export(ogi);
        var skinBefore = _assets.Export(_assets.Get(data.Skin));
        var blendSkinBefore = _assets.Export(_assets.Get(data.BlendSkin));
        var rigidModelBefore = _assets.Export(_assets.Get(data.RigidModelIds[0]));

        var read = _assets.Reload<OGIData>(ogi);

        Assert.Equal(before, _assets.Export(ogi));
        Assert.Equal(skinBefore, _assets.Export(_assets.Get(read.Skin)));
        Assert.Equal(blendSkinBefore, _assets.Export(_assets.Get(read.BlendSkin)));
        Assert.Equal(rigidModelBefore, _assets.Export(_assets.Get(read.RigidModelIds[0])));
    }

    [Fact]
    public void OgisAreTheTreeBlenderShows()
    {
        var file = ((IAsset)_assets.AddOgi()).GetData<OGIData>().WriteTlm();

        var root = file.Root!;
        Assert.Equal(OGIData.TlmKind, root.GetKind());
        Assert.Equal([OGIData.ArmatureKind, SkinData.TlmKind, BlendSkinData.TlmKind, OGIData.RigidBodiesKind, OGIData.ExitPointsKind, OGIData.CollisionHullsKind], root.GetChildren().Select(child => child.GetKind()));
        var hull = root.FindChild(OGIData.CollisionHullsKind)!.GetChildren().Single();
        Assert.Equal((TlmHulls.Kind, 2), (hull.GetKind(), hull.GetInt(TlmNodes.JointKey)));
        var body = root.FindChild(OGIData.RigidBodiesKind)!.GetChildren().Single();
        Assert.Equal((OGIData.BodyKind, 1), (body.GetKind(), body.GetInt(TlmNodes.JointKey)));
        var exitPoint = root.FindChild(OGIData.ExitPointsKind)!.GetChildren().Single();
        Assert.Equal((OGIData.ExitPointKind, 2), (exitPoint.GetKind(), exitPoint.GetInt(TlmNodes.JointKey)));
        Assert.Equal([-1, 0, 1], root.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray().OfType<JsonObject>().Select(joint => joint.GetInt("parent")));
    }

    // A bone moved in Blender puts its joint where it is, the other joints keep the game's values
    [Fact]
    public void MovedBonesMoveTheirJoint()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var joints = data.Joints.Select(Bytes).ToList();
        var file = data.WriteTlm();
        var joint = Joint(file, 2);
        var bind = TlmNodes.FromColumnVectorJson(joint.GetFloats("bind"))!.Value * Matrix4x4.CreateTranslation(1, 0, 0);
        joint["bind"] = TlmNodes.ToColumnVectorJson(bind);

        data.ReadTlm(file);

        Assert.Equal(joints.Take(2), data.Joints.Take(2).Select(Bytes));
        // The test skeleton's bind poses have no turns, its joint moved away from its parent's bind pose by as much
        Assert.Equal(1.0f, data.Joints[2].LocalTranslation.X, 4);
        Assert.Equal(bind.Translation.X, data.Joints[2].WorldTranslation.X, 4);
        Matrix4x4.Invert(bind, out var inverse);
        AssertClose(inverse, data.SkinInverseMatrices[2].ToSystem());
    }

    // Bones can't be scaled, bones still where the scaled bind pose puts them keep it
    [Fact]
    public void ScaledBindPosesSurviveBonesWithoutScale()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var scaled = Matrix4x4.CreateScale(1.02f) * data.SkinInverseMatrices[1].ToSystem();
        data.SkinInverseMatrices[1] = scaled.ToTwin();
        var file = data.WriteTlm();
        var joint = Joint(file, 1);
        Matrix4x4.Decompose(TlmNodes.FromColumnVectorJson(joint.GetFloats("bind"))!.Value, out _, out var rotation, out var translation);
        joint["bind"] = TlmNodes.ToColumnVectorJson(Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation));

        data.ReadTlm(file);

        Assert.Equal(scaled, data.SkinInverseMatrices[1].ToSystem());
    }

    [Fact]
    public void BonesAddedInBlenderAreNewJoints()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        file.Root!.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray().Add(new JsonObject
        {
            ["parent"] = 2,
            ["name"] = "Tail",
            ["bind"] = TlmNodes.ToColumnVectorJson(Matrix4x4.CreateTranslation(0.3f, 2.5f, 0.2f))
        });

        data.ReadTlm(file);

        Assert.Equal(4, data.Joints.Count);
        Assert.Equal((3, 2), (data.Joints[3].Index, data.Joints[3].ParentIndex));
        Assert.Equal(1, data.Joints[2].ChildCount);
        Assert.Equal(4, data.SkinInverseMatrices.Count);
        Assert.Equal(-2.5f, data.SkinInverseMatrices[3].ToSystem().M42, 4);
    }

    // The game takes every joint without a parent for its root, and a model of four root bones made in Blender broke the viewer, which
    // found no parent for the second one: such a file is refused saying why, like the add-on refuses to export it
    [Fact]
    public void SeveralRootBonesAreRefused()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        file.Root!.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray()[2]!["parent"] = -1;

        var error = Assert.Throws<InvalidDataException>(() => data.ReadTlm(file));

        Assert.StartsWith("The armature has 2 root bones (Joint 0, Joint 2)", error.Message);
    }

    // The game builds a skeleton in joint order, each joint under its parent's, and draws a joint with the matrix of its place in a walk of
    // the skeleton from the root down: a joint's index has to be its place in that walk
    [Fact]
    public void JointsBeforeTheirParentAreRefused()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        var joints = file.Root!.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray();
        joints[1]!["parent"] = 2;
        joints[2]!["parent"] = 0;

        var error = Assert.Throws<InvalidDataException>(() => data.ReadTlm(file));

        Assert.StartsWith("Joint 2 is joint 2, but the game walks a skeleton from the root down", error.Message);
    }

    // Every joint after its parent isn't enough: a bone added under the first joint's child after the joints of the root's other children
    // took their matrices
    [Fact]
    public void JointsOutOfTheGamesWalkAreRefused()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        var joints = file.Root!.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray();
        joints[2]!["parent"] = 0;
        joints.Add(new JsonObject { ["index"] = 3, ["parent"] = 1, ["name"] = "Tail", ["bind"] = TlmNodes.ToColumnVectorJson(Matrix4x4.Identity) });

        var error = Assert.Throws<InvalidDataException>(() => data.ReadTlm(file));

        Assert.StartsWith("Tail is joint 3, but the game walks a skeleton from the root down", error.Message);
        Assert.EndsWith("gets to it as joint 2: export the model again with the current add-on, which numbers the joints that way", error.Message);
    }

    [Fact]
    public void JointIndexesLeftOutAreRefused()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        file.Root!.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray()[2]!["index"] = 3;

        var error = Assert.Throws<InvalidDataException>(() => data.ReadTlm(file));

        Assert.StartsWith("The armature's joints leave out the index 2", error.Message);
    }

    // The game gives a joint 12 children (none for a 13th, whose own children it then reads from nothing) and draws a skin with 63 joints
    [Theory]
    [InlineData(12, 1, "Joint 0 has 13 child bones and the game gives a joint 12 at most")]
    [InlineData(61, 0, "The armature has 64 bones and the game draws a skin with 63 at most")]
    public void SkeletonsBeyondTheGamesLimitsAreRefused(int added, int underRoot, string reason)
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        var joints = file.Root!.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray();
        // Under the root, or each under the one before
        for (var index = 3; index < 3 + added; index++)
        {
            joints.Add(new JsonObject { ["index"] = index, ["parent"] = underRoot == 1 ? 0 : index - 1, ["name"] = $"Joint {index}", ["bind"] = TlmNodes.ToColumnVectorJson(Matrix4x4.Identity) });
        }

        var error = Assert.Throws<InvalidDataException>(() => data.ReadTlm(file));

        Assert.Equal(reason, error.Message);
    }

    // Exit points are locators on their joint, which Blender moves with the bone
    [Fact]
    public void ExitPointsFollowTheirLocators()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var matrix = Bytes(data.ExitPoints[0].Matrix);
        var file = data.WriteTlm();

        data.ReadTlm(file);

        // Negative zeros and all
        Assert.Equal(matrix, Bytes(data.ExitPoints[0].Matrix));
        Assert.Equal((0U, 2U), (data.ExitPoints[0].ID, data.ExitPoints[0].ParentJointIndex));

        var exitPoint = file.Root!.FindChild(OGIData.ExitPointsKind)!.GetChildren().Single();
        exitPoint["translation"] = new JsonArray(0.5f, 0, 0);
        exitPoint[TlmNodes.JointKey] = 1;
        data.ReadTlm(file);

        Assert.Equal(1U, data.ExitPoints[0].ParentJointIndex);
        Assert.Equal(0.5f, data.ExitPoints[0].Matrix.ToSystem().M41);
    }

    // The game finds an exit point by its place and never reads its ID (BindExitPoints, a character's hand is 0 and its head 1): exit
    // points go in the order of their IDs, then the file's, and get their places as IDs
    [Fact]
    public void ExitPointsAreInTheOrderOfTheirIds()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        var exitPoints = file.Root!.FindChild(OGIData.ExitPointsKind)!;
        var template = exitPoints.GetChildren().Single();
        exitPoints[TlmNodes.ChildrenKey] = new JsonArray(new[] { 5, 2, 2 }.Select((id, i) =>
        {
            var exitPoint = template.DeepClone().AsObject();
            exitPoint.GetData()["Id"] = id;
            exitPoint[TlmNodes.JointKey] = i;
            return (JsonNode)exitPoint;
        }).ToArray());

        Assert.True(data.ReadTlm(file));

        Assert.Equal([(0U, 1U), (1U, 2U), (2U, 0U)], data.ExitPoints.Select(exitPoint => (exitPoint.ID, exitPoint.ParentJointIndex)));
        Assert.False(data.ReadTlm(data.WriteTlm()));
    }

    // The game binds the joint IDs below the header's count (SetAnimatorOgi), the tools wrote how many joints have an ID: the game's count
    // stays while that's still the number, then every ID gets bound
    [Fact]
    public void JointIdsTheGameBindsFollowTheJoints()
    {
        var ogi = _assets.AddOgi();
        var data = ((IAsset)ogi).GetData<OGIData>();
        var file = data.WriteTlm();
        var joints = file.Root!.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray().OfType<JsonObject>().ToList();
        // A model of the game whose ID 3 is unbound keeps its count
        Assert.Equal(1, file.Root!.GetData().GetInt("JointIdCount"));

        data.ReadTlm(file);
        Assert.Equal(1, _assets.Export(ogi)[2]);

        joints[2].GetData()["Id"] = 5;
        data.ReadTlm(file);
        Assert.Equal(6, _assets.Export(ogi)[2]);

        // What's worked out isn't kept in the file, made in Blender a model has none
        Assert.False(data.WriteTlm().Root!.GetData().ContainsKey("JointIdCount"));
        file.Root!.GetData()["JointIdCount"] = -1;
        joints[2].GetData()["Id"] = 0;
        data.ReadTlm(file);
        Assert.Equal(4, _assets.Export(ogi)[2]);
    }

    // The game's matrix is kept next to the transform, not among the values Blender edits
    [Fact]
    public void ExitPointsKeepTheGamesMatrixNextToTheirTransform()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var matrix = Bytes(data.ExitPoints[0].Matrix);
        var file = data.WriteTlm();
        var exitPoint = file.Root!.FindChild(OGIData.ExitPointsKind)!.GetChildren().Single();

        Assert.Equal(["Id"], exitPoint.GetData().Select(pair => pair.Key));
        Assert.Equal(16, exitPoint.GetFloats(TlmNodes.MatrixKey).Length);

        data.ReadTlm(file);

        Assert.Equal(matrix, Bytes(data.ExitPoints[0].Matrix));
    }

    // The shapes of a blend skin are the shape keys of its mesh, Blender adds and removes them
    [Fact]
    public void BlendSkinsHaveTheShapesTheirMeshHas()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        var shape = file.Root!.FindChild(BlendSkinData.TlmKind)!;
        Assert.Null(shape[TlmNodes.DataKey]);
        foreach (var part in shape[TlmNodes.MeshKey]!["parts"]!.AsArray().OfType<JsonObject>())
        {
            var shapes = part["shapes"]!.AsArray();
            shapes.Add(shapes[0]!.DeepClone());
        }

        data.ReadTlm(file);

        var blendSkin = _assets.Get(data.BlendSkin).GetData<BlendSkinData>();
        Assert.Equal(3, blendSkin.BlendsAmount);
        Assert.All(blendSkin.Blends, blend => Assert.Equal(3, blend.ShapeOffsets.Count));
    }

    // A hull's mesh moved or edited in Blender gets the planes and axes the game reads worked out again, an untouched one keeps the game's
    [Fact]
    public void HullsEditedInBlenderGetNewPlanes()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var planes = data.CollisionHulls[0].Planes.Select(Bytes).ToList();
        var file = data.WriteTlm();
        var node = file.Root!.FindChild(OGIData.CollisionHullsKind)!.GetChildren().Single();
        node["twin_vertices"] = node["vertices"]!.DeepClone();
        node["twin_faces"] = node["faces"]!.DeepClone();

        data.ReadTlm(file);
        Assert.Equal(planes, data.CollisionHulls[0].Planes.Select(Bytes));

        node["translation"] = new JsonArray(0, 2, 0);
        data.ReadTlm(file);

        var moved = data.CollisionHulls[0];
        Assert.Equal(2.0f, moved.Vertexes.Min(vertex => vertex.Y));
        Assert.True(moved.DescribesFaces());
        Assert.NotEqual(planes, moved.Planes.Select(Bytes));
        Assert.Equal(2U, data.CollisionHullJoints[0]);

        // The top of the box raised in Blender: its four corners moved, the box is still a box
        node.Remove("translation");
        var vertexes = file.Read<float>(node["vertices"]);
        for (var vertex = 4; vertex < 8; vertex++)
        {
            vertexes[vertex * 4 + 1] += 0.5f;
        }

        node["vertices"] = file.Write(vertexes.AsSpan());
        data.ReadTlm(file);

        var raised = data.CollisionHulls[0];
        Assert.True(raised.DescribesFaces());
        Assert.Equal(1.5f, raised.Vertexes[4].Y);
        Assert.Equal(-1.5f, raised.Planes[5].W, 5);
    }

    // Blender keeps rigid bodies where they were put, they're moved into their joint's space
    [Fact]
    public void MovedBodiesAreBakedIntoTheirModel()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var positions = Positions(data.RigidModelIds[0]);
        var file = data.WriteTlm();
        file.Root!.FindChild(OGIData.RigidBodiesKind)!.GetChildren().Single()["translation"] = new JsonArray(0, 2, 0);

        data.ReadTlm(file);

        Assert.Equal(positions.Select(position => position + new Vector3(0, 2, 0)), Positions(data.RigidModelIds[0]));

        List<Vector3> Positions(LabURI rigidModel)
        {
            var model = _assets.Get(_assets.Get(rigidModel).GetData<RigidModelData>().Model).GetData<ModelData>();
            return model.Vertexes.SelectMany(vertexes => vertexes).Select(vertex => new Vector3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z)).ToList();
        }
    }

    private static JsonObject Joint(TlmFile file, int index)
    {
        return file.Root!.FindChild(OGIData.ArmatureKind)!["joints"]!.AsArray().OfType<JsonObject>().Single(joint => joint.GetInt("index") == index);
    }

    private static byte[] Bytes(Twinsanity.TwinsanityInterchange.Interfaces.ITwinSerializable item) => TestGeometry.Serialize(item);

    private static void AssertClose(Matrix4x4 expected, Matrix4x4 actual)
    {
        Assert.All(TlmNodes.ToArray(expected).Zip(TlmNodes.ToArray(actual)), pair => Assert.Equal(pair.First, pair.Second, 4));
    }

    // The add-on puts materials made in Blender into the file with their image
    [AvaloniaFact]
    public void MaterialsMadeInBlenderBecomeTheProjects()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var rigidModel = _assets.AddRigidModel("Chair", _assets.AddMaterial("Varnish").URI, _assets.AddMaterial("Paint").URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        var png = TextureData.CreateSolidColor(_assets.AddTexture("Scratch", 0), 8, 0xFF20C040).GetPngBytes();
        WithBlenderMaterial(rigidModel.FullDataPath, png);
        var assetsBefore = _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal);

        var data = ((IAsset)rigidModel).GetData<RigidModelData>();

        var material = _assets.Get<Material>(data.Materials[1]);
        Assert.False(material.IsInternal);
        Assert.Equal("wood-id", material.Parameters[TlmMaterials.BlenderMaterialParameter]);
        var shader = ((IAsset)material).GetData<MaterialData>().Shaders.Single();
        Assert.Equal(TwinShader.AlphaBlending.ON, shader.ABlending);
        Assert.False(_assets.Get(shader.TextureId).IsInternal);
        Assert.Equal(assetsBefore + 2, _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal));
        Assert.Equal(material.URI.ToString(), TlmFile.Load(rigidModel.FullDataPath).Materials[1]!["uri"]!.GetValue<string>());

        // Blender keeps exporting the material until the model is imported again
        WithBlenderMaterial(rigidModel.FullDataPath, png);
        rigidModel.UnloadData();
        data = ((IAsset)rigidModel).GetData<RigidModelData>();

        Assert.Equal(material.URI, data.Materials[1]);
        Assert.Equal(assetsBefore + 2, _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal));
    }

    // A material made in Blender is found again by its Blender ID among the ones made for the model it was made for: a blend file copied
    // and exported over another model makes that model's own, exported over the same model again (another picture painted) changes the
    // same material and texture in place, nothing new is made
    [AvaloniaFact]
    public void BlenderMaterialsAreFoundByTheirIdWithinTheirModel()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var spin = AddChair("Spin");
        var dead = AddChair("Dead");
        WithBlenderMaterial(spin.FullDataPath, Picture(0xFFC02020));
        WithBlenderMaterial(dead.FullDataPath, Picture(0xFF2020C0));

        var spinMaterial = BlenderMaterialOf(spin);
        var deadMaterial = BlenderMaterialOf(dead);

        Assert.NotEqual(spinMaterial, deadMaterial);
        Assert.Equal((0xFFC02020, 0xFF2020C0), (PixelOf(spinMaterial), PixelOf(deadMaterial)));
        Assert.Equal(spin.URI.ToString(), _assets.Get<Material>(spinMaterial).Parameters[BlenderAssets.OwnerParameter]?.ToString());
        var texture = TextureOfMaterial(spinMaterial);
        var assetsBefore = _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal);

        WithBlenderMaterial(spin.FullDataPath, Picture(0xFF20C040));
        spin.UnloadData();

        Assert.Equal(spinMaterial, BlenderMaterialOf(spin));
        Assert.Equal(texture, TextureOfMaterial(spinMaterial));
        Assert.Equal(0xFF20C040, PixelOf(spinMaterial));
        Assert.Equal(assetsBefore, _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal));
    }

    // Exported again, a material made in Blender gets what Blender changed since it last had the material's settings: the values changed
    // in TT Lab meanwhile stay
    [AvaloniaFact]
    public void WhatBlenderChangedGoesOverWhatTTLabChanged()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var rigidModel = _assets.AddRigidModel("Window", _assets.AddMaterial("Frame").URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        var shader = JsonNode.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(new LabShader { ShaderType = TwinShader.Type.StandardUnlit }))!.AsObject();
        shader["Image"] = 0;
        var settings = new JsonObject { ["ActivatedShaders"] = 0, ["Name"] = "GLASS", ["RenderBucket"] = 2, ["Shaders"] = new JsonArray(shader) };
        WithSettings(rigidModel.FullDataPath, settings, 0xFF808080, blenderMaterial: "glass-id");
        var material = _assets.Get<Material>(((IAsset)rigidModel).GetData<RigidModelData>().Materials[0]);
        var data = ((IAsset)material).GetData<MaterialData>();
        data.RenderBucket = 6;
        material.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);

        // Nothing changed in Blender since
        WithSettings(rigidModel.FullDataPath, settings, 0xFF808080, blenderMaterial: "glass-id", changed: []);
        rigidModel.UnloadData();
        Assert.Equal(material.URI, ((IAsset)rigidModel).GetData<RigidModelData>().Materials[0]);
        Assert.Equal(6u, ((IAsset)material).GetData<MaterialData>().RenderBucket);

        // The blending changed in Blender
        settings["Shaders"]![0]!["ABlending"] = 1;
        WithSettings(rigidModel.FullDataPath, settings, 0xFF808080, blenderMaterial: "glass-id", changed: [new JsonArray("Shaders", 0, "ABlending")]);
        rigidModel.UnloadData();
        ((IAsset)rigidModel).GetData<RigidModelData>();
        data = ((IAsset)material).GetData<MaterialData>();
        Assert.Equal((6u, TwinShader.AlphaBlending.ON), (data.RenderBucket, data.Shaders[0].ABlending));

        // A shader added in Blender before the first, the first one moved after it keeping what TT Lab changed in it
        data.Shaders[0].FixedAlphaValue = 99;
        material.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var added = JsonNode.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(new LabShader { ShaderType = TwinShader.Type.UnlitEnvironmentMap }))!.AsObject();
        settings["Shaders"] = new JsonArray(added, shader.DeepClone());
        WithSettings(rigidModel.FullDataPath, settings, 0xFF808080, blenderMaterial: "glass-id", changed: [], sources: [-1, 0]);
        rigidModel.UnloadData();
        ((IAsset)rigidModel).GetData<RigidModelData>();
        data = ((IAsset)material).GetData<MaterialData>();
        Assert.Equal([TwinShader.Type.UnlitEnvironmentMap, TwinShader.Type.StandardUnlit], data.Shaders.Select(s => s.ShaderType));
        Assert.Equal((Byte)99, data.Shaders[1].FixedAlphaValue);
    }

    // The add-on refuses a model whose file doesn't use one of its materials and pictures made in Blender any more only once nothing else
    // uses it: TT Lab deletes them, the ones another model draws stay
    [AvaloniaFact]
    public async Task UnusedBlenderMaterialsAreDeletedOnceNothingElseUsesThem()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var chair = AddChair("Chair");
        WithBlenderMaterial(chair.FullDataPath, Picture(0xFFC02020), exported: true);
        var wood = BlenderMaterialOf(chair);
        var woodTexture = TextureOfMaterial(wood);
        var stool = AddChair("Stool");
        WithBlenderMaterial(stool.FullDataPath, Picture(0xFF2020C0), id: "stool-id", exported: true);
        var stoolWood = BlenderMaterialOf(stool);
        // Another model draws the stool's
        var bench = _assets.AddRigidModel("Bench", stoolWood);
        bench.Serialize(SerializationFlags.SaveData);

        // Exported without them
        var varnish = _assets.AddMaterial("Varnish");
        foreach (var model in new[] { chair, stool })
        {
            var file = TlmFile.Load(model.FullDataPath);
            file.Materials[1] = new JsonObject { ["uri"] = varnish.URI.ToString(), ["name"] = "Varnish" };
            file.Json[TlmMaterials.ExportedByKey] = "twin_tech_tools test";
            file.Save(model.FullDataPath);
            model.UnloadData();
            ((IAsset)model).GetData<RigidModelData>();
        }

        // Deleting asks the project's link index what links to each, the texture goes once the material's gone
        await Settle(() => _project.AssetManager.DoesAssetExist(wood) || _project.AssetManager.DoesAssetExist(woodTexture));

        Assert.False(_project.AssetManager.DoesAssetExist(wood));
        Assert.False(_project.AssetManager.DoesAssetExist(woodTexture));
        Assert.True(_project.AssetManager.DoesAssetExist(stoolWood));
        Assert.True(_project.AssetManager.DoesAssetExist(TextureOfMaterial(stoolWood)));
    }

    // What reading a file the add-on wrote cleans up on its own never asks: a material made in Blender that a prefab still names, which
    // deleting would leave naming nothing, stays and the log says why
    [AvaloniaFact]
    public async Task BlenderMaterialsSomethingStillNamesStayWithoutAsking()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var chair = AddChair("Chair");
        WithBlenderMaterial(chair.FullDataPath, Picture(0xFFC02020), exported: true);
        var wood = BlenderMaterialOf(chair);
        new PrefabLibrary(_project.Project).Save(new Prefab
        {
            Name = "Varnished", Kind = PrefabKind.Instance, Platform = "PS2", Package = _project.Project.GlobalPackagePS2.URI.ToString(),
            AssetType = typeof(ObjectInstance).FullName!, DataType = typeof(ObjectInstanceData).FullName!, LayoutID = 0,
            Data = new Newtonsoft.Json.Linq.JObject { ["Material"] = new Newtonsoft.Json.Linq.JObject { ["_uri"] = wood.ToString() } }
        });
        var varnish = _assets.AddMaterial("Varnish");
        var asked = new List<string>();
        var ask = AssetRelocation.Ask;
        AssetRelocation.Ask = (title, message, _) =>
        {
            asked.Add($"{title}: {message}");
            return Task.FromResult<int?>(0);
        };
        var kept = new List<string>();
        void Listener(string line, Log.LogType type)
        {
            if (line.Contains("isn't deleted"))
            {
                lock (kept)
                {
                    kept.Add(line);
                }
            }
        }

        Log.LineWritten += Listener;
        try
        {
            var file = TlmFile.Load(chair.FullDataPath);
            file.Materials[1] = new JsonObject { ["uri"] = varnish.URI.ToString(), ["name"] = "Varnish" };
            file.Json[TlmMaterials.ExportedByKey] = "twin_tech_tools test";
            file.Save(chair.FullDataPath);
            chair.UnloadData();
            ((IAsset)chair).GetData<RigidModelData>();

            await Settle(() => kept.Count == 0);

            Assert.Contains("the prefab Varnished", Assert.Single(kept));
            Assert.Empty(asked);
            Assert.True(_project.AssetManager.DoesAssetExist(wood));
            Assert.True(_project.AssetManager.DoesAssetExist(TextureOfMaterial(wood)));
        }
        finally
        {
            Log.LineWritten -= Listener;
            AssetRelocation.Ask = ask;
        }
    }

    // Read, a file the add-on wrote is written again by its URIs: the materials made of Blender's with their Blender IDs and their pictures'
    // textures, which the add-on takes for the project's from then on
    [AvaloniaFact]
    public void TheFileWrittenAgainNamesWhatWasMadeOfBlenders()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var shader = JsonNode.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(new LabShader { TxtMapping = TwinShader.TextureMapping.ON }))!.AsObject();
        shader["Image"] = 0;
        var rigidModel = _assets.AddRigidModel("Window", _assets.AddMaterial("Frame").URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        WithSettings(rigidModel.FullDataPath, new JsonObject { ["ActivatedShaders"] = 0, ["Name"] = "FRAME", ["RenderBucket"] = 2, ["Shaders"] = new JsonArray(shader) },
            0xFFC02020, blenderMaterial: "frame-id");

        var material = ((IAsset)rigidModel).GetData<RigidModelData>().Materials[0];

        var entry = TlmFile.Load(rigidModel.FullDataPath).Materials[0]!.AsObject();
        Assert.Equal((material.ToString(), "frame-id"), (entry.GetString("uri"), entry.GetString("blender_id")));
        Assert.Null(entry["data"]);
        var image = Assert.Single(entry["images"]!.AsArray())!.AsObject();
        Assert.Equal(("scratch-id", TextureOfMaterial(material).ToString()), (image.GetString("blender_id"), image.GetString("uri")));
        Assert.Null(image["png"]);
        // What the material draws is known from the start: deleting the texture fixes it
        Assert.Contains(TextureOfMaterial(material), _assets.Get(material).References);
    }

    // Pictures and materials of Blender's are named after their names in Blender, a picture's without its file's extension, plain ASCII and
    // apart from the package's others of the kind in any case
    [AvaloniaFact]
    public void BlenderAssetsAreNamedLikeTheProjectsOthers()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        _assets.AddTexture("crash", 0xFF808080);

        Assert.Equal("Crash 2", BlenderAssets.UniqueName<Texture>(_project.Project.GlobalPackagePS2.URI, "Crash.png.png", true));
        Assert.Equal("T_Hat", BlenderAssets.UniqueName<Texture>(_project.Project.GlobalPackagePS2.URI, "T_Hat.PNG", true));
        Assert.Equal("_____", BlenderAssets.UniqueName<Material>(_project.Project.GlobalPackagePS2.URI, "Шапка"));
        Assert.Equal("Wood.png", BlenderAssets.UniqueName<Material>(_project.Project.GlobalPackagePS2.URI, "Wood.png"));
    }

    // Checking that a file another program wrote reads, before asking about the unsaved changes an editor has to it, takes nothing of what
    // it brings: no material is made and the file isn't written again, the read after the question does that (choosing to keep the
    // changes and saving them wrote the old model back over what the check had already taken)
    [AvaloniaFact]
    public void ADryReadTakesNothingTheFileBrings()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var chair = AddChair("Chair");
        WithBlenderMaterial(chair.FullDataPath, Picture(0xFFC02020), exported: true);
        var bytes = File.ReadAllBytes(chair.FullDataPath);
        var assetsBefore = _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal);

        using (var scope = new AssetDataScope { IsDryRead = true })
        {
            scope.ReadAgain(chair);
            ((IAsset)chair).GetData<RigidModelData>();
        }

        Assert.Equal(assetsBefore, _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal));
        Assert.Equal(bytes, File.ReadAllBytes(chair.FullDataPath));

        ((IAsset)chair).GetData<RigidModelData>();

        Assert.Equal(assetsBefore + 2, _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal));
        Assert.NotEqual(bytes, File.ReadAllBytes(chair.FullDataPath));
    }

    private static async Task Settle(Func<bool> waiting)
    {
        for (var i = 0; i < 100 && waiting(); i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    private LabURI TextureOfMaterial(LabURI material) => ((IAsset)_assets.Get<Material>(material)).GetData<MaterialData>().Shaders.Single().TextureId;

    private RigidModel AddChair(string name)
    {
        var rigidModel = _assets.AddRigidModel(name, _assets.AddMaterial($"{name} Varnish").URI, _assets.AddMaterial($"{name} Paint").URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        return rigidModel;
    }

    private static byte[] Picture(uint color) => TextureData.CreateSolidColor(null!, 8, color).GetPngBytes();

    private static LabURI BlenderMaterialOf(RigidModel rigidModel) => ((IAsset)rigidModel).GetData<RigidModelData>().Materials[1];

    private uint PixelOf(LabURI material)
    {
        var texture = _assets.Get<Texture>(((IAsset)_assets.Get<Material>(material)).GetData<MaterialData>().Shaders.Single().TextureId);
        return ((IAsset)texture).GetData<TextureData>().GetPixels()[0];
    }

    // Blender's images come in any size, the game's textures are powers of two of at most 256, with a palette where its tools laid one out
    [AvaloniaFact]
    public void ImagesMadeInBlenderGetTheGamesSizes()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var rigidModel = _assets.AddRigidModel("Chair", _assets.AddMaterial("Varnish").URI, _assets.AddMaterial("Paint").URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        WithBlenderMaterial(rigidModel.FullDataPath, TextureData.CreateSolidColor(_assets.AddTexture("Scratch", 0), 1024, 0xFF20C040).GetPngBytes());

        var data = ((IAsset)rigidModel).GetData<RigidModelData>();

        var texture = _assets.Get<Texture>(((IAsset)_assets.Get<Material>(data.Materials[1])).GetData<MaterialData>().Shaders.Single().TextureId);
        var textureData = ((IAsset)texture).GetData<TextureData>();
        Assert.Equal((256, 256), (textureData.Width, textureData.Height));
        Assert.Equal(0xFF20C040, textureData.GetPixels()[0]);
        Assert.Equal((ITwinTexture.TexturePixelFormat.PSMCT32, false), (texture.PixelFormat, texture.GenerateMipmaps));
    }

    // Shadows fall on what the game's scenery and objects draw, and the characters casting them keep them off their skins, or their own
    // would darken them (the game's "no FBA" bit of a shader). TT Lab's new shaders take them like nearly every one of the game's
    [AvaloniaFact]
    public void MaterialsMadeInBlenderTakeShadowsLikeTheGamesOfTheirKind()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var rigidModel = _assets.AddRigidModel("Chair", _assets.AddMaterial("Varnish").URI, _assets.AddMaterial("Paint").URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        var skin = _assets.AddSkin(_assets.AddMaterial("Fur").URI);
        skin.Serialize(SerializationFlags.SaveData);
        var png = TextureData.CreateSolidColor(_assets.AddTexture("Scratch", 0), 8, 0xFF20C040).GetPngBytes();
        WithBlenderMaterial(rigidModel.FullDataPath, png);
        WithBlenderMaterial(skin.FullDataPath, png, 0, "fur-id");

        var rigid = ShaderOf(((IAsset)rigidModel).GetData<RigidModelData>().Materials[1]);
        var fur = ShaderOf(((IAsset)skin).GetData<SkinData>().SubSkins[0].Material);

        Assert.Equal((TwinShader.Type.StandardUnlit, true), (rigid.ShaderType, rigid.ReceivesShadows));
        Assert.Equal((TwinShader.Type.LitSkinnedModel, false), (fur.ShaderType, fur.ReceivesShadows));
        Assert.True(new LabShader().ReceivesShadows);

        LabShader ShaderOf(LabURI material) => ((IAsset)_assets.Get<Material>(material)).GetData<MaterialData>().Shaders.Single();
    }

    // The skinned shader is the only one that draws a skin's packets, the game hung drawing a skin with a rigid one: a material made in
    // Blender that a rigid part and the skin share becomes one of each kind in the project, a skin part without one a skinned placeholder
    [AvaloniaFact]
    public void SkinsAreDrawnWithTheSkinnedShaderOnly()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        // The fur the mask and the skin share
        var png = TextureData.CreateSolidColor(_assets.AddTexture("Scratch", 0), 8, 0xFF20C040).GetPngBytes();
        file.Materials[0] = new JsonObject { ["name"] = "Fur", ["blender_id"] = "fur-id", ["image"] = new JsonObject { ["png"] = file.Write(png.AsSpan()), ["name"] = "fur.png" } };

        data.ReadTlm(file);
        var rigid = RigidMaterial();
        var skin = SkinMaterial();
        Assert.NotEqual(rigid, skin);
        Assert.Equal(TwinShader.Type.StandardUnlit, ShaderOf(rigid).ShaderType);
        Assert.Equal(TwinShader.Type.LitSkinnedModel, ShaderOf(skin).ShaderType);
        Assert.All([rigid, skin], material => Assert.Equal("fur-id", _assets.Get<Material>(material).Parameters[TlmMaterials.BlenderMaterialParameter]?.ToString()));

        // Read again, both are the ones made the first time
        data.ReadTlm(file);
        Assert.Equal((rigid, skin), (RigidMaterial(), SkinMaterial()));

        foreach (var part in file.Root!.Traverse().Where(node => node[TlmNodes.MeshKey] is JsonObject).SelectMany(node => node[TlmNodes.MeshKey]!["parts"]!.AsArray()))
        {
            part!["material"] = -1;
        }

        data.ReadTlm(file);
        Assert.Equal(TwinShader.Type.LitSkinnedModel, ShaderOf(SkinMaterial()).ShaderType);
        Assert.NotEqual(TwinShader.Type.LitSkinnedModel, ShaderOf(RigidMaterial()).ShaderType);

        LabURI RigidMaterial() => _project.AssetManager.GetAssetData<RigidModelData>(data.RigidModelIds[0]).Materials[0];
        LabURI SkinMaterial() => _project.AssetManager.GetAssetData<SkinData>(data.Skin).SubSkins[0].Material;
        LabShader ShaderOf(LabURI material) => _project.AssetManager.GetAssetData<MaterialData>(material).Shaders[0];
    }

    // The add-on edits a project material's settings, exporting the model brings what was changed in Blender: the material takes them in
    // place and is saved, a picture made in Blender becomes a texture of the material and a picture painted over in Blender goes into that
    // same texture, and the file is written again without the settings
    [AvaloniaFact]
    public void ProjectMaterialsTakeTheSettingsChangedInBlender()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var varnish = _assets.AddMaterial("Varnish");
        varnish.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var rigidModel = _assets.AddRigidModel("Chair", varnish.URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        var settings = JsonNode.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(((IAsset)varnish).GetData<MaterialData>()))!.AsObject();
        settings["Shaders"]![0]!["ABlending"] = 1;
        settings["Shaders"]![0]!["Image"] = 0;
        WithSettings(rigidModel.FullDataPath, settings, 0xFF20C040, changed: [new JsonArray("Shaders", 0, "ABlending"), new JsonArray("Shaders", 0, "TextureId")]);

        ((IAsset)rigidModel).GetData<RigidModelData>();

        var shader = ((IAsset)varnish).GetData<MaterialData>().Shaders[0];
        Assert.Equal(TwinShader.AlphaBlending.ON, shader.ABlending);
        Assert.True(Single.IsNaN(shader.LeftoverVector.X));
        var texture = _assets.Get<Texture>(shader.TextureId);
        Assert.Equal("scratch-id", texture.Parameters[TlmMaterials.BlenderImageParameter]?.ToString());
        Assert.Equal(0xFF20C040, ((IAsset)texture).GetData<TextureData>().GetPixels()[0]);
        Assert.Null(TlmFile.Load(rigidModel.FullDataPath).Materials[0]!["data"]);
        varnish.UnloadData();
        Assert.Equal(TwinShader.AlphaBlending.ON, ((IAsset)varnish).GetData<MaterialData>().Shaders[0].ABlending);

        // The same picture again, the same texture
        var assetsBefore = _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal);
        WithSettings(rigidModel.FullDataPath, settings, 0xFF20C040, changed: []);
        rigidModel.UnloadData();
        ((IAsset)rigidModel).GetData<RigidModelData>();

        Assert.Equal(texture.URI, ((IAsset)varnish).GetData<MaterialData>().Shaders[0].TextureId);
        Assert.Equal(assetsBefore, _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal));

        // Painted over in Blender, the same texture gets the pixels
        WithSettings(rigidModel.FullDataPath, settings, 0xFF0000FF, changed: []);
        rigidModel.UnloadData();
        ((IAsset)rigidModel).GetData<RigidModelData>();

        Assert.Equal(texture.URI, ((IAsset)varnish).GetData<MaterialData>().Shaders[0].TextureId);
        Assert.Equal(0xFF0000FF, PixelOfTexture(texture.URI));
        Assert.Equal(assetsBefore, _project.AssetManager.GetAssets().Count(asset => !asset.IsInternal));
    }

    // A material made in Blender with the add-on's settings becomes a material of the project with them, and exported again it's the same
    // material, taking the settings and pictures Blender brings in place
    [AvaloniaFact]
    public void MaterialsMadeInBlenderComeWithTheirSettings()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var rigidModel = _assets.AddRigidModel("Window", _assets.AddMaterial("Frame").URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        var shader = JsonNode.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(new LabShader { ShaderType = TwinShader.Type.UnlitEnvironmentMap, ABlending = TwinShader.AlphaBlending.ON }))!.AsObject();
        shader["Image"] = 0;
        var settings = new JsonObject { ["ActivatedShaders"] = 0, ["Name"] = "GLASS", ["RenderBucket"] = 16, ["Shaders"] = new JsonArray(shader) };
        WithSettings(rigidModel.FullDataPath, settings, 0xFF808080, blenderMaterial: "glass-id");

        var material = _assets.Get<Material>(((IAsset)rigidModel).GetData<RigidModelData>().Materials[0]);

        Assert.Equal(("glass-id", "Rigid"), (material.Parameters[TlmMaterials.BlenderMaterialParameter]?.ToString(), material.Parameters[TlmMaterials.BlenderMaterialUseParameter]?.ToString()));
        var data = ((IAsset)material).GetData<MaterialData>();
        Assert.Equal(("GLASS", 16u, TwinShader.Type.UnlitEnvironmentMap, TwinShader.AlphaBlending.ON), (data.Name, data.RenderBucket, data.Shaders[0].ShaderType, data.Shaders[0].ABlending));
        var texture = data.Shaders[0].TextureId;
        Assert.Equal("scratch-id", _assets.Get(texture).Parameters[TlmMaterials.BlenderImageParameter]?.ToString());

        settings["RenderBucket"] = 17;
        WithSettings(rigidModel.FullDataPath, settings, 0xFF2020C0, blenderMaterial: "glass-id", changed: [new JsonArray("RenderBucket")]);
        rigidModel.UnloadData();

        Assert.Equal(material.URI, ((IAsset)rigidModel).GetData<RigidModelData>().Materials[0]);
        data = ((IAsset)material).GetData<MaterialData>();
        Assert.Equal((17u, texture), (data.RenderBucket, data.Shaders[0].TextureId));
        Assert.Equal(0xFF2020C0, PixelOfTexture(texture));
    }

    // A picture made in Blender is found again by its Blender ID among the ones made for its model: a blend file copied and exported over
    // another model makes that model's own texture, the first model's texture keeps its pixels
    [AvaloniaFact]
    public void BlenderPicturesAreFoundByTheirIdWithinTheirModel()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var shader = JsonNode.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(new LabShader { TxtMapping = TwinShader.TextureMapping.ON }))!.AsObject();
        shader["Image"] = 0;
        var settings = new JsonObject { ["ActivatedShaders"] = 0, ["Name"] = "FRAME", ["RenderBucket"] = 2, ["Shaders"] = new JsonArray(shader) };
        var spin = AddWindow("Spin", 0xFFC02020);
        var dead = AddWindow("Dead", 0xFF2020C0);

        var spinTexture = TextureOf(spin);
        var deadTexture = TextureOf(dead);

        Assert.NotEqual(spinTexture, deadTexture);
        Assert.Equal((0xFFC02020, 0xFF2020C0), (PixelOfTexture(spinTexture), PixelOfTexture(deadTexture)));
        Assert.Equal(spin.URI.ToString(), _assets.Get<Texture>(spinTexture).Parameters[BlenderAssets.OwnerParameter]?.ToString());

        RigidModel AddWindow(string name, uint color)
        {
            var rigidModel = _assets.AddRigidModel(name, _assets.AddMaterial($"{name} Frame").URI);
            rigidModel.Serialize(SerializationFlags.SaveData);
            WithSettings(rigidModel.FullDataPath, settings, color, blenderMaterial: "window-id");
            return rigidModel;
        }

        LabURI TextureOf(RigidModel rigidModel) =>
            _project.AssetManager.GetAssetData<MaterialData>(((IAsset)rigidModel).GetData<RigidModelData>().Materials[0]).Shaders[0].TextureId;
    }

    private uint PixelOfTexture(LabURI texture) => ((IAsset)_assets.Get<Texture>(texture)).GetData<TextureData>().GetPixels()[0];

    private static byte[] SettingsPicture(uint color) => TextureData.CreateSolidColor(null!, 16, color).GetPngBytes();

    private static string PngHash(uint color) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(SettingsPicture(color))).ToLowerInvariant();

    // A cut-out made in Blender passes where its alpha is at least the cut-off, the GS's alpha bytes having 128 as 1
    [AvaloniaFact]
    public void CutOutsMadeInBlenderPassFromTheirCutOff()
    {
        _project.BuildProjectTree("Global PS2/Material", "Global PS2/Texture");
        var rigidModel = _assets.AddRigidModel("Fence", _assets.AddMaterial("Wire").URI);
        rigidModel.Serialize(SerializationFlags.SaveData);
        var file = TlmFile.Load(rigidModel.FullDataPath);
        file.Materials[0] = new JsonObject { ["name"] = "Leaves", ["blender_id"] = "leaves-id", ["alpha"] = "CLIP", ["alpha_cutoff"] = 0.5f };
        file.Save(rigidModel.FullDataPath);

        var shader = _project.AssetManager.GetAssetData<MaterialData>(((IAsset)rigidModel).GetData<RigidModelData>().Materials[0]).Shaders[0];

        Assert.Equal((TwinShader.AlphaTest.ON, TwinShader.AlphaTestMethod.GEQUAL, (byte)64), (shader.ATest, shader.ATestMethod, shader.AlphaValueToBeComparedTo));
    }

    // The model's first material as the add-on exports it: its settings with the paths of what was changed since TT Lab last had them
    // (none for all of them) and its picture
    private static void WithSettings(string path, JsonObject settings, uint color, string? blenderMaterial = null, JsonArray? changed = null, JsonArray? sources = null)
    {
        var file = TlmFile.Load(path);
        var png = SettingsPicture(color);
        var entry = file.Materials[0]!.AsObject();
        if (blenderMaterial != null)
        {
            entry = new JsonObject { ["name"] = "Glass", ["blender_id"] = blenderMaterial };
            file.Materials[0] = entry;
        }

        entry["data"] = settings.DeepClone();
        entry["images"] = new JsonArray(new JsonObject { ["png"] = file.Write(png.AsSpan()), ["name"] = "scratch.png", ["blender_id"] = "scratch-id" });
        if (changed != null)
        {
            entry["changed"] = changed;
        }

        if (sources != null)
        {
            entry["shader_sources"] = sources;
        }

        file.Json[TlmMaterials.ExportedByKey] = "twin_tech_tools test";
        file.Save(path);
    }

    // NTSC's beach draws a part of Cortex's skin with a StandardLit material, which only gets a warning
    [Fact]
    public void SkinsOfAnotherShaderAreStillBuilt()
    {
        var skin = ((IAsset)_assets.AddSkin(_assets.AddMaterial("Varnish").URI)).GetData<SkinData>();
        var blendSkin = ((IAsset)_assets.AddBlendSkin(_assets.AddMaterial("Lacquer").URI)).GetData<BlendSkinData>();

        Assert.Equal(2, ((ITwinSkin)skin.Export(new PS2ItemFactory())).SubSkins.Count);
        Assert.NotEmpty(((ITwinBlendSkin)blendSkin.Export(new PS2ItemFactory())).SubBlends);
    }

    // Creating a project reads the files of skins two models share back while other writes write their materials and let go of them:
    // the check read a material half let go of, found no shaders and warned about PAL's Aku Aku
    [Fact]
    public void ReadingASkinWhileAProjectIsCreatedLeavesItsMaterialsAlone()
    {
        var data = ((IAsset)_assets.AddOgi()).GetData<OGIData>();
        var file = data.WriteTlm();
        // Let go of without a file to load it back from, looking at its data throws (its hash is worked out, like creation's are)
        var plain = _assets.AddMaterial("Plain");
        ((IAsset)plain).GetDataHash();
        ((IAsset)plain).UnloadData();
        file.Materials[0]!["uri"] = plain.URI.ToString();

        using (_project.AssetManager.HookLookups(_ => { }))
        {
            data.ReadTlm(file);
        }

        Assert.False(((IAsset)plain).IsLoaded);
    }

    // The model's material of the index as an add-on of before the add-on's settings exported a material of its picture
    private static void WithBlenderMaterial(string path, byte[] png, int index = 1, string id = "wood-id", bool exported = false)
    {
        var file = TlmFile.Load(path);
        file.Materials[index] = new JsonObject { ["name"] = "Wood", ["blender_id"] = id, ["alpha"] = "BLEND", ["image"] = new JsonObject { ["png"] = file.Write(png.AsSpan()), ["name"] = "wood.png" } };
        if (exported)
        {
            file.Json[TlmMaterials.ExportedByKey] = "twin_tech_tools test";
        }

        file.Save(path);
    }
}
