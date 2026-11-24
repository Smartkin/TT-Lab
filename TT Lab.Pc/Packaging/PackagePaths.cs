using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Project;

namespace TT_Lab.Pc.Packaging;

// Where an asset of the game comes from, what its entry's name goes by when several entries want the same: the global package's first, then the levels'
// package's, then the levels' own in the order of their paths, then other packages'
internal readonly record struct Origin(int Rank, string Level) : IComparable<Origin>
{
    private const string LevelsFolder = "levels";

    public static Origin Of(LabURI uri)
    {
        if (!RetailPackages.IsRetail(uri))
        {
            return new Origin(3, string.Empty);
        }

        if (RetailPackages.IsGlobal(uri))
        {
            return new Origin(0, string.Empty);
        }

        return LevelOf(uri) is { } level ? new Origin(2, level) : new Origin(1, string.Empty);
    }

    // The path of the level whose folder an asset of the game is in (res://PS2/levels/earth/hub/beach/Texture/Sand is of earth/hub/beach)
    private static string? LevelOf(LabURI uri)
    {
        var folders = uri.GetFilePathInPackage().Split('/');
        if (!folders[0].Equals(LevelsFolder, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // The type's folder at the end, a layout's in it
        var level = folders[1..^(folders[^1].StartsWith("Layout_", StringComparison.Ordinal) ? 2 : 1)];
        return level.Length > 0 ? string.Join('/', level) : null;
    }

    public int CompareTo(Origin other)
    {
        var rank = Rank.CompareTo(other.Rank);
        return rank != 0 ? rank : string.CompareOrdinal(Level, other.Level);
    }
}

// The paths assets' entries have in the package, by the asset and the level: the path as no level has it, and what a level has otherwise (a version of it)
internal sealed class PackagePaths
{
    private readonly Dictionary<string, string> _paths = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Uri, string Level), string> _versions = new();

    public string? this[LabURI uri, string? level]
    {
        get
        {
            if (level != null && _versions.TryGetValue((uri, level), out var version))
            {
                return version;
            }

            return _paths.GetValueOrDefault(uri);
        }
    }

    public string? this[string uri, string? level] => level != null && _versions.TryGetValue((uri, level), out var version) ? version : _paths.GetValueOrDefault(uri);

    public void Set(string uri, string? level, string path)
    {
        if (level == null)
        {
            _paths[uri] = path;
        }
        else if (_paths.GetValueOrDefault(uri) == path)
        {
            _versions.Remove((uri, level));
        }
        else
        {
            _versions[(uri, level)] = path;
        }
    }

    public IEnumerable<(string Uri, string? Level, string Path)> All()
    {
        return _paths.Select(path => (path.Key, (string?)null, path.Value)).Concat(_versions.Select(version => (version.Key.Uri, (string?)version.Key.Level, version.Value)));
    }
}

// An asset as a level has it (as no level does: no level), what it holds and the names its entry can have, the first one free is taken
internal sealed record AssetContent(string Uri, string? Level, Content Content, string Kind, string Stem, string Extension, Origin Origin)
{
    // The paths next to one that are the entry's too, which nothing else can have either: a graph's starter, a spoken sound's languages
    public Func<string, IEnumerable<string>> Beside { get; init; } = _ => [];
}

// What's already there that contents are given paths over
internal interface IBasePaths
{
    // The path an asset has in a level
    string? PathOf(string uri, string? level);

    // The hash of what's at a path
    string? HashOf(string path);

    // Where a content of a kind is
    string? PathOfContent(string kind, string hash);

    bool HasPath(string path);
}

// Names entries: which paths are taken (whatever their case, so a package extracts on every system) and which path the contents of a kind get
internal sealed class PathBook(IBasePaths? packageBase)
{
    private readonly Dictionary<string, string> _taken = new(StringComparer.OrdinalIgnoreCase);

    // Takes a path of its own that nothing else is to have, the path something else has already (in another case, maybe) when it can't
    public string? Take(string path) => _taken.TryAdd(path, path) ? null : _taken[path];

    // Gives every content a path. Contents of a shared kind have one path wherever they're the same; of the others an asset's contents are its own, and
    // one path while they're the same. What the base package has keeps its path where it can
    public void Assign(IEnumerable<AssetContent> contents, bool shared, PackagePaths paths, IBasePaths? over = null)
    {
        over ??= packageBase;
        var ordered = contents.OrderBy(content => content.Origin).ThenBy(content => content.Uri, StringComparer.Ordinal).ThenBy(content => content.Level, StringComparer.Ordinal).ToList();
        var given = new Dictionary<AssetContent, string>(ReferenceEqualityComparer.Instance);
        var pathOfContent = new Dictionary<string, string>(StringComparer.Ordinal);
        if (over != null)
        {
            KeepBase(over, ordered, shared, given, pathOfContent);
        }

        var main = MainContents(ordered);
        foreach (var content in ordered)
        {
            if (given.ContainsKey(content))
            {
                continue;
            }

            var key = KeyOf(content, shared);
            if (!pathOfContent.TryGetValue(key, out var path))
            {
                path = NewPath(content, main[content.Uri] == content.Content.Hash, over);
                pathOfContent[key] = path;
            }

            given[content] = path;
        }

        // An asset's own path is the one most levels have it at, the others are those levels' versions
        foreach (var asset in ordered.GroupBy(content => content.Uri, StringComparer.Ordinal))
        {
            paths.Set(asset.Key, null, asset.GroupBy(content => given[content], StringComparer.Ordinal).MaxBy(path => path.Count())!.Key);
            foreach (var content in asset.Where(content => content.Level != null))
            {
                paths.Set(content.Uri, content.Level, given[content]);
            }
        }
    }

    // A context starts with the path it has in the base. Where all of a path's are the same now they keep it, else the ones that are what the base has
    // (or most of them, when none is) do and the others get paths of their own; what the base has under another path of the kind takes that one
    private void KeepBase(IBasePaths package, IReadOnlyList<AssetContent> ordered, bool shared, Dictionary<AssetContent, string> given, Dictionary<string, string> pathOfContent)
    {
        // What each of the base's paths holds now
        var held = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in ordered.Select(content => (Content: content, Path: package.PathOf(content.Uri, content.Level))).Where(entry => entry.Path != null)
                     .GroupBy(entry => entry.Path!, entry => entry.Content, StringComparer.Ordinal))
        {
            var groups = path.GroupBy(content => content.Content.Hash, StringComparer.Ordinal).ToList();
            var keeper = groups.FirstOrDefault(group => group.Key == package.HashOf(path.Key)) ?? groups.OrderByDescending(group => group.Count()).First();
            held[path.Key] = keeper.Key;
            foreach (var content in keeper)
            {
                given[content] = path.Key;
            }

            foreach (var kept in keeper.First().Beside(path.Key).Append(path.Key))
            {
                _taken.TryAdd(kept, kept);
            }

            if (shared)
            {
                pathOfContent.TryAdd(keeper.Key, path.Key);
            }
            else
            {
                foreach (var uri in keeper.Select(content => content.Uri).Distinct())
                {
                    pathOfContent.TryAdd($"{uri}\n{keeper.Key}", path.Key);
                }
            }
        }

        if (!shared)
        {
            return;
        }

        foreach (var content in ordered.Where(content => !given.ContainsKey(content)))
        {
            if (package.PathOfContent(content.Kind, content.Content.Hash) is { } same && held.GetValueOrDefault(same, content.Content.Hash) == content.Content.Hash)
            {
                pathOfContent.TryAdd(content.Content.Hash, same);
            }
        }
    }

    // What most levels have of each asset, the first of them when several have as many: that one is the asset's, the others are versions of it
    private static Dictionary<string, string> MainContents(IEnumerable<AssetContent> ordered)
    {
        return ordered.GroupBy(content => content.Uri, StringComparer.Ordinal)
            .ToDictionary(asset => asset.Key, asset => asset.GroupBy(content => content.Content.Hash, StringComparer.Ordinal).MaxBy(group => group.Count())!.Key, StringComparer.Ordinal);
    }

    private static string KeyOf(AssetContent content, bool shared) => shared ? content.Content.Hash : $"{content.Uri}\n{content.Content.Hash}";

    private string NewPath(AssetContent content, bool isMain, IBasePaths? over)
    {
        foreach (var candidate in Candidates(content, isMain, over != null))
        {
            var paths = content.Beside(candidate).Append(candidate).ToList();
            if (paths.Any(path => _taken.ContainsKey(path) || over?.HasPath(path) == true))
            {
                continue;
            }

            foreach (var path in paths)
            {
                _taken[path] = path;
            }

            return candidate;
        }

        throw new InvalidOperationException("Every name is taken");
    }

    private static IEnumerable<string> Candidates(AssetContent content, bool isMain, bool isOver)
    {
        // What a mod makes of the game's assets in a level alone goes under the mods' folder, its own assets are under their packages'
        var isSplit = isOver && content.Origin.Rank < 3;
        var stem = isSplit ? $"{PcFormat.SplitFolder}/{content.Stem}" : content.Stem;
        // A version is named after the first level having it, whether or not the plain name is free, and so is what a mod makes of one level's asset
        if (isMain && !(isSplit && (content.Origin.Level.Length > 0 || content.Level != null)))
        {
            yield return stem + content.Extension;
        }

        // An asset of a level's folder is that level's whichever levels have it
        var level = content.Origin.Level.Length > 0 ? content.Origin.Level : content.Level ?? string.Empty;
        var named = level.Length == 0 ? stem : $"{stem}_{level.Replace('/', '_')}";
        if (level.Length > 0)
        {
            yield return named + content.Extension;
        }

        for (var number = 2; ; number++)
        {
            yield return $"{named}_{number}{content.Extension}";
        }
    }
}

