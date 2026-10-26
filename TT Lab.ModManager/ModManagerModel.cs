using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Mods.Install;

namespace TT_Lab.ModManager;

// What the player picked: the library's mods, the ones enabled and their order, the versions pinned and the disc, and the install plan of them
// (InstallPlan), worked out again whenever any of it changes. What the player changes is kept in the settings as it's changed
internal sealed class ModManagerModel
{
    private readonly HashSet<string> _enabled;
    private List<string> _order;
    private readonly Dictionary<string, string> _pinned;

    public ModManagerModel(string libraryFolder)
    {
        LibraryFolder = libraryFolder;
        _enabled = ModManagerSettings.List(ModManagerSettings.EnabledMods).ToHashSet(StringComparer.Ordinal);
        _order = ModManagerSettings.List(ModManagerSettings.ModOrder);
        _pinned = ModManagerSettings.Map(ModManagerSettings.PinnedVersions);
        Library = ModLibrary.Read(libraryFolder);
        if (ForgetMissing())
        {
            Save();
        }

        Plan = Resolve();
    }

    public string LibraryFolder { get; private set; }

    public ModLibrary Library { get; private set; }

    public DiscIdentity? Disc { get; private set; }

    public InstallPlan Plan { get; private set; }

    public IReadOnlyCollection<string> Enabled => _enabled;

    public IReadOnlyDictionary<string, string> Pinned => _pinned;

    // Raised once whatever changed is in the plan, on the thread changing it
    public event Action? Changed;

    public bool IsEnabled(string id) => _enabled.Contains(id);

    // The library folder read again, another one when it's been changed
    public void ReadLibrary(string? folder = null)
    {
        if (folder != null && folder != LibraryFolder)
        {
            LibraryFolder = folder;
            Library = ModLibrary.Read(folder);
        }
        else
        {
            Library = ModLibrary.Read(LibraryFolder, Library);
        }

        if (ForgetMissing())
        {
            Save();
        }

        Update();
    }

    // Enables the mod and what it depends on: the IDs of the mods it brought along, which were off
    public IReadOnlyList<string> Enable(string id)
    {
        _enabled.Add(id);
        if (!_order.Contains(id))
        {
            _order.Add(id);
        }

        var pulled = Resolve().Pulled.ToList();
        foreach (var dependency in pulled)
        {
            _enabled.Add(dependency);
            if (!_order.Contains(dependency))
            {
                _order.Add(dependency);
            }
        }

        Save();
        Update();
        return pulled;
    }

    // The enabled mods that depend on the mod, which disabling it disables too
    public IReadOnlyList<string> DependentsOf(string id)
    {
        var enabled = Plan.Mods.Where(mod => _enabled.Contains(mod.Id)).Select(mod => mod.Manifest).ToList();
        return LoadOrder.DependentsOf(id, enabled);
    }

    public void Disable(IEnumerable<string> ids)
    {
        foreach (var id in ids)
        {
            _enabled.Remove(id);
        }

        Save();
        Update();
    }

    // The mod dropped at the place of the load order: the order the player has now, and why mods went elsewhere
    public OrderMove Move(string id, int index)
    {
        var move = LoadOrder.Move(Plan.Mods.Select(mod => mod.Manifest).ToList(), _order, id, index);
        // The mods of the plan in the order arranged, then the rest of the player's order (mods off keep their place for when they're on)
        _order = move.Order.Concat(_order.Where(other => !move.Order.Contains(other))).ToList();
        Save();
        Update();
        return move;
    }

    // The version of the mod to install, the newest that fits when none
    public void Pin(string id, string? version)
    {
        if (version == null)
        {
            _pinned.Remove(id);
        }
        else
        {
            _pinned[id] = version;
        }

        Save();
        Update();
    }

    public void SetDisc(DiscIdentity? disc)
    {
        Disc = disc;
        Update();
    }

    // A mod whose files left the library is off, its row went with them (the plan would refuse it with nothing to untick). A library folder
    // that isn't there (a drive not plugged in) leaves the mods on
    private bool ForgetMissing()
    {
        if (!System.IO.Directory.Exists(LibraryFolder))
        {
            return false;
        }

        var missing = _enabled.Where(id => Library.VersionsOf(id).Count == 0).Order(StringComparer.Ordinal).ToList();
        foreach (var id in missing)
        {
            _enabled.Remove(id);
        }

        if (missing.Count > 0)
        {
            Log.WriteLine($"{string.Join(", ", missing)} {(missing.Count > 1 ? "aren't" : "isn't")} in the library any more, so {(missing.Count > 1 ? "they're" : "it's")} off",
                Log.LogType.Warning);
        }

        return missing.Count > 0;
    }

    private InstallPlan Resolve()
    {
        return InstallPlan.Resolve(new InstallRequest { Library = Library, Enabled = _enabled.ToList(), Order = _order, Pinned = _pinned, Disc = Disc });
    }

    private void Update()
    {
        Plan = Resolve();
        Changed?.Invoke();
    }

    private void Save()
    {
        Preferences.SetPreference(ModManagerSettings.EnabledMods, _enabled.Order(StringComparer.Ordinal).ToList());
        Preferences.SetPreference(ModManagerSettings.ModOrder, _order.ToList());
        Preferences.SetPreference(ModManagerSettings.PinnedVersions, new Dictionary<string, string>(_pinned, StringComparer.Ordinal));
        ModManagerSettings.Save();
    }
}
