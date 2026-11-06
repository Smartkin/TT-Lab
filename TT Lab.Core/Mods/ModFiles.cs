using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using TT_Lab.Assets;
using TT_Lab.Assets.Chunks;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;

namespace TT_Lab.Mods;

/// <summary>
/// What a mod's folder (its package extracted) may have, checked before a project or an install reads anything of it: mods are anyone's
/// files. Its packages are its own (<c>&lt;id&gt;</c>, then <c>&lt;id&gt;.&lt;name&gt;</c>), every asset of its packages is one of them where its
/// URI says, what it extends is the game's or a mod's it depends on, and its overrides are of the game's assets or of the mods' it depends on,
/// kept in its own package's folder under their package's name, their data files next to them
/// </summary>
internal static class ModFiles
{
    private const string AssetsFolder = "assets";
    private const string JsonExtension = ".json";

    private static readonly char[] BadNameCharacters = [':', ..Path.GetInvalidFileNameChars()];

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
            else if (file.EndsWith(JsonExtension, StringComparison.OrdinalIgnoreCase))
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
        else
        {
            if (header.Package != $"{AssetLinks.UriPrefix}{package}")
            {
                problems.Add($"{name} says it's of the package {header.Package ?? "none"}, it's in {package}");
            }

            CheckPlace(folder, file, package, header.Uri, header, problems);
        }

        if (type == typeof(LevelChunk))
        {
            CheckElements(name, file, problems);
        }

