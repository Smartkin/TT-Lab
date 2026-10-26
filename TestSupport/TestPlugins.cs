using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Newtonsoft.Json.Linq;
using TT_Lab.Plugins;

namespace TT_Lab.Tests.Support;

// The tests' plugins: the plugin/ layouts the solution builds of Plugins/Tests (staged next to the tests by TestSupport/TestPlugins.targets),
// copied into plugins folders of the tests' own with their plugin.json changed (another entry type, API, ID or files), and assemblies of
// metadata alone for the checks, which never load them. A plugin loaded stays loaded for the test process (a load context isn't unloaded):
// the tests that load plugins share a collection that runs alone (each test project's PluginCollection), whose fixture
// (LoadedTestPlugin) loads the test plugin once and takes back what every plugin loaded registered once the collection is done
public static class TestPlugins
{
    public const string CoreProject = "TestPlugin.Core";
    public const string CoreId = "tests.core";

    // The staged layout of a test plugin project
    public static string Built(string project) => Path.Combine(AppContext.BaseDirectory, "TestPlugins", project);

    // A copy of a staged plugin in the root, in a folder named after its ID (the manifest's, or the one given), its plugin.json changed
    public static string Stage(string root, string? id = null, Action<JObject>? change = null, string project = CoreProject)
    {
        var source = Built(project);
        var manifest = JObject.Parse(File.ReadAllText(Path.Combine(source, PluginManifest.FileName)));
        if (id != null)
        {
            manifest["Id"] = id;
        }

        change?.Invoke(manifest);
        var folder = Path.Combine(root, (string)manifest["Id"]!);
        CopyFolder(source, folder);
        File.WriteAllText(Path.Combine(folder, PluginManifest.FileName), manifest.ToString());
        return folder;
    }

    // Names another entry type of the test plugin's core part
    public static Action<JObject> Entry(string type) => manifest => manifest["Core"]!["Entry"] = $"TestPlugin.Core.{type}";

    // A catalog of the root alone, nothing else of the computer's
    internal static PluginCatalog Catalog(string root, PluginApiRange? api = null, bool checksEditors = true, params string[] development)
    {
        return new PluginCatalog(root, development, api ?? PluginApiRange.Current, checksEditors);
    }

    // Discovers the root's plugins and loads the core parts that pass, giving the entry of the ID
    internal static PluginEntry Load(string root, string id)
    {
        var catalog = Catalog(root);
        catalog.Discover();
        catalog.LoadCores();
        return catalog.Plugins.Single(entry => entry.Id == id);
    }

    // A folder for a test's plugins, deleted with it
    public sealed class Root : IDisposable
    {
        public Root()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tt-lab-plugins-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A loaded plugin's files can be kept open
            }
        }
    }

    // An assembly of metadata alone: its name, version, references and target framework, and types (full names) of no members
    public static void WriteAssembly(string path, string name, Version version, IEnumerable<(string Name, Version Version)>? references = null,
        string? targetFramework = ".NETCoreApp,Version=v8.0", params string[] types)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString(name + ".dll"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
        var assembly = metadata.AddAssembly(metadata.GetOrAddString(name), version, default, default, default, AssemblyHashAlgorithm.Sha1);
        var runtime = metadata.AddAssemblyReference(metadata.GetOrAddString("System.Runtime"), new Version(8, 0, 0, 0), default, default, default, default);
        foreach (var (referenceName, referenceVersion) in references ?? [])
        {
            metadata.AddAssemblyReference(metadata.GetOrAddString(referenceName), referenceVersion, default, default, default, default);
        }

        var objectType = metadata.AddTypeReference(runtime, metadata.GetOrAddString("System"), metadata.GetOrAddString("Object"));
        metadata.AddTypeDefinition(default, default, metadata.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1),
            MetadataTokens.MethodDefinitionHandle(1));
        foreach (var type in types)
        {
            var dot = type.LastIndexOf('.');
            metadata.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, metadata.GetOrAddString(dot < 0 ? string.Empty : type[..dot]),
                metadata.GetOrAddString(type[(dot + 1)..]), objectType, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        }

        if (targetFramework != null)
        {
            var attribute = metadata.AddTypeReference(runtime, metadata.GetOrAddString("System.Runtime.Versioning"), metadata.GetOrAddString("TargetFrameworkAttribute"));
            var signature = new BlobBuilder();
            new BlobEncoder(signature).MethodSignature(isInstanceMethod: true).Parameters(1, result => result.Void(), parameters => parameters.AddParameter().Type().String());
            var constructor = metadata.AddMemberReference(attribute, metadata.GetOrAddString(".ctor"), metadata.GetOrAddBlob(signature));
            var value = new BlobBuilder();
            value.WriteUInt16(1);
            value.WriteSerializedString(targetFramework);
            value.WriteUInt16(0);
            metadata.AddCustomAttribute(assembly, constructor, metadata.GetOrAddBlob(value));
        }

        var image = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), new BlobBuilder()).Serialize(image);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        image.WriteContentTo(file);
    }

    // A plugin of a made-up core part: its plugin.json and core/<name>.dll of WriteAssembly, its entry never looked for
    public static string StageMadeUp(string root, string id, string name, IEnumerable<(string Name, Version Version)>? references = null,
        string? targetFramework = ".NETCoreApp,Version=v8.0", int pluginApi = PluginApi.Version, params string[] types)
    {
        var folder = Path.Combine(root, id);
        WriteAssembly(Path.Combine(folder, PluginManifest.CoreFolder, name + ".dll"), name, new Version(1, 0, 0, 0), references, targetFramework, types);
        var manifest = new PluginManifest
        {
            Id = id, Name = name, Version = "1.0.0", PluginApi = pluginApi, Core = new PluginPart($"core/{name}.dll", $"{name}.Entry")
        };
        File.WriteAllBytes(Path.Combine(folder, PluginManifest.FileName), manifest.ToBytes());
        return folder;
    }

    // What the plugin registered taken back and its ID let go of: the tests after its collection see TT Lab's registries as they were
    internal static void Unload(PluginEntry entry)
    {
        if (entry.Info != null)
        {
            ExtensionLedger.Revoke(entry.Info);
        }

        PluginLoader.Forget(entry);
    }

    private static void CopyFolder(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        }

        foreach (var folder in Directory.GetDirectories(source))
        {
            CopyFolder(folder, Path.Combine(destination, Path.GetFileName(folder)));
        }
    }
}

// The test plugin loaded once for a collection of tests, and every plugin its tests loaded taken back once they're done
public class LoadedTestPlugin : IDisposable
{
    private readonly TestPlugins.Root _root = new();

    public LoadedTestPlugin() : this(TestPlugins.CoreProject)
    {
    }

    protected LoadedTestPlugin(string project)
    {
        TestPlugins.Stage(_root.Path, project: project);
        Catalog = TestPlugins.Catalog(_root.Path);
        Catalog.Discover();
        Catalog.LoadCores();
        Core = Catalog.Find(TestPlugins.CoreId)!;
        if (Core.State != PluginState.Loaded)
        {
            throw new InvalidOperationException($"The test plugin didn't load: {Core.Reason}");
        }
    }

    internal PluginCatalog Catalog { get; }

    internal PluginEntry Core { get; }

    public void Dispose()
    {
        foreach (var entry in PluginLoader.All)
        {
            TestPlugins.Unload(entry);
        }

        _root.Dispose();
    }
}
