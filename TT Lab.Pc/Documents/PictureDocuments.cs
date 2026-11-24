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
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.Pc.Documents;

// The disc's pictures (PSM), fonts (PSF) and single textures (PTC): whatever textures the game keeps one in, it's one PNG and the one material it's drawn
// with, whose picture is the PNG. A picture of tiles is put together, icons are on a sheet and a font's pages side by side, the JSON says where each icon
// and each character is. What the game keeps upside down (all but a PTC of its own) is the right way up
internal static class PictureDocuments
{
    // Between the pages of a font, the icons have PsmLayout's
    private const int Gap = PsmLayout.SheetGap;
    // Of the gap, half is filled with the edge next to it, what a texture that's clamped shows past its edge
    private const int Border = Gap / 2;
    // The game's boxes are in sixteenths of a texel, which TT Lab shows a hair bigger (VectorCharacterData)
    private const float ToTexels = 4095.9375f / 4096;

    internal sealed record Document(JObject Json, byte[] Png);

    private sealed record Part(int Width, int Height, uint[] Pixels);

    // What a picture, a font or a texture is made of: its PTCs and the textures and materials those are made of
    public static HashSet<LabURI> PartsOf(IAsset asset)
    {
        var parts = new HashSet<LabURI>();
        foreach (var ptc in PtcsOf(asset).Where(AssetManager.Get().DoesAssetExist))
        {
            var data = AssetManager.Get().GetAssetData<PTCData>(ptc);
            parts.UnionWith([ptc, data.TextureID, data.MaterialID]);
        }

        parts.Remove(asset.URI);
        return parts;
    }

    // The document of an asset whose PNG is at the path. link gives what a link to anything but the picture itself is written as
    public static Document Of(IAsset asset, string picture, Func<LabURI, JToken> link, Action<string> warn)
    {
        CheckParts(asset);
        var (json, pixels) = asset switch
        {
            PSM => Psm(asset),
            Font => FontOf(asset),
            _ => Texture(asset)
        };
        json.AddFirst(new JProperty("Material", MaterialOf(asset, picture, link, warn)));
        json.AddFirst(new JProperty("Height", pixels.Height));
        json.AddFirst(new JProperty("Width", pixels.Width));
        json.AddFirst(new JProperty("Picture", picture));
        return new Document(json, TextureData.EncodePng(pixels.Pixels, pixels.Width, pixels.Height));
    }

    private static IReadOnlyList<LabURI> PtcsOf(IAsset asset) => asset switch
    {
        PSM => asset.GetData<PSMData>().PTCs,
        Font => asset.GetData<FontData>().FontPages,
        _ => [asset.URI]
    };

    // A picture is made of all its parts or not at all
    private static void CheckParts(IAsset asset)
    {
        var assets = AssetManager.Get();
        foreach (var ptc in PtcsOf(asset))
        {
            if (!assets.DoesAssetExist(ptc))
            {
                throw new InvalidDataException($"its part {ptc} isn't in the project");
            }

            var texture = assets.GetAssetData<PTCData>(ptc).TextureID;
            if (!assets.DoesAssetExist(texture) || !assets.GetAssetData<TextureData>(texture).HasPixels)
            {
                throw new InvalidDataException($"its part {ptc} has no picture");
            }
        }
    }

    private static (JObject Json, Part Pixels) Psm(IAsset asset)
    {
        var parts = PsmParts.Of(asset);
        var layout = parts.Layout;
        if (layout.IsPicture)
        {
            return (new JObject(), new Part(layout.Width, layout.Height, parts.Pixels));
        }

        var json = new JObject
        {
            ["Parts"] = new JArray(parts.Parts.Select(part => new JObject
            {
                ["Name"] = part.Name, ["X"] = part.Place.X, ["Y"] = part.Place.Y, ["Width"] = part.Place.Width, ["Height"] = part.Place.Height
            }))
        };
        foreach (var place in layout.Parts)
        {
            ExtendEdges(parts.Pixels, layout.Width, layout.Height, place.X, place.Y, place.Width, place.Height);
        }

        return (json, new Part(layout.Width, layout.Height, parts.Pixels));
    }

    private static (JObject Json, Part Pixels) FontOf(IAsset asset)
    {
        var assets = AssetManager.Get();
        var font = asset.GetData<FontData>();
        var pages = new List<(Part Page, int Left)>();
        var left = 0;
        foreach (var page in font.FontPages)
        {
            var texture = assets.GetAssetData<TextureData>(assets.GetAssetData<PTCData>(page).TextureID);
            pages.Add((new Part(texture.Width, texture.Height, PsmLayout.Flip(texture.GetPixels(), texture.Width, texture.Height)), left));
            left += texture.Width + Gap;
        }

        var width = Math.Max(left - Gap, 0);
        var height = pages.Select(page => page.Page.Height).DefaultIfEmpty(0).Max();
        var pixels = new uint[width * height];
        foreach (var (page, x) in pages)
        {
            for (var row = 0; row < page.Height; row++)
            {
                Array.Copy(page.Pixels, row * page.Width, pixels, row * width + x, page.Width);
            }

            ExtendEdges(pixels, width, height, x, 0, page.Width, page.Height);
        }

        var json = new JObject
        {
            ["FirstCharacter"] = font.FirstCharacter,
            ["Characters"] = new JArray(font.CharacterData.Select(character => Box(character, pages)))
        };
        return (json, new Part(width, height, pixels));
    }

