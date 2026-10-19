using Microsoft.Extensions.DependencyInjection;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Plugins;

// The tests that load plugins run alone, after the others (what a plugin registers is global to the process: menus, rows, editors), the
// test plugin's core and editor parts loaded once for them and what they loaded taken back once they're done
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PluginCollection : ICollectionFixture<LoadedEditorPlugin>
{
    public const string Name = "Plugins";
}

// The test plugin of both parts, its editor part loaded the way TT Lab loads one into a container of its own
public sealed class LoadedEditorPlugin : LoadedTestPlugin
{
    public const string EditorProject = "TestPlugin.Editor";

    public LoadedEditorPlugin() : base(EditorProject)
    {
        if (!PluginHost.LoadEditor(Core, Services, Catalog.Root))
        {
            throw new InvalidOperationException($"The test plugin's editor part didn't load: {Core.Reason}");
        }
    }

    public ServiceCollection Services { get; } = new();

    public Type EditorType(string name) => Core.EditorAssembly!.GetType($"TestPlugin.Editor.{name}")!;

    public Type CoreType(string name) => Core.CoreAssembly!.GetType($"TestPlugin.Core.{name}")!;
}
