using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;

namespace TT_Lab.Mods;

/// <summary>
/// What a mod's folder (its package extracted) may have, checked before a project or an install reads anything of it: mods are anyone's
/// files. Its packages are its own (<c>&lt;id&gt;</c>, then <c>&lt;id&gt;.&lt;name&gt;</c>), every asset of its packages is one of them, what it
/// extends is the game's or a mod's it depends on, and its overrides are of the game's assets or of the mods' it depends on, kept in its own
/// package's folder under their package's name, their data files next to them
/// </summary>
public static class ModFiles
{
    private const string AssetsFolder = "assets";

    // A mod broken all over says so without listing every file
    private const int MostProblems = 20;

    /// <summary>
    /// Everything wrong with the mod's folder, none for a mod TT Lab reads
    /// </summary>
    /// <param name="dependencyPackages">The packages of the mods it depends on, directly or through others</param>
    /// <param name="expectedId">The ID the mod is installed as (a project's file lists it so), none when anything goes</param>
    public static IReadOnlyList<string> Validate(string folder, ModManifest manifest, IReadOnlyCollection<string> dependencyPackages, string? expectedId = null)
    {
        var problems = new Problems();
        if (expectedId != null && manifest.Id != expectedId)
        {
            problems.Add($"Its manifest names it {manifest.Id}, it's installed as {expectedId}");
        }

        foreach (var problem in manifest.Validate())
        {
            problems.Add(problem);
        }

        var assets = Path.Combine(folder, AssetsFolder);
        if (!Directory.Exists(assets))
        {
            problems.Add($"It has no {AssetsFolder} folder");
            return problems.List;
        }

        var packages = manifest.Packages.ToHashSet(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(assets))
        {
            problems.Add($"{Relative(folder, file)} is in no package's folder");
        }

        foreach (var directory in Directory.EnumerateDirectories(assets).Order(StringComparer.Ordinal))
        {
            var package = Path.GetFileName(directory);
            if (!packages.Contains(package))
            {
                problems.Add($"{Relative(folder, directory)} is the folder of a package its manifest doesn't have");
                continue;
            }

            CheckPackage(folder, directory, package, manifest.Id, dependencyPackages, problems);
        }

        foreach (var package in packages.Where(package => !Directory.Exists(Path.Combine(assets, package))).Order(StringComparer.Ordinal))
        {
            problems.Add($"It has no folder of its package {package}");
        }

        return problems.List;
    }

