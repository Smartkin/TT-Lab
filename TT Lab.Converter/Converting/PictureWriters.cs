using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;

namespace TT_Lab.Converter.Converting;

// A PSM and a font are pictures with what they're laid out by. Their parts (PTCs, each a texture and a material) aren't files of their own: a
// picture of tiles is one PNG the right way up, anything else a PNG per part in their order, a font's pages their textures as they are (the
// game's way up, which the characters' boxes go by), and each part's material is in the JSON next to them
internal static class PictureWriters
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

    public static string WritePsm(ConversionContext context, IAsset asset, string stem)
    {
        var parts = PsmParts.Of(asset);
        var psm = asset.GetData<PSMData>();
        var layout = parts.Layout;
        var data = new JObject { ["IsPicture"] = layout.IsPicture, ["Width"] = layout.Width, ["Height"] = layout.Height };
        var file = stem + ".json";
        string? picture = null;
        if (layout.IsPicture)
        {
            picture = stem + ".png";
            context.Output.WriteBytes(picture, parts.PicturePng());
            data["Picture"] = picture;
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
                var partFile = $"{stem}/{part.Index}.png";
                context.Output.WriteBytes(partFile, parts.PartPng(part.Index));
                entry["File"] = partFile;
            }

            entry["Material"] = MaterialOf(psm.PTCs[part.Index]);
            written.Add(entry);
        }

        data["Parts"] = written;
        context.Output.WriteJson(file, AssetWriters.Document(asset, data));
        return file;
    }

    public static string WriteFont(ConversionContext context, IAsset asset, string stem)
    {
        var assets = AssetManager.Get();
        var font = asset.GetData<FontData>();
        var data = AssetWriters.DataOf(asset);
        data.Remove(nameof(FontData.FontPages));
        var pages = new JArray();
        for (var index = 0; index < font.FontPages.Count; index++)
        {
            var part = assets.GetAssetData<PTCData>(font.FontPages[index]);
            var pageFile = $"{stem}/{index}.png";
            context.Output.CopyFile(assets.GetAsset<Texture>(part.TextureID).FullDataPath, pageFile);
            pages.Add(new JObject { ["File"] = pageFile, ["Material"] = MaterialOf(font.FontPages[index]) });
        }

        data["Pages"] = pages;
        var file = stem + ".json";
        context.Output.WriteJson(file, AssetWriters.Document(asset, data));
        return file;
    }

    // Its shaders draw the part's picture, the texture they link to has no file of its own
    private static JToken MaterialOf(LabURI ptc)
    {
        var assets = AssetManager.Get();
        var material = assets.GetAssetData<PTCData>(ptc).MaterialID;
        if (material == LabURI.Empty || !assets.DoesAssetExist(material))
        {
            return JValue.CreateNull();
        }

        var document = AssetWriters.Document(assets.GetAsset(material));
        foreach (var shader in document["Data"]![nameof(MaterialData.Shaders)]!.Children<JObject>())
        {
            shader.Remove(nameof(LabShader.TextureId));
        }

        return document;
    }
}
