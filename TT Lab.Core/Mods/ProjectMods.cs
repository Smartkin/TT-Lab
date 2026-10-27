using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Mods.Install;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Install;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods;

/// <summary>
/// A mod package (.ttmod) read to be added to a project, to update one of its mods or to stand in for one a shared project lacks: its file,
/// its manifest (checked the way opening the package checks it) and the SHA-256 the project's file lists it by
/// </summary>
internal sealed record ModPackageFile(string Path, ModManifest Manifest, string Sha256)
{
    /// <summary>
    /// The package's manifest and SHA-256, a <see cref="ModPackageException"/> (an IOException) saying what's wrong with the file
    /// </summary>
    public static ModPackageFile Read(string path)
    {
        using var package = ModPackage.Open(path);
        return new ModPackageFile(System.IO.Path.GetFullPath(path), package.Manifest, FileListing.Sha256OfFile(path));
    }
}

/// <summary>
/// How a change of the project's mods went: done (the project open again with it), refused with every reason before anything changed, or
/// given up on (an editor's unsaved changes kept, a cancel), its problems empty then
/// </summary>
internal sealed record ModsChange(bool Done, IReadOnlyList<string> Problems)
{
    public static ModsChange Succeeded { get; } = new(true, []);

    public static ModsChange GivenUp { get; } = new(false, []);

    public static ModsChange Refused(IReadOnlyList<string> problems) => new(false, problems);

    public bool IsRefused => !Done && Problems.Count > 0;
}

/// <summary>
/// The project's mods as the Mods window changes them (the mods design's 3.5): adding mod packages in the order of their dependencies,
/// updating one to another version, removing one and putting them in another order. Every change is checked first, its packages extracted
/// next to their places (mods/.adding-&lt;id&gt;) and their files checked before the project closes: what the project would refuse to open
/// with is refused with every reason while nothing changed. Then the project closes (the editors asked about their unsaved changes), the
/// folders go into place, the project's file lists the mods (its <c>Mods</c>, in the order their layers apply in) and its own package depends
/// on their packages, and it opens again; a project that doesn't open with the change gets what it was back and opens again
/// </summary>
internal static class ProjectMods
{
    // Where a mod's package is extracted before it goes into its place, and where a removed or replaced mod's folder and the project's
    // overrides of its assets wait until the project opened with the change: no mod's ID starts with a dot or has two dots
    internal const string AddingPrefix = ".adding-";
    private const string RemovedSuffix = ".removed";
    private const string RemovedOverridesSuffix = ".removed-overrides";

    private sealed record PlannedMod(ProjectMod Entry, ModManifest Manifest, ModPackageFile? Source);

