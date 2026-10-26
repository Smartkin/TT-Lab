using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Mods;
using TT_Lab.Project;

namespace TT_Lab.ViewModels.Mods;

// A mod of the project as the Mods window lists it: what it is, who made it, what it installs on and what it needs
internal sealed class ProjectModRow
{
    internal ProjectModRow(LoadedMod mod)
    {
        Mod = mod;
    }

    internal LoadedMod Mod { get; }

    public string Id => Mod.Id;

    public string Title => $"{Mod.Manifest.Name} {Mod.Manifest.Version}";

    public string Details
    {
        get
        {
            var manifest = Mod.Manifest;
            var parts = new List<string> { manifest.Id };
            if (manifest.Authors.Count > 0)
            {
                parts.Add($"by {string.Join(", ", manifest.Authors)}");
            }

            parts.Add($"for {string.Join(" and ", manifest.Releases.Select(release => release.Name))}");
            if (manifest.Dependencies.Count > 0)
            {
                parts.Add($"needs {string.Join(", ", manifest.Dependencies.Select(dependency => $"{dependency.Id} {dependency.Range}"))}");
            }

            parts.Add(manifest.Packages.Count == 1 ? "1 package" : $"{manifest.Packages.Count} packages");
            if (manifest.Engine != null)
            {
                parts.Add("engine changes");
            }

            if (manifest.Plugins.Count > 0)
            {
                parts.Add($"plugins {string.Join(", ", manifest.Plugins.Select(plugin => $"{plugin.Id} {plugin.Version}"))}");
            }

            return string.Join(" · ", parts);
        }
    }

    public string? Description => Mod.Manifest.Description;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
}

// What the project's mods do to each other's values, as the Conflicts tab lists it
internal sealed record ModConflictRow(string Kind, string Description);

// Project > Mods...: the mods the project depends on in the order their layers apply in. Add takes mod packages (.ttmod), Update another
// version of the mod picked, Remove takes it out (with the project's overrides of its assets when told), Move up and Move down change the
// order Apply order puts in place: every change closes the project and opens it again (ProjectMods), what it's refused for listed. The
// Conflicts tab is what the mods do to each other (ModConflicts)
internal sealed partial class ProjectModsViewModel : ReactiveObject
{
    private readonly ProjectManager _manager;
    private List<string> _order = [];

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _summary = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isBusy;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isOrderChanged;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _conflictsStatus = "What the mods do to each other's values isn't looked for yet";

    [Reactive]
    private ProjectModRow? _selected;

