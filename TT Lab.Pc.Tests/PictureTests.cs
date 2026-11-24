using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.Pc.Tests;

// The disc's pictures, fonts and single textures: one PNG the right way up and the one material it's drawn with, whatever textures the game keeps each in
[Collection(ProjectCollection.Name)]
public sealed class PictureTests : IDisposable
{
    private const string Loading = "Language/Loading/Loading";

    private readonly PackagedProject _project = new("beach");

    public void Dispose() => _project.Dispose();

    // A part whose top row, as the game keeps it upside down, is the picture's bottom one
    private static uint[] Rows(int width, int height, uint part) => Enumerable.Range(0, height).SelectMany(row => Enumerable.Repeat(0xFF000000 | part << 8 | (uint)(height - 1 - row), width)).ToArray();

    private PTC[] Tiles(int count, int width, int height, Action<int, LabShader>? change = null)
    {
        return Enumerable.Range(0, count).Select(index => _project.AddPart($"Tile {index}", "Language/Loading", width, height, Rows(width, height, (uint)index + 1), shader => change?.Invoke(index, shader))).ToArray();
    }

    [Fact]
    public void APictureOfTilesIsOnePngAndOneMaterial()
    {
        _project.AddPsm("Loading", "Language/Loading", Tiles(8, 8, 16));
        var package = _project.Saved();
        var json = package.Json($"{Loading}.json");
        Assert.Equal(["Picture", "Width", "Height", "Material"], json.Properties().Select(property => property.Name));
        Assert.Equal((32, 32), ((int?)json["Width"], (int?)json["Height"]));
        Assert.Equal($"{Loading}.png", (string?)json["Picture"]);
        Assert.Equal("Tile 0", (string?)json["Material"]!["Name"]);
        Assert.Equal($"{Loading}.png", (string?)json["Material"]!["Shaders"]!.Single()["TextureId"]);

        // 4 across from the top left, each the right way up
        var (pixels, width, height) = package.Picture($"{Loading}.png");
        Assert.Equal((32, 32), (width, height));
        Assert.Equal(0xFF000100, pixels[0]);
        Assert.Equal(0xFF00010Fu, pixels[15 * 32]);
        Assert.Equal(0xFF000400, pixels[31]);
        Assert.Equal(0xFF000500, pixels[16 * 32]);
        Assert.Equal(0xFF00080Fu, pixels[32 * 32 - 1]);
        Assert.Empty(package.Warnings);
        // What it's put together of has no entries
        Assert.Empty(package.Paths(PcKinds.Texture));
        Assert.Empty(package.Paths(PcKinds.Material));
        Assert.DoesNotContain(package.Entries.Keys, path => path.Contains("Tile"));
    }

    [Fact]
    public void IconsAreOnASheetThatSaysWhereEachIs()
    {
        _project.AddPsm("Icons", "Startup", _project.AddPart("life", "Startup", 8, 8, Rows(8, 8, 1)), _project.AddPart("gem", "Startup", 16, 16, Rows(16, 16, 2)), _project.AddPart("crystal", "Startup", 8, 16, Rows(8, 16, 3)));
        var package = _project.Saved();
        var json = package.Json("Startup/Icons.json");
        Assert.Equal("Startup/Icons.png", (string?)json["Picture"]);
        Assert.Equal("Startup/Icons.png", (string?)json["Material"]!["Shaders"]!.Single()["TextureId"]);
        Assert.Equal(["life", "gem", "crystal"], json["Parts"]!.Select(part => (string?)part["Name"]));
        var (pixels, width, height) = package.Picture("Startup/Icons.png");
        Assert.Equal((width, height), ((int)json["Width"]!, (int)json["Height"]!));
        var places = json["Parts"]!.Select(part => (X: (int)part["X"]!, Y: (int)part["Y"]!, Width: (int)part["Width"]!, Height: (int)part["Height"]!)).ToList();
        Assert.Equal([(8, 8), (16, 16), (8, 16)], places.Select(place => (place.Width, place.Height)));
        for (var part = 0; part < places.Count; part++)
        {
            var place = places[part];
            // Its rows the right way up
            Assert.Equal(0xFF000000 | (uint)(part + 1) << 8, pixels[place.Y * width + place.X]);
            Assert.Equal(0xFF000000 | (uint)(part + 1) << 8 | (uint)(place.Height - 1), pixels[(place.Y + place.Height - 1) * width + place.X + place.Width - 1]);
        }

        // Around an icon its edges go on, what's drawn of it has nothing of its neighbours
        var gem = places[1];
        Assert.Equal(pixels[gem.Y * width + gem.X], pixels[gem.Y * width + gem.X - 1]);
        Assert.Equal(pixels[(gem.Y + 15) * width + gem.X + 15], pixels[(gem.Y + 15) * width + gem.X + 16]);
        Assert.DoesNotContain("Startup/Icons/0.png", package.Entries.Keys);
    }

