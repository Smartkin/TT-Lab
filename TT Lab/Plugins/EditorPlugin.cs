using System;
using Microsoft.Extensions.DependencyInjection;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Plugins;

// A plugin's editor part: the entry type plugin.json names, made with its constructor without parameters, registers what the editor part
// adds to TT Lab (editors, rows, icons, commands, panels, creation entries). Its viewport object providers and linked field sets are found in
// its assembly, its views and view models (the classes ending in View and ViewModel) are registered like TT Lab's own
public interface IEditorPlugin
{
    void Register(EditorPluginContext context);
}

// What an editor part gets: what it is, the services it adds (to TT Lab's container, once Register returned: a service registered here
// stands, a panel registered with a factory gets made by it), its settings, the projects TT Lab opens and closes, and opening an asset's
// editor. The project events come with the core part's, on the thread opening or closing the project, after the core part's handlers; a
// handler that throws is logged once and the others still run
public sealed class EditorPluginContext
{
    private readonly PluginProjectEvents _events;

    internal EditorPluginContext(PluginInfo plugin, IServiceCollection services, PluginSettings settings)
    {
        Plugin = plugin;
        Services = services;
        Settings = settings;
        _events = new PluginProjectEvents(plugin);
    }

    public PluginInfo Plugin { get; }

    public IServiceCollection Services { get; }

    public PluginSettings Settings { get; }

    // A project ready to work on, after the manager's ProjectReady
    public event Action<IProject>? ProjectOpened;

    // The open project is about to close
    public event Action<IProject>? ProjectClosing;

    // The asset's editor opened, or brought to the front, the way the project tree opens it: a chunk's own resource in its chunk's scene. On
    // TT Lab's UI thread
    public void OpenEditor(IAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        Locator.Current.GetService<ILabManager>()?.OpenEditor(asset);
    }

    internal void RaiseProjectOpened(IProject project) => _events.Raise(ProjectOpened, project, "its editor part's " + nameof(ProjectOpened));

    internal void RaiseProjectClosing(IProject project) => _events.Raise(ProjectClosing, project, "its editor part's " + nameof(ProjectClosing));
}