        if (header.Extends != null && !RetailPackages.IsRetail(new LabURI(header.Extends)) && !IsPackageOf(header.Extends, dependencyPackages))
        {
            problems.Add($"{name} extends {header.Extends}, which is neither one of the game's packages nor a package of a mod it depends on");
        }
    }

    // What a chunk's file keeps: its elements' URIs are made of the chunk's and their names, which is all reading one takes from the file
    private static void CheckElements(string name, string file, Problems problems)
    {
        try
        {
            ChunkDocument.Parse(File.ReadAllText(file));
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or JsonException)
        {
            problems.Add($"{name} can't be read: {exception.Message}");
        }
    }

    // Where an asset's files are is made of its URI and name (SerializableAsset.LoadPath, its data file next to its metadata), the project's
    // override of it goes where its URI puts it in the project's package (OverrideStore.PathOf) and a chunk is built at its path: its URI is
    // the place of its file in its package's folder (folders can be named in another case, DirectoryCase), its name the URI's last part and
    // its paths folders' names, so nothing of a mod leads out of its folder, the project's or a build's (a URI climbing out with "..")
    private static void CheckPlace(string folder, string file, string package, string uri, Header header, Problems problems)
    {
        var name = Relative(folder, file);
        var place = Path.GetRelativePath(Path.Combine(folder, AssetsFolder, package), file).Replace('\\', '/');
        var placeUri = $"{AssetLinks.UriPrefix}{package}/{place[..^JsonExtension.Length]}";
        if (!string.Equals(uri, placeUri, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"{name} is the asset {uri}, which isn't where its file is: its URI would be {placeUri}");
            return;
        }

        var assetName = string.IsNullOrEmpty(header.Variation) ? header.InvariantName : $"{header.InvariantName}_{header.Variation}";
        var uriName = uri[(uri.LastIndexOf('/') + 1)..];
        if (assetName != uriName)
        {
            problems.Add($"{name} is named {assetName ?? "nothing"}, its URI names it {uriName}");
        }

        foreach (var (member, path) in new[] { ("AdditionalPath", header.AdditionalPath), ("FolderInPackage", header.FolderInPackage), ("Chunk", header.Chunk) })
        {
            if (!string.IsNullOrEmpty(path) && !IsPathOfNames(path))
            {
                problems.Add($"{name} has {path} as its {member}, which isn't a path of folders' names");
            }
        }
    }

    // Folders' names between '/' or '\' (chunk paths keep the separators of the system they were made on): none empty, "." or "..", none with
    // a drive's colon or a character no file's name has, none ending in a dot or a space, which Windows drops
    private static bool IsPathOfNames(string path)
    {
        return path.Split('/', '\\').All(part => part.Length > 0 && part.IndexOfAny(BadNameCharacters) < 0 && !part.EndsWith('.') && !part.EndsWith(' '));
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

        CheckChunkEntries(name, @override, package, dependencyPackages, problems);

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

    // What a chunk's override changes of the chunk's assets is of the chunk's folder, what it adds to the chunk its own package's
    private static void CheckChunkEntries(string name, OverrideFile @override, string package, IReadOnlyCollection<string> dependencyPackages, Problems problems)
    {
        foreach (var resource in @override.Resources.Values)
        {
            if (!OverrideStore.IsOfChunk(@override.Asset, resource.Asset))
            {
                problems.Add($"{name} changes {resource.Asset}, which isn't of the chunk {@override.Asset}");
            }

            if (TypeKeys.ResolveAsset(resource.Type) == null)
            {
                problems.Add($"{name} overrides {resource.Asset} as {resource.Type}, which isn't a type TT Lab makes assets of");
            }
        }

        foreach (var element in @override.Added)
        {
            if (element.Package.ToString() != $"{AssetLinks.UriPrefix}{package}" || element.Uri.GetPackageName() != package)
            {
                problems.Add($"{name} adds {element.Uri}, which isn't of its package {package}");
            }

            if (!OverrideStore.IsOfChunk(@override.Asset, element.Uri) || element.Extends != new LabURI($"{AssetLinks.UriPrefix}{@override.Asset.GetPackageName()}"))
            {
                problems.Add($"{name} adds {element.Uri}, which isn't of the chunk {@override.Asset}");
            }

            if (!RetailPackages.IsRetail(element.Extends) && !IsPackageOf(element.Extends.ToString(), dependencyPackages))
            {
                problems.Add($"{name} extends {element.Extends}, which is neither one of the game's packages nor a package of a mod it depends on");
            }

            if (element.Name.IndexOfAny(['/', '\\']) >= 0 || element.Name is "." or ".." || element.Uri.ToString().EndsWith($"/{element.Name}", StringComparison.Ordinal) != string.IsNullOrEmpty(element.Variation))
            {
                problems.Add($"{name} adds {element.Uri}, its name {element.Name} isn't its URI's");
            }
        }
    }

    private static bool IsPackageOf(string uri, IReadOnlyCollection<string> packages)
    {
        return uri.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) && packages.Contains(new LabURI(uri).GetPackageName());
    }

    /// <summary>
    /// The chunks a checked mod's folder makes (the chunks of its packages, not what they add to other packages' chunks) with the package
    /// each is of and its path, read off their files the way <see cref="Validate"/> reads them; a file that doesn't read is none
    /// </summary>
    internal static IReadOnlyList<(string Package, string Path, string Name)> ChunksIn(string folder, ModManifest manifest) => ChunksIn(folder, manifest.Packages);

    /// <summary>
    /// The chunks of the packages a folder has in its assets folder (a mod's, a project's), read the same way
    /// </summary>
    internal static IReadOnlyList<(string Package, string Path, string Name)> ChunksIn(string folder, IEnumerable<string> packages)
    {
        var chunks = new List<(string, string, string)>();
        foreach (var package in packages)
        {
            // Chunks are made in their package's levels folder and the folders under it (Folder.GetPathInLevels)
            var levels = Path.Combine(folder, AssetsFolder, package, "levels");
            if (!Directory.Exists(levels))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(levels, "*" + JsonExtension, SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                try
                {
                    var header = Header.Read(file);
                    if (header.Extends == null && !string.IsNullOrEmpty(header.AdditionalPath) && TypeKeys.ResolveAsset(header.Type) == typeof(LevelChunk))
                    {
                        chunks.Add((package, header.AdditionalPath, header.InvariantName ?? Path.GetFileNameWithoutExtension(file)));
                    }
                }
                catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException)
                {
                    // Validate tells of a file that doesn't read
                }
            }
        }

        return chunks;
    }

    /// <summary>
    /// The first package a mod's package depends on as its package file has it, which is the version of the game it was made on: none
    /// without one
    /// </summary>
    internal static string? FirstDependencyOf(string folder, string package)
    {
        try
        {
            var json = AssetFiles.ParseObject(File.ReadAllText(Path.Combine(folder, AssetsFolder, package, $"{package}.json")));
            return json.Properties().FirstOrDefault(property => property.Name.Equals(nameof(Package.Dependencies), StringComparison.OrdinalIgnoreCase))?.Value is
                Newtonsoft.Json.Linq.JArray { Count: > 0 } dependencies && dependencies[0] is Newtonsoft.Json.Linq.JObject first && first["_uri"]?.ToString() is { } uri
                ? new LabURI(uri).GetPackageName()
                : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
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

    // What an asset's metadata says of where it is: its type, URI, package, the package it extends, its name and its paths, read without the
    // rest of it the way reading the asset reads them (SerializableAsset.Deserialize): Newtonsoft passes over comments and puts a value of a
    // member's name in any case into the member, the last one in the file
    private sealed record Header(string? Type, string? Uri, string? Package, string? Extends, string? InvariantName, string? Variation, string? AdditionalPath,
        string? FolderInPackage, string? Chunk)
    {
        private static readonly string[] Members = ["Type", "URI", "Package", "Extends", "InvariantName", "Variation", "AdditionalPath", "FolderInPackage", "Chunk"];
        private static readonly string[] Links = ["URI", "Package", "Extends"];

        public static Header Read(string file)
        {
            using var reader = new JsonTextReader(File.OpenText(file)) { DateParseHandling = DateParseHandling.None };
            if (!Next(reader) || reader.TokenType != JsonToken.StartObject)
            {
                throw new InvalidDataException("it isn't a JSON object");
            }

            var values = new string?[Members.Length];
            while (Next(reader) && reader.TokenType == JsonToken.PropertyName)
            {
                var property = (string)reader.Value!;
                Next(reader);
                var member = Array.FindIndex(Members, name => name.Equals(property, StringComparison.OrdinalIgnoreCase));
                if (member < 0)
                {
                    reader.Skip();
                    continue;
                }

                values[member] = Links.Contains(Members[member]) ? LinkOf(reader) : TextOf(reader);
            }

            if (reader.TokenType != JsonToken.EndObject)
            {
                throw new InvalidDataException("its object doesn't end");
            }

            return new Header(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7], values[8]);
        }

        // The next token but comments
        private static bool Next(JsonTextReader reader)
        {
            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.Comment)
                {
                    return true;
                }
            }

            return false;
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
                    while (Next(reader) && reader.TokenType == JsonToken.PropertyName)
                    {
                        var name = (string)reader.Value!;
                        Next(reader);
                        if (name.Equals("_uri", StringComparison.OrdinalIgnoreCase))
                        {
                            uri = reader.TokenType == JsonToken.String ? (string)reader.Value! : null;
                        }

                        reader.Skip();
                    }

                    return uri;
                default:
                    reader.Skip();
                    return null;
            }
        }
    }
}
