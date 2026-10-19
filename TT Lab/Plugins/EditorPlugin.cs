using Microsoft.Extensions.DependencyInjection;

namespace TT_Lab.Plugins;

// A plugin's editor part: the entry type plugin.json names, made with its constructor without parameters, registers what the editor part
// adds to TT Lab (editors, rows, icons, commands, panels, creation entries). Its viewport object providers and linked field sets are found in
// its assembly, its views and view models (the classes ending in View and ViewModel) are registered like TT Lab's own
public interface IEditorPlugin
{
    void Register(EditorPluginContext context);
}

// What an editor part gets: what it is, the services it adds (to TT Lab's container, once Register returned) and its settings
public sealed class EditorPluginContext
{
    internal EditorPluginContext(PluginInfo plugin, IServiceCollection services, PluginSettings settings)
    {
        Plugin = plugin;
        Services = services;
        Settings = settings;
    }

    public PluginInfo Plugin { get; }

    public IServiceCollection Services { get; }

    public PluginSettings Settings { get; }
}
