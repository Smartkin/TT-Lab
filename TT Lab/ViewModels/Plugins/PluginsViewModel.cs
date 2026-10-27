using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Assets;
using TT_Lab.Plugins;
using TT_Lab.Project;

namespace TT_Lab.ViewModels.Plugins;

// A plugin of the Plugins window: what it is, where it's from, its parts, whether it's loaded or why not, what it adds, whether the open
// project needs it and why, marking it as needed by the project, and enabling, disabling and uninstalling it for the next start
internal sealed partial class PluginRow : ReactiveObject
{
    private readonly PluginsViewModel _window;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _stateText = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _neededText = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isMarkedNeeded;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canMarkNeeded;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasProject;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isDisabled;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _waitsForRestart;

    internal PluginRow(PluginsViewModel window, string id, string folder, PluginEntry? entry, PluginManifest? manifest)
    {
        _window = window;
        Id = id;
        Folder = folder;
        Entry = entry;
        Manifest = manifest ?? entry?.Manifest;
        ToggleCommand = ReactiveCommand.Create(() => _window.SetDisabled(this, !IsDisabled));
        UninstallCommand = ReactiveCommand.CreateFromTask(() => _window.UninstallAsync(this));
        MarkNeededCommand = ReactiveCommand.Create(() => _window.SetNeeded(this, !IsMarkedNeeded));
    }

    public string Id { get; }

    // The folder it stands for, which uninstalling it takes away
    internal string Folder { get; }

    // A copy in a folder not named after the ID its manifest has (unzipped by hand, an install that stopped): no start loads it
    internal bool IsCopyNamedOtherwise => Manifest != null && Path.GetFileName(Folder) != Manifest.Id;

    internal PluginEntry? Entry { get; }

    internal PluginManifest? Manifest { get; }

    public string Name => Manifest?.Name ?? Id;

    public string Details => Manifest is { } manifest ? $"{manifest.Id} {manifest.Version} · plugin API {manifest.PluginApi} · {Source} · {Parts}" : $"{Id} · {Source}";

    public string Source => Entry?.Source switch
    {
        PluginSource.Development => "development folder",
        PluginSource.Mod => Entry.CarriedBy.Count == 0 ? "carried by a mod" : $"carried by {string.Join(" and ", Entry.CarriedBy)}",
        _ => "installed",
    };

    public string Parts => Manifest switch
    {
        { Core: not null, Editor: not null } => "core and editor parts",
        { Core: not null } => "core part",
        { Editor: not null } => "editor part",
        _ => "no part",
    };

    public string? Reason => Entry?.State == PluginState.Loaded ? Entry.EditorReason : Entry?.Reason;

    public bool HasReason => !string.IsNullOrEmpty(Reason);

    // What it registered, its asset types first
    public string Adds
    {
        get
        {
            if (Entry?.Info is not { } info || Entry.State != PluginState.Loaded)
            {
                return string.Empty;
            }

            var assetTypes = Entry.CoreAssembly == null
                ? []
                : TypeKeys.KeyedTypesOf(Entry.CoreAssembly).Where(type => typeof(IAsset).IsAssignableFrom(type) && !type.IsAbstract).Select(type => $"asset type {type.Name}");
            var extensions = ExtensionLedger.Of(info).Where(extension => extension.Registry != nameof(TypeKeys)).Select(extension => $"{Readable(extension.Registry)} {extension.Display}");
            var adds = assetTypes.Concat(extensions).ToList();
            return adds.Count == 0 ? "Adds nothing TT Lab shows" : "Adds " + string.Join(", ", adds);
        }
    }

    public bool CanUninstall => Entry?.Source is null or PluginSource.Installed;

    // Enabling and disabling are what loads as TT Lab starts: a part a mod carries loads when a project needs it, once it's allowed to run
    public bool CanToggle => Entry?.Source != PluginSource.Mod;

    public string ToggleText => IsDisabled ? "Enable" : "Disable";

    public ReactiveCommand<Unit, Unit> ToggleCommand { get; }

    public ReactiveCommand<Unit, Unit> UninstallCommand { get; }

    public bool HasNeededText => !string.IsNullOrEmpty(NeededText);

    // The project's mark of a plugin it has no assets of (one whose build steps or formats it uses), which opening it then needs
    public string MarkNeededHint => Entry is { HasCore: false } && !IsMarkedNeeded
        ? "It has no core part: a project needs the core parts of its plugins, which its mods carry and its builds run"
        : "The open project records it as needed, it doesn't open without it, whether it has assets of the plugin's types or not";

