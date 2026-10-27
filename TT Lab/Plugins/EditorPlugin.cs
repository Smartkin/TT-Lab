using System;
using Microsoft.Extensions.DependencyInjection;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Plugins;

/// <summary>
/// A plugin's editor part: the entry type its <c>plugin.json</c> names, a public class made with its constructor taking no parameters. The
/// editor part is what TT Lab's editor loads (the ModManager never does): it may use anything TT Lab ships, Avalonia and ReactiveUI included,
/// and its core part
/// </summary>
/// <remarks>
/// TT Lab finds the editor assembly's viewport object providers (<c>ViewportObjectProvider</c>) and linked field sets
/// (<c>LinkedFieldSet</c>) itself, and registers its views (ReactiveUI's <c>IViewFor</c> of a view model) and view models (the classes
/// whose names end in ViewModel, made by TT Lab's container) like its own: TT Lab's view locator shows a view model whose name ends in
/// ViewModel, or a Dock document, with its view.
/// </remarks>
/// <example>
/// Part of the sample plugin's editor part:
/// <code>
/// public sealed class NotesEditor : IEditorPlugin
/// {
///     public void Register(EditorPluginContext context)
///     {
///         ResourceTreeRows.Register&lt;Note&gt;((note, parent) => new ResourceTreeElementViewModel(note.URI, parent));
///         AssetIcons.Register&lt;Note&gt;(_ => Icon.Value);
///         AssetCreationEntries.Register(AssetCreationPlace.Normal, "Note", typeof(Note), MakeNote);
///         EditorDescRegistry.RegisterEditor(NoteData.ColorEditor, typeof(NoteColorEditorDesc));
///         context.Services.AddSingleton(_ => new NotesPanelViewModel(context));
///         DockPanels.Register&lt;NotesPanelViewModel&gt;(new DockPanelInfo("smartkin.notes/panel", "Notes", DockArea.Side));
///     }
/// }
/// </code>
/// </example>
public interface IEditorPlugin
{
    /// <summary>
    /// Registers what the editor part adds to TT Lab (editors, attribute appliers, rows, icons, commands, panels, creation entries, viewport
    /// visuals) through the registries TT Lab's own entries go through. Called once as TT Lab starts, on the UI thread, after every core
    /// part's entry point and before TT Lab's window shows
    /// </summary>
    /// <remarks>
    /// What it registers is the plugin's own. When it throws, the plugin fails: everything both its parts registered is taken back and the
    /// Plugins window shows why.
    /// </remarks>
    /// <param name="context">What the plugin is, its services, settings and project events, and opening an asset's editor</param>
    void Register(EditorPluginContext context);
}

/// <summary>
/// What an editor part gets (<see cref="IEditorPlugin.Register"/>): what it is, the services it adds, its settings, the projects TT Lab opens
/// and closes, and opening an asset's editor
/// </summary>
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

    /// <summary>
    /// The plugin as its manifest names it and where it was loaded from
    /// </summary>
    public PluginInfo Plugin { get; }

    /// <summary>
    /// The services the editor part adds to TT Lab's container, put in once <see cref="IEditorPlugin.Register"/> returned (a failed plugin's
    /// never are): a service registered here stands, and a panel registered with a factory (<c>AddSingleton(_ =&gt; new Panel(context))</c>)
    /// is made by it
    /// </summary>
    public IServiceCollection Services { get; }

    /// <summary>
    /// The plugin's settings, the same ones its core part's context has
    /// </summary>
    public PluginSettings Settings { get; }

    /// <summary>
    /// A project is ready to work on: created or opened, its tree built. Raised after the core part's handlers on the thread that opened
    /// it, not the UI thread (post to it for UI work); a handler that throws is logged once and the others still run
    /// </summary>
    public event Action<IProject>? ProjectOpened;

    /// <summary>
    /// The open project is about to close, still open while the handlers run. Raised after the core part's handlers on the thread closing
    /// it; a handler that throws is logged once and the others still run
    /// </summary>
    public event Action<IProject>? ProjectClosing;

    /// <summary>
    /// Opens the asset's editor, or brings it to the front, the way the project tree opens it: a chunk's own resource in its chunk's scene.
    /// Call it on TT Lab's UI thread
    /// </summary>
    public void OpenEditor(IAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        Locator.Current.GetService<ILabManager>()?.OpenEditor(asset);
    }

    internal void RaiseProjectOpened(IProject project) => _events.Raise(ProjectOpened, project, "its editor part's " + nameof(ProjectOpened));

    internal void RaiseProjectClosing(IProject project) => _events.Raise(ProjectClosing, project, "its editor part's " + nameof(ProjectClosing));
}
