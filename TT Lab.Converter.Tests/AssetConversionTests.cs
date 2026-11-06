using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Assets.Raw;
using TT_Lab.Converter.Converting;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Converter.Tests;

// A project of a chunk and one asset of every kind the game has, written like the game's packages are and converted from its folder: what the port
// reads of each, the layers' values in it, what's taken out of a chunk gone from it, a chunk's own values as full copies, and the project as it was
[Collection(ProjectCollection.Name)]
public sealed class AssetConversionTests : IDisposable
{
    private const string Beach = "PS2/levels/earth/beach";
    private const string Script = """
                                  [StartFrom(Start)]
                                  behaviour COM_CRAB {
                                      starter {
                                          assigner = {
                                              AssignType = ME;
                                          }
                                      }

                                      state Start() {
                                      }
                                  }
                                  """;

    private readonly TestEnvironment _environment = new();
    private readonly TestProject _project = new(legacy: false);
    private readonly LevelChunk _beach;
    private readonly GameObject _crab;
    private readonly BehaviourGraph _graph;
    private readonly Texture _texture;
    private readonly Material _material;
    private readonly SoundEffect _sound;
    private readonly ObjectInstance _instance;
    private readonly ObjectInstance _second;
    private readonly Trigger _trigger;

    public AssetConversionTests()
    {
        _project.Project.RecordRelease(TestMod.Ps2Pal);
        using var writes = RetailWrites.AllowAll();
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (defaults, levels) = chunks.Make("beach");
        _beach = levels["beach"];
        var global = Project.GlobalPackagePS2;
        var ps2 = Project.Ps2Package;

        _texture = _project.Add(new Texture(), "Crate", 0x1234, global);
        _texture.SetData(TextureData.FromPixels(_texture, Enumerable.Range(0, 16).Select(pixel => 0x80FF0000 | (uint)pixel).ToArray(), 4, 4));
        _material = _project.Add(new Material(), "CrateFace", 0x4321, global);
        _material.SetData(new MaterialData(_material) { Name = "CrateFace", RenderBucket = 2 });

        _graph = _project.Add(new BehaviourGraph(), "COM_CRAB", 0x11, ps2);
        _graph.SetData(new BehaviourGraphData(_graph) { Graph = Script });
        _crab = _project.Add(new GameObject(), "CRAB", 0x10, ps2);
        var crab = new GameObjectData(_crab) { Name = "CRAB", BehaviourPack = "ClearTrail();" };
        crab.BehaviourSlots.Add(_graph.URI);
        _crab.SetData(crab);

        var sequence = _project.Add(new BehaviourCommandsSequence(), "Library", 0x20, ps2);
        sequence.SetData(new BehaviourCommandsSequenceData(sequence));

        _sound = _project.Add(new SoundEffect { LoopStart = 28, LoopEnd = 196 }, "Splash", 0x30, ps2);
        var wave = Path.Combine(_environment.Root, "splash.wav");
        WriteWave(wave);
        _sound.SetData(new SoundEffectData(_sound, wave));

        var ogi = new TestAssets(_project).AddOgi();
        var text = _project.Add(new TextFile { GlobalPath = "Language/English" }, "Text", 0, global);
        text.SetData(new TextFileData(text, "Hello~World"));
        var font = AddFont(global);
        AddPicture(global);
        AddIcons(global);

        var item = _project.Add(new InstanceTemplate { Chunk = "startup/default", LayoutID = 0 }, "Crate_Check", 1, global);
        item.SetData(new InstanceTemplateData(item));
        defaults.ChunkResources.Add(item.URI);
        var surface = _project.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_FLOOR", 0, global);
        surface.SetData(new CollisionSurfaceData(surface));
        defaults.ChunkResources.Add(surface.URI);

        _instance = AddInstance<ObjectInstance>("Instance 0", 0, asset => new ObjectInstanceData(asset) { ObjectId = _crab.URI });
        _second = AddInstance<ObjectInstance>("Instance 1", 1, asset => new ObjectInstanceData(asset) { ObjectId = _crab.URI });
        _trigger = AddInstance<Trigger>("Trigger 0", 0, asset => new TriggerData(asset) { Instances = [_instance.URI, _second.URI] });
        AddInstance<Position>("Position 0", 0, asset => new PositionData(asset));
        chunks.Saved();
        Project.WriteProjectFile();
        Assert.NotNull(ogi);
        Assert.NotNull(font);
    }