    public ReactiveCommand<Unit, Unit> MarkNeededCommand { get; }

    internal void Refresh(PluginsFile settings, bool pending, bool installedSinceStart, bool uninstalled)
    {
        var project = _window.Project;
        HasProject = project != null;
        var why = project == null ? null : ProjectPlugins.WhyNeeded(project, Id);
        NeededText = why == null ? string.Empty : $"Needed by {project!.Name}: {why}";
        IsMarkedNeeded = project is TT_Lab.Project.Project own && own.Plugins.Any(plugin => plugin.Id == Id && plugin.Explicit);
        // An open project's marked plugins are loaded: it doesn't open otherwise. A project needs core parts, which its mods carry and its
        // builds run, an editor part alone is TT Lab's
        CanMarkNeeded = project is { IsComposed: false } && (Entry is { State: PluginState.Loaded, HasCore: true } || IsMarkedNeeded);
        this.RaisePropertyChanged(nameof(HasNeededText));
        this.RaisePropertyChanged(nameof(MarkNeededHint));

        var disabledAtStart = Entry?.State == PluginState.Disabled;
        IsDisabled = settings.IsDisabled(Id);
        WaitsForRestart = pending || installedSinceStart || uninstalled || (Entry != null && IsDisabled != disabledAtStart);
        StateText = uninstalled ? "Uninstalled at the next start"
            : WaitsForRestart ? "Waiting for a restart"
            : Entry?.State switch
            {
                PluginState.Loaded when Entry.EditorReason != null => "Loaded, but for its editor part",
                PluginState.Loaded => "Loaded",
                PluginState.Disabled => "Disabled",
                PluginState.Failed => "Failed",
                PluginState.Skipped => "Not loaded",
                _ => "Not loaded",
            };
        this.RaisePropertyChanged(nameof(ToggleText));
    }

    private static string Readable(string registry) => registry switch
    {
        "ShellMenus" => "menu item",
        "AssetCommands" => "asset command",
        "PropertyCommands" => "property command",
        "ViewportCommands" => "scene command",
        "DockPanels" => "panel",
        "AssetCreationEntries" => "creation entry",
        "AssetIcons" => "icon of",
        "ResourceTreeRows" => "tree row of",
        "ViewportObjectProviders" => "viewport objects of",
        "EditorKeys" => "editor",
        "EditorDescs" => "editor of",
        "EditorAttributeAppliers" => "attribute",
        "LinkedFields" => "linked fields",
        "ForeignPropertyAttributes" => "attributes of",
        "EnumMembers" => "enum member",
        "LinkExtractors" => "link extractor",
        "BuildSteps" => "build step",
        "AssetImporters" => "importer",
        "AssetExporters" => "exporter",
        "RawItemFormats" => "raw item format",
        _ => registry,
    };
}

// Tools > Plugins...: every plugin of this start's catalog (PluginCatalog.Current, the one TT Lab loaded) and what's installed since, why one
// isn't loaded and what each adds. Installing, enabling, disabling and uninstalling write the plugins folder and take effect at the next
// start, which a notice says while anything waits for it
internal sealed partial class PluginsViewModel : ReactiveObject
{
    private readonly PluginCatalog _catalog;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _summary = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _needsRestart;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _consentsText = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasConsents;

    public PluginsViewModel() : this(PluginCatalog.Current ?? Discovered())
    {
    }

