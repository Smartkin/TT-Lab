using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Collision;
using TT_Lab.AssetData.Instance.Scenery;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Extensions;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;
using Twinsanity.TwinsanityInterchange.Common.Lights;
using TwinVector4 = Twinsanity.TwinsanityInterchange.Common.Vector4;

namespace TT_Lab.Pc;

// Levels' sceneries taken apart: every different mesh a model of its own, the collision and the dynamic scenery models of the level's, and the rest (where the
// meshes are, the tree the game culls them with, the lights) in the level's file
internal sealed partial class PcPackager
{
    private const string MeshName = "Mesh";
    private const int HashLength = 16;

    private void MakeSceneries()
    {
        ForEach(_levels.Where(level => !level.IsDefault).ToList(), "Sceneries", 0.44, 0.64, level => level.Chunk.URI, level =>
        {
            var scenery = level.Chunk.ChunkResources.Where(_assets.DoesAssetExist).Select(_assets.GetAsset).OfType<Scenery>().FirstOrDefault();
            if (scenery == null)
            {
                return;
            }

            CheckTaken(scenery);
            MakeScenery(level, scenery, ((IAsset)scenery).GetData<SceneryData>());
        });
    }

    private void MakeScenery(LevelSource level, Scenery scenery, SceneryData data)
    {
        var meshes = new Dictionary<LabURI, string>();
        // The tree's nodes in the order the game has them, with the values it keeps: Build and Layout go through the same nodes
        var layout = SceneryTree.Layout(data.RootCell, data.TreeDepth, data.Placements);
        var built = data.BuildTree(_ => 0);
        var tree = new JArray();
        for (var index = 0; index < layout.Count; index++)
        {
            var node = built[index];
            tree.Add(new JObject
            {
                ["Path"] = layout[index].Path,
                ["BoundsCenter"] = Vector(node.BoundsCenter),
                ["BoundsMin"] = Vector(node.BoundsMin),
                ["BoundsMax"] = Vector(node.BoundsMax),
                ["BoundsHalfSize"] = Vector(node.BoundsHalfSize),
                ["Placements"] = new JArray(layout[index].Meshes.Concat(layout[index].Lods).Cast<object>().ToArray())
            });
        }

        level.Scenery = new JObject
        {
            ["Fog"] = data.Fog,
            ["UnusedByte"] = data.UnusedByte,
            ["TreeDepth"] = data.TreeDepth,
            ["BoundsMin"] = new JArray(data.BoundsMin.X, data.BoundsMin.Y, data.BoundsMin.Z),
            ["BoundsMax"] = new JArray(data.BoundsMax.X, data.BoundsMax.Y, data.BoundsMax.Z),
            ["Placements"] = new JArray(data.Placements.Select(placement => Placement(level, placement, meshes))),
            ["Tree"] = tree,
            ["AmbientLights"] = Lights(data.AmbientLights),
            ["DirectionalLights"] = Lights(data.DirectionalLights),
            ["PointLights"] = Lights(data.PointLights),
            ["SpotLights"] = Lights(data.SpotLights),
            ["LightOrder"] = new JArray(data.LightOrder.Cast<object>().ToArray())
        };
        level.Meshes.UnionWith(meshes.Values);
        if (data.CollisionDataOrNull() is { } collision)
        {
            level.Collision = MakeCollision(level, scenery, collision);
        }

        if (data.DynamicScenery != LabURI.Empty && _assets.DoesAssetExist(data.DynamicScenery) && _assets.GetAssetData<DynamicSceneryData>(data.DynamicScenery) is { DynamicModels.Count: > 0 } dynamic)
        {
            level.DynamicScenery = MakeDynamicScenery(level, scenery, dynamic);
        }
    }

    private JObject Placement(LevelSource level, SceneryPlacement placement, Dictionary<LabURI, string> meshes)
    {
        var json = new JObject();
        if (placement.IsLod)
        {
            var lod = _assets.GetAssetData<LodModelData>(placement.Model);
            json["Levels"] = new JArray(lod.Meshes.Select(mesh => MeshPath(level, mesh, meshes)));
            json["LodType"] = lod.Type.ToString();
            json["MinDrawDistance"] = lod.MinDrawDistance;
            json["MaxDrawDistance"] = lod.MaxDrawDistance;
            json["SwitchDistances"] = new JArray(lod.SwitchDistances.Cast<object>().ToArray());
        }
        else
        {
            json["Mesh"] = MeshPath(level, placement.Model, meshes);
        }

        json["Matrix"] = new JArray(TlmNodes.ToArray(placement.Matrix.ToSystem()).Cast<object>().ToArray());
        json["BoundingBox"] = placement.Box == null ? new JArray() : new JArray(Vector(placement.Box.V1).Concat(Vector(placement.Box.V2)));
        return json;
    }