    /// <summary>
    /// Why the mods can't be added, every reason, none when they can: a package given twice, a mod the project has (another version of
    /// it is an update), one this TT Lab doesn't read, the ID the project's own mod is exported as, one of another release than the
    /// project's, one whose dependencies the project and the packages given don't have in versions it takes, one whose packages the project
    /// or another mod has, an engine mod while the project has engine sources of its own or with another mod's engine changes not its base
    /// </summary>
    public static IReadOnlyList<string> WhyNotAdd(Project.Project project, IReadOnlyList<ModPackageFile> mods)
    {
        var problems = new List<string>();
        if (mods.Count == 0)
        {
            return ["No mod package is given"];
        }

        foreach (var twice in mods.GroupBy(mod => mod.Manifest.Id, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            problems.Add($"{twice.First().Manifest.Name} ({twice.Key}) is given twice: {string.Join(" and ", twice.Select(mod => Path.GetFileName(mod.Path)))}");
        }

        foreach (var mod in mods)
        {
            if (project.Mods.FirstOrDefault(listed => listed.Id == mod.Manifest.Id) is { } listed)
            {
                problems.Add(listed.Version == mod.Manifest.Version
                    ? $"{mod.Manifest.Name} {listed.Version} is in the project already"
                    : $"{mod.Manifest.Name} is in the project already, of version {listed.Version}: Update takes {mod.Manifest.Version} in its place");
            }
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        var current = Current(project);
        var after = Arrange([..current, ..mods.Select(PlannedOf)], [..project.Mods.Select(mod => mod.Id), ..mods.Select(mod => mod.Manifest.Id)], problems);
        if (after == null)
        {
            return problems;
        }

        return Check(project, after, current, mods.Select(mod => mod.Manifest.Id).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>
    /// Why the project's mod can't take the package's version in place of its own, none when it can: what adding checks, and the versions
    /// the other mods take of it
    /// </summary>
    public static IReadOnlyList<string> WhyNotUpdate(Project.Project project, ModPackageFile update)
    {
        var id = update.Manifest.Id;
        if (project.Mods.FirstOrDefault(mod => mod.Id == id) is not { } listed)
        {
            return [$"{update.Manifest.Name} ({id}) isn't one of the project's mods: Add takes it"];
        }

        if (string.Equals(listed.Sha256, update.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return [$"{Path.GetFileName(update.Path)} is the package of {update.Manifest.Name} {listed.Version} the project has already"];
        }

        var problems = new List<string>();
        var current = Current(project);
        var after = Arrange(current.Select(mod => mod.Entry.Id == id ? PlannedOf(update) : mod).ToList(), project.Mods.Select(mod => mod.Id).ToList(), problems);
        return after == null ? problems : Check(project, after, current, new HashSet<string>(StringComparer.Ordinal) { id });
    }

    /// <summary>
    /// Why the project's mod can't be removed, none when it can: another mod depends on it, a package of the user's depends on it, or the
    /// user's assets link to its assets (the link index's holders, which Find usages lists). The project's own overrides of its assets and
    /// what it added to its chunks go with it or stay as orphans, they don't keep it
    /// </summary>
    public static async Task<IReadOnlyList<string>> WhyNotRemoveAsync(Project.Project project, string id, CancellationToken cancel = default)
    {
        if (project.LoadedMods.FirstOrDefault(mod => mod.Id == id) is not { } removed)
        {
            return [$"{id} isn't one of the project's mods"];
        }

        var problems = new List<string>();
        var manifests = project.LoadedMods.Select(mod => mod.Manifest).ToList();
        var names = manifests.ToDictionary(mod => mod.Id, mod => mod.Name, StringComparer.Ordinal);
        var dependents = LoadOrder.DependentsOf(id, manifests);
        if (dependents.Count > 0)
        {
            problems.Add($"{Join(dependents.Select(dependent => names[dependent]))} {(dependents.Count > 1 ? "depend" : "depends")} on {removed.Manifest.Name}: " +
                         $"remove {(dependents.Count > 1 ? "them" : "it")} first");
        }

        var packages = removed.Manifest.Packages.ToHashSet(StringComparer.Ordinal);
        foreach (var package in UserPackages(project).Where(package => package.Dependencies.Any(dependency => packages.Contains(dependency.GetPackageName()))))
        {
            problems.Add($"The package {package.Name} depends on {removed.Manifest.Name}: take its dependency on {Join(package.Dependencies.Select(dependency => dependency.GetPackageName()).Where(packages.Contains))} away first");
        }

        var holders = await LinkingHoldersAsync(project, removed.Manifest, cancel);
        if (holders.Count > 0)
        {
            const int named = 8;
            var listed = string.Join(", ", holders.Take(named).Select(holder => $"{holder.Alias} ({holder.Package.GetPackageName()})"));
            problems.Add($"Assets of the project link to {removed.Manifest.Name}'s: {listed}{(holders.Count > named ? $" and {holders.Count - named} more" : string.Empty)}. " +
                         "Point their links elsewhere first (Find usages on the mod's assets lists them)");
        }

        return problems;
    }

    /// <summary>
    /// The project's override files and additions of the mod's assets: what removing it offers to delete with it
    /// </summary>
    public static int OwnFilesOf(Project.Project project, string id)
    {
        if (project.LoadedMods.FirstOrDefault(mod => mod.Id == id) is not { } mod)
        {
            return 0;
        }

        return mod.Manifest.Packages.Select(package => OwnFolderOf(project.ProjectPath, project.Name, package)).Where(Directory.Exists)
            .Sum(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Count(file => file.EndsWith(Assets.Overrides.OverrideFile.Extension, StringComparison.OrdinalIgnoreCase) ||
                               file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The project's mods with one moved to the place (an index of the order): a mod above one it depends on goes below it, one below a mod
    /// depending on it takes it below itself, each said (<see cref="LoadOrder.Move"/>)
    /// </summary>
    public static OrderMove Move(Project.Project project, IReadOnlyList<string> order, string id, int index)
    {
        return LoadOrder.Move(project.LoadedMods.Select(mod => mod.Manifest).ToList(), order, id, index);
    }

    /// <summary>
    /// Why the project's mods can't go in the order, none when they can: every mod once, each after the mods it depends on
    /// </summary>
    public static IReadOnlyList<string> WhyNotReorder(Project.Project project, IReadOnlyList<string> order)
    {
        var listed = project.Mods.Select(mod => mod.Id).ToList();
        if (order.Count != listed.Count || !order.ToHashSet(StringComparer.Ordinal).SetEquals(listed))
        {
            return ["The order has to have every mod of the project once"];
        }

        var manifests = project.LoadedMods.ToDictionary(mod => mod.Id, mod => mod.Manifest, StringComparer.Ordinal);
        return ModLayers.Problems(order.Select(id => manifests[id]).ToList(), OwnPackages(project.ProjectPath));
    }

    /// <summary>
    /// Adds the mods (<see cref="WhyNotAdd"/>), the project closed and opened again with them
    /// </summary>
    public static async Task<ModsChange> AddAsync(ProjectManager manager, IReadOnlyList<ModPackageFile> mods, CancellationToken cancel = default)
    {
        if (manager.OpenedProject is not Project.Project project)
        {
            return ModsChange.Refused(["No project is open"]);
        }

        if (WhyNotAdd(project, mods) is { Count: > 0 } problems)
        {
            return ModsChange.Refused(problems);
        }

        var current = Current(project);
        var after = Arrange([..current, ..mods.Select(PlannedOf)], [..project.Mods.Select(mod => mod.Id), ..mods.Select(mod => mod.Manifest.Id)], [])!;
        var title = mods.Count == 1 ? $"Adding {mods[0].Manifest.Name} {mods[0].Manifest.Version}" : $"Adding {mods.Count} mods";
        return await ApplyAsync(manager, project, title, current, after, [], [], cancel);
    }

    /// <summary>
    /// Takes the package's version of the project's mod in place of its own (<see cref="WhyNotUpdate"/>), the project closed and opened
    /// again. Its overrides of assets the new version doesn't have stay as orphans, which export refuses until they're reverted
    /// </summary>
    public static async Task<ModsChange> UpdateAsync(ProjectManager manager, ModPackageFile update, CancellationToken cancel = default)
    {
        if (manager.OpenedProject is not Project.Project project)
        {
            return ModsChange.Refused(["No project is open"]);
        }

        if (WhyNotUpdate(project, update) is { Count: > 0 } problems)
        {
            return ModsChange.Refused(problems);
        }

        var id = update.Manifest.Id;
        var current = Current(project);
        var after = Arrange(current.Select(mod => mod.Entry.Id == id ? PlannedOf(update) : mod).ToList(), project.Mods.Select(mod => mod.Id).ToList(), [])!;
        var from = project.Mods.First(mod => mod.Id == id).Version;
        return await ApplyAsync(manager, project, $"Updating {update.Manifest.Name} from {from} to {update.Manifest.Version}", current, after, [id], [], cancel);
    }

    /// <summary>
    /// Removes the project's mod (<see cref="WhyNotRemoveAsync"/>), its folder and its packages from the project's own package's
    /// dependencies, and when told the project's overrides of its assets and what it added to its chunks; the project closed and opened again
    /// </summary>
    public static async Task<ModsChange> RemoveAsync(ProjectManager manager, string id, bool deleteOwnFiles, CancellationToken cancel = default)
    {
        if (manager.OpenedProject is not Project.Project project)
        {
            return ModsChange.Refused(["No project is open"]);
        }

        if (await WhyNotRemoveAsync(project, id, cancel) is { Count: > 0 } problems)
        {
            return ModsChange.Refused(problems);
        }

        var removed = project.LoadedMods.First(mod => mod.Id == id);
        var current = Current(project);
        var after = current.Where(mod => mod.Entry.Id != id).ToList();
        var ownFiles = deleteOwnFiles ? removed.Manifest.Packages : [];
        return await ApplyAsync(manager, project, $"Removing {removed.Manifest.Name}", current, after, [id], ownFiles, cancel);
    }

    /// <summary>
    /// Puts the project's mods in the order (<see cref="WhyNotReorder"/>), the project closed and opened again
    /// </summary>
    public static async Task<ModsChange> ReorderAsync(ProjectManager manager, IReadOnlyList<string> order, CancellationToken cancel = default)
    {
        if (manager.OpenedProject is not Project.Project project)
        {
            return ModsChange.Refused(["No project is open"]);
        }

        if (WhyNotReorder(project, order) is { Count: > 0 } problems)
        {
            return ModsChange.Refused(problems);
        }

        var current = Current(project);
        var after = order.Select(id => current.First(mod => mod.Entry.Id == id)).ToList();
        return await ApplyAsync(manager, project, "Putting the mods in their new order", current, after, [], [], cancel);
    }

    /// <summary>
    /// Extracts the packages given for the mods a shared project's mods folder lacks (<see cref="Hosting.IProjectHost.AskForModsAsync"/>) and lists
    /// them in its file, the project not open yet: a package of another mod is left out, one of another version than the file lists is an
    /// update (the host confirmed it). Everything given is checked the way the Mods window checks an update before anything is extracted or
    /// written: a package that doesn't read, a mod still missing, what the project would refuse to open with (a mod this TT Lab doesn't read,
    /// versions the other mods don't take, a circle, plugins neither TT Lab nor the mods have a part of that loads, and of an update another
    /// release than the project's, the ID the project's own mod is exported as, engine changes the project's engine sources aren't built on or
    /// breaking the chain: the version listed was in the project with them), files TT Lab doesn't read and chunks at a path the project or
    /// another mod has. The plugins the project needs (its file's and the mods') that TT Lab hasn't loaded and the mods carry a part meeting are
    /// asked about before anything is extracted and loaded before the mods' files are checked, which can be of their types; one nothing meets
    /// refuses the project the way opening it would. A <see cref="ProjectException"/> naming every problem then, and the project asks again
    /// when it's opened next
    /// </summary>
    internal static async Task ProvideMissingAsync(ProjectManager manager, Project.Project stored, IReadOnlyList<string> files, IReadOnlyCollection<ProjectMod> missing)
    {
        var problems = new List<string>();
        var given = new Dictionary<string, ModPackageFile>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            ModPackageFile package;
            try
            {
                package = ModPackageFile.Read(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add(exception.Message);
                continue;
            }

            var id = package.Manifest.Id;
            if (missing.All(mod => mod.Id != id))
            {
                Log.WriteLine($"{file} is the mod {id}, which isn't one of the mods {stored.Name} doesn't have, it's left out", Log.LogType.Warning);
                continue;
            }

            if (!given.TryAdd(id, package))
            {
                problems.Add($"{package.Manifest.Name} ({id}) is given twice: {Path.GetFileName(given[id].Path)} and {Path.GetFileName(file)}");
            }
        }

        var folder = stored.ProjectPath;
        var listed = new List<PlannedMod>();
        foreach (var mod in stored.Mods)
        {
            if (given.TryGetValue(mod.Id, out var package))
            {
                listed.Add(PlannedOf(package));
            }
            else if (ProjectModFolders.Has(folder, mod.Id))
            {
                listed.Add(new PlannedMod(mod, Project.Project.ReadModManifest(ProjectModFolders.FolderOf(folder, mod.Id), mod), null));
            }
            else
            {
                problems.Add($"{stored.Name} depends on {mod.Id} {mod.Version}, whose package wasn't given");
            }
        }

        RefuseGiven(stored, problems);
        var updated = listed.Where(mod => mod.Source != null && stored.Mods.First(entry => entry.Id == mod.Entry.Id).Version != mod.Manifest.Version)
            .Select(mod => mod.Entry.Id).ToHashSet(StringComparer.Ordinal);
        // An update can depend on other mods than the version it replaces, the order goes by them like the Mods window's
        var after = Arrange(listed, stored.Mods.Select(mod => mod.Id).ToList(), problems);
        RefuseGiven(stored, problems);
        // A version of the mod the project listed went with its releases, its engine sources (built on the last of its engine mods, not on the
        // ones under it) and its own mod's ID, an update is checked like the Mods window checks it (a project made before its releases were
        // recorded gets them once it opens). What the project had is the versions listed, an update's of no manifest here
        problems.AddRange(Check(stored, after!, listed.Where(mod => !updated.Contains(mod.Entry.Id)).ToList(), given.Keys.ToHashSet(StringComparer.Ordinal), updated,
            stored.Releases.Count > 0 ? updated : new HashSet<string>(StringComparer.Ordinal), updated));
        RefuseGiven(stored, problems);

        // The project's own needs weighed with the mods' (what its file records of its assets' plugins and of the ones it marks): a part a mod
        // carries of an older version than the project needs isn't asked about or run, and what nothing meets refuses the project the way its
        // opening does once the mods are there, before anything is extracted
        var carriers = after!.Select(mod => CarrierOf(folder, mod)).ToList();
        if (ProjectPlugins.WhyNotOpenable(stored, carriers, manager.Catalog) is { } unmet)
        {
            throw new ProjectException(unmet);
        }

        var carried = ProjectPlugins.CarriedFor(ProjectPlugins.NeedsOf(stored, carriers), carriers);
        if (await manager.AskPluginConsentsAsync(stored.Name, carried, ProjectManager.AskedAgainWhenOpened) is { } declined)
        {
            throw new ProjectException($"The mods given for {stored.Name} can't be used: {declined}");
        }

        var staged = new List<(PlannedMod Mod, string Folder)>();
        try
        {
            foreach (var mod in after!.Where(mod => mod.Source != null))
            {
                staged.Add((mod, Stage(folder, mod.Source!, CancellationToken.None)));
            }

            if (manager.LoadCarriedPlugins(stored.Name, carried) is { } failed)
            {
                problems.Add(failed);
            }
            else
            {
                problems.AddRange(CheckStaged(after!, staged, StoredPlacesOf(stored, after!, staged)));
            }

            RefuseGiven(stored, problems);
            Commit(folder, stored.Name, stored.Mods.Select(mod => mod.Id).ToList(), after!, staged, [], [], new FileJournal());
            DeleteAside(folder, staged.Select(mod => mod.Mod.Entry.Id));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ToolInstallException)
        {
            throw new ProjectException($"The mods given for {stored.Name} couldn't be extracted into its mods folder: {exception.Message}", exception);
        }
        finally
        {
            DeleteStaged(staged);
        }

        foreach (var mod in after!.Where(mod => mod.Source != null))
        {
            var listedVersion = stored.Mods.First(entry => entry.Id == mod.Entry.Id).Version;
            Log.WriteLine(listedVersion == mod.Manifest.Version
                ? $"Extracted {mod.Manifest.Name} {mod.Manifest.Version} into the mods folder of {stored.Name}"
                : $"Extracted {mod.Manifest.Name} {mod.Manifest.Version} into the mods folder of {stored.Name} in place of {listedVersion}, which it had");
        }
    }

    // What's given for a shared project's missing mods can't be used, every reason said
    private static void RefuseGiven(Project.Project stored, IReadOnlyList<string> problems)
    {
        if (problems.Count > 0)
        {
            throw new ProjectException($"The mods given for {stored.Name} can't be used: {string.Join("; ", problems)}");
        }
    }

    // A mod of a change as the plugins it carries are looked for in: its folder in the project's mods folder, a package given the folder it's
    // extracted into, whose parts are checked once they're there
    private static CarryingMod CarrierOf(string projectFolder, PlannedMod mod) => mod.Source == null
        ? new CarryingMod(mod.Manifest.Name, ProjectModFolders.FolderOf(projectFolder, mod.Entry.Id), mod.Manifest)
        : new CarryingMod(mod.Manifest.Name, StagingFolderOf(projectFolder, mod.Entry.Id), mod.Manifest, IsExtracted: false);

    // The plugins the mods after a change carry that TT Lab hasn't loaded, of the parts they carry: what's asked about, then loaded
    private static IReadOnlyList<CarriedNeed> CarriedBy(string projectFolder, IReadOnlyList<PlannedMod> after)
    {
        var carriers = after.Select(mod => CarrierOf(projectFolder, mod)).ToList();
        return ProjectPlugins.CarriedFor(ProjectPlugins.NeedsOf(carriers), carriers);
    }

    // The project's mods as they are, their folders kept
    private static List<PlannedMod> Current(Project.Project project)
    {
        return project.Mods.Zip(project.LoadedMods).Select(pair => new PlannedMod(pair.First, pair.Second.Manifest, null)).ToList();
    }

    private static PlannedMod PlannedOf(ModPackageFile package) => new(new ProjectMod(package.Manifest.Id, package.Manifest.Version, package.Sha256), package.Manifest, package);

    // The mods in the order their layers apply in: what each depends on before it, otherwise in the order given. None for mods depending on
    // each other in a circle, which is said
    private static List<PlannedMod>? Arrange(IReadOnlyList<PlannedMod> mods, IReadOnlyList<string> order, List<string> problems)
    {
        var arranged = LoadOrder.Arrange(mods.Select(mod => mod.Manifest).ToList(), order, out var cycle);
        if (cycle != null)
        {
            problems.Add($"{Join(cycle)} depend on each other in a circle, they have no order");
            return null;
        }

        return arranged.Select(manifest => mods.First(mod => mod.Manifest.Id == manifest.Id)).ToList();
    }

    // What the project would refuse to open with, the mods changed checked like a new package is: what TT Lab reads of them and the plugins
    // they need, and of the ones updated (the changed ones when none are said) the project's own mod's ID, its engine sources and the releases
    // (of the ones asked when they're said). Before are the project's mods but the ones whose version before has no manifest here (a shared
    // project's missing mods given in another version): a refusal of the engine chain naming one of those is the change's
    private static List<string> Check(Project.Project project, IReadOnlyList<PlannedMod> after, IReadOnlyList<PlannedMod> before, IReadOnlySet<string> changed,
        IReadOnlySet<string>? updated = null, IReadOnlySet<string>? releasesChecked = null, IReadOnlySet<string>? unknownBefore = null)
    {
        var problems = new List<string>();
        updated ??= changed;
        var ownId = OwnModId(project.ProjectPath);
        var carriers = after.Select(mod => CarrierOf(project.ProjectPath, mod)).ToList();
        // Mods carrying a plugin's versions of two majors are told once, not as each mod's need; ones that were there before the change are told
        // elsewhere, like the engine chain
        var conflicts = ProjectPlugins.MajorConflicts(after.Select(mod => mod.Manifest));
        var conflictedBefore = ProjectPlugins.MajorConflicts(before.Select(mod => mod.Manifest));
        problems.AddRange(conflicts.Where(conflict => !conflictedBefore.ContainsKey(conflict.Key)).Select(conflict => conflict.Value));
        foreach (var mod in after.Where(mod => changed.Contains(mod.Entry.Id)))
        {
            var manifest = mod.Manifest;
            if (manifest.WhyNotCompatible() is { } incompatible)
            {
                problems.Add(incompatible);
            }

            if (updated.Contains(mod.Entry.Id) && manifest.Id == ownId)
            {
                problems.Add($"{manifest.Name} is {manifest.Id}, the ID the project's own mod is exported as");
            }

            if ((releasesChecked ?? updated).Contains(mod.Entry.Id))
            {
                problems.AddRange(ReleaseProblems(manifest, project.Releases));
            }

            if (updated.Contains(mod.Entry.Id) && EngineProblem(project, manifest) is { } engine)
            {
                problems.Add(engine);
            }

            // The project wouldn't open needing a plugin neither TT Lab nor the mods have a part of that loads (once it's allowed to run)
            var plugins = ProjectPlugins.Problems(ProjectPlugins.NeedsOf(manifest).Where(need => !conflicts.ContainsKey(need.Id)).ToList(), ProjectPlugins.CurrentCatalog, carriers);
            if (plugins.Count > 0)
            {
                problems.Add($"{manifest.Name} needs plugins TT Lab can't load: {string.Join("; ", plugins)} (Tools > Plugins installs plugins, which load as TT Lab starts)");
            }
        }

        var manifests = after.Select(mod => mod.Manifest).ToList();
        problems.AddRange(ModLayers.Problems(manifests, OwnPackages(project.ProjectPath)));
        // An install uses one chain of engine mods (EngineChain): a change can't break it, mods that were refused before are told elsewhere. A
        // refusal about a mod whose version before is unknown is the change's: the mods built on it are on no chain without it
        var engines = EngineChain.Choose(manifests);
        if (engines.IsRefused && (engines.Mods.Any(id => unknownBefore?.Contains(id) == true) || !EngineChain.Choose(before.Select(mod => mod.Manifest).ToList()).IsRefused))
        {
            problems.Add(engines.Refusal!);
        }

        return problems;
    }

    // For every version the project has, the mod's release of it is the project's; the project has at least one of the mod's versions
    private static IEnumerable<string> ReleaseProblems(ModManifest mod, IReadOnlyList<ReleaseRecord> projectReleases)
    {
        var shared = mod.Releases.Where(release => projectReleases.Any(own => own.Platform == release.Platform)).ToList();
        if (shared.Count == 0)
        {
            yield return projectReleases.Count == 0
                ? $"{mod.Name} installs on {Compatibility.Needs(mod)}, and the project has no release recorded: its game files are of no release TT Lab knows"
                : $"{mod.Name} installs on {Compatibility.Needs(mod)}, the project is made from {string.Join(" and ", projectReleases.Select(release => release.Name))}";
            yield break;
        }

        foreach (var release in shared)
        {
            var own = projectReleases.First(record => record.Platform == release.Platform);
            if (release.Matches(own))
            {
                continue;
            }

            yield return release.IsSameRelease(own)
                ? $"{mod.Name} was made from other game files of {release.Name} than the project's (a modified disc or a bad dump)"
                : $"{mod.Name} needs {release.Name}, the project's {release.Platform} version is made from {own.Name}";
        }
    }

    // A project has one engine folder: an engine mod is added before engine sources, which then build on its engine (engine.json's BasedOn)
    private static string? EngineProblem(Project.Project project, ModManifest mod)
    {
        if (mod.Engine == null || EngineFolder.OfProject(project) is not { } engine)
        {
            return null;
        }

        return engine.TryReadInfo(out _)?.BasedOn?.Id == mod.Id
            ? null
            : $"{mod.Name} has engine changes, and the project has engine sources of its own: remove the project's engine folder, or add the mod before " +
              "adding engine sources, which then build on its engine";
    }

    // The ID the project's own mod is exported as: its mod/mod.json's, which Export Mod writes, none before the first export
    private static string? OwnModId(string projectFolder)
    {
        var file = Path.Combine(projectFolder, "mod", "mod.json");
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            return JObject.Parse(File.ReadAllText(file))["Id"] is { Type: JTokenType.String } id ? (string?)id : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The packages of the project's assets folder: the game's, its own and the user's, which no mod's package may be named like
    private static IReadOnlyList<string> OwnPackages(string projectFolder)
    {
        var assets = Path.Combine(projectFolder, "assets");
        return Directory.Exists(assets) ? Directory.GetDirectories(assets).Select(Path.GetFileName).OfType<string>().ToList() : [];
    }

    // The packages of the user's: neither the game's nor the project's own nor a mod's
    private static IEnumerable<Package> UserPackages(Project.Project project)
    {
        return project.AssetManager.GetAllAssetsOf<Package>().Where(package => !RetailPackages.IsRetail(package.URI) && package.URI != project.BasePackage?.URI &&
                                                                                 project.ModOf(package.URI) == null);
    }

    // The user's assets keeping links to the mod's assets: of the project's own package or a package of the user's, but what the project
    // added to the mod's chunks (which goes with it). The game's assets and the mods' link to it through the mods' layers and the project's
    // overrides, which leave a link to what's gone out once it's gone. The link index's holders once it's built, the assets' references
    // without it
    private static async Task<IReadOnlyList<IAsset>> LinkingHoldersAsync(Project.Project project, ModManifest mod, CancellationToken cancel)
    {
        var packages = mod.Packages.ToHashSet(StringComparer.Ordinal);
        var users = UserPackages(project).Select(package => package.URI).Append(project.BasePackage.URI).ToHashSet();
        var assets = project.AssetManager;
        bool Keeps(IAsset asset) => asset is not (Package or Folder) && !asset.IsInternal && users.Contains(asset.Package) &&
                                    (asset.Extends == null || !packages.Contains(asset.Extends.GetPackageName()));

        var holders = new List<IAsset>();
        if (LinkIndex.Current is { } index)
        {
            await index.Ready.WaitAsync(cancel);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var package in mod.Packages)
            {
                foreach (var link in await index.LinksInto(new LabURI($"{AssetLinks.UriPrefix}{package}"), cancel))
                {
                    if (!seen.Add(link.Holder) || !link.Holder.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) || !assets.DoesAssetExist(new LabURI(link.Holder)))
                    {
                        continue;
                    }

                    var holder = assets.GetAsset(new LabURI(link.Holder));
                    if (Keeps(holder))
                    {
                        holders.Add(holder);
                    }
                }
            }

            return holders;
        }

        return assets.GetAssets().Where(asset => Keeps(asset) && asset.References.Any(reference => packages.Contains(reference.GetPackageName()))).ToList();
    }

    // Extracts the mod's package next to its place in the mods folder, in place of what an earlier try left there
    private static string StagingFolderOf(string projectFolder, string id) => Path.Combine(projectFolder, Project.Project.ModsFolder, AddingPrefix + id);

    private static string Stage(string projectFolder, ModPackageFile package, CancellationToken cancel)
    {
        var staging = StagingFolderOf(projectFolder, package.Manifest.Id);
        if (Directory.Exists(staging))
        {
            ToolFolders.DeleteTree(staging);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(staging)!);
        using var opened = ModPackage.Open(package.Path);
        // The file read when it was checked is the file extracted
        if (!string.Equals(opened.Manifest.Version, package.Manifest.Version, StringComparison.Ordinal) || opened.Manifest.Id != package.Manifest.Id)
        {
            throw new IOException($"{package.Path} changed since it was read");
        }

        opened.ExtractTo(staging, cancel);
        return staging;
    }

    // Where the chunks the project and its mods have are, by version and path, with what each is (its layer's name and its own), and the
    // version of the game a package is of: what the mods given are checked against
    private sealed record ChunkPlaces(Dictionary<(GamePlatform Version, string Path), string> Paths, Func<string, GamePlatform> VersionOf);

    // What the extracted mods' files have that TT Lab doesn't read (ModFiles), and chunks of theirs at the path of one the project or another
    // mod has in the version (the build writes one of them)
    private static List<string> CheckStaged(IReadOnlyList<PlannedMod> after, IReadOnlyList<(PlannedMod Mod, string Folder)> staged, ChunkPlaces places)
    {
        var problems = new List<string>();
        var manifests = after.Select(mod => mod.Manifest).ToList();
        foreach (var (mod, folder) in staged)
        {
            problems.AddRange(ModFiles.Validate(folder, mod.Manifest, ModLayers.DependencyPackages(mod.Manifest, manifests), mod.Manifest.Id)
                .Select(problem => $"{mod.Manifest.Name}: {problem}"));
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        var paths = new Dictionary<(GamePlatform Version, string Path), string>(places.Paths);
        foreach (var (mod, folder) in staged)
        {
            foreach (var (package, path, name) in ModFiles.ChunksIn(folder, mod.Manifest))
            {
                var key = (places.VersionOf(package), Normalized(path));
                if (!paths.TryAdd(key, $"{mod.Manifest.Name}'s {name}"))
                {
                    problems.Add($"{mod.Manifest.Name}'s chunk {name} is at {path} of the {key.Item1} version, like {paths[key]}: the build writes one of them");
                }
            }
        }

        return problems;
    }

    // The open project's chunks but the ones of the mods replaced or removed, its packages' versions, a package extracted next to its place
    // the version its first dependency is
    private static ChunkPlaces PlacesOf(Project.Project project, IReadOnlyCollection<string> replaced, IReadOnlyList<(PlannedMod Mod, string Folder)> staged)
    {
        var paths = new Dictionary<(GamePlatform Version, string Path), string>();
        foreach (var chunk in project.AssetManager.GetAllAssetsOf<LevelChunk>().Where(chunk => !string.IsNullOrEmpty(chunk.AdditionalPath)))
        {
            if (project.ModOf(chunk.HomePackage()) is { } mod && replaced.Contains(mod.Id))
            {
                continue;
            }

            paths.TryAdd((project.VersionOf(chunk), Normalized(chunk.AdditionalPath!)), $"{ModIds.Of(project, chunk).Layer}'s {chunk.Alias}");
        }

        var roots = staged.SelectMany(mod => mod.Mod.Manifest.Packages.Select(package => (Package: package, mod.Folder))).ToDictionary(pair => pair.Package, pair => pair.Folder,
            StringComparer.Ordinal);
        return new ChunkPlaces(paths, package => VersionOfPackage(package, roots, other => project.GetPlatform(new LabURI($"{AssetLinks.UriPrefix}{other}"))));
    }

    // The chunks of a project not open yet, read off its packages' files and the files of the mods it keeps: the game's and its own packages'
    // in its assets folder (the game's when they're unpacked), the kept mods' in their folders, every package's version its first dependency's
    private static ChunkPlaces StoredPlacesOf(Project.Project stored, IReadOnlyList<PlannedMod> after, IReadOnlyList<(PlannedMod Mod, string Folder)> staged)
    {
        var folder = stored.ProjectPath;
        var roots = new Dictionary<string, string>(StringComparer.Ordinal);
        var own = OwnPackages(folder);
        foreach (var package in own)
        {
            roots.TryAdd(package, folder);
        }

        var kept = after.Where(mod => mod.Source == null).ToList();
        foreach (var mod in kept)
        {
            foreach (var package in mod.Manifest.Packages)
            {
                roots.TryAdd(package, ProjectModFolders.FolderOf(folder, mod.Entry.Id));
            }
        }

        foreach (var (mod, stagedFolder) in staged)
        {
            foreach (var package in mod.Manifest.Packages)
            {
                roots[package] = stagedFolder;
            }
        }

        GamePlatform VersionOf(string package) => VersionOfPackage(package, roots, _ => GamePlatform.PS2);
        var paths = new Dictionary<(GamePlatform Version, string Path), string>();
        foreach (var (package, path, name) in ModFiles.ChunksIn(folder, own))
        {
            var layer = RetailPackages.IsRetail(new LabURI($"{AssetLinks.UriPrefix}{package}")) ? "the game" : stored.Name;
            paths.TryAdd((VersionOf(package), Normalized(path)), $"{layer}'s {name}");
        }

        foreach (var mod in kept)
        {
            foreach (var (package, path, name) in ModFiles.ChunksIn(ProjectModFolders.FolderOf(folder, mod.Entry.Id), mod.Manifest))
            {
                paths.TryAdd((VersionOf(package), Normalized(path)), $"{mod.Manifest.Name}'s {name}");
            }
        }

        return new ChunkPlaces(paths, VersionOf);
    }

    // A package is the version its first dependency is, down to the game's packages: read off the package files of the folders given (a
    // package's folder is <root>/assets/<package>), the others' asked of what knows them
    private static GamePlatform VersionOfPackage(string package, IReadOnlyDictionary<string, string> roots, Func<string, GamePlatform> elsewhere)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var current = package;
        while (current != null && visited.Add(current))
        {
            if (RetailPackages.Platform(new LabURI($"{AssetLinks.UriPrefix}{current}")) is { } platform)
            {
                return platform;
            }

            if (!roots.TryGetValue(current, out var root))
            {
                return elsewhere(current);
            }

            current = ModFiles.FirstDependencyOf(root, current);
        }

        return GamePlatform.PS2;
    }

    // Chunk paths compared like the game's file system compares them, without case or separators
    private static string Normalized(string path) => path.Replace('\\', '/').ToLowerInvariant();

    // Asks about the plugins the mods carry, extracts the packages, loads those plugins (the mods' files can be of their types) and checks
    // the files before anything closes, then closes the editors (their unsaved changes asked about: nothing refuses the change any more), puts
    // the folders in place and writes the project's file and its own package's while the project is closed, and opens it again: what can't be
    // done is taken back, so is a change the project doesn't open with
    private static async Task<ModsChange> ApplyAsync(ProjectManager manager, Project.Project project, string title, IReadOnlyList<PlannedMod> before,
        IReadOnlyList<PlannedMod> after, IReadOnlyList<string> aside, IReadOnlyList<string> ownFiles, CancellationToken cancel)
    {
        var folder = project.ProjectPath;
        var name = project.Name;
        // Asked before the progress shows, which takes the window's input
        var carried = CarriedBy(folder, after);
        if (await manager.AskPluginConsentsAsync(name, carried, "making the change again asks again") is { } declined)
        {
            return ModsChange.Refused([declined]);
        }

        var staged = new List<(PlannedMod Mod, string Folder)>();
        using (var checking = manager.ShowProgress(title))
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, checking.CancellationToken);
            try
            {
                foreach (var mod in after.Where(mod => mod.Source != null))
                {
                    checking.Report($"Extracting {mod.Manifest.Name} {mod.Manifest.Version}");
                    staged.Add((mod, await Task.Run(() => Stage(folder, mod.Source!, linked.Token), linked.Token)));
                }

                if (carried.Count > 0)
                {
                    checking.Report("Loading the plugins the mods carry");
                    if (await Task.Run(() => manager.LoadCarriedPlugins(name, carried), linked.Token) is { } failed)
                    {
                        await DeleteStagedAsync(staged);
                        return ModsChange.Refused([failed]);
                    }
                }

                checking.Report("Checking the mods' files");
                var problems = await Task.Run(() => CheckStaged(after, staged, PlacesOf(project, aside, staged)), linked.Token);
                if (problems.Count > 0)
                {
                    await DeleteStagedAsync(staged);
                    return ModsChange.Refused(problems);
                }
            }
            catch (OperationCanceledException)
            {
                await DeleteStagedAsync(staged);
                return ModsChange.GivenUp;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ToolInstallException)
            {
                await DeleteStagedAsync(staged);
                return ModsChange.Refused([exception.Message]);
            }
        }

        // Asked once nothing refuses the change: discarded edits were lost for a change that didn't happen
        if (!await manager.CloseEditorsAsync())
        {
            await DeleteStagedAsync(staged);
            return ModsChange.GivenUp;
        }

        using var progress = manager.ShowProgress(title);
        var journal = new FileJournal();
        var beforeIds = before.Select(mod => mod.Entry.Id).ToList();
        try
        {
            // The project closes for good from here on: what's given up on now is given up on once it's open again
            if (!await manager.CloseAndReopenAsync(progress, (_, _, _) =>
                {
                    Commit(folder, name, beforeIds, after, staged, aside, ownFiles, journal);
                    return Task.CompletedTask;
                }, CancellationToken.None))
            {
                await DeleteStagedAsync(staged);
                return ModsChange.GivenUp;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            await DeleteStagedAsync(staged);
            Log.WriteLine($"{title} failed: {exception.Message}", Log.LogType.Error);
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            return ModsChange.Refused([$"The change couldn't be made, the project is as it was: {exception.Message}"]);
        }

        // A project whose assets don't read stays the opened one, never ready
        if (manager.OpenedProject == null || manager.ProjectReadyAt == null)
        {
            progress.Report("Opening the project as it was");
            journal.Rollback();
            await DeleteStagedAsync(staged);
            await manager.OpenProjectAsync(folder);
            return ModsChange.Refused(["The project didn't open with the change, which is taken back: the Log says why"]);
        }

        // Whole folders: off the thread the change was asked on (the UI's)
        await Task.Run(() => DeleteAside(folder, aside.Concat(staged.Select(mod => mod.Mod.Entry.Id))));
        Log.WriteLine($"{title}: done");
        return ModsChange.Succeeded;
    }

    // The mods' folders moved into place (what's replaced or removed aside), the project's overrides of a removed mod's assets aside when
    // they go with it, then the project's file and its own package's dependencies written: all through the journal, taken back when anything
    // fails. The mods' packages are the last of the package's dependencies, in the mods' order
    private static void Commit(string folder, string projectName, IReadOnlyList<string> beforeIds, IReadOnlyList<PlannedMod> after,
        IReadOnlyList<(PlannedMod Mod, string Folder)> staged, IReadOnlyList<string> aside, IReadOnlyList<string> ownFiles, FileJournal journal)
    {
        var mods = Path.Combine(folder, Project.Project.ModsFolder);
        try
        {
            foreach (var id in aside)
            {
                var current = ProjectModFolders.FolderOf(folder, id);
                var removed = Path.Combine(mods, id + RemovedSuffix);
                if (Directory.Exists(removed))
                {
                    ToolFolders.DeleteTree(removed);
                }

                if (Directory.Exists(current))
                {
                    journal.MoveDirectory(current, removed);
                }

                foreach (var package in ownFiles)
                {
                    var own = OwnFolderOf(folder, projectName, package);
                    if (Directory.Exists(own))
                    {
                        journal.MoveDirectory(own, Path.Combine(mods, id + RemovedOverridesSuffix, package));
                    }
                }
            }

            foreach (var (mod, stagedFolder) in staged)
            {
                // What an earlier extraction left of a mod a shared project lacks, a folder without its manifest, waits aside like a replaced one
                var destination = ProjectModFolders.FolderOf(folder, mod.Entry.Id);
                if (Directory.Exists(destination))
                {
                    var removed = Path.Combine(mods, mod.Entry.Id + RemovedSuffix);
                    if (Directory.Exists(removed))
                    {
                        ToolFolders.DeleteTree(removed);
                    }

                    journal.MoveDirectory(destination, removed);
                }

                journal.MoveDirectory(stagedFolder, destination);
            }

            var projectFile = Path.Combine(folder, $"{projectName}.tson");
            var stored = Project.Project.ReadProjectFile(projectFile);
            stored.Mods = after.Select(mod => mod.Entry).ToList();
            journal.Overwrite(projectFile);
            stored.WriteProjectFile();
            WriteDependencies(folder, projectName, [..beforeIds, ..after.Select(mod => mod.Entry.Id)], after.SelectMany(mod => mod.Manifest.Packages).ToList(), journal);
        }
        catch
        {
            journal.Rollback();
            throw;
        }
    }

    // The project's own package depends on the mods' packages: the packages of the mods before and after the change taken out of its
    // dependencies, then the ones of the mods after it put at their end. A mod's packages are its ID and the ID with a name after a dot, which
    // also takes out an earlier version's whose manifest isn't known (a shared project's missing mod given in another version), but never one
    // of the project's own packages, the folders of its assets folder, which ModLayers keeps every mod's package from being named like: a
    // package of the user's may be named smartkin.beach.fixes next to the mod smartkin.beach
    private static void WriteDependencies(string folder, string projectName, IReadOnlyCollection<string> ids, IReadOnlyList<string> packages, FileJournal journal)
    {
        var file = Path.Combine(folder, "assets", projectName, $"{projectName}.json");
        var json = AssetFiles.ParseObject(File.ReadAllText(file));
        var dependencies = json[nameof(Package.Dependencies)] as JArray ?? [];
        var own = OwnPackages(folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool IsModsPackage(string package) => !own.Contains(package) && ids.Any(id => IsPackageOf(package, id));
        var kept = dependencies.Where(dependency => dependency is JObject link && link["_uri"]?.ToString() is { } uri && !IsModsPackage(new LabURI(uri).GetPackageName()))
            .ToList();
        var written = new JArray(kept.Select(dependency => dependency.DeepClone()).Concat(packages.Select(package => new JObject { ["_uri"] = $"{AssetLinks.UriPrefix}{package}" })));
        if (JToken.DeepEquals(written, dependencies))
        {
            return;
        }

        json[nameof(Package.Dependencies)] = written;
        journal.WriteText(file, json.ToString(Formatting.Indented), false);
    }

    private static bool IsPackageOf(string package, string id) => package == id || package.StartsWith(id + ".", StringComparison.Ordinal);

    // The folder of the project's own package keeping its overrides of a package's assets and what it added to its chunks
    private static string OwnFolderOf(string folder, string projectName, string package) => Path.Combine(folder, "assets", projectName, package);

    // Off the thread the change was asked on (the UI's): a mod's folder is a whole package
    private static Task DeleteStagedAsync(IReadOnlyList<(PlannedMod Mod, string Folder)> staged) => staged.Count == 0 ? Task.CompletedTask : Task.Run(() => DeleteStaged(staged));

    private static void DeleteStaged(IEnumerable<(PlannedMod Mod, string Folder)> staged)
    {
        foreach (var (_, folder) in staged)
        {
            TryDelete(folder);
        }
    }

    // What waited aside until the project opened with the change
    private static void DeleteAside(string folder, IEnumerable<string> aside)
    {
        foreach (var id in aside)
        {
            TryDelete(Path.Combine(folder, Project.Project.ModsFolder, id + RemovedSuffix));
            TryDelete(Path.Combine(folder, Project.Project.ModsFolder, id + RemovedOverridesSuffix));
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                ToolFolders.DeleteTree(folder);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{folder} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
        }
    }

    private static string Join(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count <= 1 ? string.Join(string.Empty, list) : $"{string.Join(", ", list[..^1])} and {list[^1]}";
    }
}