    private static void CheckPackage(string folder, string directory, string package, string id, IReadOnlyCollection<string> dependencyPackages, Problems problems)
    {
        var packageFile = Path.Combine(directory, $"{package}.json");
        if (!File.Exists(packageFile))
        {
            problems.Add($"Its package {package} has no {package}.json");
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (file.EndsWith(OverrideFile.Extension, StringComparison.OrdinalIgnoreCase))
            {
                CheckOverride(folder, file, package, id, dependencyPackages, problems);
            }
            else if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                CheckAsset(folder, file, package, file == packageFile, dependencyPackages, problems);
            }
        }
    }

    // An asset's metadata: of a type TT Lab makes assets of, its URI and its Package of the package whose folder it's in, extending the game's
    // packages or the mods' it depends on
    private static void CheckAsset(string folder, string file, string package, bool isPackageFile, IReadOnlyCollection<string> dependencyPackages, Problems problems)
    {
        var name = Relative(folder, file);
        Header header;
        try
        {
            header = Header.Read(file);
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException)
        {
            problems.Add($"{name} can't be read: {exception.Message}");
            return;
        }

        var type = TypeKeys.ResolveAsset(header.Type);
        if (type == null)
        {
            problems.Add(header.Type == null ? $"{name} names no asset type" : $"{name} names the asset type {header.Type}, which isn't one TT Lab makes assets of");
            return;
        }

        if (isPackageFile)
        {
            if (type != typeof(Package) || header.Uri != $"{AssetLinks.UriPrefix}{package}")
            {
                problems.Add($"{name} isn't the package file of {package}");
            }

            return;
        }

        if (type == typeof(Package) || type == typeof(Folder))
        {
            problems.Add($"{name} is a {type.Name.ToLowerInvariant()} inside the package {package}");
            return;
        }

        if (header.Uri == null || !header.Uri.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) || new LabURI(header.Uri).GetPackageName() != package)
        {
            problems.Add($"{name} is the asset {header.Uri ?? "of no URI"}, which isn't of its package {package}");
        }
        else if (header.Package != $"{AssetLinks.UriPrefix}{package}")
        {
            problems.Add($"{name} says it's of the package {header.Package ?? "none"}, it's in {package}");
        }

        if (header.Extends != null && !RetailPackages.IsRetail(new LabURI(header.Extends)) && !IsPackageOf(header.Extends, dependencyPackages))
        {
            problems.Add($"{name} extends {header.Extends}, which is neither one of the game's packages nor a package of a mod it depends on");
        }
    }

    // An override of the game's assets or of the mods' it depends on, kept in the mod's own package's folder under its asset's package's name,
    // its data file a file next to it
    private static void CheckOverride(string folder, string file, string package, string id, IReadOnlyCollection<string> dependencyPackages, Problems problems)
    {
        var name = Relative(folder, file);
        OverrideFile @override;
        try
        {
            @override = OverrideFile.Read(file);
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException)
        {
            problems.Add($"{name} can't be read: {exception.Message}");
            return;
        }

        var target = @override.Asset.GetPackageName();
        if (!RetailPackages.IsRetail(@override.Asset) && !dependencyPackages.Contains(target))
        {
            problems.Add($"{name} overrides {@override.Asset}, which is neither the game's nor a mod's it depends on");
        }
        else
        {
            var expected = Path.Combine(folder, AssetsFolder, id, target) + Path.DirectorySeparatorChar;
            if (package != id || !file.StartsWith(expected, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{name} overrides {@override.Asset}, its override goes under {AssetsFolder}/{id}/{target}");
            }
        }

        if (TypeKeys.ResolveAsset(@override.Type) == null)
        {
            problems.Add($"{name} overrides {@override.Asset} as {@override.Type}, which isn't a type TT Lab makes assets of");
        }

        if (@override.Data is { } data)
        {
            if (data.File.Length == 0 || data.File is "." or ".." || data.File.IndexOfAny(['/', '\\']) >= 0 || Path.GetFileName(data.File) != data.File)
            {
                problems.Add($"{name} names its data file {data.File}, which isn't a file next to it");
            }
            else if (!File.Exists(Path.Combine(Path.GetDirectoryName(file)!, data.File)))
            {
                problems.Add($"{name} names its data file {data.File}, which isn't there");
            }
        }
    }

    private static bool IsPackageOf(string uri, IReadOnlyCollection<string> packages)
    {
        return uri.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) && packages.Contains(new LabURI(uri).GetPackageName());
    }

    private static string Relative(string folder, string path) => Path.GetRelativePath(folder, path).Replace('\\', '/');

    private sealed class Problems
    {
        private readonly List<string> _list = [];
        private int _more;

        public IReadOnlyList<string> List => _more == 0 ? _list : [.._list, $"and {_more} more"];

        public void Add(string problem)
        {
            if (_list.Count < MostProblems)
            {
                _list.Add(problem);
            }
            else
            {
                _more++;
            }
        }
    }

    // What an asset's metadata says of where it is: its type, URI, package and the package it extends, read without the rest of it
    private sealed record Header(string? Type, string? Uri, string? Package, string? Extends)
    {
        public static Header Read(string file)
        {
            using var reader = new JsonTextReader(File.OpenText(file)) { DateParseHandling = DateParseHandling.None };
            if (!reader.Read() || reader.TokenType != JsonToken.StartObject)
            {
                throw new InvalidDataException("it isn't a JSON object");
            }

            string? type = null, uri = null, package = null, extends = null;
            while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
            {
                var property = (string)reader.Value!;
                reader.Read();
                switch (property)
                {
                    case "Type":
                        type = TextOf(reader);
                        break;
                    case "URI":
                        uri = LinkOf(reader);
                        break;
                    case "Package":
                        package = LinkOf(reader);
                        break;
                    case "Extends":
                        extends = LinkOf(reader);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return new Header(type, uri, package, extends);
        }

        // A text value, none for any other (passed over whole: an object's properties aren't the asset's)
        private static string? TextOf(JsonTextReader reader)
        {
            if (reader.TokenType == JsonToken.String)
            {
                return (string)reader.Value!;
            }

            reader.Skip();
            return null;
        }

        // A URI as assets keep them, {"_uri": "res://..."}, or as plain text
        private static string? LinkOf(JsonTextReader reader)
        {
            switch (reader.TokenType)
            {
                case JsonToken.String:
                    return (string)reader.Value!;
                case JsonToken.StartObject:
                    string? uri = null;
                    while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                    {
                        var name = (string)reader.Value!;
                        reader.Read();
                        if (name == "_uri" && reader.TokenType == JsonToken.String)
                        {
                            uri = (string)reader.Value!;
                        }
                        else
                        {
                            reader.Skip();
                        }
                    }

                    return uri;
                default:
                    reader.Skip();
                    return null;
            }
        }
    }
}