    private TT_Lab.Project.Project Project => _project.Project;

    public void Dispose()
    {
        _project.Dispose();
        _environment.Dispose();
    }

    private T AddInstance<T>(string name, uint id, Func<IAsset, TT_Lab.AssetData.AbstractAssetData> data, int layout = 0) where T : SerializableInstance, new()
    {
        const string chunk = "levels/earth/beach";
        var instance = _project.Add(new T { Chunk = chunk, AdditionalPath = chunk, LayoutID = layout }, name, id, Project.Ps2Package);
        instance.SetData(data(instance));
        _beach.ChunkResources.Add(instance.URI);
        return instance;
    }

    private static void WriteWave(string path)
    {
        short channels = 1;
        uint rate = 22050;
        var pcm = new byte[280 * 2];
        using var writer = new BinaryWriter(File.Create(path));
        Riff.SaveRiff(writer, pcm, ref channels, ref rate);
    }

    private PTC AddPart(Package package, string name, string folder, int width, int height)
    {
        var texture = _project.Add(new Texture { AdditionalPath = folder }, $"{name} texture", 0, package);
        texture.SetData(TextureData.FromPixels(texture, Enumerable.Range(0, width * height).Select(pixel => 0xFF000000 | (uint)pixel).ToArray(), width, height));
        var material = _project.Add(new Material { AdditionalPath = folder }, $"{name} material", 0, package);
        material.SetData(new MaterialData(material) { Name = name });
        var ptc = _project.Add(new PTC { GlobalPath = folder }, name, 0, package);
        ptc.SetData(new PTCData(ptc) { TextureID = texture.URI, MaterialID = material.URI });
        return ptc;
    }

    private Font AddFont(Package package)
    {
        const string folder = "Startup/Fonts";
        var page = AddPart(package, "Arial page", folder, 8, 8);
        var font = _project.Add(new Font { GlobalPath = folder }, "Arial", 0, package);
        font.SetData(new FontData(font) { FontPages = [page.URI], FirstCharacter = 32, CharacterData = [] });
        return font;
    }

    // 4 tiles of 8 by 16 are one picture
    private void AddPicture(Package package)
    {
        const string folder = "Language/Loading";
        var parts = Enumerable.Range(0, 4).Select(index => AddPart(package, $"Tile {index}", folder, 8, 16).URI).ToList();
        var psm = _project.Add(new PSM { GlobalPath = folder }, "Loading", 0, package);
        psm.SetData(new PSMData(psm) { PTCs = parts });
    }

    // Icons of other sizes are pictures of their own
    private void AddIcons(Package package)
    {
        const string folder = "Startup";
        var parts = new[] { AddPart(package, "Small", folder, 8, 8).URI, AddPart(package, "Big", folder, 16, 16).URI };
        var psm = _project.Add(new PSM { GlobalPath = folder }, "Icons", 0, package);
        psm.SetData(new PSMData(psm) { PTCs = parts.ToList() });
    }

    private Task<ConvertResult> ConvertAsync() => new GameConverter(_project.Manager).RunAsync(new ConvertRequest
    {
        Input = Project.ProjectPath, Output = _environment.Output, Music = false, Videos = false
    });

    private string File_(string relative) => Path.Combine(_environment.Output, relative.Replace('/', Path.DirectorySeparatorChar));

    private JObject Json(string relative) => JObject.Parse(File.ReadAllText(File_(relative)));

    private async Task<ConvertResult> ConvertedAsync()
    {
        var result = await ConvertAsync();
        Assert.True(result.Succeeded, string.Join("; ", result.Steps.SelectMany(step => step.Problems ?? [step.Message])));
        return result;
    }

