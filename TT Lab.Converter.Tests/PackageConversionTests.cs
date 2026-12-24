using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Converter.Converting;
using TT_Lab.Pc;
using TT_Lab.Pc.Packaging;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Converter.Tests;

// The assets of a project converted from its folder: the package and the levels as the output has them, the layers' values in them, what's taken out of a
// chunk gone, what goes wrong told, and the project as it was. What the package's entries hold is TT Lab.Pc's own (TT Lab.Pc.Tests)
[Collection(ProjectCollection.Name)]
public sealed class PackageConversionTests : IDisposable
{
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
    private readonly BehaviourGraph _graph;
    private readonly Texture _texture;
    private readonly Material _material;
    private readonly ObjectInstance _first;
    private readonly ObjectInstance _second;

    public PackageConversionTests()
    {
        _project.Project.RecordRelease(TestMod.Ps2Pal);
        using var writes = RetailWrites.AllowAll();
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        _beach = chunks.Make("beach").Levels["beach"];
        _texture = _project.Add(new Texture(), "Crate", 0x1234, Project.GlobalPackagePS2);
        _texture.SetData(TextureData.FromPixels(_texture, Enumerable.Range(0, 16).Select(pixel => 0x80FF0000 | (uint)pixel).ToArray(), 4, 4));
        _material = _project.Add(new Material(), "CrateFace", 0x4321, Project.GlobalPackagePS2);
        _material.SetData(new MaterialData(_material) { Name = "CrateFace", RenderBucket = 2 });
        _graph = _project.Add(new BehaviourGraph(), "COM_CRAB", 0x11, Project.Ps2Package);
        _graph.SetData(new BehaviourGraphData(_graph) { Graph = Script });
        var crab = _project.Add(new GameObject(), "CRAB", 0x10, Project.Ps2Package);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", BehaviourSlots = [_graph.URI] });
        new TestAssets(_project).AddOgi();
        _first = AddInstance<ObjectInstance>("Instance 0", 0, asset => new ObjectInstanceData(asset) { ObjectId = crab.URI });
        _second = AddInstance<ObjectInstance>("Instance 1", 1, asset => new ObjectInstanceData(asset) { ObjectId = crab.URI });
        AddInstance<Trigger>("Trigger 0", 0, asset => new TriggerData(asset) { Instances = [_first.URI, _second.URI] });
        chunks.Saved();
        Project.WriteProjectFile();
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private string Output => _environment.Output;

    public void Dispose()
    {
        _project.Dispose();
        _environment.Dispose();
    }

    private T AddInstance<T>(string name, uint id, Func<IAsset, TT_Lab.AssetData.AbstractAssetData> data) where T : SerializableInstance, new()
    {
        const string chunk = "levels/earth/beach";
        var instance = _project.Add(new T { Chunk = chunk, AdditionalPath = chunk, LayoutID = 0 }, name, id, Project.Ps2Package);
        instance.SetData(data(instance));
        _beach.ChunkResources.Add(instance.URI);
        return instance;
    }

    private Task<ConvertResult> ConvertAsync(string? output = null) => new GameConverter(_project.Manager).RunAsync(new ConvertRequest
    {
        Input = Project.ProjectPath, Output = output ?? Output, Music = false, Videos = false
    });

    private async Task<ConvertResult> ConvertedAsync(string? output = null)
    {
        var result = await ConvertAsync(output);
        Assert.True(result.Succeeded, string.Join("; ", result.Steps.SelectMany(step => step.Problems ?? [step.Message])));
        return result;
    }

    private JObject Manifest => JObject.Parse(File.ReadAllText(Path.Combine(Output, OutputFolder.ManifestFile)));

    [Fact]
    public async Task AConversionIsThePackageTheLevelsAndTheManifest()
    {
        await ConvertedAsync();
        Assert.Equal(["Levels", "Resources.zip", "manifest.json"], Directory.EnumerateFileSystemEntries(Output).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["Levels/default.json", "Levels/earth/beach.json"], TestFolders.Files(Output).Keys.Select(file => file.Replace('\\', '/')).Where(file => file.StartsWith("Levels/")).Order(StringComparer.Ordinal));
        var entries = TestOutput.Entries(Output);
        Assert.Contains("Texture/Crate.png", entries);
        Assert.Contains("OGI/Crash.tlm", entries);
        Assert.Contains("Index.json", entries);
        Assert.Equal("GameObject/CRAB.json", (string?)TestOutput.Level(Output, "earth/beach")["Resources"]!["Objects"]!["16"]);

        var manifest = Manifest;
        Assert.Equal(GameConverter.Format, (int?)manifest["Format"]);
        Assert.Equal("Resources.zip", (string?)manifest["Package"]!["File"]);
        // What a mod package says it's made over
        Assert.Equal(ContentStore.ContentOf(TestOutput.Entry(Output, PcFormat.IndexEntry)).Hash, (string?)manifest["Package"]!["Index"]);
        Assert.Equal(PackageBase.Read(TestOutput.Package(Output)).IndexHash, (string?)manifest["Package"]!["Index"]);
        Assert.True(JToken.DeepEquals(manifest["Source"], manifest["Package"]!["Source"]));
        Assert.Equal(1, (int?)manifest["Counts"]!["GameObject"]);
        Assert.Equal(2, (int?)manifest["Counts"]!["Level"]);
    }

    [Fact]
    public async Task TheSameInputIsTheSameOutput()
    {
        await ConvertedAsync();
        var other = Path.Combine(_environment.Root, "Other");
        await ConvertedAsync(other);
        Assert.Equal(await File.ReadAllBytesAsync(TestOutput.Package(Output)), await File.ReadAllBytesAsync(TestOutput.Package(other)));
        Assert.Equal(await File.ReadAllBytesAsync(TestOutput.LevelFile(Output, "earth/beach")), await File.ReadAllBytesAsync(TestOutput.LevelFile(other, "earth/beach")));
    }

    [Fact]
    public async Task AGameAssetsLayerValuesAreInTheOutput()
    {
        var opened = _project.Reopen();
        var material = opened.AssetManager.GetAsset<Material>(_material.URI);
        ((IAsset)material).GetData<MaterialData>().RenderBucket = 9;
        material.Save();

        await ConvertedAsync();
        Assert.Equal(9, (int?)TestOutput.Json(Output, "Material/CrateFace.json")["RenderBucket"]);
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
        Assert.Equal(File.ReadAllBytes(replacement), TestOutput.Entry(Output, "Texture/Crate.png"));
    }

    [Fact]
    public async Task ATakenOutInstanceIsntInItsLevel()
    {
        var opened = _project.Reopen();
        _project.Manager.BuildProjectTree(follows: false);
        Assert.True(await AssetDeletion.DeleteAsync(opened.AssetManager.GetAsset(_first.URI)));

        await ConvertedAsync();
        var layout = TestOutput.Level(Output, "earth/beach")["Layouts"]![0]!;
        // The game finds it by its place
        Assert.Equal([("Instance 1", 0)], layout[nameof(ObjectInstance)]!.Select(element => ((string)element["Name"]!, (int)element["ID"]!)));
        Assert.Equal([(0, 0)], layout[nameof(Trigger)]![0]!["Data"]!["Instances"]!.Select(link => ((int)link["Layout"]!, (int)link["ID"]!)));
    }

    [Fact]
    public async Task ABrokenAssetFailsTheStepAndTheOthersAreThere()
    {
        File.WriteAllText(Project.AssetManager.GetAsset(_graph.URI).FullDataPath, "this is no script");
        var result = await ConvertAsync();
        Assert.False(result.Succeeded);
        var step = result.Steps.Single(step => step.Name == OutputState.AssetsStep);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains(step.Problems!, problem => problem.Contains(_graph.URI.ToString()));
        Assert.Contains("Texture/Crate.png", TestOutput.Entries(Output));
        Assert.Equal("Failed", (string?)Manifest["Steps"]![OutputState.AssetsStep]!["State"]);
    }

    // A package that can't be written is the step's failure, the other steps run and the manifest says so
    [Fact]
    public async Task APackageThatCantBeWrittenFailsTheStep()
    {
        Directory.CreateDirectory(Path.Combine(Output));
        await ConvertedAsync();
        File.Delete(TestOutput.Package(Output));
        Directory.CreateDirectory(Path.Combine(TestOutput.Package(Output), "mine"));
        var manifest = Manifest;
        ((JArray)manifest["Folders"]!).First(name => (string?)name == PcFormat.PackageFile).Remove();
        await File.WriteAllTextAsync(Path.Combine(Output, OutputFolder.ManifestFile), manifest.ToString());

        var result = await ConvertAsync();
        Assert.False(result.Succeeded);
        Assert.Equal(StepState.Failed, result.Steps.Single(step => step.Name == OutputState.AssetsStep).State);
        Assert.Equal("Failed", (string?)Manifest["Steps"]![OutputState.AssetsStep]!["State"]);
        Assert.Equal(JTokenType.Null, Manifest["Package"]!.Type);
        Assert.True(Directory.Exists(Path.Combine(TestOutput.Package(Output), "mine")));
        Assert.Empty(Directory.GetFiles(Output, "*spool*"));
    }

    // A file of the name the contents are kept in isn't the converter's to delete
    [Fact]
    public async Task AFileWhereTheContentsWouldBeFailsTheStepAndStays()
    {
        await ConvertedAsync();
        var file = Path.Combine(Output, OutputFolder.SpoolFile);
        await File.WriteAllTextAsync(file, "mine");
        var result = await ConvertAsync();
        Assert.Equal(StepState.Failed, result.Steps.Single(step => step.Name == OutputState.AssetsStep).State);
        Assert.Equal("mine", await File.ReadAllTextAsync(file));
        Assert.DoesNotContain(OutputFolder.SpoolFile, Manifest["Folders"]!.Values<string>());
        Assert.Equal(JTokenType.Null, Manifest["Package"]!.Type);
    }

    [Fact]
    public async Task AFolderWhereTheContentsWouldBeFailsTheStepAndStays()
    {
        await ConvertedAsync();
        Directory.CreateDirectory(Path.Combine(Output, OutputFolder.SpoolFile, "mine"));
        var result = await ConvertAsync();
        Assert.Equal(StepState.Failed, result.Steps.Single(step => step.Name == OutputState.AssetsStep).State);
        Assert.True(Directory.Exists(Path.Combine(Output, OutputFolder.SpoolFile, "mine")));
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
        Assert.Contains(Manifest["Warnings"]!, warning => warning.ToString().Contains("res://Global PS2/OGI/Crash"));
    }

    // A project has the game's disc files, whose executable it was unpacked with, only when it was made of a disc
    [Fact]
    public async Task WithoutTheGamesExecutableThereAreNoTablesAndItsTold()
    {
        await ConvertedAsync();
        Assert.DoesNotContain(PcFormat.TablesEntry, TestOutput.Entries(Output));
        Assert.Contains(Manifest["Warnings"]!, warning => warning.ToString().Contains("Tables.json"));
    }
}
