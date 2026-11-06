using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using TT_Lab.Assets;
using TT_Lab.Mods;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project;

/// <summary>
/// The game's own packages a project is made on (Global PS2, PS2, Global XBOX and XBOX), which a project shared without the game's assets
/// (a repository can't have them) doesn't have. Its packages need a version's when they link to its assets or depend on its packages,
/// TT Lab unpacks them from the game's files again the way creating the project did
/// </summary>
internal static class RetailAssets
{
    /// <summary>
    /// A version of the game: whether its packages are missing and whether the project's own packages need them, and the release it was made
    /// from, whose game files they're unpacked from again (none when the project has no record of it, any release then)
    /// </summary>
    internal sealed record Version(GamePlatform Platform, bool Missing, bool Required, ReleaseRecord? Release = null);

    /// <param name="ProjectName">The project's name, its own package's</param>
    /// <param name="Versions">The PS2 and Xbox versions</param>
    /// <param name="Problem">Why the project can't get them back, null when it can</param>
    internal sealed record Check(string ProjectName, IReadOnlyList<Version> Versions, string? Problem)
    {
        public bool IsMissingAny => Versions.Any(version => version.Missing);
    }

    public static string GlobalPackageName(GamePlatform platform) => RetailPackages.NameOf(platform, true);

    public static string PackageName(GamePlatform platform) => RetailPackages.NameOf(platform, false);

    private static bool HasPackage(string assets, string name) => File.Exists(Path.Combine(assets, name, $"{name}.json"));

    // TT Lab 1.x and the first builds of 2.0.0 named the game's packages after the project (Global PS2_<project>): those projects are made
    // again, unpacking the game's packages into one would give it a second copy of them. A package made in the project has its whole name as
    // its invariant name
    private static bool IsNamedAfterTheProject(string assets, string retail, string projectName)
    {
        var name = $"{retail}_{projectName}";
        var file = Path.Combine(assets, name, $"{name}.json");
        try
        {
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject package && package["InvariantName"] is JsonValue invariant
                   && invariant.TryGetValue<string>(out var invariantName) && invariantName == retail;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// What the project in the folder of the project file lacks of the game's packages and what its own packages need, each version with the
    /// release the project was made from (<see cref="Project.Releases"/>). The versions the project's mods install on are needed too
    /// </summary>
    public static Check Of(string projectFile, string projectName, IReadOnlyCollection<ReleaseRecord>? releases = null, IReadOnlyCollection<ProjectMod>? mods = null)
    {
        ReleaseRecord? ReleaseOf(GamePlatform platform) => releases?.FirstOrDefault(release => release.Platform == platform.ToString());

        var assets = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectFile))!, "assets");
        var platforms = new[] { GamePlatform.PS2, GamePlatform.Xbox };
        var missing = platforms.ToDictionary(platform => platform, platform => (Global: !HasPackage(assets, GlobalPackageName(platform)),
            Package: !HasPackage(assets, PackageName(platform))));
        if (!missing.Values.Any(pair => pair.Global || pair.Package))
        {
            return new Check(projectName, platforms.Select(platform => new Version(platform, false, false, ReleaseOf(platform))).ToList(), null);
        }

        if (RetailPackages.Names.FirstOrDefault(name => IsNamedAfterTheProject(assets, name, projectName)) is { } named)
        {
            return new Check(projectName, [], $"The project has the game's package {named} named after it, {named}_{projectName}, as TT Lab 1.x and the first builds of " +
                                              "2.0.0 named them. Create the project again from the game's files to use it with this version.");
        }

        foreach (var (platform, (global, package)) in missing)
        {
            if (global != package)
            {
                var (present, absent) = global ? (PackageName(platform), GlobalPackageName(platform)) : (GlobalPackageName(platform), PackageName(platform));
                return new Check(projectName, [], $"The project has the package {present} but not {absent}. Put {absent}'s folder back into the project's assets folder, or take " +
                                                  $"{present}'s out to have TT Lab unpack the {Describe(platform)} version's packages again.");
            }
        }

        if (!HasPackage(assets, projectName))
        {
            return new Check(projectName, [], $"The project has no package of its own, {projectName}, nor the game's packages.");
        }

        // Unpacking takes a minute and writes the project's file: not for a project its reading refuses
        if (WhyOfAnEarlierBuild(assets) is { } why)
        {
            return new Check(projectName, [], why);
        }

