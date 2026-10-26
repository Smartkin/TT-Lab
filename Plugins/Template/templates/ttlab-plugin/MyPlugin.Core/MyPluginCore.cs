using TT_Lab.Plugins;

namespace MyPlugin;

// The plugin's core part, what TT Lab and the ModManager load. TT Lab registers its asset types before Register runs; what else it adds
// (build steps, importers and exporters, raw item formats, link extractors) goes through their registries here, its IDs starting with the
// plugin's ID and a '/'
public sealed class MyPluginCore : ICorePlugin
{
    public void Register(CorePluginContext context)
    {
        context.Log("Loaded");
    }
}
