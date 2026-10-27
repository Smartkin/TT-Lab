using System;
using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Mods;

// What a mod package (.ttmod, a zip) holds, all of it named by its manifest: manifest.json, preview.png when it names a preview,
// assets/<package>/ of each of its packages (with <package>.json, the package's file), plugins/<id>/ of each plugin it carries (with its
// plugin.json) and the engine changes' files in engine/. Entries are named with '/' between their folders, a folder's own entry ends with
// one; anything else is refused: names Windows can't extract, names going up or absolute, longer than the export allows, two entries named
// alike but for their case
internal static class ModPackageLayout
{
    public const string ManifestEntry = ModManifest.FileName;
    public const string PreviewEntry = "preview.png";
    public const string AssetsFolder = "assets/";
    public const string PluginsFolder = "plugins/";
    public const string EngineFolder = "engine/";
    public const string PluginFile = "plugin.json";
    public const int MostEntryLength = 200;

    public static string PackageFileOf(string package) => $"{AssetsFolder}{package}/{package}.json";

    public static string PluginFileOf(string pluginId) => $"{ModPlugin.FolderOf(pluginId)}/{PluginFile}";

    // Why the entry can't be in a package of the manifest, none when it can
    public static string? WhyNot(ModManifest manifest, string entry)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (WhyNotName(entry) is { } whyNotName)
        {
            return $"The entry {entry} {whyNotName}";
        }

        var isFolder = entry.EndsWith('/');
        if (entry == ManifestEntry || entry == PreviewEntry && manifest.Preview == PreviewEntry)
        {
            return null;
        }

        if (Under(entry, AssetsFolder) is { } inAssets)
        {
            return inAssets.Length == 0 && isFolder || manifest.Packages.Contains(FirstPart(inAssets, out var inPackage), StringComparer.Ordinal) && (inPackage.Length > 0 || isFolder)
                ? null
                : $"The entry {entry} isn't in a folder of one of the mod's packages ({string.Join(", ", manifest.Packages)})";
        }

        if (Under(entry, PluginsFolder) is { } inPlugins)
        {
            return inPlugins.Length == 0 && isFolder || manifest.Plugins.Any(plugin => plugin.Id == FirstPart(inPlugins, out var inPlugin) && (inPlugin.Length > 0 || isFolder))
                ? null
                : $"The entry {entry} isn't in the folder of a plugin the mod carries";
        }

        if (manifest.Engine != null && (entry == EngineFolder || manifest.Engine.Files.Contains(entry, StringComparer.Ordinal)))
        {
            return null;
        }

        return $"The entry {entry} isn't part of a mod package: it has {ManifestEntry}, {PreviewEntry}, the folders of its packages under {AssetsFolder}, " +
               $"of its plugins under {PluginsFolder} and its engine changes' files under {EngineFolder}, as its manifest names them";
    }

    // The entries a package of the manifest has to have
    public static IReadOnlyList<string> RequiredEntries(ModManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var required = new List<string> { ManifestEntry };
        if (manifest.Preview == PreviewEntry)
        {
            required.Add(PreviewEntry);
        }

        required.AddRange(manifest.Packages.Select(PackageFileOf));
        required.AddRange(manifest.Plugins.Select(plugin => PluginFileOf(plugin.Id)));
        if (manifest.Engine != null)
        {
            required.AddRange(manifest.Engine.Files);
        }

        return required;
    }

    // Every problem of a package's entries, none when it's laid out as its manifest says
    public static IReadOnlyList<string> Check(ModManifest manifest, IEnumerable<string> entries)
    {
        var problems = new List<string>();
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (seen.TryGetValue(entry, out var other))
            {
                problems.Add(other == entry ? $"The entry {entry} is there twice" : $"The entries {other} and {entry} differ only in their case");
                continue;
            }

            seen[entry] = entry;
            if (WhyNot(manifest, entry) is { } whyNot)
            {
                problems.Add(whyNot);
            }
        }

        problems.AddRange(RequiredEntries(manifest).Where(entry => !seen.TryGetValue(entry, out var found) || found != entry).Select(entry => $"The package has no {entry}"));
        return problems;
    }

    private static string? WhyNotName(string entry)
    {
        if (entry.Length == 0)
        {
            return "has no name";
        }

        if (entry.Length > MostEntryLength)
        {
            return $"is longer than {MostEntryLength} characters";
        }

        if (entry.Contains('\\'))
        {
            return "has a '\\', entries have '/' between their folders";
        }

        if (entry.StartsWith('/'))
        {
            return "is absolute";
        }

        if (entry.Any(character => character < ' ' || character is ':' or '*' or '?' or '"' or '<' or '>' or '|'))
        {
            return "has a character Windows refuses in a file's name";
        }

        var parts = (entry.EndsWith('/') ? entry[..^1] : entry).Split('/');
        if (parts.Any(part => part.Length == 0))
        {
            return "has an empty folder name";
        }

        if (parts.Any(part => part is "." or ".."))
        {
            return "has a folder named . or ..";
        }

        return parts.Any(part => part.EndsWith('.') || part.EndsWith(' ')) ? "has a name ending with a dot or a space, which Windows drops" : null;
    }

    private static string? Under(string entry, string folder) => entry.StartsWith(folder, StringComparison.Ordinal) ? entry[folder.Length..] : null;

    // The first folder's name and what's after it
    private static string FirstPart(string path, out string rest)
    {
        var slash = path.IndexOf('/');
        if (slash < 0)
        {
            rest = string.Empty;
            return path;
        }

        rest = path[(slash + 1)..];
        return path[..slash];
    }
}