    internal PluginsViewModel(PluginCatalog catalog)
    {
        _catalog = catalog;
        InstallFileCommand = ReactiveCommand.CreateFromTask(async () => await InstallAsync(await PickFile()));
        InstallFolderCommand = ReactiveCommand.CreateFromTask(async () => await InstallAsync(await PickFolder()));
        OpenFolderCommand = ReactiveCommand.Create(() =>
        {
            Directory.CreateDirectory(_catalog.Root);
            Tools.ExternalTools.ShowInFileManager(_catalog.Root);
        });
        CloseCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke());
        ForgetConsentsCommand = ReactiveCommand.CreateFromTask(ForgetConsentsAsync);
        Reload();
    }

    // What the user allowed of the plugins mods carry, in the plugins folder like the plugins: what Forget forgets
    internal PluginConsentStore Consents => new(Path.Combine(_catalog.Root, PluginConsentStore.FileName));

    // The open project, whose needs the rows say and whose marks they change
    internal IProject? Project => ProjectContext.Current;

    // The zip and the folder to install, which the dialogue picks with its window and tests give
    internal Func<Task<string?>> PickFile { get; set; } = () => Task.FromResult<string?>(null);

    internal Func<Task<string?>> PickFolder { get; set; } = () => Task.FromResult<string?>(null);

    // Whether to go on, asked before installing and uninstalling: tests answer it
    internal static Func<string, string, Task<bool>> Confirm { get; set; } = async (title, question) =>
        await Controls.ChoiceDialogue.Ask(title, question, [title]) == 0;

    public event Action? CloseRequested;

    public ObservableCollection<PluginRow> Rows { get; } = [];

    public string Folder => $"Plugins folder: {_catalog.Root}" +
                            (_catalog.DevelopmentFolders.Count > 0 ? $"\nDevelopment folders ({PluginLocations.DevelopmentVariable}): {string.Join(", ", _catalog.DevelopmentFolders)}" : string.Empty);

    public string RestartNotice => "Restart TT Lab for the changes to plugins to take effect: plugins only load as it starts";

    public ReactiveCommand<Unit, Unit> InstallFileCommand { get; }

    public ReactiveCommand<Unit, Unit> InstallFolderCommand { get; }

    public ReactiveCommand<Unit, Unit> OpenFolderCommand { get; }

    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    public ReactiveCommand<Unit, Unit> ForgetConsentsCommand { get; }

    public string ForgetConsentsHint => "The plugins mods carry that were allowed to run are asked about again, the copies of their parts that aren't loaded are deleted";

    // Shows what's to be installed and that it runs code here before anything of it is copied
    internal async Task InstallAsync(string? source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return;
        }

        PluginPackage package;
        try
        {
            package = PluginPackage.Inspect(source);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Summary = exception.Message;
            return;
        }

        var manifest = package.Manifest;
        var question = $"{manifest.Name} {manifest.Version} ({manifest.Id}), built for plugin API {manifest.PluginApi}\n" +
                       $"Core part SHA-256: {(manifest.Core == null ? "it has none" : package.CorePartSha256)}\n\n" +
                       "Plugins run code on this computer with TT Lab's rights: install only the plugins you trust.";
        if (!await Confirm("Install", question))
        {
            return;
        }

        try
        {
            _catalog.Install(package);
            Summary = $"{manifest.Name} {manifest.Version} is installed, it loads at the next start of TT Lab";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Summary = $"{manifest.Name} couldn't be installed: {exception.Message}";
        }

        Reload();
    }

    // Writes the open project's file at once: what it needs is the project's, not the next start's
    internal void SetNeeded(PluginRow row, bool needed)
    {
        if (Project is not { } project)
        {
            return;
        }

        try
        {
            ProjectPlugins.Mark(project, row.Id, needed);
            Summary = needed ? $"{project.Name} needs {row.Name}, it doesn't open without it" : $"{project.Name} doesn't mark {row.Name} as needed any more";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Summary = $"{project.Name}'s file couldn't record it: {exception.Message}";
        }

        Reload();
    }

    internal void SetDisabled(PluginRow row, bool disabled)
    {
        _catalog.SetDisabled(row.Id, disabled);
        Summary = disabled ? $"{row.Name} is disabled from the next start of TT Lab" : $"{row.Name} is enabled from the next start of TT Lab";
        Reload();
    }

    // Forgets every plugin of a mod allowed to run, the next project or mod needing one asks again; the copies of their parts no program has
    // loaded go
    internal async Task ForgetConsentsAsync()
    {
        var allowed = Consents.Allowed;
        if (allowed.Count == 0)
        {
            return;
        }

        var listed = string.Join("\n", allowed.Select(consent => $"• {consent.Id} {consent.Version}{(consent.CarriedBy.Count > 0 ? $", carried by {string.Join(" and ", consent.CarriedBy)}" : string.Empty)}"));
        if (!await Confirm("Forget", $"Forget that these plugins of mods may run? A project or mod needing one asks again.\n{listed}"))
        {
            return;
        }

        try
        {
            Consents.Forget();
            var deleted = await Task.Run(() => CarriedParts.DeleteUnloadedCopies(_catalog.Root));
            Summary = $"{allowed.Count} {(allowed.Count == 1 ? "plugin of a mod is" : "plugins of mods are")} asked about again" +
                      (deleted > 0 ? $", {deleted} {(deleted == 1 ? "copy" : "copies")} of their parts deleted" : string.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Summary = $"The consents couldn't be forgotten: {exception.Message}";
        }

        Reload();
    }

    // The row's folder: a copy named otherwise than its ID goes on its own, the plugin of the ID stays
    internal async Task UninstallAsync(PluginRow row)
    {
        var folder = Path.GetFileName(row.Folder);
        var question = row.IsCopyNamedOtherwise
            ? $"Delete the folder {folder}? It holds a copy of {row.Name} ({row.Manifest!.Id}) that doesn't load, the plugin of the ID stays."
            : $"Uninstall {row.Name} ({row.Id})? Its files are deleted, its settings stay.";
        if (!await Confirm("Uninstall", question))
        {
            return;
        }

        try
        {
            _catalog.UninstallFolder(row.Folder);
            Summary = row.IsCopyNamedOtherwise ? $"The folder {folder} is deleted" : $"{row.Name} is uninstalled";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Summary = $"{row.Name} couldn't be uninstalled: {exception.Message}";
        }

        Reload();
    }

    // The catalog's plugins, then what's in the plugins folder since this start: installed or waiting in .pending
    internal void Reload()
    {
        var settings = _catalog.Settings;
        var rows = new List<PluginRow>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in _catalog.Plugins.Where(entry => entry.Source != PluginSource.Mod || entry.State == PluginState.Loaded))
        {
            var row = new PluginRow(this, entry.Id, entry.Folder, entry, null);
            var uninstalled = entry.Source == PluginSource.Installed && (settings.IsRemoved(entry.Id) || !Directory.Exists(entry.Folder));
            row.Refresh(settings, _catalog.IsPending(entry.Id), false, uninstalled);
            rows.Add(row);
            known.Add(entry.Id);
        }

        foreach (var (id, folder, manifest) in InstalledSinceStart(known))
        {
            var row = new PluginRow(this, id, folder, null, manifest);
            row.Refresh(settings, _catalog.IsPending(id), true, false);
            rows.Add(row);
        }

        Rows.Clear();
        foreach (var row in rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase))
        {
            Rows.Add(row);
        }

        NeedsRestart = Rows.Any(row => row.WaitsForRestart);
        var consents = Consents.Allowed.Count;
        HasConsents = consents > 0;
        ConsentsText = consents == 0
            ? "No plugin a mod carries is allowed to run yet: a project or mod needing one asks first"
            : $"{consents} {(consents == 1 ? "plugin a mod carries is" : "plugins mods carry are")} allowed to run";
        if (string.IsNullOrEmpty(Summary))
        {
            Summary = Rows.Count == 0 ? "No plugin is installed" : $"{Rows.Count(row => row.Entry?.State == PluginState.Loaded)} of {Rows.Count} plugins loaded";
        }
    }

    // The plugins folder's folders the catalog didn't find, and what waits in .pending of a plugin the catalog has no row of (a row says its
    // plugin's waits), each by its folder's name
    private IEnumerable<(string Id, string Folder, PluginManifest? Manifest)> InstalledSinceStart(ISet<string> known)
    {
        var found = _catalog.Plugins.Select(entry => entry.Folder).ToHashSet(StringComparer.Ordinal);
        foreach (var plugin in FoldersIn(_catalog.Root).Where(plugin => !found.Contains(plugin)))
        {
            known.Add(Path.GetFileName(plugin));
            yield return (Path.GetFileName(plugin), plugin, ManifestOf(plugin));
        }

        foreach (var plugin in FoldersIn(Path.Combine(_catalog.Root, PluginCatalog.PendingFolder)).Where(plugin => known.Add(Path.GetFileName(plugin))))
        {
            yield return (Path.GetFileName(plugin), plugin, ManifestOf(plugin));
        }
    }

    private static IEnumerable<string> FoldersIn(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateDirectories(folder).Where(path => !Path.GetFileName(path).StartsWith('.')).ToList() : [];

    // None when it doesn't read, listed by its folder's name
    private static PluginManifest? ManifestOf(string plugin)
    {
        try
        {
            return PluginManifest.Read(plugin);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            return null;
        }
    }

    private static PluginCatalog Discovered()
    {
        var catalog = PluginCatalog.ForUser();
        catalog.Discover();
        return catalog;
    }
}