    private static VectorCharacterData Character(float left, float bottom, float width, float height, byte page) => new()
    {
        PageUv = new Vector2 { X = left * 4096 / 4095.9375f, Y = bottom * 4096 / 4095.9375f }, Size = new Vector2 { X = width * 4096 / 4095.9375f, Y = height * 4096 / 4095.9375f }, FontPageSpecifier = page
    };

    [Fact]
    public void AFontsPagesAreOnePictureThatSaysWhereEachCharacterIs()
    {
        const string folder = "Startup/Fonts";
        var font = _project.Test.Add(new Font { GlobalPath = folder }, "Crash", 0, _project.Global);
        font.SetData(new FontData(font)
        {
            FontPages = [_project.AddPart("page 0", folder, 16, 32, Rows(16, 32, 1)).URI, _project.AddPart("page 1", folder, 16, 32, Rows(16, 32, 2)).URI],
            FirstCharacter = 32,
            // The game's boxes are from the middle of their first texel, up from the glyph's top on a page that's upside down
            CharacterData = [Character(0.5f, 31.5f, 4, 8, 0), Character(4.5f, 30.5f, 6, 10, 1), Character(2.5f, 15.5f, 5, 7, 2), Character(0, 0, 0, 0, 0)]
        });

        var package = _project.Saved();
        var json = package.Json("Startup/Fonts/Crash.json");
        Assert.Equal(["Picture", "Width", "Height", "Material", "FirstCharacter", "Characters"], json.Properties().Select(property => property.Name));
        Assert.Equal(32, (int?)json["FirstCharacter"]);
        Assert.Equal("Startup/Fonts/Crash.png", (string?)json["Picture"]);
        Assert.Equal("Startup/Fonts/Crash.png", (string?)json["Material"]!["Shaders"]!.Single()["TextureId"]);
        var (pixels, width, height) = package.Picture("Startup/Fonts/Crash.png");
        Assert.Equal((40, 32), (width, height));
        Assert.Equal((40, 32), ((int)json["Width"]!, (int)json["Height"]!));
        var boxes = (JArray)json["Characters"]!;
        Assert.Equal([0f, 0f, 4f, 8f], Box(boxes[0]));
        Assert.Equal([4f, 1f, 6f, 10f], Box(boxes[1]));
        Assert.Equal([16f + 8f + 2f, 16f, 5f, 7f], Box(boxes[2]));
        Assert.Equal(JTokenType.Null, boxes[3].Type);
        // The second page's row 16 from the top, the right way up
        Assert.Equal(0xFF000210, pixels[16 * width + 26]);

        static float[] Box(JToken box) => [(float)box["X"]!, (float)box["Y"]!, (float)box["Width"]!, (float)box["Height"]!];
    }

    // A PTC of its own (the decals' picture): its rectangles go by the way up it's kept
    [Fact]
    public void ATextureOfItsOwnIsItsPngAndItsMaterial()
    {
        _project.AddPart("Decal", "Startup", 8, 8, Rows(8, 8, 1));
        var package = _project.Saved();
        var json = package.Json("Startup/Decal.json");
        Assert.Equal(["Picture", "Width", "Height", "Material"], json.Properties().Select(property => property.Name));
        Assert.Equal("Startup/Decal.png", (string?)json["Material"]!["Shaders"]!.Single()["TextureId"]);
        Assert.Equal(Rows(8, 8, 1), package.Picture("Startup/Decal.png").Pixels);
        Assert.Empty(package.Paths(PcKinds.Texture));
    }