    // A placed mesh as a model file of its own, named after what it is: the same mesh of other levels, or placed again in this one, is the same entry
    private string MeshPath(LevelSource level, LabURI uri, Dictionary<LabURI, string> meshes)
    {
        if (meshes.TryGetValue(uri, out var path))
        {
            return path;
        }

        var file = new TlmFile(MeshData.TlmAssetType, MeshName);
        var root = TlmNodes.Create("mesh", MeshName);
        root[TlmNodes.MeshKey] = _assets.GetAssetData<MeshData>(uri).WriteTlmMesh(file, new TlmMaterials(file));
        file.Root = root;
        var (content, links) = ModelContent(file, level);
        path = $"{PcKinds.Mesh}/{content.Hash[..HashLength]}{PcKinds.ModelExtension}";
        SetEntry(path, PcKinds.Mesh, content, links);
        return meshes[uri] = path;
    }

    // A model of a level's as the package has it, with the materials it's drawn with there
    private (Content Content, IReadOnlyList<string> Links) ModelContent(TlmFile file, LevelSource level)
    {
        var links = ModelDocuments.MaterialsOf(file.Json).OfType<string>().Select(material => _paths[material, level.Path]).OfType<string>().Distinct().ToList();
        return (Add(ModelDocuments.Bytes(file, uri =>
        {
            var path = _paths[uri, level.Path];
            if (path == null)
            {
                Warn($"{level.Chunk.Alias}'s scenery uses {uri}, which isn't in the package");
            }

            return path;
        })), links);
    }

    // The collision with the tree TT Lab builds for the game: its boxes, the leaves' runs of triangles and the triangles in the tree's order
    private string MakeCollision(LevelSource level, Scenery scenery, CollisionData collision)
    {
        var file = new TlmFile("Collision", scenery.Name);
        var root = collision.WriteTlmNode(file);
        var surfaces = collision.Triangles.Select(triangle => triangle.Surface).Distinct().Select((surface, index) => (surface, index)).ToDictionary(entry => entry.surface, entry => (uint)entry.index);
        var faces = collision.Triangles.Select(triangle => new BvhBuilder.Face(triangle.Face.Indexes![0], triangle.Face.Indexes[1], triangle.Face.Indexes[2])).ToList();
        var tree = BvhBuilder.Build(faces, collision.Vertexes);
        root["tree"] = new JsonObject
        {
            ["min"] = file.Write(tree.Nodes.SelectMany(node => new[] { node.Min.x, node.Min.y, node.Min.z }).ToList()),
            ["max"] = file.Write(tree.Nodes.SelectMany(node => new[] { node.Max.x, node.Max.y, node.Max.z }).ToList()),
            ["first_child"] = file.Write(tree.Nodes.Select(node => node.Left).ToList()),
            ["second_child"] = file.Write(tree.Nodes.Select(node => node.Right).ToList()),
            ["group_first"] = file.Write(tree.Groups.Select(group => (uint)group.Offset).ToList()),
            ["group_count"] = file.Write(tree.Groups.Select(group => (uint)group.Size).ToList()),
            ["vertexes"] = file.Write(collision.Vertexes.SelectMany(vertex => new[] { vertex.X, vertex.Y, vertex.Z }).ToList()),
            ["triangles"] = file.Write(tree.TriangleOrder.SelectMany(index => new[] { (uint)faces[index].A, (uint)faces[index].B, (uint)faces[index].C }).ToList()),
            ["surfaces"] = file.Write(tree.TriangleOrder.Select(index => surfaces[collision.Triangles[index].Surface]).ToList())
        };
        file.Root = root;
        return SetLevelModel(level, PcKinds.Collision, file, surfaces.Keys.Select(surface => LinkPath(surface, level.Path)).OfType<string>().ToList());
    }

    private string MakeDynamicScenery(LevelSource level, Scenery scenery, DynamicSceneryData dynamic)
    {
        var file = new TlmFile(DynamicSceneryData.TlmAssetType, scenery.Name);
        file.Root = dynamic.WriteTlmNode(file, new TlmMaterials(file));
        return SetLevelModel(level, PcKinds.DynamicScenery, file, []);
    }

    private string SetLevelModel(LevelSource level, string kind, TlmFile file, IReadOnlyList<string> links)
    {
        var (content, materials) = ModelContent(file, level);
        var path = $"{kind}/{level.Path}{PcKinds.ModelExtension}";
        SetEntry(path, kind, content, materials.Concat(links).ToList());
        return path;
    }

    // Lists are by kind, and the tools' bounds the game works out again are left as they are
    private static JArray Lights<T>(IEnumerable<T> lights) where T : Light
    {
        return new JArray(lights.Select(light =>
        {
            var json = JObject.FromObject(light);
            json.Remove(nameof(Light.Type));
            JsonDocuments.LeaveOutEditorValues(json);
            return json;
        }));
    }

    private static JArray Vector(TwinVector4 vector) => new(vector.X, vector.Y, vector.Z, vector.W);
}
