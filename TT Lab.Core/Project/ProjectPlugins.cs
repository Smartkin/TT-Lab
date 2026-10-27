using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Mods;
using TT_Lab.Plugins;

namespace TT_Lab.Project;

/// <summary>
/// A plugin a project needs as its file records it: its ID, its name to show, the newest version the project was written with and whether
/// it's marked as needed by hand (a plugin whose assets the project doesn't have, Explicit) rather than for the project's assets of its types
/// </summary>
internal sealed record ProjectPlugin(string Id, string Name, string Version, bool Explicit = false);

/// <summary>
/// A plugin the project needs once it's opened, and why, said as a clause: the project has assets of its types, marks it as needed, a mod
/// carries it
/// </summary>
internal sealed record PluginNeed(string Id, string Name, string Version, string Why);

/// <summary>
/// A mod the plugins a project needs are looked for in: its name, the folder it's read from (its folder in the project's mods folder, or the
/// one it's extracted into before it goes there), its manifest, whose <c>Plugins</c> are the core parts it carries, and whether its files are
/// there yet (a package not extracted yet has its parts checked once they are, when they're loaded)
/// </summary>
internal sealed record CarryingMod(string Name, string Folder, ModManifest Manifest, bool IsExtracted = true);

/// <summary>
/// A need no loaded plugin meets that a mod's carried core part does once the user allows it to run: the part of the newest version meeting
/// it, the mod it's taken from (the last carrying that version) and every mod carrying that version by name
/// </summary>
internal sealed record CarriedNeed(PluginNeed Need, ModPlugin Part, CarryingMod Carrier, IReadOnlyList<string> CarriedBy)
{
    public PluginConsent Consent => CarriedParts.ConsentOf(Part, CarriedBy);
}

/// <summary>
/// The plugins a project needs (the plugins design's section 5): the owners of its assets' types, the plugins its mods carry (their
/// manifests' <c>Plugins</c>) and the ones marked as needed. Its file records the first and the last (<see cref="Project.Plugins"/>): a
/// plugin is recorded the first time one of its assets is written (<see cref="Note"/>), the project's file works them out again of the
/// loaded assets and the marks whenever it's written, and a version recorded never goes down. Before any asset file is read, opening a
/// project checks that each is loaded at a version of the same major that isn't older (<see cref="WhyNotOpenable(Project, PluginCatalog)"/>): one version of a
/// plugin per process, a newer one only loads after a restart
/// </summary>
internal static class ProjectPlugins
{
    /// <summary>
    /// The plugin of the asset's type is recorded the first time one of its assets is written, the project's file written with it (the open
    /// project's, a composed project has no file)
    /// </summary>
    internal static void Note(IAsset asset)
    {
        var type = asset.GetType();
        // Most of a project is TT Lab's own assets, which need no plugin
        if (type.Assembly == typeof(ProjectPlugins).Assembly || PluginLoader.OwnerOf(type) is not { Manifest: { } manifest } owner ||
            ProjectContext.Current is not Project { IsComposed: false } project)
        {
            return;
        }

        if (project.Plugins.FirstOrDefault(plugin => plugin.Id == owner.Id) is { } recorded && !IsOlder(recorded.Version, manifest.Version))
        {
            return;
        }

        project.WriteProjectFile(asset);
    }