    [Fact]
    public void PartsThatOnlyDifferInWhatTheGameDoesntReadAreOneMaterialToIt()
    {
        _project.AddPsm("Loading", "Language/Loading", Tiles(4, 8, 8, (index, shader) =>
        {
            shader.LeftoverVector = new Vector4(index, 2, 3, 4);
            shader.ATest = TwinShader.AlphaTest.OFF;
            shader.ATestMethod = (TwinShader.AlphaTestMethod)(index & 3);
            shader.FixedAlphaValue = (byte)index;
            shader.UvScroll = new Vector4(index, 0, 0, 0);
        }));
        Assert.Empty(_project.Saved().Warnings);
    }

    [Fact]
    public void PartsDrawnWithDifferentMaterialsAreToldAbout()
    {
        var psm = _project.AddPsm("Loading", "Language/Loading", Tiles(4, 8, 8, (index, shader) => shader.ABlending = index == 2 ? TwinShader.AlphaBlending.OFF : TwinShader.AlphaBlending.ON));
        var package = _project.Saved();
        Assert.Contains(package.Warnings, warning => warning.Contains(psm.URI));
        Assert.Equal((int)TwinShader.AlphaBlending.ON, (int)package.Json($"{Loading}.json")["Material"]!["Shaders"]![0]!["ABlending"]!);
    }

    // A picture is made whole or not at all
    [Fact]
    public void APictureWithAPartMissingIsAProblem()
    {
        var parts = Tiles(4, 8, 8);
        var psm = _project.AddPsm("Loading", "Language/Loading", parts);
        _project.AddPsm("Other", "Language/Loading", _project.AddPart("Tile", "Language/Loading", 8, 8));
        _project.Save();
        using (RetailWrites.AllowAll())
        {
            File.Delete(Texture("Tile 2 texture").FullDataPath);
        }

        var package = _project.Make();
        Assert.Contains(package.Problems, problem => problem.Contains(psm.URI));
        Assert.DoesNotContain($"{Loading}.json", package.Entries.Keys);
        Assert.DoesNotContain($"{Loading}.png", package.Entries.Keys);
        Assert.Contains("Language/Loading/Other.png", package.Entries.Keys);
    }

    [Fact]
    public void APartThatIsntThereIsAProblemWhateverElseLinksIt()
    {
        var psm = _project.AddPsm("Icons", "Startup", _project.AddPart("Icon", "Startup/Icons", 16, 16));
        var texture = Texture("Icon texture");
        var material = _project.AddMaterial("Sign", 6, texture.URI);
        _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        _project.Save();
        _project.Test.AssetManager.RemoveAsset(texture);
        var package = _project.Make();
        Assert.Contains(package.Problems, problem => problem.Contains(psm.URI));
        Assert.Contains(package.Warnings, warning => warning.Contains(material.URI));
        Assert.Equal(["Texture/Crate.png"], package.Paths(PcKinds.Texture));
        Assert.Equal(JTokenType.Null, package.Json("Material/Sign.json")["Shaders"]![0]!["TextureId"]!.Type);
    }

    private Texture Texture(string name) => _project.Test.AssetManager.GetAssets().OfType<Texture>().Single(texture => texture.Alias == name);

    // A modder's material can draw with an icon's texture, or an icon's material with another picture
    [Fact]
    public void WhatSomethingElseUsesOfAPictureHasItsEntries()
    {
        var other = _project.AddTexture("Gold", 5, 0xFFFFFF00);
        var parts = Tiles(4, 8, 8, (index, shader) => shader.TextureId = index == 0 ? other.URI : shader.TextureId);
        _project.AddPsm("Loading", "Language/Loading", parts);
        var used = new LabURI("res://Global PS2/Language/Loading/Texture/Tile 1 texture");
        _project.AddMaterial("Sign", 6, used);

        var package = _project.Saved();
        Assert.Equal(["Texture/Gold.png", "Texture/Tile 1 texture.png"], package.Paths(PcKinds.Texture));
        Assert.Equal("Texture/Tile 1 texture.png", (string?)package.Json("Material/Sign.json")["Shaders"]![0]!["TextureId"]);
        Assert.Equal("Texture/Gold.png", (string?)package.Json($"{Loading}.json")["Material"]!["Shaders"]![0]!["TextureId"]);
    }
}
