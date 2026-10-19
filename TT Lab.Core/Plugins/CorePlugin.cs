using System;
using System.Collections.Concurrent;
using System.IO;
using TT_Lab.Project;

namespace TT_Lab.Plugins;

// A plugin's core part: the entry type plugin.json names, made with its constructor without parameters, registers what the core part
// adds (asset types are registered with TypeKeys before it's called)
public interface ICorePlugin
{
    void Register(CorePluginContext context);
}

// What a core part gets: what it is, its settings and its data folder (<plugins>/.data/<id>/), the projects TT Lab opens and closes, and the
// log. The project events come on the thread opening or closing the project, a handler that throws is logged once and the others still run
public sealed class CorePluginContext
{
    private readonly Lazy<PluginSettings> _settings;
    private readonly ConcurrentDictionary<string, byte> _failed = new(StringComparer.Ordinal);
    private readonly string _dataFolder;

    internal CorePluginContext(PluginInfo plugin, string dataFolder)
    {
        Plugin = plugin;
        _dataFolder = dataFolder;
        _settings = new Lazy<PluginSettings>(() => new PluginSettings(Path.Combine(dataFolder, PluginSettings.FileName)));
    }

    public PluginInfo Plugin { get; }

    public PluginSettings Settings => _settings.Value;

    // Made when it's asked for
    public string DataFolder
    {
        get
        {
            Directory.CreateDirectory(_dataFolder);
            return _dataFolder;
        }
    }

    // A project ready to work on, after the manager's ProjectReady
    public event Action<IProject>? ProjectOpened;

    // The open project is about to close
    public event Action<IProject>? ProjectClosing;

    public void Log(string text, TT_Lab.Log.LogType type = TT_Lab.Log.LogType.Info)
    {
        TT_Lab.Log.WriteLine($"[{Plugin.Name}] {text}", type);
    }

    internal void RaiseProjectOpened(IProject project) => Raise(ProjectOpened, project, nameof(ProjectOpened));

    internal void RaiseProjectClosing(IProject project) => Raise(ProjectClosing, project, nameof(ProjectClosing));

    private void Raise(Action<IProject>? handlers, IProject project, string what)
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
                    TT_Lab.Log.WriteLine($"{Plugin}: {what} failed: {exception.Message}", TT_Lab.Log.LogType.Error);
                }
            }
        }
    }
}
