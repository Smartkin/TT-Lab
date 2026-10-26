using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Util;

namespace TT_Lab.Plugins;

// The plugins a TT Lab (or the ModManager) has: the ones installed in the user's plugins folder (<root>/<id>/) and the development folders
// TT_LAB_PLUGIN_DEV names (a plugin's folder, or a folder of them), which win over an installed copy of the same ID. Discover first applies
// what waits for a start (plugins.json's uninstalls, .pending/'s installs and updates), then reads every plugin's manifest and checks it
// without running any of its code (PluginChecks); LoadCores loads the core parts of the ones that passed, in the order of their IDs, which is
// also the order their registrations go by (the first plugin to register a key keeps it). Enabling, disabling, installing and uninstalling
// take effect at the next start
internal sealed class PluginCatalog
{
    public const string PendingFolder = ".pending";
    public const string CarriedFolder = ".carried";
    public const string DataFolder = ".data";

    private readonly IReadOnlyList<string> _developmentFolders;
    private readonly PluginApiRange _api;
    private readonly bool _checksEditors;
    private readonly object _carriedLock = new();
    private List<PluginEntry> _plugins = [];

    internal PluginCatalog(string root, IReadOnlyList<string> developmentFolders, PluginApiRange api, bool checksEditors)
    {
        Root = Path.GetFullPath(root);
        _developmentFolders = developmentFolders.Select(Path.GetFullPath).ToList();
        _api = api;
        _checksEditors = checksEditors;
    }

    // The user's plugins (UserFolders.Plugins) and development folders. A program without TT Lab's editor (the ModManager) doesn't check
    // editor parts, it never loads them
    public static PluginCatalog ForUser(bool checksEditors = true)
    {
        return new PluginCatalog(UserFolders.Plugins, PluginLocations.DevelopmentFolders(), PluginApiRange.Current, checksEditors);
    }

    // The catalog the process loaded its plugins from (TT Lab's at start-up), none before
    public static PluginCatalog? Current { get; internal set; }

    public string Root { get; }

    public IReadOnlyList<string> DevelopmentFolders => _developmentFolders;

    public IReadOnlyList<PluginEntry> Plugins => _plugins;

    // The plugin API whose plugins it loads
    internal PluginApiRange Api => _api;

    // What's disabled and uninstalled now, which may differ from what this start went by
    internal PluginsFile Settings => PluginsFile.Read(Root);

    public PluginEntry? Find(string id) => _plugins.FirstOrDefault(entry => entry.Id == id && entry.Source != PluginSource.Mod && entry.State != PluginState.Skipped)
                                           ?? _plugins.FirstOrDefault(entry => entry.Id == id);

    // Whether the folder has a plugin waiting for the next start of TT Lab
    public bool IsPending(string id) => Directory.Exists(Path.Combine(Root, PendingFolder, id));

    public void Discover()
    {
        ApplyWhatWaitsForAStart();
        var settings = PluginsFile.Read(Root);
        var found = new List<PluginEntry>();
        foreach (var folder in _developmentFolders)
        {
            found.AddRange(PluginsIn(folder, PluginSource.Development));
        }

        if (Directory.Exists(Root))
        {
            found.AddRange(Directory.EnumerateDirectories(Root).Where(folder => !Path.GetFileName(folder).StartsWith('.'))
                .Order(StringComparer.Ordinal).Select(folder => new PluginEntry(folder, PluginSource.Installed)));
        }

        var kept = new Dictionary<string, PluginEntry>(StringComparer.Ordinal);
        foreach (var entry in found)
        {
            Check(entry, settings, kept);
        }

        // The parts of mods loaded since the start stay listed: they're loaded
        lock (_carriedLock)
        {
            _plugins = [..found, .._plugins.Where(entry => entry is { Source: PluginSource.Mod, State: PluginState.Loaded })];
        }
    }