// What assets' entries are called
internal static class EntryNames
{
    private const string Scheme = "res://";
    private const string Forbidden = "\\:*?\"<>|";

    private static readonly HashSet<string> Devices =
        new(Enumerable.Range(1, 9).SelectMany(number => new[] { $"COM{number}", $"LPT{number}" }).Concat(["CON", "PRN", "AUX", "NUL"]), StringComparer.OrdinalIgnoreCase);

    // The path of an asset's entry without its extension: the game's assets by their kind and name, the disc's own files by their path on the disc, other
    // packages' assets by their URI, under their package's folder
    public static string StemOf(IAsset asset, string kind)
    {
        if (!RetailPackages.IsRetail(asset.URI))
        {
            return PathOf(asset.URI);
        }

        // The folders of the package are the disc's, the file's name is the asset's without the variation
        if (kind == PcKinds.DiscFile)
        {
            return $"{asset.URI.GetFilePathInPackage()}/{Clean(asset.InvariantName)}";
        }

        var name = PathOf(asset.URI);
        return $"{kind}/{name[(name.LastIndexOf('/') + 1)..]}";
    }

    // A spoken sound's, in its language's folder: {language} stands for it
    public static string StemOfSpoken(IAsset asset, string kind)
    {
        var name = PathOf(asset.URI);
        name = name[(name.LastIndexOf('/') + 1)..];
        if (RetailPackages.IsRetail(asset.URI))
        {
            return $"{kind}/{PcKinds.LanguageInPath}/{name}";
        }

        // The type's folder is the kind's, whichever language the asset is of
        var folders = PathOf(asset.URI).Split('/')[..^1].Select(folder => folder == asset.GetType().Name ? kind : folder);
        return $"{string.Join('/', folders)}/{PcKinds.LanguageInPath}/{name}";
    }

