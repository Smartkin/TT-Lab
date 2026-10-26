using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.ModManager.Services;
using TT_Lab.Mods.Install;
using TT_Lab.Util;

namespace TT_Lab.ModManager.ViewModels;

// The Settings window: the library folder, the data folder (the release caches and extracted mods, the user's ModManager folder when empty)
// with each release's cache, its size and Clear, PCSX2's executable or Flatpak and its arguments (the core's Pcsx2Path and Pcsx2Arguments,
// which Play goes by) and the memory an install's build keeps within (the core's BuildMemoryBudget). Taken with Apply, the window's OK
public sealed class SettingsViewModel : ViewModelBase
{
    private readonly IDialogs _dialogs;
    private string _libraryFolder;
    private string _dataFolder;
    private string _pcsx2Path;
    private string _pcsx2Arguments;
    private string _memoryBudget;
    private string? _problem;

    public SettingsViewModel(IDialogs dialogs)
    {
        _dialogs = dialogs;
        _libraryFolder = Preferences.GetPreference<string>(ModManagerSettings.LibraryFolder);
        _dataFolder = Preferences.GetPreference<string>(ModManagerSettings.DataFolder);
        _pcsx2Path = Preferences.GetPreference<string>(Preferences.Pcsx2Path);
        _pcsx2Arguments = Preferences.GetPreference<string>(Preferences.Pcsx2Arguments);
        _memoryBudget = Preferences.GetPreference<double>(Preferences.BuildMemoryBudget).ToString(CultureInfo.InvariantCulture);
        BrowseLibrary = new Command(async () => LibraryFolder = await _dialogs.PickFolderAsync("The library of mods", LibraryFolder) ?? LibraryFolder);
        BrowseData = new Command(async () => DataFolder = await _dialogs.PickFolderAsync("The ModManager's data folder", DataFolderShown) ?? DataFolder);
        CachesRead = ReadCachesAsync();
    }

    // The release caches of the data folder in use (one changed here takes its caches along only once it's applied)
    public IReadOnlyList<CacheRow> Caches
    {
        get => _caches;
        private set => Set(ref _caches, value);
    }

    // Done once the caches are read, their sizes take a while
    public Task CachesRead { get; }

    private IReadOnlyList<CacheRow> _caches = [];

    public string LibraryFolder
    {
        get => _libraryFolder;
        set
        {
            Set(ref _libraryFolder, value);
            Check();
        }
    }

    public string DataFolder
    {
        get => _dataFolder;
        set
        {
            Set(ref _dataFolder, value);
            Raise(nameof(DataFolderShown));
        }
    }

    // The data folder the empty one is
    public string DataFolderShown => string.IsNullOrWhiteSpace(DataFolder) ? UserFolders.ModManagerData : DataFolder;

    public string Pcsx2Path
    {
        get => _pcsx2Path;
        set => Set(ref _pcsx2Path, value);
    }

    public string Pcsx2Arguments
    {
        get => _pcsx2Arguments;
        set => Set(ref _pcsx2Arguments, value);
    }

    // Megabytes
    public string MemoryBudget
    {
        get => _memoryBudget;
        set
        {
            Set(ref _memoryBudget, value);
            Check();
        }
    }

    public string? Problem
    {
        get => _problem;
        private set
        {
            if (Set(ref _problem, value))
            {
                Raise(nameof(CanApply));
            }
        }
    }

    public bool CanApply => Problem == null;

    public Command BrowseLibrary { get; }

    public Command BrowseData { get; }

    // Puts the settings into the ModManager's file, false when they don't do
    public bool Apply()
    {
        Check();
        if (Problem != null)
        {
            return false;
        }

        Preferences.SetPreference(ModManagerSettings.LibraryFolder, LibraryFolder.Trim());
        Preferences.SetPreference(ModManagerSettings.DataFolder, DataFolder.Trim());
        Preferences.SetPreference(Preferences.Pcsx2Path, Pcsx2Path.Trim());
        Preferences.SetPreference(Preferences.Pcsx2Arguments, Pcsx2Arguments);
        Preferences.SetPreference(Preferences.BuildMemoryBudget, double.Parse(MemoryBudget, CultureInfo.InvariantCulture));
        ModManagerSettings.Save();
        return true;
    }

    private async Task ReadCachesAsync()
    {
        var cache = new RetailCache(ModManagerSettings.DataFolderPath);
        var caches = await Task.Run(cache.List);
        Caches = caches.Select(info => new CacheRow(info, async row =>
        {
            await cache.ClearAsync(row.Folder);
            Caches = Caches.Where(other => other != row).ToList();
        })).ToList();
    }

    private void Check()
    {
        if (string.IsNullOrWhiteSpace(LibraryFolder))
        {
            Problem = "The library folder can't be empty";
        }
        else if (!double.TryParse(MemoryBudget, NumberStyles.Float, CultureInfo.InvariantCulture, out var megabytes) || megabytes < 512 || !double.IsFinite(megabytes))
        {
            Problem = "The memory budget is a number of megabytes, 512 or more";
        }
        else
        {
            Problem = null;
        }
    }
}

// A release's cache of the data folder: its release, the room it takes, and Clear, which deletes it (the next install makes it again)
public sealed class CacheRow : ViewModelBase
{
    public CacheRow(CachedReleaseInfo info, Func<CacheRow, Task> clear)
    {
        Folder = info.Folder;
        Name = info.Record?.Name ?? Path.GetFileName(info.Folder);
        Size = info.Bytes >= 1L << 30 ? $"{info.Bytes / (double)(1L << 30):0.0} GB" : $"{info.Bytes / (double)(1 << 20):0.0} MB";
        Clear = new Command(() => clear(this));
    }

    public string Folder { get; }

    public string Name { get; }

    public string Size { get; }

    public Command Clear { get; }
}