    [Fact]
    public async Task EveryKindOfAssetIsWrittenNextToItsUrisPath()
    {
        await ConvertedAsync();
        Assert.True(File.Exists(File_("Global PS2/Texture/Crate.png")));
        Assert.True(File.Exists(File_("Global PS2/Material/CrateFace.json")));
        Assert.True(File.Exists(File_("Global PS2/OGI/Crash.tlm")));
        Assert.True(File.Exists(File_("PS2/SoundEffect/Splash.wav")));
        Assert.True(File.Exists(File_("PS2/GameObject/CRAB.json")));
        Assert.True(File.Exists(File_("PS2/GameObject/CRAB.pack.bin")));
        Assert.True(File.Exists(File_("PS2/BehaviourGraph/COM_CRAB.bin")));
        Assert.True(File.Exists(File_("PS2/BehaviourGraph/COM_CRAB.starter.bin")));
        Assert.True(File.Exists(File_("PS2/BehaviourCommandsSequence/Library.bin")));
        Assert.True(File.Exists(File_("Global PS2/Language/English/Text.txt")));
        Assert.True(File.Exists(File_($"{Beach}/beach.json")));
        Assert.True(File.Exists(File_($"{Beach}/Scenery/Scenery.tlm")));
    }

    [Fact]
    public async Task DataFilesAreTheProjectsAsTheyAre()
    {
        var picture = File.ReadAllBytes(_texture.FullDataPath);
        await ConvertedAsync();
        Assert.Equal(picture, File.ReadAllBytes(File_("Global PS2/Texture/Crate.png")));
        Assert.Equal("Hello~World", File.ReadAllText(File_("Global PS2/Language/English/Text.txt"), Encoding.Latin1));
    }

    [Fact]
    public async Task AJsonAssetIsItsBuildsIdItsNameAndItsDataLinksAsTheProjectKeepsThem()
    {
        await ConvertedAsync();
        var material = Json("Global PS2/Material/CrateFace.json");
        Assert.Equal(["ID", "Name", "Data"], material.Properties().Select(property => property.Name));
        Assert.Equal("CrateFace", (string?)material["Name"]);
        Assert.Equal(2, (int?)material["Data"]!["RenderBucket"]);
        var crab = Json("PS2/GameObject/CRAB.json");
        Assert.Equal(0x10, (int?)crab["ID"]);
        Assert.Equal(_graph.URI.ToString(), (string?)crab["Data"]!["BehaviourSlots"]![0]!["_uri"]);
    }

    [Fact]
    public async Task WhatTheEditorsHaveOfAValueIsLeftOut()
    {
        await ConvertedAsync();
        var chunk = File.ReadAllText(File_($"{Beach}/beach.json"));
        Assert.DoesNotContain("DocumentName", chunk);
        Assert.DoesNotContain("StoresColorWithAlphaBlend", chunk);
        Assert.DoesNotContain("DocumentName", File.ReadAllText(File_("Global PS2/Material/CrateFace.json")));
    }

    [Fact]
    public async Task AnObjectsCommandsAreBytecodeNotText()
    {
        await ConvertedAsync();
        var crab = Json("PS2/GameObject/CRAB.json");
        Assert.Null(crab["Data"]![nameof(GameObjectData.BehaviourPack)]);
        Assert.True(new FileInfo(File_("PS2/GameObject/CRAB.pack.bin")).Length > 0);
    }

    [Fact]
    public async Task AGraphsBytecodeIsWhatTheBuildCompiles()
    {
        await ConvertedAsync();
        var graph = File.ReadAllBytes(File_("PS2/BehaviourGraph/COM_CRAB.bin"));
        var starter = File.ReadAllBytes(File_("PS2/BehaviourGraph/COM_CRAB.starter.bin"));
        Assert.NotEmpty(graph);
        Assert.NotEmpty(starter);

        // Opened again and compiled the way a build does it: the same bytes
        var opened = _project.Reopen();
        var data = ((IAsset)opened.AssetManager.GetAsset<BehaviourGraph>(_graph.URI)).GetData<BehaviourGraphData>();
        var item = data.GetCompiledBehaviour(opened.CreateFactory(GamePlatform.PS2)).Get<Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab.ITwinBehaviourGraph>();
        item.SetID(0x11);
        item.Compile();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        writer.Flush();
        Assert.Equal(stream.ToArray(), graph);
    }

