using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;

namespace TT_Lab.Pc.Documents;

// A PSM and a font are pictures with what they're laid out by. Their parts (PTCs, each a texture and a material) have no entries: a picture of tiles is one
// PNG the right way up, anything else a PNG per part in their order, a font's pages their textures as they are (the game's way up, which the characters'
// boxes go by), and each part's material is in the JSON
internal static class PictureDocuments
{
    // Every PTC a PSM or a font is made of and the textures and materials those are made of
    public static HashSet<LabURI> PartsOf(IAsset picture)
    {
        var assets = AssetManager.Get();
        var ptcs = picture is PSM ? picture.GetData<PSMData>().PTCs : picture.GetData<FontData>().FontPages;
        var parts = new HashSet<LabURI>();
        foreach (var ptc in ptcs.Where(assets.DoesAssetExist))
        {
            var part = assets.GetAssetData<PTCData>(ptc);
            parts.Add(ptc);
            parts.Add(part.TextureID);
            parts.Add(part.MaterialID);
        }

        return parts;
    }

    // The picture's JSON at <stem>.json and its PNGs next to it, by their paths
    public static (JObject Json, IReadOnlyList<(string Path, byte[] Png)> Pictures) Psm(IAsset asset, string stem)
    {
        var parts = PsmParts.Of(asset);
        var psm = asset.GetData<PSMData>();
        var layout = parts.Layout;
        var pictures = new List<(string, byte[])>();
        var json = new JObject { ["IsPicture"] = layout.IsPicture, ["Width"] = layout.Width, ["Height"] = layout.Height };
        if (layout.IsPicture)
        {
            var picture = $"{stem}.png";
            pictures.Add((picture, parts.PicturePng()));
            json["Picture"] = picture;
        }

        var written = new JArray();
        foreach (var part in parts.Parts)
        {
            var entry = new JObject
            {
                ["Index"] = part.Index, ["X"] = part.Place.X, ["Y"] = part.Place.Y, ["Width"] = part.Place.Width, ["Height"] = part.Place.Height,
                ["Name"] = part.Name
            };
            if (!layout.IsPicture)
            {
                var file = $"{stem}/{part.Index}.png";
                pictures.Add((file, parts.PartPng(part.Index)));
                entry["File"] = file;
            }

            entry["Material"] = MaterialOf(psm.PTCs[part.Index]);
            written.Add(entry);
        }

        json["Parts"] = written;
        return (json, pictures);
    }

    public static (JObject Json, IReadOnlyList<(string Path, byte[] Png)> Pictures) Font(IAsset asset, string stem)
    {
        var assets = AssetManager.Get();
        var font = asset.GetData<FontData>();
        var json = JsonDocuments.DataOf(asset);
        json.Remove(nameof(FontData.FontPages));
        var pictures = new List<(string, byte[])>();
        var pages = new JArray();
        for (var index = 0; index < font.FontPages.Count; index++)
        {
            var part = assets.GetAssetData<PTCData>(font.FontPages[index]);
            var file = $"{stem}/{index}.png";
            pictures.Add((file, File.ReadAllBytes(assets.GetAsset<Texture>(part.TextureID).FullDataPath)));
            pages.Add(new JObject { ["File"] = file, ["Material"] = MaterialOf(font.FontPages[index]) });
        }

        json["Pages"] = pages;
        return (json, pictures);
    }

    // Its shaders draw the part's picture, the texture they link to has no entry
    private static JToken MaterialOf(LabURI ptc)
    {
        var assets = AssetManager.Get();
        var material = assets.GetAssetData<PTCData>(ptc).MaterialID;
        if (material == LabURI.Empty || !assets.DoesAssetExist(material))
        {
            return JValue.CreateNull();
        }

        var document = JsonDocuments.DataOf(assets.GetAsset(material));
        foreach (var shader in document[nameof(MaterialData.Shaders)]!.Children<JObject>())
        {
            shader.Remove(nameof(LabShader.TextureId));
        }

        return document;
    }
}
