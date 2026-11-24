using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using TT_Lab.AssetData.Graphics.TlModel;

namespace TT_Lab.Pc.Documents;

// Model files with their links in the package's paths: TT Lab's own contents, but for the materials (and a collision's surfaces) being entries of the
// package and Blender's bookkeeping left out
internal static class ModelDocuments
{
    private const string UriKey = "uri";
    private const string NameKey = "name";
    private const string SurfaceKey = "surface";
    private const string SurfacesKey = "surfaces";

    // The materials a file's parts are drawn with, by their URIs in the order of their indexes (none for one the file keeps in itself)
    public static IReadOnlyList<string?> MaterialsOf(JsonObject json)
    {
        return (json["materials"] as JsonArray ?? []).Select(material => material?[UriKey] is JsonValue uri ? uri.GetValue<string>() : null).ToList();
    }

    // The file as the package has it, its names TT Lab's
    public static byte[] Bytes(TlmFile file, Func<string, string?> pathOf)
    {
        if (file.Root is { } root)
        {
            WriteSurfaces(root, pathOf);
        }

        for (var index = 0; index < file.Materials.Count; index++)
        {
            // One a file of Blender's keeps in itself has no entry
            var path = file.Materials[index]?[UriKey] is JsonValue uri ? pathOf(uri.GetValue<string>()) : null;
            file.Materials[index] = new JsonObject { [UriKey] = path, [NameKey] = path == null ? null : NameOf(path) };
        }

        file.Json.Remove(TlmMaterials.ExportedByKey);
        using var stream = new MemoryStream();
        file.WriteTo(stream);
        return stream.ToArray();
    }

    // An entry's name without its folder and extension
    public static string NameOf(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    private static void WriteSurfaces(JsonObject node, Func<string, string?> pathOf)
    {
        if (node[SurfacesKey] is JsonArray surfaces)
        {
            foreach (var surface in surfaces.OfType<JsonObject>())
            {
                if (surface[SurfaceKey] is JsonValue uri && uri.TryGetValue<string>(out var text) && text.StartsWith("res://", StringComparison.Ordinal))
                {
                    surface[SurfaceKey] = pathOf(text);
                }
            }
        }

        foreach (var child in (node["children"] as JsonArray ?? []).OfType<JsonObject>())
        {
            WriteSurfaces(child, pathOf);
        }
    }
}