    /// <summary>
    /// The plugins the open project's file records once it's written: the loaded plugins owning its assets' types (and the asset written,
    /// which may not be the project's yet), then the marked ones, each at the newer of the version recorded and the one loaded
    /// </summary>
    internal static IReadOnlyList<ProjectPlugin> Recompute(Project project, IAsset? written = null)
    {
        var recorded = project.Plugins.GroupBy(plugin => plugin.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
        var owners = PluginNeeds.OwnersOfTypes(project.AssetManager.GetAssets().Select(asset => asset.GetType()).Append(written?.GetType()).OfType<Type>());
        var plugins = new Dictionary<string, ProjectPlugin>(StringComparer.Ordinal);
        foreach (var owner in owners)
        {
            var before = recorded.GetValueOrDefault(owner.Id);
            plugins[owner.Id] = new ProjectPlugin(owner.Id, owner.Name, Newer(before?.Version, owner.Manifest!.Version), before?.Explicit ?? false);
        }

        foreach (var marked in recorded.Values.Where(plugin => plugin.Explicit && !plugins.ContainsKey(plugin.Id)))
        {
            plugins[marked.Id] = marked with { Version = Newer(marked.Version, PluginLoader.Find(marked.Id)?.Manifest?.Version) };
        }

        return plugins.Values.OrderBy(plugin => plugin.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Marks the loaded plugin as needed by the open project, or not, and writes the project's file: a project needing a plugin it has no
    /// assets of (one whose build steps or formats it uses)
    /// </summary>
    public static void Mark(IProject project, string id, bool needed)
    {
        if (project is not Project { IsComposed: false } own)
        {
            throw new InvalidOperationException("A project put together of other folders has no file to record its plugins in");
        }

        var loaded = needed ? PluginLoader.Find(id) ?? throw new InvalidOperationException($"{id} isn't a plugin TT Lab loaded") : null;
        if (loaded is { HasCore: false })
        {
            throw new InvalidOperationException($"{loaded.Name} has no core part: a project needs the core parts of its plugins, which its mods carry and its builds run");
        }

        // An asset saved meanwhile works the list out again under the lock: the mark goes in under it too
        lock (own.ProjectFileLock)
        {
            var plugins = own.Plugins.Where(plugin => plugin.Id != id).ToList();
            var recorded = own.Plugins.FirstOrDefault(plugin => plugin.Id == id);
            if (loaded != null)
            {
                plugins.Add(new ProjectPlugin(id, loaded.Name, Newer(recorded?.Version, loaded.Manifest?.Version), true));
            }
            else if (recorded != null)
            {
                plugins.Add(recorded with { Explicit = false });
            }

            own.Plugins = plugins;
            own.WriteProjectFile();
        }
    }

    /// <summary>
    /// Whether the open project needs the plugin, and why: it has assets of the plugin's types, marks it as needed, a mod carries it. None
    /// when it doesn't
    /// </summary>
    public static string? WhyNeeded(IProject project, string id)
    {
        if (project is not Project own)
        {
            return null;
        }

        var needs = NeedsOf(own, CarryingModsOf(own), false).ToDictionary(need => need.Id, StringComparer.Ordinal);
        foreach (var owner in PluginNeeds.OwnersOfTypes(own.AssetManager.GetAssets().Select(asset => asset.GetType())))
        {
            Add(needs, new PluginNeed(owner.Id, owner.Name, owner.Manifest!.Version, HasAssets));
        }

        return needs.GetValueOrDefault(id)?.Why;
    }

    /// <summary>
    /// What the project needs, from its file and its mods' manifests: what its file records, the plugins its mods carry, one need per plugin
    /// at the newest version any of them asks for
    /// </summary>
    public static IReadOnlyList<PluginNeed> NeedsOf(Project project) => NeedsOf(project, CarryingModsOf(project), true);

    /// <summary>
    /// What the project needs with the mods given in place of the ones it has (a change of its mods): what its file records and the plugins
    /// those mods carry
    /// </summary>
    internal static IReadOnlyList<PluginNeed> NeedsOf(Project project, IReadOnlyList<CarryingMod> mods) => NeedsOf(project, mods, true);

    /// <summary>
    /// What the open project needs besides the plugins of the assets it has: the marked ones and the mods'. What the file records for the
    /// assets is what the assets were when it was written
    /// </summary>
    internal static IReadOnlyList<PluginNeed> BeyondAssets(Project project) => NeedsOf(project, CarryingModsOf(project), false);

    /// <summary>
    /// What tells why a plugin a project needs isn't loaded: the catalog of the manager that opened the open project, else the process's
    /// </summary>
    internal static PluginCatalog? CurrentCatalog => ProjectContext.Manager?.PluginCatalog ?? PluginCatalog.Current;

    private const string HasAssets = "the project has assets of its types";

    private static IReadOnlyList<PluginNeed> NeedsOf(Project project, IReadOnlyList<CarryingMod> mods, bool withAssets)
    {
        var needs = new Dictionary<string, PluginNeed>(StringComparer.Ordinal);
        foreach (var plugin in project.Plugins.Where(plugin => withAssets || plugin.Explicit))
        {
            Add(needs, new PluginNeed(plugin.Id, plugin.Name, plugin.Version, plugin.Explicit ? "the project marks it as needed" : HasAssets));
        }

        foreach (var mod in mods)
        {
            foreach (var need in NeedsOf(mod.Manifest))
            {
                Add(needs, need);
            }
        }

        return needs.Values.OrderBy(need => need.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// What a mod needs: the plugins it carries
    /// </summary>
    internal static IEnumerable<PluginNeed> NeedsOf(ModManifest mod) => mod.Plugins.Select(plugin => new PluginNeed(plugin.Id, plugin.Id, plugin.Version, $"the mod {mod.Name} carries it"));

    /// <summary>
    /// What mods need: the plugins they carry, one need per plugin at the newest version any of them carries
    /// </summary>
    internal static IReadOnlyList<PluginNeed> NeedsOf(IReadOnlyList<CarryingMod> mods)
    {
        var needs = new Dictionary<string, PluginNeed>(StringComparer.Ordinal);
        foreach (var need in mods.SelectMany(mod => NeedsOf(mod.Manifest)))
        {
            Add(needs, need);
        }

        return needs.Values.OrderBy(need => need.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Why the project can't open in this process, none when it can: every plugin it needs that isn't loaded at a version of its major that
    /// isn't older than the one it needs, with why (not installed, disabled, failed, built for another plugin API or another TT Lab, an older
    /// version loaded, which a restart after updating it replaces). The catalog tells what TT Lab found of the plugins it didn't load
    /// </summary>
    public static string? WhyNotOpenable(Project project, PluginCatalog? catalog = null) => WhyNotOpenable(project, CarryingModsOf(project), catalog);

    /// <summary>
    /// Why the project can't open with the mods given in place of the ones its mods folder has (a shared project's missing mods given, not
    /// extracted yet)
    /// </summary>
    internal static string? WhyNotOpenable(Project project, IReadOnlyList<CarryingMod> mods, PluginCatalog? catalog)
    {
        var problems = Problems(NeedsOf(project, mods), catalog ?? PluginCatalog.Current, mods);
        return problems.Count == 0
            ? null
            : $"{project.Name} needs plugins TT Lab hasn't loaded: {string.Join("; ", problems)}. Tools > Plugins installs, enables and updates plugins, which load as TT Lab starts";
    }

    /// <summary>
    /// Why each need isn't met, none for the ones a loaded plugin meets or a mod given carries a core part of that loads once it's allowed to
    /// run (<see cref="CarriedFor"/>): no copy of the plugin loaded, a part of a version meeting the need that's the one its mod's manifest
    /// names, of a plugin API this TT Lab loads
    /// </summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<PluginNeed> needs, PluginCatalog? catalog, IReadOnlyList<CarryingMod>? mods = null)
    {
        var problems = new List<string>();
        foreach (var need in needs)
        {
            var loaded = PluginLoader.Find(need.Id);
            if (loaded is { State: PluginState.Loaded, Manifest: { } manifest } && Satisfies(manifest.Version, need.Version))
            {
                continue;
            }

            var carried = CarriedPartFor(need, mods ?? [], out var whyNotCarried);
            if (carried != null && loaded == null)
            {
                continue;
            }

            var name = loaded?.Name ?? catalog?.Find(need.Id)?.Manifest?.Name ?? need.Name;
            problems.Add($"{name} ({need.Id} {need.Version}; {need.Why}): {WhyNotMet(need, loaded, catalog, carried, whyNotCarried)}");
        }

        return problems;
    }

    /// <summary>
    /// The needs no copy of the plugin loaded meets that a mod given carries a core part of, which loads once the user allows it
    /// (<see cref="AskConsentsAsync"/>, <see cref="LoadCarried"/>)
    /// </summary>
    internal static IReadOnlyList<CarriedNeed> CarriedFor(IReadOnlyList<PluginNeed> needs, IReadOnlyList<CarryingMod> mods)
    {
        return needs.Where(need => PluginLoader.Find(need.Id) == null).Select(need => CarriedPartFor(need, mods, out _)).OfType<CarriedNeed>().ToList();
    }

    /// <summary>
    /// Asks for each carried part the user hasn't allowed to run yet whether it may, the answers allowing it remembered, until one isn't
    /// allowed: why that one doesn't load (the need and the mods carrying it), none when every part may run
    /// </summary>
    internal static async Task<string?> AskConsentsAsync(IReadOnlyList<CarriedNeed> carried, PluginConsentStore consents, Func<PluginConsent, Task<bool>> ask)
    {
        foreach (var part in carried)
        {
            var consent = part.Consent;
            if (consents.IsAllowed(consent))
            {
                continue;
            }

            if (!await ask(consent).ConfigureAwait(false))
            {
                Log.WriteLine($"The plugin {part.Part.Id} {part.Part.Version} that {string.Join(" and ", part.CarriedBy)} {Carries(part.CarriedBy)} wasn't allowed to run", Log.LogType.Warning);
                return $"{part.Need.Name} ({part.Need.Id} {part.Need.Version}; {part.Need.Why}): running the part {string.Join(" and ", part.CarriedBy)} {Carries(part.CarriedBy)} wasn't allowed";
            }

            consents.Allow(consent);
        }

        return null;
    }

    /// <summary>
    /// Loads the carried parts the user allowed to run from their mods' folders (copied and checked first, <see cref="CarriedParts.Prepare"/>):
    /// why each that didn't load didn't
    /// </summary>
    internal static IReadOnlyList<string> LoadCarried(IReadOnlyList<CarriedNeed> carried, PluginCatalog catalog)
    {
        var problems = new List<string>();
        foreach (var part in carried)
        {
            var entry = CarriedParts.Prepare(catalog, part.Carrier.Folder, part.Part, part.CarriedBy);
            if (entry.State != PluginState.Loaded)
            {
                problems.Add($"{part.Need.Name} ({part.Need.Id} {part.Need.Version}; {part.Need.Why}): the part {part.Carrier.Name} carries didn't load: {entry.Reason}");
            }
        }

        return problems;
    }

    /// <summary>
    /// The mods the project's file lists that its mods folder has, read from their folders (the open project's as it read them): a missing
    /// one is asked for before, one that doesn't read refused when the project's mods are read
    /// </summary>
    internal static IReadOnlyList<CarryingMod> CarryingModsOf(Project project)
    {
        if (project.LoadedMods.Count > 0)
        {
            return project.LoadedMods.Select(mod => new CarryingMod(mod.Manifest.Name, Path.Combine(project.ProjectPath, mod.Root), mod.Manifest)).ToList();
        }

        var mods = new List<CarryingMod>();
        foreach (var mod in project.Mods)
        {
            var folder = ProjectModFolders.FolderOf(project.ProjectPath, mod.Id);
            try
            {
                var manifest = Project.ReadModManifest(folder, mod);
                mods.Add(new CarryingMod(manifest.Name, folder, manifest));
            }
            catch (ProjectException)
            {
            }
        }

        return mods;
    }

    // The part of the newest version meeting the need the mods carry, of the last of them carrying that version, the part the mod's manifest
    // names and of a plugin API this TT Lab loads; none, with why when a mod carries the plugin, when none does
    private static CarriedNeed? CarriedPartFor(PluginNeed need, IReadOnlyList<CarryingMod> mods, out string? whyNot)
    {
        whyNot = null;
        var candidates = new List<(CarryingMod Mod, ModPlugin Part, SemVer Version)>();
        foreach (var mod in mods)
        {
            foreach (var part in mod.Manifest.Plugins.Where(plugin => plugin.Id == need.Id))
            {
                if (!SemVer.TryParse(part.Version, out var version) || !Satisfies(part.Version, need.Version))
                {
                    whyNot ??= $"the mod {mod.Name} carries {part.Version}, which doesn't meet the project's {need.Version}";
                    continue;
                }

                if (PluginApiRange.Current.WhyNotCore(part.PluginApi) is { } api)
                {
                    whyNot ??= $"the part the mod {mod.Name} carries isn't loaded: {api}";
                    continue;
                }

                var source = Path.Combine(mod.Folder, part.Folder.Replace('/', Path.DirectorySeparatorChar));
                if (mod.IsExtracted && CarriedParts.WhyNotCarried(source, part, out _) is { } broken)
                {
                    whyNot ??= $"the mod {mod.Name} carries it, but {broken}";
                    continue;
                }

                candidates.Add((mod, part, version));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var newest = candidates.Max(candidate => candidate.Version)!;
        var carriers = candidates.Where(candidate => candidate.Version.CompareTo(newest) == 0).ToList();
        var taken = carriers[^1];
        whyNot = null;
        return new CarriedNeed(need, taken.Part, taken.Mod, carriers.Select(candidate => candidate.Mod.Name).Distinct().ToList());
    }

    private static string Carries(IReadOnlyList<string> mods) => mods.Count > 1 ? "carry" : "carries";

    /// <summary>
    /// The plugins mods carry of versions no one version meets, by plugin ID with why: TT Lab, like an install, loads one version of a
    /// plugin, the newest, which a mod carrying an older one of its major takes (a minor version reads what the ones before it wrote) and one
    /// of an older major doesn't
    /// </summary>
    internal static IReadOnlyDictionary<string, string> MajorConflicts(IEnumerable<ModManifest> mods)
    {
        var conflicts = new Dictionary<string, string>(StringComparer.Ordinal);
        var carried = mods.SelectMany(mod => mod.Plugins.Select(plugin => (Mod: mod, Plugin: plugin, Version: SemVer.TryParse(plugin.Version, out var version) ? version : null)))
            .Where(entry => entry.Version != null).GroupBy(entry => entry.Plugin.Id, StringComparer.Ordinal);
        foreach (var plugin in carried)
        {
            var newest = plugin.Max(entry => entry.Version)!;
            var older = plugin.Where(entry => !VersionRange.Caret(entry.Version!).Contains(newest)).ToList();
            if (older.Count > 0)
            {
                var newer = plugin.Last(entry => entry.Version!.CompareTo(newest) == 0);
                conflicts[plugin.Key] = $"{string.Join(" and ", older.Select(entry => $"{entry.Mod.Name} carries {entry.Version}"))} of the plugin {plugin.Key}, and " +
                                        $"{newer.Mod.Name} {newest}: TT Lab loads one version of a plugin, the newest, which doesn't open what an older major's mods made";
            }
        }

        return conflicts;
    }

    /// <summary>
    /// The plugin TT Lab found that defines the type an asset file names (its core assembly's metadata, read without loading it), none
    /// when none does
    /// </summary>
    public static PluginEntry? DefinedBy(string typeKey, PluginCatalog? catalog = null)
    {
        foreach (var entry in (catalog ?? PluginCatalog.Current)?.Plugins ?? [])
        {
            if (entry.Manifest?.Core is not { } core)
            {
                continue;
            }

            var assembly = Path.Combine(entry.Folder, core.Assembly.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(assembly) && Defines(assembly, typeKey))
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// What an asset file of an unknown type is, said with the plugin that defines it when TT Lab found one
    /// </summary>
    public static string Explained(UnknownAssetTypeException unknown, PluginCatalog? catalog = null)
    {
        if (DefinedBy(unknown.TypeKey, catalog) is not { } plugin)
        {
            return string.Empty;
        }

        var why = plugin.State == PluginState.Loaded ? "it's loaded but didn't register it" : plugin.Reason ?? "it isn't loaded";
        return $": the plugin {plugin.Name} ({plugin.Id} {plugin.Manifest?.Version}) defines it, and {why} (Tools > Plugins)";
    }

    private static string WhyNotMet(PluginNeed need, PluginEntry? loaded, PluginCatalog? catalog, CarriedNeed? carried, string? whyNotCarried)
    {
        if (loaded is { State: PluginState.Loaded, Manifest: { } manifest })
        {
            // The mod's part can't take the place of the copy loaded in this process. One of the plugins folder is loaded before any a mod
            // carries, which a project then needs no consent for
            if (carried != null)
            {
                var (where, what) = loaded.Source switch
                {
                    PluginSource.Mod => ($"from the part {string.Join(" and ", loaded.CarriedBy)} {Carries(loaded.CarriedBy)}",
                        $"install {need.Id} {carried.Part.Version} or newer in the plugins folder (Tools > Plugins) and restart TT Lab"),
                    PluginSource.Development => ("from a development folder", $"update it or take its folder out of {PluginLocations.DevelopmentVariable} and restart TT Lab"),
                    _ => ("from the plugins folder", "update, disable or uninstall the plugin of the plugins folder and restart TT Lab"),
                };
                return $"{manifest.Version} is loaded {where}, the mod {carried.Carrier.Name} carries {carried.Part.Version}, and a program loads one copy of a plugin " +
                       $"until it starts again: {what}";
            }

            if (!IsOlder(manifest.Version, need.Version))
            {
                return $"{manifest.Version} is loaded, a version of another major than the project's {need.Version}: a plugin's new major doesn't open projects of the old one";
            }

            return catalog?.IsPending(need.Id) == true
                ? $"{manifest.Version} is loaded, older than the project's {need.Version}: restart TT Lab to load the version installed since, it loads one version of a plugin a start"
                : $"{manifest.Version} is loaded, older than the project's {need.Version}: update the plugin and restart TT Lab, which loads one version of a plugin a start";
        }

        var notCarried = whyNotCarried == null ? string.Empty : $", and {whyNotCarried}";
        if ((catalog?.Find(need.Id) ?? loaded) is not { } found)
        {
            return $"it isn't installed{notCarried}";
        }

        var version = found.Manifest?.Version is { } installed && IsOlder(installed, need.Version) ? $" (and {installed} is older than the project's {need.Version})" : string.Empty;
        return found.State switch
        {
            PluginState.Disabled => $"it's disabled{version}",
            PluginState.Failed => $"it failed to load: {found.Reason}",
            PluginState.Skipped => $"it isn't loaded: {found.Reason}",
            _ when !found.HasCore => "it has no core part",
            _ => $"it isn't loaded{version}",
        } + notCarried;
    }

    // A loaded version meets a need of the same major that isn't newer than it (npm's ^). A need of no version (a project's file edited by
    // hand) has nothing to compare: the plugin loaded meets it
    internal static bool Satisfies(string loaded, string needed)
    {
        if (!SemVer.TryParse(needed, out var need))
        {
            return true;
        }

        return SemVer.TryParse(loaded, out var have) && VersionRange.Caret(need).Contains(have);
    }

    private static bool IsOlder(string version, string than)
    {
        return SemVer.TryParse(version, out var first) && SemVer.TryParse(than, out var second) && first.CompareTo(second) < 0;
    }

    // The newer of a version recorded and one loaded: a recorded version never goes down, one that isn't a version is the loaded one's
    private static string Newer(string? recorded, string? loaded)
    {
        if (recorded == null || (loaded != null && !SemVer.TryParse(recorded, out _)))
        {
            return loaded ?? recorded ?? string.Empty;
        }

        return loaded != null && IsOlder(recorded, loaded) ? loaded : recorded;
    }

    // One need per plugin: the newest version asked for, named the way the project's file names it, every reason said
    private static void Add(Dictionary<string, PluginNeed> needs, PluginNeed need)
    {
        if (!needs.TryGetValue(need.Id, out var known))
        {
            needs[need.Id] = need;
            return;
        }

        var why = known.Why.Contains(need.Why, StringComparison.Ordinal) ? known.Why : $"{known.Why} and {need.Why}";
        needs[need.Id] = (IsOlder(known.Version, need.Version) ? need : known) with { Name = known.Name, Why = why };
    }

    // Whether the assembly has a type of the full name (a nested type's name after its declaring type's and a '+', the way TypeKeys names it)
    private static bool Defines(string assembly, string typeKey)
    {
        try
        {
            using var stream = File.OpenRead(assembly);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return false;
            }

            var metadata = pe.GetMetadataReader();
            foreach (var handle in metadata.TypeDefinitions)
            {
                if (FullNameOf(metadata, metadata.GetTypeDefinition(handle)) == typeKey)
                {
                    return true;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
        {
            return false;
        }

        return false;
    }

    private static string FullNameOf(MetadataReader metadata, TypeDefinition type)
    {
        var name = metadata.GetString(type.Name);
        if (type.IsNested)
        {
            return $"{FullNameOf(metadata, metadata.GetTypeDefinition(type.GetDeclaringType()))}+{name}";
        }

        var space = metadata.GetString(type.Namespace);
        return space.Length == 0 ? name : $"{space}.{name}";
    }
}
