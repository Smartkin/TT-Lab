using System.Reflection;
using System.Reflection.Emit;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Project.Prefabs;
using TT_Lab.Tests.Support;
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
    public async Task TypesNamedWithTheirAssemblyRead()
    {
        var crab = AddObject("Crab", 0x10);
        var crate = AddObject("Crate", 0x11);
        _project.Project.Serialize();
        NameType(FileOf("Crab"), OldGameObjectName);
        NameType(FileOf("Crate"), "TT_Lab.Assets.Code.GameObject, TT Lab.Core");

        await Task.Run(() => TT_Lab.Project.Project.Deserialize(ProjectFile)).WaitAsync(TimeSpan.FromSeconds(60));

        var opened = _project.Manager.OpenedProject!;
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
        Assert.DoesNotContain(TypeKeys.KeyedTypesOf(typeof(ITwinObject).Assembly).Select(TypeKeys.KeyOf), keys.Contains);
    }

    // A plugin's assembly of types of these keys, each with its aliases. What an assembly registers stays registered for the whole test run,
    // so the tests name their types apart
    private static (Assembly Plugin, Type[] Types) DefinePlugin(params (string Key, string[] Aliases)[] types)
    {
        var name = new AssemblyName($"TypeKeysPlugin{Guid.NewGuid():N}");
        var plugin = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
        var module = plugin.DefineDynamicModule(name.Name!);
        var made = types.Select(type =>
        {
            var builder = module.DefineType(type.Key, TypeAttributes.Public | TypeAttributes.Class);
            foreach (var alias in type.Aliases)
            {
                builder.SetCustomAttribute(new CustomAttributeBuilder(typeof(TypeKeyAliasAttribute).GetConstructor([typeof(string)])!, [alias]));
            }

            return builder.CreateType();
        }).ToArray();
        return (plugin, made);
    }

    // Like a plugin's: its types are found by their keys and the ones they had before they got renamed, never in place of TT Lab's
    [Fact]
    public void RegisteredAssembliesAddTheirTypesAndAliases()
    {
        var (plugin, types) = DefinePlugin(("Plugin.Assets.Renamed", ["Plugin.Assets.Old"]), (GameObjectKey, []));
        Assert.Null(TypeKeys.Resolve("Plugin.Assets.Renamed"));

        TypeKeys.Register(plugin);
        TypeKeys.Register(plugin);

        Assert.Same(types[0], TypeKeys.Resolve("Plugin.Assets.Renamed"));
        Assert.Same(types[0], TypeKeys.Resolve("Plugin.Assets.Old"));
        Assert.Same(types[0], TypeKeys.Resolve("Plugin.Assets.Old, Plugin, Version=0.9.0.0"));
        Assert.Same(typeof(GameObject), TypeKeys.Resolve(GameObjectKey));
    }

    // A name a type of an assembly registered before has stays that type's, an alias as much as a key: a type renamed with its old name as
    // an alias keeps its files when a plugin has a type of the old name. In one assembly a type's key comes before another type's alias
    [Fact]
    public void NamesStayWithTheTypesOfTheAssemblyRegisteredFirst()
    {
        var (first, earlier) = DefinePlugin(("Earlier.Assets.New", ["Earlier.Assets.Old"]), ("Earlier.Assets.Keyed", []),
            ("Earlier.Assets.Shadowing", ["Earlier.Assets.Keyed"]));
        TypeKeys.Register(first);
        var (second, later) = DefinePlugin(("Earlier.Assets.Old", []), ("Later.Assets.Other", ["Earlier.Assets.New", GameObjectKey]));

        TypeKeys.Register(second);

        Assert.Same(earlier[0], TypeKeys.Resolve("Earlier.Assets.Old"));
        Assert.Same(earlier[0], TypeKeys.Resolve("Earlier.Assets.New"));
        Assert.Same(typeof(GameObject), TypeKeys.Resolve(GameObjectKey));
        Assert.Same(later[1], TypeKeys.Resolve("Later.Assets.Other"));
        Assert.Same(earlier[1], TypeKeys.Resolve("Earlier.Assets.Keyed"));
        Assert.Same(earlier[2], TypeKeys.Resolve("Earlier.Assets.Shadowing"));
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
}
