using System.Collections.Concurrent;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Newtonsoft.Json.Linq;
using Splat;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Project.Prefabs;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Path = System.IO.Path;
using PrefabPreview = TT_Lab.Rendering.Objects.PrefabPreview;

namespace TT_Lab.Tests.Assets;

// What TT Lab reads of type names the core's TypeKeys finds (TypeKeysTests in the core's tests): prefabs placed, drawn and pictured, the
// project tree's rows, copied values
[Collection(ProjectCollection.Name)]
public sealed class TypeKeysUiTests : IDisposable
{
    private const string GameObjectKey = "TT_Lab.Assets.Code.GameObject";
    private const string OldGameObjectName = "TT_Lab.Assets.Code.GameObject, TT Lab, Version=1.1.0.0, Culture=neutral, PublicKeyToken=null";

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private Package Global => _project.Project.GlobalPackagePS2;

    private GameObject AddObject(string name, UInt32 id)
    {
        var gameObject = _project.Add(new GameObject(), name, id);
        gameObject.SetData(new GameObjectData(gameObject) { Name = name.ToUpperInvariant() });
        return gameObject;
    }

    // A game object's file another program left in the project, naming its type so
    private LabURI WriteObjectFile(string name, string type)
    {
        var gameObject = new GameObject { Package = Global.URI, InvariantName = name, Alias = name, Variation = string.Empty };
        gameObject.RegenerateUri();
        var json = JObject.FromObject(gameObject);
        json["Type"] = type;
        File.WriteAllText(Path.Combine(_project.AssetsPath, Global.Name, "GameObject", $"{name}.json"), json.ToString());
        return gameObject.URI;
    }

