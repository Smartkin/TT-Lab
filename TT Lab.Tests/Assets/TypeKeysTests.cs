using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Newtonsoft.Json.Linq;
using Splat;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Project.Prefabs;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// Asset files name their type by its full name, which is only looked up among the types of the registered assemblies (TT Lab's and
// TwinTech's, a plugin's once it registers its own): Type.GetType on a file's text loads any assembly the text names, and mods are
// anyone's files. Files written before the keys name the type with its assembly, which reads whatever the assembly ("TT Lab" before,
// "TT Lab.Core" once the core is split out of it)
[Collection(ProjectCollection.Name)]
public sealed class TypeKeysTests : IDisposable
{
    private const string GameObjectKey = "TT_Lab.Assets.Code.GameObject";
    private const string OldGameObjectName = "TT_Lab.Assets.Code.GameObject, TT Lab, Version=1.1.0.0, Culture=neutral, PublicKeyToken=null";

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private Package Global => _project.Project.GlobalPackagePS2;

    private string ProjectFile => Path.Combine(_project.Project.ProjectPath, "Test.tson");

    private GameObject AddObject(string name, UInt32 id)
    {
        var gameObject = _project.Add(new GameObject(), name, id);
        gameObject.SetData(new GameObjectData(gameObject) { Name = name.ToUpperInvariant() });
        return gameObject;
    }

    private string FileOf(string name) => Directory.GetFiles(_project.AssetsPath, $"{name}.json", SearchOption.AllDirectories).Single();

    private static string? TypeIn(string file) => (string?)JObject.Parse(File.ReadAllText(file))["Type"];

