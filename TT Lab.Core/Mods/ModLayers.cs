using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Util;

namespace TT_Lab.Mods;

/// <summary>
/// The layers a project's assets are read with (<see cref="OverrideStore"/>): the game's files, then a read-only layer per mod the project
/// depends on in the project's order (what each depends on before it), then the project's own, which a composed project doesn't have. A
/// mod's layer is its own package's folder, the project's its package's: their overrides of the game's assets, a mod's of the assets of the
/// mods it depends on and the project's of any mod's
/// </summary>
internal static class ModLayers
{
    /// <summary>
    /// The project's layers in the order they apply in
    /// </summary>
    public static IReadOnlyList<OverrideLayer> Of(IProject project)
    {
        var layers = new List<OverrideLayer>();
        var mods = project.LoadedMods;
        foreach (var mod in mods)
        {
            var root = Path.IsPathRooted(mod.LayerRoot) ? mod.LayerRoot : Path.Combine(project.ProjectPath, mod.LayerRoot);
            layers.Add(new OverrideLayer(mod.Id, new LabURI($"{AssetLinks.UriPrefix}{mod.Id}"), DirectoryCase.Resolve(root), false)
            {
                ModPackages = DependencyPackages(mod.Manifest, mods.Select(other => other.Manifest).ToList())
            });
        }

        if (!project.IsComposed)
        {
            var root = DirectoryCase.Resolve(Path.Combine(project.ProjectPath, "assets", project.Name));
            layers.Add(new OverrideLayer(project.Name, new LabURI($"{AssetLinks.UriPrefix}{project.Name}"), root, true));
        }

        return layers;
    }

    /// <summary>
    /// The packages of the mods the mod depends on, directly or through others, of the mods there are
    /// </summary>
    public static IReadOnlySet<string> DependencyPackages(ModManifest mod, IReadOnlyCollection<ModManifest> mods)
    {
        var byId = mods.GroupBy(other => other.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var packages = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal) { mod.Id };
        var pending = new Stack<string>(mod.Dependencies.Select(dependency => dependency.Id));
        while (pending.TryPop(out var id))
        {
            if (!visited.Add(id) || !byId.TryGetValue(id, out var dependency))
            {
                continue;
            }

            packages.UnionWith(dependency.Packages);
            foreach (var next in dependency.Dependencies)
            {
                pending.Push(next.Id);
            }
        }

        return packages;
    }

    /// <summary>
    /// What keeps the mods' layers from applying in their order: a mod listed twice, a dependency the mods don't have, have after the mod
    /// depending on it or of a version it doesn't take, and a package two mods have or a mod has of the name of one of the project's own
    /// packages (<paramref name="ownPackages"/>, the folders of its assets folder)
    /// </summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<ModManifest> mods, IReadOnlyCollection<string> ownPackages)
    {
        var problems = new List<string>();
        var placed = new Dictionary<string, (int Index, ModManifest Mod)>(StringComparer.Ordinal);
        for (var index = 0; index < mods.Count; index++)
        {
            if (!placed.TryAdd(mods[index].Id, (index, mods[index])))
            {
                problems.Add($"The mod {mods[index].Id} is listed twice");
            }
        }

        for (var index = 0; index < mods.Count; index++)
        {
            var mod = mods[index];
            foreach (var dependency in mod.Dependencies)
            {
                if (!placed.TryGetValue(dependency.Id, out var found))
                {
                    problems.Add($"{mod.Name} needs {dependency.Id} {dependency.Range}, which isn't one of the mods");
                }
                else if (found.Index > index)
                {
                    problems.Add($"{mod.Name} depends on {found.Mod.Name}, which comes after it: their layers would apply the wrong way round");
                }
                else if (!VersionRange.TryParse(dependency.Range, out var range) || !SemVer.TryParse(found.Mod.Version, out var version) || !range.Contains(version))
                {
                    problems.Add($"{mod.Name} needs {dependency.Range} of {found.Mod.Name}, which is {found.Mod.Version}");
                }
            }
        }

        // Folders of packages named alike but for their case are one folder on Windows
        var owners = new Dictionary<string, (string? Id, string Name)>(StringComparer.OrdinalIgnoreCase);
        foreach (var own in ownPackages)
        {
            owners.TryAdd(own, (null, "the project"));
        }

        foreach (var mod in mods)
        {
            foreach (var package in mod.Packages)
            {
                if (owners.TryGetValue(package, out var owner) && owner.Id != mod.Id)
                {
                    problems.Add($"{mod.Name} has the package {package}, which {owner.Name} has too");
                }
                else
                {
                    owners.TryAdd(package, (mod.Id, mod.Name));
                }
            }
        }

        return problems;
    }
}