    [Fact]
    public async Task ASoundsLoopIsInASamplerChunk()
    {
        await ConvertedAsync();
        using var reader = new BinaryReader(File.OpenRead(File_("PS2/SoundEffect/Splash.wav")));
        byte[] pcm = [];
        short channels = 0;
        uint rate = 0;
        Riff.LoadRiff(reader, ref pcm, ref channels, ref rate, out var loopStart, out var loopEnd);
        Assert.Equal((28, 196), (loopStart, loopEnd));
        Assert.Equal((short)1, channels);
        Assert.Equal(22050u, rate);
        Assert.Equal(280 * 2, pcm.Length);
        Assert.Equal(reader.BaseStream.Length - 8, BitConverter.ToUInt32(File.ReadAllBytes(File_("PS2/SoundEffect/Splash.wav")), 4));
    }

    private void ChangeSound(Action<SoundEffect> change)
    {
        var sound = _project.Reopen().AssetManager.GetAsset<SoundEffect>(_sound.URI);
        change(sound);
        using (RetailWrites.AllowAll())
        {
            sound.Serialize();
        }
    }

    // The inspector's Sample rate is the asset's pitch, which a build plays it at
    [Fact]
    public async Task ASoundIsAtTheRateItsPitchPlaysItAt()
    {
        ChangeSound(sound => sound.Pitch = ITwinSound.PitchOf(16000));
        await ConvertedAsync();
        using var reader = new BinaryReader(File.OpenRead(File_("PS2/SoundEffect/Splash.wav")));
        byte[] pcm = [];
        short channels = 0;
        uint rate = 0;
        Riff.LoadRiff(reader, ref pcm, ref channels, ref rate, out var loopStart, out var loopEnd);
        Assert.Equal(15996u, rate);
        Assert.Equal(new byte[280 * 2], pcm);
        Assert.Equal((28, 196), (loopStart, loopEnd));
    }

    [Fact]
    public async Task ASoundWhosePitchIsItsRatesIsItsFile()
    {
        ChangeSound(sound => sound.LoopStart = sound.LoopEnd = -1);
        var wave = await File.ReadAllBytesAsync(_sound.FullDataPath);
        await ConvertedAsync();
        Assert.Equal(wave, await File.ReadAllBytesAsync(File_("PS2/SoundEffect/Splash.wav")));
    }

    [Fact]
    public async Task AChunkHasItsElementsAndLinksWhatHasFilesOfItsOwn()
    {
        await ConvertedAsync();
        var chunk = Json($"{Beach}/beach.json");
        Assert.Equal("beach", (string?)chunk["Name"]);
        Assert.Equal(_beach.ChunkResources.First(uri => uri.ToString().Contains("/Scenery/")).ToString(), (string?)chunk["Scenery"]!["_uri"]);
        Assert.Equal("Chunk Links", (string?)chunk["ChunkLinks"]!["Name"]);
        Assert.Equal("Particles", (string?)chunk["Particles"]!["Name"]);
        var layout = (JObject)chunk["Layouts"]![0]!;
        Assert.Equal(0, (int?)layout["Layout"]);
        Assert.Equal(["Instance 0", "Instance 1"], layout[nameof(ObjectInstance)]!.Select(element => (string?)element["Name"]));
        Assert.Equal(["ID", "Name", "Data"], ((JObject)layout[nameof(Trigger)]![0]!).Properties().Select(property => property.Name));
        Assert.Equal(_instance.URI.ToString(), (string?)layout[nameof(Trigger)]![0]!["Data"]!["Instances"]![0]!["_uri"]);
        Assert.False(Directory.Exists(File_($"{Beach}/ObjectInstance")));
    }

    [Fact]
    public async Task ADefaultChunksResourcesAreFilesOfTheirOwn()
    {
        await ConvertedAsync();
        var chunk = Json("Global PS2/startup/default/default.json");
        var resources = chunk["Resources"]!.Select(link => (string?)link["_uri"]).ToList();
        Assert.Contains("res://Global PS2/startup/default/InstanceTemplate/Layout_0/Crate_Check", resources);
        Assert.Null(chunk["Layouts"]);
        Assert.True(File.Exists(File_("Global PS2/startup/default/InstanceTemplate/Layout_0/Crate_Check.json")));
        Assert.True(File.Exists(File_("Global PS2/startup/default/CollisionSurface/Layout_7/SURF_FLOOR.json")));
    }

