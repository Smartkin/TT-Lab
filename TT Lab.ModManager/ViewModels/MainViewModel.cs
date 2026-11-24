using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using TT_Lab.ModManager.Services;
using TT_Lab.Mods.Install;

namespace TT_Lab.ModManager.ViewModels;

// The main window: the disc bar with the install (Build Image, Cancel, Play), the library, the load order and the Details, Conflicts and Log
// tabs, all of the one model (ModManagerModel) and its install plan, whose state is said under the disc bar. The library folder is watched,
// mods put there or taken out show up on their own
internal sealed class MainViewModel : ViewModelBase, IDisposable
{
    private readonly IDialogs _dialogs;
    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _reread;
    private ModEntryViewModel? _selected;
    private DetailsViewModel? _details;
    private bool _disposed;

    public MainViewModel(IDialogs dialogs, IInstaller? installer = null, IGameLauncher? launcher = null)
    {
        _dialogs = dialogs;
        Model = new ModManagerModel(Preferences.GetPreference<string>(ModManagerSettings.LibraryFolder));
        Disc = new DiscViewModel(Model, dialogs);
        Library = new LibraryViewModel(Model, dialogs);
        LoadOrder = new LoadOrderViewModel(Model);
        Log = new LogViewModel();
        Install = new InstallViewModel(Model, Disc, installer ?? new CoreInstaller(), launcher ?? new Pcsx2Launcher(), dialogs);
        Conflicts = new ConflictsViewModel();
        Install.Installed += (result, plan) => Conflicts.Show(result.Conflicts, plan);
        Install.Refused += (refusal, plan) =>
        {
            if (refusal.Conflicts is { } conflicts)
            {
                Conflicts.Show(conflicts, plan);
            }
        };
        OpenSettings = new Command(OpenSettingsAsync);
        Disc.PropertyChanged += OnDiscChanged;
        Model.Changed += OnModelChanged;
        Conflicts.Update(Model.Plan);
        Watch();
        Disc.Start();
    }

    public ModManagerModel Model { get; }

    public DiscViewModel Disc { get; }

    public LibraryViewModel Library { get; }

    public LoadOrderViewModel LoadOrder { get; }

    public LogViewModel Log { get; }

    public InstallViewModel Install { get; }

    public ConflictsViewModel Conflicts { get; }

    public Command OpenSettings { get; }

    public string Title => $"TT Lab ModManager {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)}";

    public ModEntryViewModel? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                ShowDetails();
            }
        }
    }

    public DetailsViewModel? Details
    {
        get => _details;
        private set
        {
            var old = _details;
            if (Set(ref _details, value))
            {
                old?.Dispose();
            }
        }
    }

    // Whether the mods can be installed, else why not
    public string PlanStatus
    {
        get
        {
            var plan = Model.Plan;
            if (plan.WhyNotReady is { } why)
            {
                return why;
            }

            return $"Ready to make {Disc.Target.Target.Name} with {plan.Mods.Count} {(plan.Mods.Count == 1 ? "mod" : "mods")}";
        }
    }

    public bool IsReady => Model.Plan.CanInstall;

    // Every problem and warning of the plan, a line each
    public IReadOnlyList<string> PlanMessages => Model.Plan.Problems.Select(problem => problem.Message)
        .Concat(Model.Plan.Warnings.Select(warning => $"Warning: {(warning.Message == InstallPlan.NoMods ? Disc.Target.NoMods : null) ?? warning.Message}")).ToList();

    public void Dispose()
    {
        _disposed = true;
        Disc.PropertyChanged -= OnDiscChanged;
        Model.Changed -= OnModelChanged;
        Install.Detach();
        _watcher?.Dispose();
        _reread?.Stop();
        Log.Dispose();
        Details = null;
    }

    // The library read again, mods added or taken out
    public void Refresh() => Model.ReadLibrary();

    private void OnDiscChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiscViewModel.Target))
        {
            Raise(nameof(PlanStatus));
            Raise(nameof(PlanMessages));
        }
    }

    private void OnModelChanged()
    {
        Library.Update();
        LoadOrder.Update();
        if (Selected != null)
        {
            // The rows of a library read again are new
            _selected = Library.Find(Selected.Id);
            Raise(nameof(Selected));
            ShowDetails();
        }

        Conflicts.Update(Model.Plan);
        Raise(nameof(PlanStatus));
        Raise(nameof(IsReady));
        Raise(nameof(PlanMessages));
    }

    // The details of the selected row's version, what the plan says of it brought up to date while it's the same file
    private void ShowDetails()
    {
        if (Selected == null)
        {
            Details = null;
        }
        else if (Details != null && Details.Mod == Selected.Shown)
        {
            Details.Update(Model);
        }
        else
        {
            Details = new DetailsViewModel(Selected.Shown, Model);
        }
    }

    private async Task OpenSettingsAsync()
    {
        var settings = new SettingsViewModel(_dialogs);
        if (!await _dialogs.EditSettingsAsync(settings))
        {
            return;
        }

        var folder = Preferences.GetPreference<string>(ModManagerSettings.LibraryFolder);
        if (folder != Model.LibraryFolder)
        {
            Model.ReadLibrary(folder);
            Watch();
        }
    }

    // Mods put into the library folder or taken out by anyone, read once the writes stop for half a second
    private void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        var folder = Model.LibraryFolder;
        try
        {
            Directory.CreateDirectory(folder);
            _watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            _watcher.Changed += (_, _) => ReadSoon();
            _watcher.Created += (_, _) => ReadSoon();
            _watcher.Deleted += (_, _) => ReadSoon();
            _watcher.Renamed += (_, _) => ReadSoon();
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            TT_Lab.Log.WriteLine($"The library folder {folder} can't be watched, mods put there show once the ModManager reads it again: {exception.Message}", TT_Lab.Log.LogType.Warning);
        }
    }

    private void ReadSoon()
    {
        Dispatcher.UIThread.Post(() =>
        {
            // A change the watcher told just before the window closed
            if (_disposed)
            {
                return;
            }

            _reread ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) =>
            {
                _reread?.Stop();
                if (!_disposed)
                {
                    Refresh();
                }
            });
            _reread.Stop();
            _reread.Start();
        });
    }
}