    public ProjectModsViewModel(ProjectManager manager)
    {
        _manager = manager;
        var idle = this.WhenAnyValue(model => model.IsBusy, busy => !busy);
        var selected = this.WhenAnyValue(model => model.Selected, model => model.IsBusy, (row, busy) => row != null && !busy);
        AddCommand = ReactiveCommand.CreateFromTask(AddAsync, idle);
        UpdateCommand = ReactiveCommand.CreateFromTask(UpdateAsync, selected);
        RemoveCommand = ReactiveCommand.CreateFromTask(RemoveAsync, selected);
        MoveUpCommand = ReactiveCommand.Create(() => Move(-1), selected);
        MoveDownCommand = ReactiveCommand.Create(() => Move(1), selected);
        ApplyOrderCommand = ReactiveCommand.CreateFromTask(ApplyOrderAsync, this.WhenAnyValue(model => model.IsOrderChanged, model => model.IsBusy, (changed, busy) => changed && !busy));
        FindConflictsCommand = ReactiveCommand.CreateFromTask(FindConflictsAsync, idle);
        CloseCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke());
        Reload();
    }

    // The mod packages to add and the one to update with, which the dialogue picks with its window and tests give
    internal Func<Task<IReadOnlyList<string>>> PickPackages { get; set; } = () => Task.FromResult<IReadOnlyList<string>>([]);

    internal Func<string, Task<string?>> PickPackage { get; set; } = _ => Task.FromResult<string?>(null);

    // What's asked before removing and updating, the answer's index: tests answer it
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> Ask { get; set; } = Controls.ChoiceDialogue.Ask;

    public event Action? CloseRequested;

    public ObservableCollection<ProjectModRow> Rows { get; } = [];

    // Why the last change was refused
    public ObservableCollection<string> Problems { get; } = [];

    public ObservableCollection<ModConflictRow> Conflicts { get; } = [];

    // What keeps the mods from being built together
    public ObservableCollection<string> Blocking { get; } = [];

    public string Intro => "The mods the project depends on, in the order their layers apply in: a mod's values over the game's and the mods' above it, the project's over them all. " +
                           "Every change closes the project and opens it again.";

    public ReactiveCommand<Unit, Unit> AddCommand { get; }

    public ReactiveCommand<Unit, Unit> UpdateCommand { get; }

    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    public ReactiveCommand<Unit, Unit> MoveUpCommand { get; }

    public ReactiveCommand<Unit, Unit> MoveDownCommand { get; }

    public ReactiveCommand<Unit, Unit> ApplyOrderCommand { get; }

    public ReactiveCommand<Unit, Unit> FindConflictsCommand { get; }

    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    private TT_Lab.Project.Project? Project => _manager.OpenedProject as TT_Lab.Project.Project;

    internal async Task AddAsync()
    {
        var files = await PickPackages();
        if (files.Count == 0 || Project == null)
        {
            return;
        }

        await RunAsync(async () =>
        {
            var packages = await ReadAsync(files);
            if (packages == null)
            {
                return;
            }

            var change = await ProjectMods.AddAsync(_manager, packages);
            Tell(change, packages.Count == 1 ? $"Added {packages[0].Manifest.Name} {packages[0].Manifest.Version}" : $"Added {packages.Count} mods");
        });
    }

    internal async Task UpdateAsync()
    {
        if (Selected is not { } row || Project == null || await PickPackage(row.Mod.Manifest.Name) is not { } file)
        {
            return;
        }

        await RunAsync(async () =>
        {
            if (await ReadAsync([file]) is not [var package])
            {
                return;
            }

            if (package.Manifest.Id != row.Id)
            {
                Refuse($"{Path.GetFileName(file)} is {package.Manifest.Name} ({package.Manifest.Id}), not {row.Mod.Manifest.Name} ({row.Id})");
                return;
            }

            var from = row.Mod.Manifest.Version;
            var to = package.Manifest.Version;
            var older = SemVer.TryParse(from, out var fromVersion) && SemVer.TryParse(to, out var toVersion) && toVersion.CompareTo(fromVersion) < 0;
            var question = $"Update {row.Mod.Manifest.Name} from {from} to {to}{(older ? ", an older version" : string.Empty)}? The project's overrides of its assets the new " +
                           "version doesn't have stay as orphans, which export refuses until they're reverted.";
            if (await Ask("Update a mod", question, ["Update It"]) != 0)
            {
                return;
            }

            Tell(await ProjectMods.UpdateAsync(_manager, package), $"Updated {row.Mod.Manifest.Name} from {from} to {to}");
        });
    }

    internal async Task RemoveAsync()
    {
        if (Selected is not { } row || Project is not { } project)
        {
            return;
        }

        await RunAsync(async () =>
        {
            var problems = await ProjectMods.WhyNotRemoveAsync(project, row.Id);
            if (problems.Count > 0)
            {
                Refuse(problems);
                return;
            }

            var name = row.Mod.Manifest.Name;
            var own = ProjectMods.OwnFilesOf(project, row.Id);
            var answer = own == 0
                ? await Ask("Remove a mod", $"Remove {name} from the project?", ["Remove It"])
                : await Ask("Remove a mod", $"Remove {name} from the project? The project has {own} files of its own of the mod's assets: its overrides of them and what it added " +
                                            "to its chunks. Deleted with the mod, or kept as orphans, which export refuses until they're reverted.",
                    ["Remove It and Its Overrides", "Remove It, Keep Its Overrides"]);
            if (answer == null)
            {
                return;
            }

            Tell(await ProjectMods.RemoveAsync(_manager, row.Id, own > 0 && answer == 0), $"Removed {name}");
        });
    }

    // The selected mod a place up or down the order Apply order puts in place, the mods it depends on staying above it
    internal void Move(int by)
    {
        if (Selected is not { } row || Project is not { } project)
        {
            return;
        }

        var move = ProjectMods.Move(project, _order, row.Id, _order.IndexOf(row.Id) + by);
        Problems.Clear();
        foreach (var reason in move.Reasons)
        {
            Problems.Add(reason);
        }

        _order = move.Order.ToList();
        ShowOrder();
        Selected = Rows.FirstOrDefault(other => other.Id == row.Id);
    }

    internal async Task ApplyOrderAsync()
    {
        if (!IsOrderChanged || Project == null)
        {
            return;
        }

        var order = _order.ToList();
        await RunAsync(async () => Tell(await ProjectMods.ReorderAsync(_manager, order), "The mods are in their new order"));
    }

    internal async Task FindConflictsAsync()
    {
        if (Project is not { } project)
        {
            return;
        }

        Conflicts.Clear();
        Blocking.Clear();
        if (project.LoadedMods.Count == 0)
        {
            ConflictsStatus = "The project has no mods";
            return;
        }

        IsBusy = true;
        ConflictsStatus = "Looking at what the mods do to each other...";
        try
        {
            var report = await Task.Run(() => ModConflicts.Compute(project));
            foreach (var line in report.Blocking)
            {
                Blocking.Add(line);
            }

            foreach (var conflict in report.Conflicts)
            {
                Conflicts.Add(new ModConflictRow(KindOf(conflict.Kind), conflict.Description));
            }

            // The game tells assets apart by their IDs: builds give a later layer's of an earlier layer's ID another
            foreach (var given in report.NewIds)
            {
                Conflicts.Add(new ModConflictRow(GivenNewId, given.Description));
            }

            ConflictsStatus = report.Conflicts.Count == 0 && report.NewIds.Count == 0 && report.Blocking.Count == 0
                ? "The mods don't set each other's values, nothing keeps them from being built together"
                : $"{Count(report.Conflicts.Count, "value")} the mods set differently or pass over" +
                  (report.NewIds.Count > 0 ? $", {Count(report.NewIds.Count, "asset")} given new IDs" : string.Empty) +
                  (report.Blocking.Count > 0 ? $", {Count(report.Blocking.Count, "thing")} keeping them from being built together" : string.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ConflictsStatus = $"The conflicts couldn't be worked out: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // The project's mods as they are now, the project being the one opened last
    internal void Reload()
    {
        var project = Project;
        _order = project?.Mods.Select(mod => mod.Id).ToList() ?? [];
        ShowOrder();
        Conflicts.Clear();
        Blocking.Clear();
        ConflictsStatus = "What the mods do to each other's values isn't looked for yet";
        if (string.IsNullOrEmpty(Summary))
        {
            Summary = project == null ? "No project is open" : Rows.Count == 0 ? "The project has no mods" : Count(Rows.Count, "mod");
        }
    }

    private void ShowOrder()
    {
        var mods = Project?.LoadedMods ?? [];
        Rows.Clear();
        foreach (var id in _order)
        {
            if (mods.FirstOrDefault(mod => mod.Id == id) is { } mod)
            {
                Rows.Add(new ProjectModRow(mod));
            }
        }

        IsOrderChanged = Project is { } project && !_order.SequenceEqual(project.Mods.Select(mod => mod.Id));
    }

    // The packages read (off the UI thread: every package is hashed whole), none when one doesn't read, which is said
    private async Task<List<ModPackageFile>?> ReadAsync(IReadOnlyList<string> files)
    {
        var (packages, problems) = await Task.Run(() =>
        {
            var read = new List<ModPackageFile>();
            var refused = new List<string>();
            foreach (var file in files)
            {
                try
                {
                    read.Add(ModPackageFile.Read(file));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    refused.Add(exception.Message);
                }
            }

            return (read, refused);
        });

        if (problems.Count == 0)
        {
            return packages;
        }

        Refuse(problems);
        return null;
    }

    private async Task RunAsync(Func<Task> change)
    {
        IsBusy = true;
        Problems.Clear();
        try
        {
            await change();
        }
        finally
        {
            IsBusy = false;
            Reload();
        }
    }

    private void Tell(ModsChange change, string done)
    {
        if (change.Done)
        {
            Summary = $"{done}: the project opened again with it";
            return;
        }

        if (change.IsRefused)
        {
            Refuse(change.Problems);
            return;
        }

        Summary = "Nothing changed";
    }

    private void Refuse(string problem) => Refuse([problem]);

    private void Refuse(IReadOnlyList<string> problems)
    {
        Problems.Clear();
        foreach (var problem in problems)
        {
            Problems.Add(problem);
        }

        Summary = "Nothing changed: " + (problems.Count == 1 ? "see why below" : $"see the {problems.Count} reasons below");
    }

    // The kind of the rows of assets builds give new IDs
    internal const string GivenNewId = "New ID";

    private static string KindOf(ModConflictKind kind) => kind switch
    {
        ModConflictKind.SameValue => "Set by two",
        ModConflictKind.Replaced => "Replaced data",
        _ => "Passed over",
    };

    private static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";
}
