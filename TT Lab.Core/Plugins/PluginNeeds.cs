using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Project;

namespace TT_Lab.Plugins;

// The loaded plugins a project needs (Project.ProjectPlugins): the ones of its assets' types, and for a project of its own the ones its file
// marks as needed and its mods carry. A project only opens with all of them loaded, so they're the plugins its builds run the steps of and its
// cache was built with
internal static class PluginNeeds
{
    public static IReadOnlyList<PluginEntry> Of(IProject project)
    {
        var owners = OwnersOfTypes(project.AssetManager.GetAssets().Select(asset => asset.GetType()));
        if (project is not TT_Lab.Project.Project own)
        {
            return owners;
        }

        return owners.Concat(ProjectPlugins.BeyondAssets(own).Select(need => PluginLoader.Find(need.Id)).OfType<PluginEntry>())
            .Where(entry => entry.State == PluginState.Loaded).Distinct().OrderBy(entry => entry.Id, StringComparer.Ordinal).ToList();
    }

    // The build cache knows the project by its assets: the open project's when they're its
    public static IReadOnlyList<PluginEntry> Of(AssetManager assets)
    {
        return ProjectContext.Current is { } project && ReferenceEquals(project.AssetManager, assets)
            ? Of(project)
            : OwnersOfTypes(assets.GetAssets().Select(asset => asset.GetType()));
    }

    // The loaded plugins whose load contexts hold the types
    public static IReadOnlyList<PluginEntry> OwnersOfTypes(IEnumerable<Type> types)
    {
        return types.Where(type => type.Assembly != typeof(PluginNeeds).Assembly).Distinct().Select(PluginLoader.OwnerOf).OfType<PluginEntry>().Distinct()
            .OrderBy(entry => entry.Id, StringComparer.Ordinal).ToList();
    }

    // What the build cache's files were built with of the plugins: each needed plugin's ID, version and core part's module version ID
    public static string Fingerprint(IEnumerable<PluginEntry> plugins)
    {
        return string.Join(";", plugins.Select(entry => $"{entry.Id}@{entry.Manifest?.Version}@{entry.CoreAssembly?.ManifestModule.ModuleVersionId:N}"));
    }
}