    // A mod's core part loaded from its copy (CarriedParts), listed in place of an earlier entry of the ID that's a mod's
    internal void AddCarried(PluginEntry entry)
    {
        lock (_carriedLock)
        {
            _plugins = [.._plugins.Where(other => other.Source != PluginSource.Mod || other.Id != entry.Id), entry];
        }
    }

    // Loads the core parts of what passed the checks, in the order of the IDs
    public void LoadCores()
    {
        foreach (var entry in _plugins.Where(entry => entry.State == PluginState.Ready && entry.HasCore).OrderBy(entry => entry.Id, StringComparer.Ordinal))
        {
            if (!PluginLoader.Claim(entry, out var other))
            {
                entry.Skip($"another copy of it is loaded, from {other!.Folder}");
                continue;
            }

            PluginLoader.LoadCore(entry, Path.Combine(Root, DataFolder));
        }
    }

    // The core parts' project events follow the manager's projects
    public void FollowProjects(ProjectManager manager)
    {
        manager.ProjectReady += project =>
        {
            foreach (var context in LoadedContexts())
            {
                context.RaiseProjectOpened(project);
            }
        };
        manager.ProjectClosing += () =>
        {
            if (manager.OpenedProject is not { } project)
            {
                return;
            }

            foreach (var context in LoadedContexts())
            {
                context.RaiseProjectClosing(project);
            }
        };
    }

    // Takes effect at the next start
    public void SetDisabled(string id, bool disabled)
    {
        PluginsFile.Update(Root, file => file with
        {
            Disabled = disabled ? file.Disabled.Append(id).ToList() : file.Disabled.Where(disabledId => disabledId != id).ToList()
        });
    }

    // The installed copy goes at the next start, at once when no copy of it is loaded
    public void Uninstall(string id)
    {
        if (!ModId.IsValid(id))
        {
            throw new ArgumentException($"{id} isn't a plugin's ID", nameof(id));
        }

        var folder = Path.Combine(Root, id);
        PluginPackage.DeleteTree(Path.Combine(Root, PendingFolder, id));
        if (PluginLoader.Find(id) == null && TryDelete(folder))
        {
            return;
        }

        PluginsFile.Update(Root, file => file with { Remove = file.Remove.Append(id).ToList() });
    }

    // Uninstalls what a folder of the plugins folder or of its .pending holds: the plugin it's named after (Uninstall), else the folder itself
    // at once (a plugin unzipped by hand, an install that stopped), which no start loads: uninstalling the ID its manifest has would take the
    // plugin of that ID away
    public void UninstallFolder(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var name = Path.GetFileName(path);
        var relative = Path.GetRelativePath(Root, path);
        if (name.Length == 0 || name.StartsWith('.') || relative != name && relative != Path.Combine(PendingFolder, name))
        {
            throw new ArgumentException($"{folder} isn't a plugin's folder of {Root}", nameof(folder));
        }

        if (ModId.IsValid(name))
        {
            Uninstall(name);
            return;
        }

        PluginPackage.DeleteTree(path);
    }

    // Installs a zip or a folder Inspect read, waiting for the next start when a copy of it is loaded. Gives where it went
    public string Install(PluginPackage package) => package.InstallInto(Root);

    private IEnumerable<CorePluginContext> LoadedContexts() =>
        _plugins.Where(entry => entry.State == PluginState.Loaded).Select(entry => entry.CoreContext).OfType<CorePluginContext>();

    private static IEnumerable<PluginEntry> PluginsIn(string folder, PluginSource source)
    {
        if (File.Exists(Path.Combine(folder, PluginManifest.FileName)))
        {
            return [new PluginEntry(folder, source)];
        }

        return Directory.Exists(folder)
            ? Directory.EnumerateDirectories(folder).Where(child => File.Exists(Path.Combine(child, PluginManifest.FileName))).Order(StringComparer.Ordinal)
                .Select(child => new PluginEntry(child, source))
            : [];
    }