    // Why a URI can't be a path, none when it can
    public static string? WhyNotPath(string uri) => FoldersOf(uri).All(IsName) ? null : "its URI leads out of its package";

    // A URI as a path that extracts on every system: an empty folder in it leads nowhere, and nothing leads out of the package
    public static string PathOf(string uri)
    {
        return WhyNotPath(uri) == null ? string.Join('/', FoldersOf(uri).Select(Clean)) : throw new InvalidOperationException($"{uri} leads out of the package");
    }

    // One name in a folder as it is
    public static bool IsPlain(string name) => IsName(name) && Clean(name) == name;

    private static string[] FoldersOf(string uri)
    {
        var path = uri.StartsWith(Scheme, StringComparison.Ordinal) ? uri[Scheme.Length..] : uri;
        return path.Split('/', StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool IsName(string name) => name.TrimEnd('.', ' ').Length > 0;

    private static string Clean(string name)
    {
        var clean = new string(name.Select(character => character < ' ' || Forbidden.Contains(character) ? '_' : character).ToArray());
        if (clean.EndsWith('.') || clean.EndsWith(' '))
        {
            clean = clean[..^1] + '_';
        }

        // A device's name is the device whatever its extension
        var stem = clean.Split('.')[0];
        return Devices.Contains(stem.TrimEnd(' ')) ? $"{stem}_{clean[stem.Length..]}" : clean;
    }

    // A path with a language's name in place of {language}, and the other way round: the language's folder is the last one
    public static string WithLanguage(string path, string language) => path.Replace($"/{PcKinds.LanguageInPath}/", $"/{language}/", StringComparison.Ordinal);

    public static string? WithoutLanguage(string path, string language)
    {
        var folders = path.Split('/');
        if (folders.Length < 2 || folders[^2] != language)
        {
            return null;
        }

        folders[^2] = PcKinds.LanguageInPath;
        return string.Join('/', folders);
    }
}