    [Fact]
    public async Task APictureOfTilesIsOnePngTheRightWayUp()
    {
        await ConvertedAsync();
        var psm = Json("Global PS2/Language/Loading/Loading.json");
        Assert.True((bool?)psm["Data"]!["IsPicture"]);
        Assert.Equal((32, 16), ((int?)psm["Data"]!["Width"], (int?)psm["Data"]!["Height"]));
        Assert.Equal("Global PS2/Language/Loading/Loading.png", (string?)psm["Data"]!["Picture"]);
        Assert.True(File.Exists(File_("Global PS2/Language/Loading/Loading.png")));
        Assert.Equal(4, psm["Data"]!["Parts"]!.Count());
        Assert.Equal("Tile 0 material", (string?)psm["Data"]!["Parts"]![0]!["Material"]!["Name"]);
        Assert.DoesNotContain("TextureId", File.ReadAllText(File_("Global PS2/Language/Loading/Loading.json")));
        // Its parts' own files aren't written
        Assert.False(File.Exists(File_("Global PS2/Language/Loading/Tile 0.json")));
        Assert.Empty(Directory.GetFiles(_environment.Output, "Tile 0 texture.png", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(_environment.Output, "Tile 0 material.json", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task IconsAreAPngEachInTheirOrder()
    {
        await ConvertedAsync();
        var psm = Json("Global PS2/Startup/Icons.json");
        Assert.False((bool?)psm["Data"]!["IsPicture"]);
        Assert.Equal(["Global PS2/Startup/Icons/0.png", "Global PS2/Startup/Icons/1.png"], psm["Data"]!["Parts"]!.Select(part => (string?)part["File"]));
        Assert.True(File.Exists(File_("Global PS2/Startup/Icons/1.png")));
        Assert.False(File.Exists(File_("Global PS2/Startup/Icons.png")));
    }

    [Fact]
    public async Task AFontIsItsTableAndItsPagesAsTheyAre()
    {
        await ConvertedAsync();
        var font = Json("Global PS2/Startup/Fonts/Arial.json");
        Assert.Equal(32, (int?)font["Data"]!["FirstCharacter"]);
        Assert.Null(font["Data"]![nameof(FontData.FontPages)]);
        Assert.Equal("Global PS2/Startup/Fonts/Arial/0.png", (string?)font["Data"]!["Pages"]![0]!["File"]);
        Assert.True(File.Exists(File_("Global PS2/Startup/Fonts/Arial/0.png")));
    }

    [Fact]
    public async Task TheIndexMapsIdsToUris()
    {
        await ConvertedAsync();
        var index = Json("index.json");
        Assert.Equal(_crab.URI.ToString(), (string?)index["Objects"]!["16"]![0]);
        Assert.Equal(_graph.URI.ToString(), (string?)index["Behaviours"]!["17"]![0]);
        Assert.Equal(_graph.URI.ToString(), (string?)index["Starters"]!["16"]![0]);
        Assert.Equal(_sound.URI.ToString(), (string?)index["Sounds"]!["48"]![0]);
        Assert.Equal("res://Global PS2/OGI/Crash", (string?)index["Models"]!["5"]![0]);
        Assert.Equal(_texture.URI.ToString(), (string?)index["Textures"]!["res://Global PS2"]!.Values().Single()[0]!.Value<string>());
    }

    [Fact]
    public async Task AGameAssetsLayerValuesAreInTheOutput()
    {
        var opened = _project.Reopen();
        var material = opened.AssetManager.GetAsset<Material>(_material.URI);
        ((IAsset)material).GetData<MaterialData>().RenderBucket = 9;
        material.Save();

        await ConvertedAsync();
        Assert.Equal(9, (int?)Json("Global PS2/Material/CrateFace.json")["Data"]!["RenderBucket"]);
    }

    [Fact]
    public async Task AReplacedPictureIsInTheOutput()
    {
        var opened = _project.Reopen();
        var texture = opened.AssetManager.GetAsset<Texture>(_texture.URI);
        texture.SetData(TextureData.FromPixels(texture, Enumerable.Repeat(0xFF00FF00u, 16).ToArray(), 4, 4));
        texture.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var replacement = texture.FullDataPath;
        Assert.Contains(Path.Combine(Project.Name, "Global PS2"), replacement);

        await ConvertedAsync();
        Assert.Equal(File.ReadAllBytes(replacement), File.ReadAllBytes(File_("Global PS2/Texture/Crate.png")));
    }

    [Fact]
    public async Task ATakenOutInstanceIsntInItsChunk()
    {
        var opened = _project.Reopen();
        _project.Manager.BuildProjectTree();
        Assert.True(await AssetDeletion.DeleteAsync(opened.AssetManager.GetAsset(_second.URI)));

        await ConvertedAsync();
        var layout = Json($"{Beach}/beach.json")["Layouts"]![0]!;
        Assert.Equal(["Instance 0"], layout[nameof(ObjectInstance)]!.Select(element => (string?)element["Name"]));
        Assert.Equal([_instance.URI.ToString()], layout[nameof(Trigger)]![0]!["Data"]!["Instances"]!.Select(link => (string?)link["_uri"]));
    }

    [Fact]
    public async Task ElementsHaveTheIdsTheBuildGivesThemWhereTheChunkHasGaps()
    {
        var opened = _project.Reopen();
        _project.Manager.BuildProjectTree();
        Assert.True(await AssetDeletion.DeleteAsync(opened.AssetManager.GetAsset(_instance.URI)));

        await ConvertedAsync();
        var element = Json($"{Beach}/beach.json")["Layouts"]![0]![nameof(ObjectInstance)]![0]!;
        Assert.Equal("Instance 1", (string?)element["Name"]);
        Assert.Equal(0, (int?)element["ID"]);
    }

    [Fact]
    public async Task AChunksOwnValueIsAFullCopyListedInOwn()
    {
        var opened = _project.Reopen();
        var beach = opened.AssetManager.GetAsset<LevelChunk>(_beach.URI);
        beach.Overrides.Add(new AssetOverride { Asset = _crab.URI, Values = { ["AssetData.ExitPointCount"] = 4, ["AssetData.BehaviourPack"] = "ClearTrail();\nClearTrail();" } });
        using (RetailWrites.AllowAll())
        {
            beach.Serialize();
        }

        await ConvertedAsync();
        const string copy = $"{Beach}/Own/GameObject/CRAB";
        var chunk = Json($"{Beach}/beach.json");
        Assert.Equal($"{copy}.json", (string?)chunk["Own"]![_crab.URI.ToString()]);
        var own = Json($"{copy}.json");
        Assert.Equal(4, (int?)own["Data"]!["ExitPointCount"]);
        Assert.Equal(_graph.URI.ToString(), (string?)own["Data"]!["BehaviourSlots"]![0]!["_uri"]);
        Assert.Equal(0, (int?)Json("PS2/GameObject/CRAB.json")["Data"]!["ExitPointCount"]);
        Assert.NotEqual(File.ReadAllBytes(File_("PS2/GameObject/CRAB.pack.bin")), File.ReadAllBytes(File_($"{copy}.pack.bin")));
    }

    [Fact]
    public async Task ABrokenAssetFailsTheStepAndTheOthersAreWritten()
    {
        File.WriteAllText(Project.AssetManager.GetAsset(_graph.URI).FullDataPath, "this is no script");
        var result = await ConvertAsync();
        Assert.False(result.Succeeded);
        var step = result.Steps.Single(step => step.Name == OutputState.AssetsStep);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains(step.Problems!, problem => problem.Contains(_graph.URI.ToString()));
        Assert.True(File.Exists(File_("Global PS2/Texture/Crate.png")));
        Assert.Equal("Failed", (string?)Json("manifest.json")["Steps"]![OutputState.AssetsStep]!["State"]);
    }

    [Fact]
    public async Task NothingOfTheProjectIsWritten()
    {
        var before = TestFolders.Files(Project.ProjectPath);
        await ConvertedAsync();
        Assert.Equal(before, TestFolders.Files(Project.ProjectPath));
    }

    [Fact]
    public async Task AModelTheAddOnWroteThatTtLabHasntReadIsToldAbout()
    {
        var path = Project.AssetManager.GetAsset<OGI>(new LabURI("res://Global PS2/OGI/Crash")).FullDataPath;
        var file = TT_Lab.AssetData.Graphics.TlModel.TlmFile.Load(path);
        file.Json["exported_by"] = "twin_tech_tools 2.0.0";
        using (RetailWrites.AllowAll())
        {
            file.Save(path);
        }

        await ConvertedAsync();
        Assert.Contains(Json("manifest.json")["Warnings"]!, warning => warning.ToString().Contains("res://Global PS2/OGI/Crash"));
    }
}