    private void Check(PluginEntry entry, PluginsFile settings, Dictionary<string, PluginEntry> kept)
    {
        try
        {
            entry.Manifest = PluginManifest.Read(entry.Folder);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            entry.Skip($"its manifest is invalid: {exception.Message}");
            return;
        }

        var manifest = entry.Manifest;
        if (manifest.WhyInvalid() is { } invalid)
        {
            entry.Manifest = null;
            entry.Skip($"its manifest is invalid: {invalid}");
            return;
        }

        entry.Info = new PluginInfo(manifest.Id, manifest.Name, manifest.Version, manifest.PluginApi, entry.Folder, entry.Source);
        if (entry.Source == PluginSource.Installed && Path.GetFileName(entry.Folder) != manifest.Id)
        {
            entry.Skip($"its folder {Path.GetFileName(entry.Folder)} isn't named after its ID {manifest.Id}");
            return;
        }

        // A development copy is found first and wins while it passes its checks
        if (kept.TryGetValue(manifest.Id, out var first))
        {
            entry.Skip($"another copy of it is loaded, from {first.Folder}");
            return;
        }

        if (PluginLoader.Find(manifest.Id) is { } loaded && loaded.Folder != entry.Folder)
        {
            entry.Skip($"another copy of it is loaded, from {loaded.Folder}");
            return;
        }

        if (settings.IsRemoved(manifest.Id) && entry.Source == PluginSource.Installed)
        {
            entry.Skip("it's uninstalled at the next start of TT Lab");
            return;
        }

        if (settings.IsDisabled(manifest.Id))
        {
            entry.State = PluginState.Disabled;
            entry.Reason = "it's disabled";
            return;
        }

        if (PluginLocations.WhyNot(entry.Folder, [Root, .._developmentFolders]) is { } location)
        {
            entry.Skip(location);
            return;
        }

        if (manifest.Core != null && (_api.WhyNotCore(manifest.PluginApi) ?? PluginChecks.WhyNotPart(entry.Folder, manifest.Core, true)) is { } core)
        {
            entry.Skip(core);
            return;
        }

        if (manifest.Editor != null)
        {
            var editor = _api.WhyNotEditor(manifest.PluginApi, manifest.Core != null) ??
                         (_checksEditors ? PluginChecks.WhyNotPart(entry.Folder, manifest.Editor, false) : null);
            if (editor != null && manifest.Core == null)
            {
                entry.Skip(editor);
                return;
            }

            entry.EditorReason = editor;
        }

        kept[manifest.Id] = entry;
        entry.State = PluginState.Ready;
    }

    // Uninstalls first, then what's pending takes the place of what's installed, both only of plugins this process hasn't loaded
    private void ApplyWhatWaitsForAStart()
    {
        if (!Directory.Exists(Root))
        {
            return;
        }

        var settings = PluginsFile.Read(Root);
        var removed = settings.Remove.Where(id => PluginLoader.Find(id) == null && ModId.IsValid(id) && TryDelete(Path.Combine(Root, id))).ToList();
        if (removed.Count > 0)
        {
            PluginsFile.Update(Root, file => file with { Remove = file.Remove.Except(removed, StringComparer.Ordinal).ToList() });
        }

        var pending = Path.Combine(Root, PendingFolder);
        if (!Directory.Exists(pending))
        {
            return;
        }

        foreach (var update in Directory.EnumerateDirectories(pending).Where(folder => !folder.EndsWith(".installing", StringComparison.Ordinal)).ToList())
        {
            var id = Path.GetFileName(update);
            if (PluginLoader.Find(id) != null || !ModId.IsValid(id))
            {
                continue;
            }

            var installed = Path.Combine(Root, id);
            try
            {
                PluginPackage.DeleteTree(installed);
                Directory.Move(update, installed);
                Log.WriteLine($"Installed the update of {id} that waited for this start");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"The update of {id} waiting in {update} couldn't take its place: {exception.Message}", Log.LogType.Warning);
            }
        }
    }

    private static bool TryDelete(string folder)
    {
        try
        {
            PluginPackage.DeleteTree(folder);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{folder} couldn't be deleted yet: {exception.Message}", Log.LogType.Warning);
            return false;
        }
    }
}
