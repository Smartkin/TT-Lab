using System.Reflection;
using System.Reflection.Emit;
using TT_Lab.AssetData;
using TT_Lab.Assets;

namespace TT_Lab.Tests.Assets;

// The files assets keep their data in, which the project's watcher hands hot reloading: every asset type's data file's kind and its
// sidecars' (a graph's blueprint layout), the project's overrides, a plugin's kinds once it registers its types
public sealed class AssetFileKindsTests
{
    // What a plugin's kind of asset derives from, its data files its own kind (the other test's kinds of the same base its own)
    public abstract class SidecarAsset : SerializableAsset
    {
        public override UInt32 Section => 0;
        protected override string DataExt => ".sidecar";
        public override AbstractAssetData GetData() => throw new NotSupportedException();
    }

    [Fact]
    public void AssetsDataFilesAndOverridesAreDataFiles()
    {
        foreach (var extension in new[] { ".data", ".tlm", ".lab", ".blab", ".png", ".wav", ".txt", ".override" })
        {
            Assert.Contains(extension, AssetFileKinds.Extensions);
        }

        Assert.True(AssetFileKinds.IsDataFile(Path.Combine("assets", "PS2", "OGI", "Crash.TLM")));
        Assert.False(AssetFileKinds.IsDataFile(Path.Combine("assets", "PS2", "OGI", "Crash.json")));
        Assert.False(AssetFileKinds.IsDataFile(Path.Combine("assets", "PS2", "OGI", "Crash")));
    }

    public abstract class TakenBackAsset : SerializableAsset
    {
        public override UInt32 Section => 0;
        protected override string DataExt => ".takenback";
        public override AbstractAssetData GetData() => throw new NotSupportedException();
    }

    [Fact]
    public void APluginsKindsOfDataFilesAreFoundOnceItRegistersItsTypes()
    {
        var plugin = PluginOf(typeof(SidecarAsset));
        Assert.DoesNotContain(".sidecar", AssetFileKinds.Extensions);

        TypeKeys.Register(plugin);

        Assert.Contains(".sidecar", AssetFileKinds.Extensions);
        Assert.True(AssetFileKinds.IsDataFile("Model.sidecar"));
    }

    // Taken back (a plugin that failed or was unloaded), its kinds aren't data files any more
    [Fact]
    public void APluginsKindsGoWithItsTypes()
    {
        var plugin = PluginOf(typeof(TakenBackAsset));
        TypeKeys.Register(plugin);
        Assert.Contains(".takenback", AssetFileKinds.Extensions);

        TypeKeys.Revoke(plugin);

        Assert.DoesNotContain(".takenback", AssetFileKinds.Extensions);
        Assert.False(AssetFileKinds.IsDataFile("Model.takenback"));
    }

    // An assembly of a plugin's asset type deriving from the base given, made without parameters
    private static AssemblyBuilder PluginOf(Type baseType)
    {
        var name = new AssemblyName($"SidecarPlugin{Guid.NewGuid():N}");
        var plugin = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
        var type = plugin.DefineDynamicModule(name.Name!).DefineType($"{name.Name}.Assets.Sidecar", TypeAttributes.Public | TypeAttributes.Class, baseType);
        type.DefineDefaultConstructor(MethodAttributes.Public);
        type.CreateType();
        return plugin;
    }
}