    private static void NameType(string file, string? type)
    {
        var json = JObject.Parse(File.ReadAllText(file));
        if (type == null)
        {
            json.Remove("Type");
        }
        else
        {
            json["Type"] = type;
        }

        File.WriteAllText(file, json.ToString());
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

    // Newtonsoft takes the converter from the interface's property, the serializer's own names a type with its assembly
    [Fact]
    public void ASavedAssetNamesItsTypeByItsFullName()
    {
        AddObject("Crab", 0x10);

        _project.Project.Serialize();

        Assert.Equal(GameObjectKey, TypeIn(FileOf("Crab")));
        // Packages write theirs themselves
        Assert.Equal("TT_Lab.Assets.Package", TypeIn(FileOf(Global.Name)));
    }

    [Fact]
    public void TypesNamedWithTheirAssemblyRead()
    {
        var crab = AddObject("Crab", 0x10);
        var crate = AddObject("Crate", 0x11);
        _project.Project.Serialize();
        NameType(FileOf("Crab"), OldGameObjectName);
        NameType(FileOf("Crate"), "TT_Lab.Assets.Code.GameObject, TT Lab.Core");

        var opening = Task.Run(() => TT_Lab.Project.Project.Deserialize(ProjectFile));
        Assert.True(opening.Wait(TimeSpan.FromSeconds(60)), "Opening the project never ended");

        var opened = Locator.Current.GetService<ProjectManager>()!.OpenedProject!;
        Assert.Equal("CRAB", ((IAsset)opened.AssetManager.GetAsset<GameObject>(crab.URI)).GetData<GameObjectData>().Name);
        Assert.Equal("CRATE", ((IAsset)opened.AssetManager.GetAsset<GameObject>(crate.URI)).GetData<GameObjectData>().Name);
        // Saved again it's named by its key
        opened.AssetManager.GetAsset(crab.URI).Serialize();
        Assert.Equal(GameObjectKey, TypeIn(FileOf("Crab")));
    }

    [Theory]
    [InlineData("TT_Lab.Assets.Code.Nothing")]
    [InlineData("System.IO.FileInfo")]
    [InlineData("System.IO.FileInfo, System.Private.CoreLib")]
    // TT Lab's types that aren't the assets it makes
    [InlineData("TT_Lab.Util.MiscUtils")]
    [InlineData("TT_Lab.Assets.SerializableAsset")]
    [InlineData(null)]
    public void AFileOfAnUnknownTypeIsNamedWithTheType(string? type)
    {
        AddObject("Crab", 0x10);
        _project.Project.Serialize();
        var file = FileOf("Crab");
        NameType(file, type);

        var exception = Assert.ThrowsAny<AggregateException>(() => TT_Lab.Project.Project.Deserialize(ProjectFile));

        var reason = Assert.IsType<ProjectException>(exception.Flatten().InnerExceptions[0]);
        Assert.Contains(Path.GetRelativePath(_project.Project.ProjectPath, file), reason.Message);
        Assert.EndsWith(type == null ? "it names no asset type" : $"unknown asset type {type}", reason.Message);
    }

    [Fact]
    public void KeysOnlyFindTypesOfTheRegisteredAssemblies()
    {
        Assert.Same(typeof(GameObject), TypeKeys.Resolve(GameObjectKey));
        Assert.Same(typeof(GameObject), TypeKeys.Resolve(OldGameObjectName));
        Assert.Same(typeof(GameObject), TypeKeys.Resolve(typeof(GameObject).AssemblyQualifiedName));
        Assert.Equal(GameObjectKey, TypeKeys.KeyOf(typeof(GameObject)));
        // TwinTech's, nested ones too
        Assert.Same(typeof(CameraLine2), TypeKeys.Resolve("Twinsanity.TwinsanityInterchange.Common.CameraSubtypes.CameraLine2"));
        Assert.Same(typeof(ITwinObject.ObjectType), TypeKeys.Resolve(TypeKeys.KeyOf(typeof(ITwinObject.ObjectType))));
        // Nothing else, whatever assembly the name gives
        Assert.Null(TypeKeys.Resolve("System.IO.FileInfo"));
        Assert.Null(TypeKeys.Resolve(typeof(FileInfo).AssemblyQualifiedName));
        Assert.Null(TypeKeys.Resolve(typeof(TypeKeysTests).AssemblyQualifiedName));
        Assert.Null(TypeKeys.Resolve(typeof(List<GameObject>).AssemblyQualifiedName));
        Assert.Null(TypeKeys.Resolve("TT_Lab.Assets.Code.GameObject+<>c"));
        Assert.Null(TypeKeys.Resolve(""));
        Assert.Null(TypeKeys.Resolve(null));
    }

    // The keys of TT Lab's and TwinTech's types are all different, which they stay once the core is split out of TT Lab (the types the
    // compiler makes have the same names in every assembly, nothing writes them)
    [Fact]
    public void TheRegisteredAssembliesKeyTheirTypesApart()
    {
        var keys = TypeKeys.KeyedTypesOf(typeof(TypeKeys).Assembly).Select(TypeKeys.KeyOf).ToHashSet();

        Assert.Contains(GameObjectKey, keys);
        Assert.Empty(TypeKeys.KeyedTypesOf(typeof(ITwinObject).Assembly).Select(TypeKeys.KeyOf).Where(keys.Contains));
    }

    // Like a plugin's: its types are found by their keys and the ones they had before they got renamed, never in place of TT Lab's
    [Fact]
    public void RegisteredAssembliesAddTheirTypesAndAliases()
    {
        var name = new AssemblyName($"TypeKeysPlugin{Guid.NewGuid():N}");
        var plugin = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
        var module = plugin.DefineDynamicModule(name.Name!);
        var renamed = module.DefineType("Plugin.Assets.Renamed", TypeAttributes.Public | TypeAttributes.Class);
        renamed.SetCustomAttribute(new CustomAttributeBuilder(typeof(TypeKeyAliasAttribute).GetConstructor([typeof(string)])!, ["Plugin.Assets.Old"]));
        var type = renamed.CreateType()!;
        module.DefineType(GameObjectKey, TypeAttributes.Public | TypeAttributes.Class).CreateType();
        Assert.Null(TypeKeys.Resolve("Plugin.Assets.Renamed"));

        TypeKeys.Register(plugin);
        TypeKeys.Register(plugin);

        Assert.Same(type, TypeKeys.Resolve("Plugin.Assets.Renamed"));
        Assert.Same(type, TypeKeys.Resolve("Plugin.Assets.Old"));
        Assert.Same(type, TypeKeys.Resolve("Plugin.Assets.Old, Plugin, Version=0.9.0.0"));
        Assert.Same(typeof(GameObject), TypeKeys.Resolve(GameObjectKey));
    }

    [Fact]
    public void PrefabsFindTheirTypes()
    {
        var instance = new Prefab
        {
            Name = "Crate", Kind = PrefabKind.Instance, Platform = "PS2", AssetType = typeof(ObjectInstance).FullName!, DataType = typeof(ObjectInstanceData).FullName,
            LayoutID = 0
        };
        var element = new Prefab
        {
            Name = "Link", Kind = PrefabKind.Element, Platform = "PS2", AssetType = typeof(ChunkLinks).FullName!, ListPath = "AssetData.Links",
            ElementType = typeof(ChunkLink).FullName
        };

        Assert.Equal("Object instance of the main layout, PS2", PrefabLibrary.Describe(instance));
        Assert.Equal("Chunk link of the chunk links, PS2", PrefabLibrary.Describe(element));
        // Named with its assembly (by hand, or the way asset files were), which Assembly.GetType threw on
        instance.AssetType = typeof(ObjectInstance).AssemblyQualifiedName!;
        Assert.Equal("Object instance of the main layout, PS2", PrefabLibrary.Describe(instance));
        instance.AssetType = "System.IO.FileInfo";
        Assert.Throws<InvalidDataException>(() => PrefabLibrary.Describe(instance));
    }

    // Asset files another program writes into the project (a checkout, a copy) come in by either name of their type, and files naming what
    // isn't a type of asset stay out: the tree made an instance of whatever type a file named
    [AvaloniaFact]
    public void TheTreeTakesInAssetFilesByEitherNameOfTheirType()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"));
        var old = WriteObjectFile("Old", OldGameObjectName);
        var keyed = WriteObjectFile("Keyed", GameObjectKey);
        var stray = WriteObjectFile("Stray", "System.IO.FileInfo");
        var helper = WriteObjectFile("Helper", "TT_Lab.Util.MiscUtils");

        Locator.Current.GetService<ProjectManager>()!.SyncProjectTree();

        var folder = _project.GetFolder(Global, "GameObject");
        Assert.IsType<GameObject>(_project.AssetManager.GetAsset(old));
        Assert.IsType<GameObject>(_project.AssetManager.GetAsset(keyed));
        Assert.Contains(old, folder.Children);
        Assert.Contains(keyed, folder.Children);
        Assert.DoesNotContain(stray, folder.Children);
        Assert.DoesNotContain(helper, folder.Children);
        Assert.False(_project.AssetManager.DoesAssetExist(stray));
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
