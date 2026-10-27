using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Project;
using TT_Lab.Tools.Install;
using TT_Lab.Util;

namespace TT_Lab.Mods.Install;

/// <summary>
/// The mods an install reads, each mod package extracted once per version and SHA-256 into the ModManager's data folder
/// (<c>mods/&lt;id&gt;/&lt;version&gt;-&lt;sha256[..12]&gt;</c>) and its files checked every time against the mods it's installed with
/// (<see cref="ModFiles"/>). A package's SHA-256 is worked out once per file, kept by its path, length and write time
/// </summary>
internal sealed class ModStore(string dataFolder)
{
    private const string LockFile = ".lock";
    private const string HashesFile = "packages.json";

    public string ModsFolder { get; } = Path.Combine(dataFolder, "mods");

    /// <summary>
    /// The library's mod as an install reads it: its folder of the package extracted, made when there's none of its version and package.
    /// Refused (<see cref="InvalidDataException"/>) when its files aren't a mod TT Lab reads or the package isn't the one the library read
    /// </summary>
    /// <param name="dependencyPackages">The packages of the mods it depends on, of the install, directly or through others</param>
    public LoadedMod Ensure(LibraryMod mod, IReadOnlyCollection<string> dependencyPackages, CancellationToken cancel = default)
    {
        var loaded = Extract(mod, cancel);
        Check(loaded, dependencyPackages, mod.Path);
        return loaded;
    }

    /// <summary>
    /// The library's mod's folder of its package extracted, made when there's none of its version and package, its files not checked yet:
    /// what an install loads the plugins it carries from before its files, which can be of their types, are checked (<see cref="Check"/>)
    /// </summary>
    public LoadedMod Extract(LibraryMod mod, CancellationToken cancel = default)
    {
        var manifest = mod.Manifest ?? throw new InvalidDataException($"{mod.Path} isn't a mod package TT Lab reads: {mod.Problem}");
        using var held = FileLock.Acquire(Path.Combine(ModsFolder, LockFile), Timeout.InfiniteTimeSpan, cancel);
        var sha256 = Sha256Of(mod, manifest.Id);
        var folder = Path.Combine(ModsFolder, manifest.Id, $"{manifest.Version}-{sha256[..12]}");
        if (!File.Exists(Path.Combine(folder, ModManifest.FileName)))
        {
            if (Directory.Exists(folder))
            {
                ToolFolders.DeleteTree(folder);
            }

            using var package = ModPackage.Open(mod.Path);
            if (package.Manifest.Id != manifest.Id || package.Manifest.Version != manifest.Version)
            {
                throw new InvalidDataException($"{mod.Path} is {package.Manifest.Id} {package.Manifest.Version} now, the library had {manifest.Id} {manifest.Version} there");
            }

            package.ExtractTo(folder, cancel);
        }

        return new LoadedMod(manifest, folder, sha256);
    }

    /// <summary>
    /// Refuses (<see cref="InvalidDataException"/>) an extracted mod whose files aren't a mod TT Lab reads: the ID the folder is of, what it
    /// extends and overrides of the mods it depends on, checked again with the mods it's installed with
    /// </summary>
    /// <param name="dependencyPackages">The packages of the mods it depends on, of the install, directly or through others</param>
    /// <param name="packagePath">The mod package it was extracted from, which the refusal names</param>
    public static void Check(LoadedMod mod, IReadOnlyCollection<string> dependencyPackages, string? packagePath = null)
    {
        var manifest = mod.Manifest;
        var problems = ModFiles.Validate(mod.Root, manifest, dependencyPackages, manifest.Id);
        if (problems.Count > 0)
        {
            var source = packagePath == null ? string.Empty : $" ({Path.GetFileName(packagePath)})";
            throw new InvalidDataException($"{manifest.Name} {manifest.Version}{source} isn't a mod TT Lab reads: {string.Join("; ", problems)}");
        }
    }

    // The package's SHA-256, the one worked out of the file before while its length and write time are what they were
    private string Sha256Of(LibraryMod mod, string id)
    {
        var hashes = Path.Combine(ModsFolder, id, HashesFile);
        var known = ReadHashes(hashes);
        var key = Path.GetFullPath(mod.Path);
        var file = new FileInfo(mod.Path);
        if (known[key] is JObject entry && (long?)entry["Length"] == file.Length && (long?)entry["Written"] == file.LastWriteTimeUtc.Ticks && (string?)entry["Sha256"] is { Length: 64 } kept)
        {
            return kept;
        }

        var sha256 = FileListing.Sha256OfFile(mod.Path);
        known[key] = new JObject { ["Length"] = file.Length, ["Written"] = file.LastWriteTimeUtc.Ticks, ["Sha256"] = sha256 };
        Directory.CreateDirectory(Path.GetDirectoryName(hashes)!);
        File.WriteAllText(hashes, known.ToString(Formatting.Indented));
        return sha256;
    }

    private static JObject ReadHashes(string file)
    {
        try
        {
            return File.Exists(file) ? JObject.Parse(File.ReadAllText(file)) : new JObject();
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            return new JObject();
        }
    }
}