        var required = RequiredVersions(assets, projectName);
        required.UnionWith(ModVersions(Path.GetDirectoryName(Path.GetFullPath(projectFile))!, mods ?? []));
        return new Check(projectName, platforms.Select(platform => new Version(platform, missing[platform].Global, required.Contains(platform), ReleaseOf(platform))).ToList(),
            null);
    }

    private static string? WhyOfAnEarlierBuild(string assets)
    {
        return Directory.EnumerateDirectories(assets).Where(package => !RetailPackages.Names.Contains(Path.GetFileName(package)))
            .SelectMany(package => Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories)).Select(AssetFiles.WhyOfAnEarlierBuild).FirstOrDefault(why => why != null);
    }

    public static string Describe(GamePlatform platform) => platform == GamePlatform.Xbox ? "Xbox" : "PS2";

    // The versions the project's mods install on, of the ones whose files it has (the others are asked for before)
    private static IEnumerable<GamePlatform> ModVersions(string projectFolder, IReadOnlyCollection<ProjectMod> mods)
    {
        foreach (var mod in mods)
        {
            ModManifest manifest;
            try
            {
                manifest = Project.ReadModManifest(Path.Combine(projectFolder, Project.ModsFolder, mod.Id), mod);
            }
            catch (ProjectException)
            {
                continue;
            }

            foreach (var release in manifest.Releases)
            {
                if (Enum.TryParse<GamePlatform>(release.Platform, out var platform))
                {
                    yield return platform;
                }
            }
        }
    }

    // The versions whose packages the project's own packages link to: a URI of an asset in one, or a package depending on one. The
    // project's own package depends on every one of them whatever it has
    private static HashSet<GamePlatform> RequiredVersions(string assets, string projectName)
    {
        var prefixes = new[] { GamePlatform.PS2, GamePlatform.Xbox }
            .SelectMany(platform => new[] { RetailPackages.UriOf(platform, true), RetailPackages.UriOf(platform, false) }.Select(uri => (Platform: platform, Uri: uri.ToString())))
            .ToList();
        var retail = prefixes.Select(prefix => prefix.Uri[AssetLinks.UriPrefix.Length..]).ToHashSet(StringComparer.Ordinal);
        var ownPackageFile = Path.Combine(assets, projectName, $"{projectName}.json");
        var required = new HashSet<GamePlatform>();
        foreach (var package in Directory.EnumerateDirectories(assets).Where(directory => !retail.Contains(Path.GetFileName(directory))))
        {
            foreach (var file in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
            {
                if (required.Count == prefixes.Select(prefix => prefix.Platform).Distinct().Count())
                {
                    return required;
                }

                if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(ownPackageFile), StringComparison.Ordinal))
                {
                    continue;
                }

                var text = ReadLinks(file);
                if (text == null)
                {
                    continue;
                }

                foreach (var (platform, uri) in prefixes)
                {
                    if (LinksTo(text, uri))
                    {
                        required.Add(platform);
                    }
                }
            }
        }

        return required;
    }

    // A URI of the package or of an asset in it, not one of another package whose name starts the same way
    private static bool LinksTo(string text, string packageUri)
    {
        for (var index = text.IndexOf(packageUri, StringComparison.Ordinal); index >= 0; index = text.IndexOf(packageUri, index + 1, StringComparison.Ordinal))
        {
            var end = index + packageUri.Length;
            if (end >= text.Length || text[end] is '/' or '"' or '\'')
            {
                return true;
            }
        }

        return false;
    }

    // The text that can have links: JSON, scripts, a model file's JSON. Pictures and sounds have none. An override of a game's asset names
    // the asset it overrides and links to what its values do, a data file in place of the asset's is read like the asset's would be
    private static string? ReadLinks(string file)
    {
        var extension = Path.GetExtension(file).ToLowerInvariant();
        try
        {
            return extension switch
            {
                ".json" or ".data" or ".lab" or Assets.Overrides.OverrideFile.Extension => File.ReadAllText(file),
                ".tlm" => string.Join('\n', AssetLinks.UrisInModelFile(file)),
                _ => null
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"Couldn't read {file}: {exception.Message}", Log.LogType.Warning);
            return null;
        }
    }

    /// <summary>
    /// Whether the folder has the game's files of the version the way creating a project takes them: the PS2 disc's SYSTEM.CNF, the
    /// Xbox disc's default.xbe
    /// </summary>
    public static bool IsDisc(GamePlatform platform, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return false;
        }

        var file = platform == GamePlatform.Xbox ? "default.xbe" : "system.cnf";
        return Directory.EnumerateFiles(folder).Any(path => string.Equals(Path.GetFileName(path), file, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Why the folder won't do for the version's game files, none when it will: it doesn't have them, or they're another release than the one
    /// the project was made from. Only the release is looked at (its executable read): whether they're its files is known once they're read
    /// for unpacking, which refuses other files of the release
    /// </summary>
    public static string? WhyNotDisc(GamePlatform platform, string? folder, ReleaseRecord? release)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return "No folder is given.";
        }

        if (!IsDisc(platform, folder))
        {
            return $"The folder doesn't have the {(platform == GamePlatform.Xbox ? "Xbox disc's default.xbe" : "PS2 disc's SYSTEM.CNF")}.";
        }

        if (release == null)
        {
            return null;
        }

        try
        {
            return RetailReleases.WhyNotTheProjects(release, RetailReleases.Detect(platform, folder), folder);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return $"The {Describe(platform)} game files in {folder} aren't {release.Name}'s, which the project was made from: {exception.Message}";
        }
    }

    /// <summary>
    /// Where each missing version is unpacked from without asking: the folder of the game's files the preferences have, when it has them, of
    /// the release the project was made from
    /// </summary>
    public static Dictionary<GamePlatform, string> FromPreferences(Check check, Func<GamePlatform, string?> preferred)
    {
        return check.Versions.Where(version => version.Missing && WhyNotDisc(version.Platform, preferred(version.Platform), version.Release) == null)
            .ToDictionary(version => version.Platform, version => preferred(version.Platform)!);
    }

    /// <summary>
    /// Whether the folders do without asking: every version the project's packages need, at least one when they need none
    /// </summary>
    public static bool Suffice(Check check, IReadOnlyDictionary<GamePlatform, string> folders)
    {
        var required = check.Versions.Where(version => version.Missing && version.Required).ToList();
        return required.Count > 0 ? required.All(version => folders.ContainsKey(version.Platform)) : folders.Count > 0;
    }
}
