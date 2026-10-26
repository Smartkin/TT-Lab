using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TT_Lab.Mods.Export;
using TT_Lab.Project;
using TT_Lab.Util;

namespace TT_Lab.Plugins;

// What exporting a mod takes of the plugins (ModProviders.PluginParts): every plugin with a core part the open project needs (the owners of its
// assets' types, the ones it marks as needed and the ones its mods carry) at the version loaded, which wrote what the project has of its
// types: an install loads the newest version its mods carry (the mods design's decision 16), so the mod carries the one its data was made
// with, even of a plugin a mod it depends on carries. One TT Lab hasn't loaded (which the project's opening refuses) goes at the version
// needed, which Find has no part of: the export's gate refuses the mod naming it. Find gives a loaded plugin's core part, its plugin.json
// without the editor part and the files under core/, by the SHA-256 consents are bound to
internal sealed class PluginParts : IModPluginParts
{
    public IReadOnlyList<(string Id, string Version)> Required(IProject project)
    {
        var required = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var owner in PluginNeeds.OwnersOfTypes(project.AssetManager.GetAssets().Select(asset => asset.GetType())).Where(owner => owner.HasCore))
        {
            required[owner.Id] = owner.Manifest!.Version;
        }

        if (project is not TT_Lab.Project.Project own)
        {
            return Ordered(required);
        }

        // What the project's file records for assets is what they were when it was written, the assets loaded say what they are now
        var beyondAssets = ProjectPlugins.BeyondAssets(own).Select(need => need.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var need in ProjectPlugins.NeedsOf(own).Where(need => !required.ContainsKey(need.Id)))
        {
            if (PluginLoader.Find(need.Id) is { State: PluginState.Loaded, Manifest: { } manifest } loaded && ProjectPlugins.Satisfies(manifest.Version, need.Version))
            {
                // An editor part alone is TT Lab's, a mod carries nothing of it
                if (beyondAssets.Contains(need.Id) && loaded.HasCore)
                {
                    required[need.Id] = manifest.Version;
                }

                continue;
            }

            required[need.Id] = need.Version;
        }

        return Ordered(required);
    }

    public CorePart? Find(string id, string version)
    {
        if (PluginLoader.Find(id) is not { State: PluginState.Loaded, Manifest: { Core: not null } manifest } entry || manifest.Version != version)
        {
            return null;
        }

        return Of(entry.Folder, manifest);
    }

    // The core part of a plugin's folder: its files under core/, the manifest without its editor part and their SHA-256
    internal static CorePart Of(string folder, PluginManifest manifest)
    {
        var core = Path.Combine(folder, PluginManifest.CoreFolder);
        var files = Directory.Exists(core) ? FileListing.OfFolder(core) : [];
        var json = manifest.CorePartBytes();
        var sha256 = PluginPackage.CorePartSha256Of(manifest, files.Select(file => ($"{PluginManifest.CoreFolder}/{file.Path}", file.Length, file.Sha256)));
        var parts = files.OrderBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => new CorePartFile($"{PluginManifest.CoreFolder}/{file.Path}", Path.Combine(core, file.Path.Replace('/', Path.DirectorySeparatorChar)))).ToList();
        return new CorePart(manifest.Id, manifest.Version, manifest.PluginApi, sha256, new UTF8Encoding(false).GetString(json), parts);
    }

    private static List<(string Id, string Version)> Ordered(Dictionary<string, string> required)
    {
        return required.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)).ToList();
    }
}
