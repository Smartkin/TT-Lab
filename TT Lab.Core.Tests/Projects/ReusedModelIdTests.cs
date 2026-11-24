using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.PS2Hardware;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.Graphics;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Layout;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using static TT_Lab.Tests.Support.TestGeometry;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// The game reuses the IDs of rigid models and models for other geometry in other chunks, under OGIs (and rigid models) of the same bytes: the gibs of
// Nina's and Cortex's fiery deaths. An OGI's content was its item's, and it found its parts by their IDs, the first chunk's: Nina's gibs were
// Cortex's bodies in every chunk of the PAL version. An OGI is what its parts are in the chunk too, the one most chunks have is the asset of its
// name and the chunks with another one list it. A material's ID is reused as well (lambert6 of two High Seas chunks and of the throne's): the
// models drawing it are shared, so a chunk's own was lost, the chunk has its values of it now
[Collection(ProjectCollection.Name)]
public sealed class ReusedModelIdTests : IDisposable
{
    private const UInt16 GibsId = 0x1010;
    private const UInt16 DeathId = 0x1011;
    private const UInt16 CrateId = 0x1012;
    private const UInt16 GibsModelId = 0x7020;
    private const UInt16 DeathModelId = 0x7021;
    private const UInt16 CrateModelId = 0x7022;
    private const UInt32 RigidModelId = 0x30;
    private const UInt32 ModelId = 0x40;
    private const UInt32 SkinId = 0x42;
    private const UInt32 BlendSkinId = 0x43;
    private const UInt32 MaterialId = 0x50;
    private const UInt32 CrateMaterialId = 0x51;
    private const UInt32 LidMaterialId = 0x52;
    private const UInt32 TextureId = 0x60;
    private const UInt32 OtherTextureId = 0x61;

    private readonly Dictionary<string, ITwinSection> _disc = [];
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
    private FakeRelease? _release;
    private TestProject? _project;