    // Where a character's glyph is in the picture, none without a size. The game's box is from the middle of its first texel (the GS draws a pixel with what's
    // at its corner) and goes up from the glyph's top on a page that's upside down. Page 0 and 1 are the first one
    private static JToken Box(VectorCharacterData character, List<(Part Page, int Left)> pages)
    {
        var (width, height) = (Texels(character.Size.X), Texels(character.Size.Y));
        var index = Math.Max(character.FontPageSpecifier - 1, 0);
        if (width <= 0 || height <= 0 || index >= pages.Count)
        {
            return JValue.CreateNull();
        }

        var (page, left) = pages[index];
        return new JObject
        {
            ["X"] = left + Texels(character.PageUv.X) - 0.5f,
            ["Y"] = page.Height - Texels(character.PageUv.Y) - 0.5f,
            ["Width"] = width,
            ["Height"] = height
        };
    }

    private static float Texels(float value) => MathF.Round(value * ToTexels * 16) / 16;

    private static (JObject Json, Part Pixels) Texture(IAsset asset)
    {
        var texture = AssetManager.Get().GetAssetData<TextureData>(asset.GetData<PTCData>().TextureID);
        return (new JObject(), new Part(texture.Width, texture.Height, texture.GetPixels()));
    }

    // What's around a part of a sheet gets its edges' pixels, so what's drawn of it alone has nothing of its neighbours at its edges
    private static void ExtendEdges(uint[] pixels, int width, int height, int left, int top, int partWidth, int partHeight)
    {
        if (partWidth == 0 || partHeight == 0)
        {
            return;
        }

        for (var y = Math.Max(top - Border, 0); y < Math.Min(top + partHeight + Border, height); y++)
        {
            for (var x = Math.Max(left - Border, 0); x < Math.Min(left + partWidth + Border, width); x++)
            {
                var fromX = Math.Clamp(x, left, left + partWidth - 1);
                var fromY = Math.Clamp(y, top, top + partHeight - 1);
                pixels[y * width + x] = pixels[fromY * width + fromX];
            }
        }
    }

    // The material all of it is drawn with, the first part's. The game's parts have a material each that only differ in what the game doesn't read
    private static JToken MaterialOf(IAsset asset, string picture, Func<LabURI, JToken> link, Action<string> warn)
    {
        var assets = AssetManager.Get();
        JObject? material = null;
        JToken? drawn = null;
        foreach (var part in PtcsOf(asset).Select(ptc => assets.GetAssetData<PTCData>(ptc)).Where(part => part.MaterialID != LabURI.Empty && assets.DoesAssetExist(part.MaterialID)))
        {
            var document = JsonDocuments.DataOf(assets.GetAsset(part.MaterialID));
            JsonDocuments.ReplaceLinks(document, uri => uri == part.TextureID ? picture : link(uri));
            var drawnHere = WhatsRead(document);
            if (material == null)
            {
                material = document;
                drawn = drawnHere;
            }
            else if (!JToken.DeepEquals(drawn, drawnHere))
            {
                warn($"{asset.URI}'s parts are drawn with different materials, its picture is drawn with the first one's");
                break;
            }
        }

        return (JToken?)material ?? JValue.CreateNull();
    }

    // A material without its name and what the game doesn't read of it with the settings it has
    private static JObject WhatsRead(JObject material)
    {
        var read = (JObject)material.DeepClone();
        read.Remove(nameof(MaterialData.Name));
        foreach (var shader in read[nameof(MaterialData.Shaders)]!.Children<JObject>())
        {
            shader.Remove(nameof(LabShader.LeftoverVector));
            if (Is(shader[nameof(LabShader.ATest)], (int)TwinShader.AlphaTest.OFF))
            {
                Remove(shader, nameof(LabShader.ATestMethod), nameof(LabShader.AlphaValueToBeComparedTo), nameof(LabShader.ProcessMethodWhenAlphaTestFailed));
            }

            if (Is(shader[nameof(LabShader.DAlphaTest)], (int)TwinShader.DestinationAlphaTest.OFF))
            {
                Remove(shader, nameof(LabShader.DAlphaTestMode));
            }

            if (shader[nameof(LabShader.UseCustomAlphaRegSettings)] is JValue { Value: false })
            {
                Remove(shader, nameof(LabShader.SpecOfColA), nameof(LabShader.SpecOfColB), nameof(LabShader.SpecOfAlphaC), nameof(LabShader.SpecOfColD), nameof(LabShader.FixedAlphaValue));
            }

            if (Is(shader[nameof(LabShader.XScrollSettings)], (int)TwinShader.XScrollFormula.Disabled) && Is(shader[nameof(LabShader.YScrollSettings)], (int)TwinShader.YScrollFormula.Disabled))
            {
                Remove(shader, nameof(LabShader.UvScroll));
            }
        }

        return read;
    }

    private static bool Is(JToken? value, int number) => value is JValue { Type: JTokenType.Integer } integer && (long)integer == number;

    private static void Remove(JObject json, params string[] names)
    {
        foreach (var name in names)
        {
            json.Remove(name);
        }
    }
}