    // Every look at a prefab's type goes through TypeKeys, so a prefab naming its type by an alias or with its assembly is of that type: it
    // goes into its resource, it's drawn and pictured as an instance of its object (a box, the object has no model) and not as a marker, and
    // From the chunks knows its configuration
    [AvaloniaFact]
    public void APrefabIsOfItsTypeWhicheverWayItNamesIt()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "levels"), Path.Combine(Global.Name, "Graphics"));
        AddObject("Crash", 0x0);
        var surface = new CollisionSurface { Chunk = "default" };
        surface.Parameters.Add(CollisionSurface.EditorColorParameter, CollisionSurface.DefaultColors[0]);
        _project.Add(surface, "Surface", 0x0);
        var folder = _project.GetFolder(Global, "levels");
        var chunk = (LevelChunk)AssetFactory.CreateAsset(typeof(LevelChunk), folder, "beach", string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<LevelChunk>(), asset => AssetDataFactory.CreateChunkData(folder, asset))!;
        var library = new PrefabLibrary(_project.Project);
        Assert.Equal((1, 0), InstancePrefabs.Make(_project.Project, library));
        var file = Assert.Single(library.Load(InstancePrefabs.GlobalFolder)).FilePath!;
        var json = JObject.Parse(File.ReadAllText(file));
        json[nameof(Prefab.AssetType)] = typeof(ObjectInstance).AssemblyQualifiedName;
        File.WriteAllText(file, json.ToString());
        var link = new Prefab
        {
            Name = "Link", Kind = PrefabKind.Element, Platform = "PS2", Package = Global.URI, AssetType = typeof(ChunkLinks).AssemblyQualifiedName!,
            ListPath = "AssetData.Links", ElementType = typeof(ChunkLink).FullName, Data = new JObject()
        };
        var document = new DocumentViewModel(chunk);
        document.Initialize();

        var prefab = Assert.Single(library.Load(InstancePrefabs.GlobalFolder));

        Assert.Equal((0, 1), InstancePrefabs.Make(_project.Project, library));
        Assert.Equal(LabURI.Empty, Assert.Single(PrefabPreview.PartsOf(prefab)).Model);
        Assert.Equal(LabURI.Empty, Assert.Single(PrefabPictures.Looks([prefab])).Model);
        Assert.True(PrefabPlacement.CanPlace(library, link, chunk, document, out var reason), reason);
    }

    // Asset files another program writes into the project (a checkout, a copy) come in by either name of their type, and files naming what
    // isn't a type of asset stay out: the tree made an instance of whatever type a file named. A file of a type TT Lab knows but makes no
    // assets of is a broken asset file and warned about, one of a type it doesn't know isn't TT Lab's
    [AvaloniaFact]
    public void TheTreeTakesInAssetFilesByEitherNameOfTheirType()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"));
        var old = WriteObjectFile("Old", OldGameObjectName);
        var keyed = WriteObjectFile("Keyed", GameObjectKey);
        var stray = WriteObjectFile("Stray", "System.IO.FileInfo");
        var helper = WriteObjectFile("Helper", "TT_Lab.Util.MiscUtils");
        var warnings = new ConcurrentQueue<string>();
        Action<string, Log.LogType> listener = (line, type) =>
        {
            if (type == Log.LogType.Warning)
            {
                warnings.Enqueue(line);
            }
        };

        Log.LineWritten += listener;
        try
        {
            Locator.Current.GetService<ProjectManager>()!.SyncProjectTree();
        }
        finally
        {
            Log.LineWritten -= listener;
        }

        var folder = _project.GetFolder(Global, "GameObject");
        Assert.IsType<GameObject>(_project.AssetManager.GetAsset(old));
        Assert.IsType<GameObject>(_project.AssetManager.GetAsset(keyed));
        Assert.Contains(old, folder.Children);
        Assert.Contains(keyed, folder.Children);
        Assert.DoesNotContain(stray, folder.Children);
        Assert.DoesNotContain(helper, folder.Children);
        Assert.False(_project.AssetManager.DoesAssetExist(stray));
        var helperFile = Path.Combine(Global.Name, "GameObject", "Helper.json");
        Assert.Contains(warnings, line => line.EndsWith($"{helperFile} into the project tree: TT_Lab.Util.MiscUtils is no type TT Lab makes assets of"));
        Assert.DoesNotContain(warnings, line => line.Contains(Path.Combine(Global.Name, "GameObject", "Stray.json")));
    }

    // Copied values name their types like asset files, the ones TypeKeys doesn't find (lists, the framework's) with their assembly, and
    // read what TT Lab wrote before the keys
    [Fact]
    public void CopiedValuesNameTypesByTheirKeys()
    {
        Assert.Equal("Twinsanity.TwinsanityInterchange.Common.CameraSubtypes.CameraLine2", CopiedValues.TypeName(typeof(CameraLine2)));
        Assert.Equal("TT_Lab.AssetData.Code.GameObjectData", CopiedValues.TypeName(typeof(GameObjectData)));
        var list = CopiedValues.TypeName(typeof(List<CameraLine2>));
        Assert.EndsWith(", System.Private.CoreLib", list);
        Assert.Same(typeof(List<CameraLine2>), Type.GetType(list));

        using var old = JsonDocument.Parse("""{ "$type": "Twinsanity.TwinsanityInterchange.Common.CameraSubtypes.CameraLine2, TwinTech" }""");
        Assert.Same(typeof(CameraLine2), CopiedValues.TypeOf(old.RootElement, typeof(CameraSubBase)));
        using var keyed = JsonDocument.Parse("""{ "$type": "Twinsanity.TwinsanityInterchange.Common.CameraSubtypes.CameraLine2" }""");
        Assert.Same(typeof(CameraLine2), CopiedValues.TypeOf(keyed.RootElement, typeof(CameraSubBase)));
        var copied = CopiedValues.Read("""{ "TT Lab values": 1, "From": "Data", "Type": "TT_Lab.AssetData.Code.GameObjectData, TT Lab", "Values": {} }""");
        Assert.Same(typeof(GameObjectData), copied?.Type);
    }
}
