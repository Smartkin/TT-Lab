using System;
using System.Collections.Concurrent;
using System.IO;
using TT_Lab.Project;

namespace TT_Lab.Plugins;

/// <summary>
/// A plugin's core part: the entry type its <c>plugin.json</c> names (the SDK writes it of <c>TtLabPluginEntry</c>), a public class made with
/// its constructor taking no parameters. The core part is what TT Lab and the ModManager both load, so it uses TT Lab.Core and TwinTech
/// alone, never TT Lab's editor or a UI library
/// </summary>
/// <example>
/// The sample plugin's core part:
/// <code>
/// public sealed class NotesCore : ICorePlugin
/// {
///     public void Register(CorePluginContext context)
///     {
///         BuildSteps.Register(new NotesBuildStep());
///         RawItemFormats.Register(new NotesTextFormat());
///         AssetImporters.Register(new NoteTextImporter());
///         AssetExporters.Register(new NoteTextExporter());
///         context.ProjectOpened += project => context.Log($"{project.Name} has {project.AssetManager.GetAllAssetsOf&lt;Note&gt;().Count} notes");
///     }
/// }
/// </code>
/// </example>
public interface ICorePlugin
{
    /// <summary>
    /// Registers what the core part adds, through the registries TT Lab's own entries go through (<see cref="Project.Build.BuildSteps"/>,
    /// <see cref="Assets.Importing.AssetImporters"/>, <see cref="Assets.Importing.AssetExporters"/>, <see cref="Assets.Raw.RawItemFormats"/>,
    /// <see cref="Project.Links.LinkExtractors"/>). Called once as TT Lab starts (or, for a part a mod carries, as a project needing it
    /// opens), after TT Lab registered the part's asset and data types (<see cref="Assets.TypeKeys"/>)
    /// </summary>
    /// <remarks>
    /// What it registers is the plugin's own. When it throws, the plugin fails: everything it registered is taken back and the Plugins
    /// window shows why. Keep it quick, every plugin's entry runs before TT Lab's window shows; work that takes long belongs in what the
    /// registrations call later.
    /// </remarks>
    /// <param name="context">What the plugin is, its settings, data folder and project events</param>
    void Register(CorePluginContext context);
}

/// <summary>
/// What a core part gets (<see cref="ICorePlugin.Register"/>): what it is, its settings and its data folder, the projects TT Lab opens and
/// closes, and the log
/// </summary>
public sealed class CorePluginContext
{
    private readonly Lazy<PluginSettings> _settings;
    private readonly PluginProjectEvents _events;
    private readonly string _dataFolder;

    internal CorePluginContext(PluginInfo plugin, string dataFolder)
    {
        Plugin = plugin;
        _events = new PluginProjectEvents(plugin);
        _dataFolder = dataFolder;
        _settings = new Lazy<PluginSettings>(() => new PluginSettings(Path.Combine(dataFolder, PluginSettings.FileName)));
    }

    /// <summary>
    /// The plugin as its manifest names it and where it was loaded from
    /// </summary>
    public PluginInfo Plugin { get; }

    /// <summary>
    /// The plugin's settings, kept for it in the user's plugins folder and saved whenever one changes
    /// </summary>
    public PluginSettings Settings => _settings.Value;

    /// <summary>
    /// A folder of the plugin's own for what it keeps (caches, files of its own): <c>&lt;plugins&gt;/.data/&lt;id&gt;/</c> in the user's plugins
    /// folder, made when it's asked for. It stays when the plugin is updated or uninstalled
    /// </summary>
    public string DataFolder
    {
        get
        {
            Directory.CreateDirectory(_dataFolder);
            return _dataFolder;
        }
    }

    /// <summary>
    /// A project is ready to work on: created or opened, its tree built. Raised on the thread that opened it, not the UI thread; a handler
    /// that throws is logged once and the others still run
    /// </summary>
    public event Action<IProject>? ProjectOpened;

    /// <summary>
    /// The open project is about to close, still open while the handlers run. Raised on the thread closing it; a handler that throws is
    /// logged once and the others still run
    /// </summary>
    public event Action<IProject>? ProjectClosing;

    /// <summary>
    /// Writes a line to TT Lab's log with the plugin's name in front of it (<c>[Notes] ...</c>), from any thread
    /// </summary>
    /// <param name="text">The line</param>
    /// <param name="type">What it is, <see cref="TT_Lab.Log.LogType.Info"/> by default</param>
    public void Log(string text, TT_Lab.Log.LogType type = TT_Lab.Log.LogType.Info)
    {
        TT_Lab.Log.WriteLine($"[{Plugin.Name}] {text}", type);
    }

    internal void RaiseProjectOpened(IProject project) => _events.Raise(ProjectOpened, project, nameof(ProjectOpened));

    internal void RaiseProjectClosing(IProject project) => _events.Raise(ProjectClosing, project, nameof(ProjectClosing));
}

// A plugin's project events raised to its handlers, the core part's and the editor part's: one that throws is logged once per event and the
// others still run
internal sealed class PluginProjectEvents(PluginInfo plugin)
{
    private readonly ConcurrentDictionary<string, byte> _failed = new(StringComparer.Ordinal);

    public void Raise(Action<IProject>? handlers, IProject project, string what)
    {
        foreach (var handler in handlers?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action<IProject>)handler).Invoke(project);
            }
            catch (Exception exception)
            {
                if (_failed.TryAdd(what, 0))
                {
                    TT_Lab.Log.WriteLine($"{plugin}: {what} failed: {exception.Message}", TT_Lab.Log.LogType.Error);
                }
            }
        }
    }
}
