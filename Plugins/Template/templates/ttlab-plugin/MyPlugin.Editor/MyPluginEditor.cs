using System.Threading.Tasks;
using TT_Lab;
using TT_Lab.Commands;
using TT_Lab.Plugins;
#if (HasCore)
using TT_Lab.Assets.Factory;
using TT_Lab.ViewModels.ResourceTree;
#endif

namespace MyPlugin;

// The plugin's editor part, what TT Lab's editor loads: rows, icons, creation entries, editors, commands, panels and viewport objects go
// through the registries TT Lab's own entries use. TT Lab registers its view models and views like its own
public sealed class MyPluginEditor : IEditorPlugin
{
    public void Register(EditorPluginContext context)
    {
#if (HasCore)
        // Its asset's row in the project tree, and Create Asset making one in a package's folders
        ResourceTreeRows.Register<MyPluginAsset>((asset, parent) => new ResourceTreeElementViewModel(asset.URI, parent));
        AssetCreationEntries.Register(AssetCreationPlace.Normal, "TTLAB_PLUGIN_NAME Asset", typeof(MyPluginAsset), creation =>
        {
            creation.Asset.SetData(new MyPluginAssetData(creation.Asset));
            return AssetCreationStatus.Success;
        });
#endif
        // Tools > Hello from TTLAB_PLUGIN_NAME
        ShellMenus.Add(new MenuCommand($"{context.Plugin.Id}/hello", ShellMenus.Tools, "Hello from TTLAB_PLUGIN_NAME")
        {
            Run = _ =>
            {
                Log.WriteLine($"Hello from {context.Plugin.Name} {context.Plugin.Version}");
                return Task.CompletedTask;
            },
        });
        // The projects TT Lab opens and closes (on the thread opening or closing them: a panel posts to the UI thread), and opening an asset's
        // editor (context.OpenEditor) where a command's context isn't there
        context.ProjectOpened += project => Log.WriteLine($"{context.Plugin.Name} sees {project.Name} open");
    }
}
