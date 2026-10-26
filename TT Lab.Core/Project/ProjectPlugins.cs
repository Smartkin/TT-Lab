using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using TT_Lab.Assets;
using TT_Lab.Mods;
using TT_Lab.Plugins;

namespace TT_Lab.Project;

/// <summary>
/// A plugin a project needs as its file records it: its ID, its name to show, the newest version the project was written with and whether
/// it's marked as needed by hand (a plugin whose assets the project doesn't have, Explicit) rather than for the project's assets of its types
/// </summary>
public sealed record ProjectPlugin(string Id, string Name, string Version, bool Explicit = false);

/// <summary>
/// A plugin the project needs once it's opened, and why, said as a clause: the project has assets of its types, marks it as needed, a mod
/// carries it
/// </summary>
public sealed record PluginNeed(string Id, string Name, string Version, string Why);

/// <summary>
/// The plugins a project needs (the plugins design's section 5): the owners of its assets' types, the plugins its mods carry (their
/// manifests' <c>Plugins</c>) and the ones marked as needed. Its file records the first and the last (<see cref="Project.Plugins"/>): a
/// plugin is recorded the first time one of its assets is written (<see cref="Note"/>), the project's file works them out again of the
/// loaded assets and the marks whenever it's written, and a version recorded never goes down. Before any asset file is read, opening a
/// project checks that each is loaded at a version of the same major that isn't older (<see cref="WhyNotOpenable"/>): one version of a
/// plugin per process, a newer one only loads after a restart
/// </summary>
public static class ProjectPlugins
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

        var needs = NeedsOf(own, false).ToDictionary(need => need.Id, StringComparer.Ordinal);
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
    public static IReadOnlyList<PluginNeed> NeedsOf(Project project) => NeedsOf(project, true);

    /// <summary>
    /// What the open project needs besides the plugins of the assets it has: the marked ones and the mods'. What the file records for the
    /// assets is what the assets were when it was written
    /// </summary>
    internal static IReadOnlyList<PluginNeed> BeyondAssets(Project project) => NeedsOf(project, false);

    /// <summary>
    /// What tells why a plugin a project needs isn't loaded: the catalog of the manager that opened the open project, else the process's
    /// </summary>
    internal static PluginCatalog? CurrentCatalog => ProjectContext.Manager?.PluginCatalog ?? PluginCatalog.Current;

    private const string HasAssets = "the project has assets of its types";

    private static IReadOnlyList<PluginNeed> NeedsOf(Project project, bool withAssets)
    {
        var needs = new Dictionary<string, PluginNeed>(StringComparer.Ordinal);
        foreach (var plugin in project.Plugins.Where(plugin => withAssets || plugin.Explicit))
        {
            Add(needs, new PluginNeed(plugin.Id, plugin.Name, plugin.Version, plugin.Explicit ? "the project marks it as needed" : HasAssets));
        }

        foreach (var mod in ModsOf(project))
        {
            foreach (var plugin in mod.Plugins)
            {
                Add(needs, new PluginNeed(plugin.Id, plugin.Id, plugin.Version, $"the mod {mod.Name} carries it"));
            }
        }

        return needs.Values.OrderBy(need => need.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Why the project can't open in this process, none when it can: every plugin it needs that isn't loaded at a version of its major that
    /// isn't older than the one it needs, with why (not installed, disabled, failed, built for another plugin API or another TT Lab, an older
    /// version loaded, which a restart after updating it replaces). The catalog tells what TT Lab found of the plugins it didn't load
    /// </summary>
    public static string? WhyNotOpenable(Project project, PluginCatalog? catalog = null)
    {
        var problems = Problems(NeedsOf(project), catalog ?? PluginCatalog.Current);
        return problems.Count == 0
            ? null
            : $"{project.Name} needs plugins TT Lab hasn't loaded: {string.Join("; ", problems)}. Tools > Plugins installs, enables and updates plugins, which load as TT Lab starts";
    }

    /// <summary>
    /// Why each need isn't met, none for the ones a loaded plugin meets. A mod carrying a satisfying core part meets its need once TT Lab
    /// loads mods' parts after asking (P9 and M10): until then it's a plugin like any other
    /// </summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<PluginNeed> needs, PluginCatalog? catalog)
    {
        var problems = new List<string>();
        foreach (var need in needs)
        {
            var loaded = PluginLoader.Find(need.Id);
            if (loaded is { State: PluginState.Loaded, Manifest: { } manifest } && Satisfies(manifest.Version, need.Version))
            {
                continue;
            }

            var name = loaded?.Name ?? catalog?.Find(need.Id)?.Manifest?.Name ?? need.Name;
            problems.Add($"{name} ({need.Id} {need.Version}; {need.Why}): {WhyNotMet(need, loaded, catalog)}");
        }

        return problems;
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

    private static string WhyNotMet(PluginNeed need, PluginEntry? loaded, PluginCatalog? catalog)
    {
        if (loaded is { State: PluginState.Loaded, Manifest: { } manifest })
        {
            if (!IsOlder(manifest.Version, need.Version))
            {
                return $"{manifest.Version} is loaded, a version of another major than the project's {need.Version}: a plugin's new major doesn't open projects of the old one";
            }

            return catalog?.IsPending(need.Id) == true
                ? $"{manifest.Version} is loaded, older than the project's {need.Version}: restart TT Lab to load the version installed since, it loads one version of a plugin a start"
                : $"{manifest.Version} is loaded, older than the project's {need.Version}: update the plugin and restart TT Lab, which loads one version of a plugin a start";
        }

        if ((catalog?.Find(need.Id) ?? loaded) is not { } found)
        {
            return "it isn't installed";
        }

        var version = found.Manifest?.Version is { } installed && IsOlder(installed, need.Version) ? $" (and {installed} is older than the project's {need.Version})" : string.Empty;
        return found.State switch
        {
            PluginState.Disabled => $"it's disabled{version}",
            PluginState.Failed => $"it failed to load: {found.Reason}",
            PluginState.Skipped => $"it isn't loaded: {found.Reason}",
            _ when !found.HasCore => "it has no core part",
            _ => $"it isn't loaded{version}",
        };
    }

    // A loaded version meets a need of the same major that isn't newer than it (npm's ^). A need of no version (a project's file edited by
    // hand) has nothing to compare: the plugin loaded meets it
    private static bool Satisfies(string loaded, string needed)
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

    // The manifests of the mods the project's file lists that its mods folder has: a missing one is asked for before, one that doesn't read
    // refused when the project's mods are read
    private static IEnumerable<ModManifest> ModsOf(Project project)
    {
        if (project.LoadedMods.Count > 0)
        {
            foreach (var mod in project.LoadedMods)
            {
                yield return mod.Manifest;
            }

            yield break;
        }

        foreach (var mod in project.Mods)
        {
            ModManifest manifest;
            try
            {
                manifest = Project.ReadModManifest(ProjectModFolders.FolderOf(project.ProjectPath, mod.Id), mod);
            }
            catch (ProjectException)
            {
                continue;
            }

            yield return manifest;
        }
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
