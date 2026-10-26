using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using TT_Lab.Tools.Engine;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project;

// The AgentLab definitions a project's scripts are checked, completed and built with (the decomp design's 6.4): the PS2 version's with what
// the project's engine sources add (engine/agentlab.json, EngineAgentLab: merged and registered under a name of their text's hash), the game's
// own without them or when they have problems (logged when a text of the file is read, each located in it, the same text never read twice in
// a row); the Xbox version's always the game's own. The file is read again by its stamp (length, write time) whenever the definitions are asked for and once a watcher sees it
// change, DefinitionsChanged telling that the PS2 version's are others now. One per project (Project.AgentLab), let go of with it
public sealed class ProjectAgentLab : IDisposable
{
    public const string GamePs2 = "ActionDefinitionsPs2.lab";
    public const string GameXbox = "ActionDefinitionsXbox.lab";
    // The build cache's key of the definitions a chunk was built with, agentlab:PS2 (BuildCache.TrackValues)
    public const string CachePrefix = "agentlab:";

    private readonly IProject _project;
    private readonly object _lock = new();
    private string _ps2 = GamePs2;
    private (long Length, DateTime Written)? _stamp;
    // The text the definitions were made of last, none for no file
    private string? _sha256;
    private EngineWatcher? _watcher;
    private ProjectManager? _manager;
    private bool _disposed;

    public ProjectAgentLab(IProject project)
    {
        _project = project;
    }

    private string ProjectPath => Path.GetFullPath(_project.ProjectPath);

    public string AdditionsPath => Path.Combine(ProjectPath, EngineFolder.FolderName, EngineFolder.AgentLabFile);

    // The PS2 version's definitions became others (the file was changed, made or deleted), raised on the thread that found it: the watcher's or
    // one asking for them
    public event Action? DefinitionsChanged;

    // The definitions' name for the compiler, completion and hover
    public string DefinitionsFor(GamePlatform platform)
    {
        if (platform == GamePlatform.Xbox)
        {
            return GameXbox;
        }

        Watch();
        return Refresh(false);
    }

    // What tells the definitions apart for the build cache: the registered name's hash, empty for the game's own
    public string DefinitionsHash(GamePlatform platform) => HashOf(DefinitionsFor(platform));

    public static string HashOf(string definitionsName)
    {
        var hash = definitionsName.IndexOf('#');
        return hash < 0 ? string.Empty : definitionsName[(hash + 1)..];
    }

    public void Dispose()
    {
        EngineWatcher? watcher;
        ProjectManager? manager;
        lock (_lock)
        {
            _disposed = true;
            watcher = _watcher;
            _watcher = null;
            manager = _manager;
            _manager = null;
        }

        watcher?.Dispose();
        if (manager != null)
        {
            manager.ProjectClosing -= Dispose;
        }
    }

    // The file read again when its stamp changed (or, told it changed, whatever its stamp: a write in the same tick of the same length): its
    // additions merged into the game's definitions and registered, the game's own when there are none or they have problems, which are told
    // once for every text of the file
    private string Refresh(bool changedOnDisk)
    {
        List<(string Text, Log.LogType Type, Log.SourceLocation? Location)> told = [];
        string name;
        bool changed;
        lock (_lock)
        {
            var path = AdditionsPath;
            var info = new FileInfo(path);
            (long, DateTime)? stamp = info.Exists ? (info.Length, info.LastWriteTimeUtc) : null;
            if (_stamp == stamp && !changedOnDisk)
            {
                return _ps2;
            }

            _stamp = stamp;
            name = stamp == null ? Forget() : Read(path, told);
            changed = name != _ps2;
            _ps2 = name;
        }

        // Outside the lock: the Log's and the event's listeners may ask for the definitions again
        foreach (var (text, type, location) in told)
        {
            if (location is { } at)
            {
                Log.WriteLine(text, type, at);
            }
            else
            {
                Log.WriteLine(text, type);
            }
        }

        if (changed)
        {
            // Problems told say it already
            if (told.Count == 0)
            {
                Log.WriteLine(name == GamePs2
                    ? "The PS2 version's scripts are checked and built with the game's commands and conditions"
                    : "The PS2 version's scripts are checked and built with the commands and conditions engine/agentlab.json adds");
            }

            DefinitionsChanged?.Invoke();
        }

        return name;
    }

    private string Forget()
    {
        _sha256 = null;
        return GamePs2;
    }

    private string Read(string path, List<(string Text, Log.LogType Type, Log.SourceLocation? Location)> told)
    {
        var additions = EngineAgentLab.Load(path);
        if (additions.Sha256.Length > 0 && additions.Sha256 == _sha256)
        {
            return _ps2;
        }

        _sha256 = additions.Sha256;
        if (additions.Problems.Count == 0 && additions.Commands.Count == 0 && additions.Conditions.Count == 0)
        {
            return GamePs2;
        }

        var merged = EngineAgentLab.Merge(PS2BehaviourGraph.GetAgentLabDefs(), additions);
        var problems = new List<EngineAgentLabProblem>(merged.Problems);
        var name = GamePs2;
        if (merged.Definitions != null)
        {
            try
            {
                name = EngineAgentLab.Register(merged.Definitions);
            }
            catch (InvalidDataException exception)
            {
                problems.Add(new EngineAgentLabProblem($"The compiler can't take the definitions: {exception.Message}", 0, 0));
            }
        }

        if (problems.Count == 0)
        {
            return name;
        }

        var shown = $"{EngineFolder.FolderName}/{EngineFolder.AgentLabFile}";
        foreach (var problem in problems)
        {
            var place = problem.Line > 0 ? $"{shown}:{problem.Line}:{problem.Column}" : shown;
            told.Add(($"{place}: error: {problem.Message}", Log.LogType.Error, new Log.SourceLocation(path, Math.Max(problem.Line, 1), problem.Column)));
        }

        told.Add(($"{shown} has {(problems.Count == 1 ? "a problem" : $"{problems.Count} problems")}, the PS2 version's scripts are checked and built " +
                  "with the game's commands and conditions alone", Log.LogType.Error, null));
        return GamePs2;
    }

    // From the first time the definitions are asked for until the project closes (its manager's ProjectClosing, else Dispose)
    private void Watch()
    {
        lock (_lock)
        {
            if (_watcher != null || _disposed || !Directory.Exists(ProjectPath))
            {
                return;
            }

            _watcher = new EngineWatcher(ProjectPath, EngineChanges.AgentLab);
            _watcher.Changed += _ => OnFileChanged();
            if (ReferenceEquals(ProjectContext.Current, _project) && ProjectContext.Manager is { } manager)
            {
                _manager = manager;
                manager.ProjectClosing += Dispose;
            }
        }
    }

    // A project closed without its manager telling (it went from the project context) stops being watched
    private void OnFileChanged()
    {
        if (_manager != null && !ReferenceEquals(ProjectContext.Current, _project))
        {
            Dispose();
            return;
        }

        Refresh(true);
    }
}