    public void Dispose()
    {
        _project?.Dispose();
        _release?.Dispose();
        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }
    }

    // The game's packages unpacked of a disc of levels filled with the game's items, and put together as a project
    private TT_Lab.Project.Project Unpack(string[] levels, Action<string, ITwinSection> fill)
    {
        _release = FakeRelease.Make(GamePlatform.PS2, levels, (name, chunk) =>
        {
            _disc[name] = chunk;
            fill(name, chunk);
        });
        _project = new TestProject(legacy: false);
        var retail = Path.Combine(_elsewhere, "Retail");
        _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = retail, Versions = [GamePlatform.PS2], DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = _release.Folder }
        });
        return (TT_Lab.Project.Project)_project.Manager.OpenComposed(new ProjectComposition { Location = Path.Combine(_elsewhere, "Install"), RetailRoot = retail });
    }

    // Each hub's gibs, 'N' Nina's and 'C' Cortex's: one rigid model's bytes, the model it names is hers or his. Nina's death, drawn by the same rigid
    // model, is only where her gibs are. The gibs' object is the same in every hub but the heavy ones'
    private TT_Lab.Project.Project UnpackGibs(string[] hubs, string gibs, char inDefault = ' ', params string[] heavy)
    {
        return Unpack(hubs, (name, chunk) =>
        {
            var hub = Array.IndexOf(hubs, name);
            var whose = hub < 0 ? inDefault : gibs[hub];
            if (whose == ' ')
            {
                return;
            }

            AddBody(chunk, RigidModelId, ModelId, whose, MaterialId);
            AddMaterial(chunk, MaterialId, 2);
            AddObject(chunk, GibsId, GibsModelId, RigidModelId);
            Code(chunk).GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION).GetItem<ITwinObject>(GibsId).FloatProperties[0] = heavy.Contains(name) ? 2 : 1;
            if (whose == 'N')
            {
                AddObject(chunk, DeathId, DeathModelId, RigidModelId);
            }
        });
    }

    private static void Add(ITwinSection section, Int32 kind, UInt32 id, ITwinItem item)
    {
        item.SetID(id);
        section.GetItem<ITwinSection>((UInt32)kind).AddItem(item);
    }

    private static ITwinSection Graphics(ITwinSection chunk) => chunk.GetItem<ITwinSection>(Constants.LEVEL_GRAPHICS_SECTION);

    private static ITwinSection Code(ITwinSection chunk) => chunk.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION);

    // A rigid model of made-up geometry
    private static void AddBody(ITwinSection chunk, UInt32 rigidModelId, UInt32 modelId, int geometry, UInt32 material)
    {
        var model = new PS2AnyModel { SubModels = [RigidSubModel(new Random(geometry), TwinVifPadding.QuadWord, [12], false)] };
        model.Compile();
        Add(Graphics(chunk), Constants.GRAPHICS_MODELS_SECTION, modelId, model);
        Add(Graphics(chunk), Constants.GRAPHICS_RIGID_MODELS_SECTION, rigidModelId, new PS2AnyRigidModel { Header = 257, Model = modelId, Materials = [material] });
    }

    // Without an alpha test the game reads neither its method nor its value, and the tools' leftover vector and the name never
    private static void AddMaterial(ITwinSection chunk, UInt32 id, UInt32 bucket, UInt32 texture = 0, Byte unread = 0)
    {
        Add(Graphics(chunk), Constants.GRAPHICS_MATERIALS_SECTION, id, new PS2AnyMaterial
        {
            Name = $"lambert{unread}", RenderBucket = bucket, ActivatedShaders = Enums.AppliedShaders.StandardUnlit,
            Shaders =
            [
                new TwinShader
                {
                    ShaderType = TwinShader.Type.StandardUnlit, TextureId = texture, ATest = TwinShader.AlphaTest.OFF, AlphaValueToBeComparedTo = unread,
                    ATestMethod = unread == 0 ? TwinShader.AlphaTestMethod.NEVER : TwinShader.AlphaTestMethod.ALWAYS, LeftoverVector = new Vector4(unread, 0, 0, 0)
                }
            ]
        });
    }

    private static void AddTexture(ITwinSection chunk, UInt32 id, Byte red, Byte blue)
    {
        var texture = new PS2AnyTexture();
        texture.FromBitmap(Enumerable.Range(0, 16 * 16).Select(_ => new Color(red, 0, blue, 255)).ToList(), 16, ITwinTexture.TextureFunction.MODULATE, ITwinTexture.TexturePixelFormat.PSMT8);
        Add(Graphics(chunk), Constants.GRAPHICS_TEXTURES_SECTION, id, texture);
    }

    // An object of an OGI drawn by the bodies, else the skins, and where it stands in the chunk
    private static void AddObject(ITwinSection chunk, UInt16 id, UInt16 modelId, params UInt32[] bodies)
    {
        Add(Code(chunk), Constants.CODE_OGIS_SECTION, modelId, new PS2AnyOGI
        {
            Joints =
            [
                ..Enumerable.Range(0, 3).Select(joint => new TwinJoint
                {
                    Index = joint, ParentIndex = joint == 0 ? 255 : joint - 1, Id = 255, LocalTranslation = new Vector4(0, 0, 0, 1), LocalRotation = new Vector4(0, 0, 0, 1),
                    WorldTranslation = new Vector4(0, 0, 0, 1), UnusedRotation = new Vector4(0, 0, 0, 1), AdditionalAnimationRotation = new Vector4(0, 0, 0, 1)
                })
            ],
            RigidModelIds = [..bodies], RigidModelJoints = [..bodies.Select(_ => (Byte)0)], SkinInverseBindMatrices = [..Enumerable.Range(0, 3).Select(_ => new Matrix4())],
            SkinID = bodies.Length == 0 ? SkinId : 0, BlendSkinID = bodies.Length == 0 ? BlendSkinId : 0
        });
        Add(Code(chunk), Constants.CODE_GAME_OBJECTS_SECTION, id, new PS2AnyObject
        {
            Type = ITwinObject.ObjectType.GenericObject, Name = $"OBJECT_{id:X}", OGISlots = [modelId], AnimationSlots = [UInt16.MaxValue], RefOGIs = [modelId],
            FloatProperties = [1], IntProperties = [0, 255], BehaviourPack = new PS2BehaviourCommandPack()
        });
        var instances = Section(chunk, Constants.LEVEL_LAYOUT_1_SECTION, Constants.LAYOUT_INSTANCES_SECTION);
        Add(chunk.GetItem<ITwinSection>(Constants.LEVEL_LAYOUT_1_SECTION), Constants.LAYOUT_INSTANCES_SECTION, (UInt32)instances.GetItemsAmount(),
            new PS2AnyInstance { ObjectId = id, RefListIndex = -1, SpawnScriptId = UInt16.MaxValue, IntProperties = [0, 255] });
    }

    private static ITwinSection Section(ITwinSection chunk, Int32 section, Int32 kind) => chunk.GetItem<ITwinSection>((UInt32)section).GetItem<ITwinSection>((UInt32)kind);

    private static List<UInt32> Ids(ITwinSection section) => Enumerable.Range(0, section.GetItemsAmount()).Select(i => section.GetItem(i).GetID()).Order().ToList();

    private static LevelChunk Level(TT_Lab.Project.Project project, string name) => project.AssetManager.GetAllAssetsOf<LevelChunk>().Single(chunk => chunk.Alias == name);

    private static List<OGI> Ogis(TT_Lab.Project.Project project, UInt32 id) =>
        project.AssetManager.GetAllAssetsOf<OGI>().Where(ogi => ogi.ID == id).OrderBy(ogi => ogi.Variation, StringComparer.Ordinal).ToList();

    // The OGIs the chunk lists as its versions of them
    private static List<LabURI> VersionsOf(LevelChunk chunk) => chunk.ItemVersions.Where(uri => AssetManager.Get().GetAsset(uri) is OGI).ToList();

    private Dictionary<string, PS2AnyTwinsanityRM2> Build(TT_Lab.Project.Project project, string[] levels)
    {
        var files = project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        return levels.ToDictionary(level => level, level => TestChunks.Read<PS2AnyTwinsanityRM2>(Directory.EnumerateFiles(files, $"{level}.rm2", SearchOption.AllDirectories).Single()));
    }

    private void AssertTheDiscs(string level, ITwinSection built, params (Int32 Kind, UInt32 Id)[] items)
    {
        foreach (var (kind, id) in items)
        {
            Assert.Equal(Serialize(Section(_disc[level], Constants.LEVEL_GRAPHICS_SECTION, kind).GetItem<ITwinItem>(id)),
                Serialize(Section(built, Constants.LEVEL_GRAPHICS_SECTION, kind).GetItem<ITwinItem>(id)));
        }
    }

    [Theory]
    // Cortex's are the asset though Nina's were read first, as many of each leave the first read the asset
    [InlineData("NCCCN", 'C', "huba")]
    [InlineData("CNNCC", 'C', "hubb")]
    [InlineData("NC", 'N', "hubb")]
    public void TheModelMostChunksHaveIsTheAssetAndTheOthersListTheirOwn(string gibs, char most, string first)
    {
        var hubs = new[] { "huba", "hubb", "hubc", "hubd", "hube" }[..gibs.Length];

        var project = UnpackGibs(hubs, gibs);

        Assert.Equal(["", $"levels_earth_{first}"], Ogis(project, GibsModelId).Select(ogi => ogi.Variation));
        var (asset, variant) = (Ogis(project, GibsModelId)[0], Ogis(project, GibsModelId)[1]);
        Assert.Equal((asset.InvariantName, $"{asset.InvariantName}_levels_earth_{first}"), (asset.Alias, variant.Alias));
        foreach (var (hub, whose) in hubs.Zip(gibs))
        {
            Assert.Equal(whose == most ? [] : [variant.URI], VersionsOf(Level(project, hub)));
        }

        // Objects link the asset whatever chunk they're found in, and an OGI whose parts are another chunk's other ones is no variant
        var gameObject = project.AssetManager.GetAllAssetsOf<GameObject>().Single(gameObject => gameObject.ID == GibsId);
        Assert.Equal(asset.URI, Assert.Single(((IAsset)gameObject).GetData<GameObjectData>().ModelSlots).Ogi);
        Assert.Empty(Assert.Single(Ogis(project, DeathModelId)).Variation);
    }

    // The chunk's version of an object was found in the chunk of the variant and is another chunk's too, which has the asset
    [Fact]
    public void AnObjectsVersionLinksTheAssetToo()
    {
        string[] hubs = ["huba", "hubb", "hubc"];

        var project = UnpackGibs(hubs, "CNC", ' ', "hubb", "hubc");

        Assert.Equal([0, 1, 0], hubs.Select(hub => VersionsOf(Level(project, hub)).Count));
        Assert.Equal([0, 1, 1], hubs.Select(hub => Level(project, hub).Overrides.Count));
        Assert.All(hubs.SelectMany(hub => Level(project, hub).Overrides), entry => Assert.Equal(["AssetData.FloatProperties[0]"], entry.Values.Keys));
    }

    // Byte for byte the disc's items, the model only Nina's chunks have with her bodies too
    [Theory]
    [InlineData("NCCCN")]
    [InlineData("CNNCC")]
    public void EveryChunkIsBuiltWithItsOwnModels(string gibs)
    {
        string[] hubs = ["huba", "hubb", "hubc", "hubd", "hube"];

        var built = Build(UnpackGibs(hubs, gibs), hubs);

        foreach (var (hub, whose) in hubs.Zip(gibs))
        {
            var ogis = Section(built[hub], Constants.LEVEL_CODE_SECTION, Constants.CODE_OGIS_SECTION);
            Assert.Equal(whose == 'N' ? [GibsModelId, DeathModelId] : [GibsModelId], Ids(ogis));
            Assert.All(Ids(ogis), id => Assert.Equal([RigidModelId], ogis.GetItem<ITwinOGI>(id).RigidModelIds));
            Assert.Equal([RigidModelId], Ids(Section(built[hub], Constants.LEVEL_GRAPHICS_SECTION, Constants.GRAPHICS_RIGID_MODELS_SECTION)));
            AssertTheDiscs(hub, built[hub], (Constants.GRAPHICS_MODELS_SECTION, ModelId), (Constants.GRAPHICS_RIGID_MODELS_SECTION, RigidModelId), (Constants.GRAPHICS_MATERIALS_SECTION, MaterialId));
        }
    }

    // The game has the default chunk's of an ID loaded before any level, it stays the global package's asset
    [Fact]
    public void TheDefaultChunksModelStaysTheAsset()
    {
        var project = UnpackGibs(["huba", "hubb", "hubc", "hubd"], "NNNC", 'C');

        var (asset, variant) = (Ogis(project, GibsModelId)[0], Ogis(project, GibsModelId)[1]);
        Assert.Equal((string.Empty, project.GlobalPackagePS2.URI), (asset.Variation, asset.Package));
        Assert.Equal(("levels_earth_huba", project.Ps2Package.URI), (variant.Variation, variant.Package));
        Assert.Equal([[variant.URI], [variant.URI], [variant.URI], [], []], new[] { "huba", "hubb", "hubc", "hubd", "default" }.Select(chunk => VersionsOf(Level(project, chunk))));
    }

    // An OGI's skins are its parts too: the second hub has another skin of the ID, the third another blend skin
    [Fact]
    public void AModelOfOtherSkinsIsAnotherOne()
    {
        string[] hubs = ["huba", "hubb", "hubc", "hubd"];
        var project = Unpack(hubs, (hub, chunk) =>
        {
            if (!hubs.Contains(hub))
            {
                return;
            }

            AddMaterial(chunk, MaterialId, 2);
            var skin = new PS2AnySkin { SubSkins = [SubSkin(new Random(hub == "hubb" ? 2 : 1), TwinVifPadding.QuadWord, MaterialId, [12])] };
            skin.Compile();
            Add(Graphics(chunk), Constants.GRAPHICS_SKINS_SECTION, SkinId, skin);
            var blendSkin = new PS2AnyBlendSkin { BlendsAmount = 2, SubBlends = [SubBlend(new Random(hub == "hubc" ? 4 : 3), 2, MaterialId, [12])] };
            blendSkin.Compile();
            Add(Graphics(chunk), Constants.GRAPHICS_BLEND_SKINS_SECTION, BlendSkinId, blendSkin);
            AddObject(chunk, GibsId, GibsModelId);
        });

        Assert.Equal(["", "levels_earth_hubb", "levels_earth_hubc"], Ogis(project, GibsModelId).Select(ogi => ogi.Variation));
        var built = Build(project, hubs);
        byte[] Item(string hub, Int32 kind, UInt32 id) => Serialize(Section(built[hub], Constants.LEVEL_GRAPHICS_SECTION, kind).GetItem<ITwinItem>(id));
        var skins = hubs.Select(hub => Convert.ToHexString(Item(hub, Constants.GRAPHICS_SKINS_SECTION, SkinId))).ToList();
        var blendSkins = hubs.Select(hub => Convert.ToHexString(Item(hub, Constants.GRAPHICS_BLEND_SKINS_SECTION, BlendSkinId))).ToList();
        Assert.Equal([true, false, true, true], skins.Select(skin => skin == skins[0]));
        Assert.Equal([true, true, false, true], blendSkins.Select(skin => skin == blendSkins[0]));
    }

    // A crate's model is every hub's, so nothing of a hub leads to a variant of its materials. Their textures are red and blue, two pictures of one ID
    private TT_Lab.Project.Project UnpackCrates(string[] hubs)
    {
        return Unpack(hubs, (hub, chunk) =>
        {
            if (!hubs.Contains(hub))
            {
                return;
            }

            var isBlue = hub is "hubb" or "hubd" or "hube";
            AddTexture(chunk, TextureId, isBlue ? (Byte)0 : (Byte)255, isBlue ? (Byte)255 : (Byte)0);
            AddTexture(chunk, OtherTextureId, 0, 64);
            AddBody(chunk, RigidModelId, ModelId, 1, CrateMaterialId);
            AddBody(chunk, RigidModelId + 1, ModelId + 1, 2, LidMaterialId);
            AddMaterial(chunk, LidMaterialId, 2, TextureId);
            AddMaterial(chunk, CrateMaterialId, hub is "hubc" or "hubd" or "hube" ? 3u : 2u, hub == "hube" ? OtherTextureId : TextureId, hub == "huba" ? (Byte)0 : (Byte)1);
            AddObject(chunk, CrateId, CrateModelId, RigidModelId, RigidModelId + 1);
        });
    }

    // The hubs whose material differs in what the game reads have their values of that, the others none: the first one's is the asset, the second's and
    // the last one's only differ in what the game doesn't read. A material draws its hub's own picture, whichever texture it draws
    [Fact]
    public void AChunksOwnMaterialIsItsValuesOfWhatTheGameReads()
    {
        string[] hubs = ["huba", "hubb", "hubc", "hubd", "hube", "hubf"];

        var project = UnpackCrates(hubs);

        var crate = project.AssetManager.GetAllAssetsOf<Material>().Single(material => material.ID == CrateMaterialId).URI;
        var lid = project.AssetManager.GetAllAssetsOf<Material>().Single(material => material.ID == LidMaterialId).URI;
        var blue = project.AssetManager.GetAllAssetsOf<Texture>().Single(texture => texture.ID == TextureId && texture.Variation.Length > 0).URI;
        var other = project.AssetManager.GetAllAssetsOf<Texture>().Single(texture => texture.ID == OtherTextureId).URI;
        var bucket = ("AssetData.RenderBucket", "3");
        (string, string) Link(LabURI texture) => ("AssetData.Shaders[0].TextureId", texture.ToString());
        var expected = new Dictionary<string, Dictionary<LabURI, (string, string)[]>>
        {
            ["huba"] = [],
            ["hubb"] = new() { [crate] = [Link(blue)], [lid] = [Link(blue)] },
            ["hubc"] = new() { [crate] = [bucket] },
            ["hubd"] = new() { [crate] = [bucket, Link(blue)], [lid] = [Link(blue)] },
            ["hube"] = new() { [crate] = [bucket, Link(other)], [lid] = [Link(blue)] },
            ["hubf"] = []
        };
        foreach (var hub in hubs)
        {
            var overrides = Level(project, hub).Overrides.ToDictionary(entry => entry.Asset, entry => entry.Values
                .Select(value => (value.Key, value.Value is JObject link ? (string)link["_uri"]! : value.Value.ToString())).ToArray());
            Assert.Equal(expected[hub].Keys.Order(), overrides.Keys.Order());
            Assert.All(overrides, entry => Assert.Equal(expected[hub][entry.Key], entry.Value));
        }
    }

    [Fact]
    public void AChunkIsBuiltWithItsOwnMaterials()
    {
        string[] hubs = ["huba", "hubb", "hubc", "hubd", "hube", "hubf"];

        var built = Build(UnpackCrates(hubs), hubs);

        foreach (var hub in hubs)
        {
            var (discs, builts) = (Graphics(_disc[hub]), Graphics(built[hub]));
            foreach (var id in new[] { CrateMaterialId, LidMaterialId })
            {
                var (disc, own) = (Materials(discs).GetItem<ITwinMaterial>(id), Materials(builts).GetItem<ITwinMaterial>(id));
                Assert.Equal((disc.RenderBucket, Assert.Single(disc.Shaders).TextureId), (own.RenderBucket, Assert.Single(own.Shaders).TextureId));
                Assert.Equal(IsBlue(discs, disc.Shaders[0].TextureId), IsBlue(builts, own.Shaders[0].TextureId));
            }
        }
    }

    private static ITwinSection Materials(ITwinSection graphics) => graphics.GetItem<ITwinSection>(Constants.GRAPHICS_MATERIALS_SECTION);

    private static bool IsBlue(ITwinSection graphics, UInt32 texture)
    {
        var item = graphics.GetItem<ITwinSection>(Constants.GRAPHICS_TEXTURES_SECTION).GetItem<PS2AnyTexture>(texture);
        item.CalculateData();
        Assert.NotEqual(item.Colors[0].R > 0, item.Colors[0].B > 0);
        return item.Colors[0].B > 0;
    }
}
