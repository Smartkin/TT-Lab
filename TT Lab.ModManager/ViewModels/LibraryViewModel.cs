using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.ModManager.Services;
using TT_Lab.Mods.Install;

namespace TT_Lab.ModManager.ViewModels;

// The library's rows: a mod by its ID with the version the install takes, the files that aren't mods TT Lab reads after them. Enabling a mod
// enables what it depends on, disabling one asks before it disables the mods depending on it
internal sealed class LibraryViewModel : ViewModelBase
{
    private readonly ModManagerModel _model;
    private readonly IDialogs _dialogs;
    private string _notice = string.Empty;

    public LibraryViewModel(ModManagerModel model, IDialogs dialogs)
    {
        _model = model;
        _dialogs = dialogs;
        AddMods = new Command(AddModsAsync);
        OpenFolder = new Command(() => _dialogs.OpenFolder(_model.LibraryFolder));
        Rebuild();
    }

    public ObservableCollection<ModEntryViewModel> Entries { get; } = [];

    public string Folder => _model.LibraryFolder;

    // What the last change brought along or left out, said under the list
    public string Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    public Command AddMods { get; }

    public Command OpenFolder { get; }

    public ModEntryViewModel? Find(string id) => Entries.FirstOrDefault(entry => entry.Id == id);

    // The rows made again for a library read again (mods added, removed or changed), else what they show updated
    internal void Update()
    {
        var rows = Rows();
        if (rows.Count != Entries.Count || rows.Zip(Entries).Any(pair => !pair.First.SequenceEqual(pair.Second.Versions)))
        {
            Rebuild();
            return;
        }

        foreach (var entry in Entries)
        {
            entry.Update(_model);
        }

        Raise(nameof(Folder));
    }

    // Enables the mod and what it depends on, or disables it and, once the player agrees, the mods depending on it
    internal async Task SetEnabledAsync(ModEntryViewModel entry, bool enabled)
    {
        if (enabled)
        {
            var pulled = _model.Enable(entry.Id);
            Notice = pulled.Count == 0 ? string.Empty : $"Also enabled what {entry.Name} needs: {string.Join(", ", pulled.Select(NameOf))}";
            return;
        }

        var dependents = _model.DependentsOf(entry.Id);
        if (dependents.Count > 0)
        {
            var names = string.Join(", ", dependents.Select(NameOf));
            if (!await _dialogs.ConfirmAsync("Disable the mods depending on it?", $"{names} {(dependents.Count > 1 ? "depend" : "depends")} on {entry.Name}, which they can't be " +
                                                                                     $"installed without. Disable {(dependents.Count > 1 ? "them" : "it")} too?", dependents.Count > 1 ? "Disable them too" : "Disable it too",
                    $"Keep {entry.Name} enabled"))
            {
                // The box goes back to what the model has
                entry.Update(_model);
                return;
            }

            Notice = $"Also disabled what depends on {entry.Name}: {names}";
        }
        else
        {
            Notice = string.Empty;
        }

        _model.Disable([entry.Id, ..dependents]);
    }

    private string NameOf(string id) => _model.Library.Newest(id)?.Manifest?.Name ?? id;

    // A row's mods: every version of a mod by its name, then each file that isn't a mod package TT Lab reads
    private List<IReadOnlyList<LibraryMod>> Rows()
    {
        var rows = _model.Library.Ids.OrderBy(id => _model.Library.Newest(id)!.Manifest!.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(id => id, StringComparer.Ordinal)
            .Select(id => _model.Library.VersionsOf(id)).ToList();
        rows.AddRange(_model.Library.Mods.Where(mod => !mod.IsValid).Select(mod => (IReadOnlyList<LibraryMod>)[mod]));
        return rows;
    }

    private void Rebuild()
    {
        Entries.Clear();
        foreach (var versions in Rows())
        {
            Entries.Add(versions[0].IsValid
                ? new ModEntryViewModel(versions, (entry, enabled) => SetEnabledAsync(entry, enabled), (entry, version) => _model.Pin(entry.Id, version))
                : new ModEntryViewModel(versions, (_, _) => Task.CompletedTask, (_, _) => { }));
        }

        foreach (var entry in Entries)
        {
            entry.Update(_model);
        }

        Raise(nameof(Folder));
    }

    // The packages copied into the library (a file of the name there already and other bytes gets a name of its own), read again
    private async Task AddModsAsync()
    {
        var files = await _dialogs.PickModsAsync();
        if (files.Count == 0)
        {
            return;
        }

        Directory.CreateDirectory(_model.LibraryFolder);
        var added = new List<string>();
        foreach (var file in files)
        {
            try
            {
                var target = FreeName(file);
                if (target == null)
                {
                    continue;
                }

                File.Copy(file, target);
                added.Add(Path.GetFileName(target));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"{file} couldn't be added to the library: {exception.Message}", Log.LogType.Error);
            }
        }

        Notice = added.Count == 0 ? "The library has those mods already" : $"Added {string.Join(", ", added)}";
        _model.ReadLibrary();
    }

    // The file's name in the library, numbered when another file has it; none when the library has the same file
    private string? FreeName(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var extension = Path.GetExtension(file);
        var target = Path.Combine(_model.LibraryFolder, name + extension);
        for (var number = 2; File.Exists(target); number++)
        {
            if (SameFile(file, target))
            {
                return null;
            }

            target = Path.Combine(_model.LibraryFolder, $"{name} ({number}){extension}");
        }

        return target;
    }

    private static bool SameFile(string first, string second)
    {
        if (Path.GetFullPath(first) == Path.GetFullPath(second))
        {
            return true;
        }

        if (new FileInfo(first).Length != new FileInfo(second).Length)
        {
            return false;
        }

        // Mods can be hundreds of megabytes: compared a block at a time
        using var firstStream = File.OpenRead(first);
        using var secondStream = File.OpenRead(second);
        var firstBlock = new byte[1 << 16];
        var secondBlock = new byte[1 << 16];
        int read;
        while ((read = firstStream.ReadAtLeast(firstBlock, firstBlock.Length, false)) > 0)
        {
            if (secondStream.ReadAtLeast(secondBlock.AsSpan(0, read), read, false) != read || !firstBlock.AsSpan(0, read).SequenceEqual(secondBlock.AsSpan(0, read)))
            {
                return false;
            }
        }

        return true;
    }
}
