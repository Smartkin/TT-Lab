using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using TT_Lab.Project;
using TT_Lab.Util;

namespace TT_Lab.Mods;

/// <summary>
/// A project's mods folder: a mod the project depends on is its package extracted into <c>mods/&lt;id&gt;</c>, read-only
/// </summary>
public static class ProjectModFolders
{
    // Where a mod is extracted before it takes its folder's place, so a folder of a mod is always a whole one
    private const string AddingPrefix = ".adding-";

    public static string FolderOf(string projectFolder, string id) => Path.Combine(projectFolder, TT_Lab.Project.Project.ModsFolder, id);

    /// <summary>
    /// Whether the project's mods folder has the mod's files
    /// </summary>
    public static bool Has(string projectFolder, string id) => File.Exists(Path.Combine(FolderOf(projectFolder, id), ModManifest.FileName));

    /// <summary>
    /// Extracts a mod package into the project's mods folder in place of what's there of the mod, what the project's file lists it as
    /// (its version and the package's SHA-256). Extracted next to its place first (<c>mods/.adding-&lt;id&gt;</c>), a mod package that can't
    /// be extracted leaves the folder as it was (<see cref="ModPackageException"/> and <see cref="SafeExtraction"/>'s refusals)
    /// </summary>
    public static ProjectMod Extract(string projectFolder, string packageFile, CancellationToken cancel = default)
    {
        string sha256;
        using (var file = File.OpenRead(packageFile))
        {
            sha256 = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
        }

        using var package = ModPackage.Open(packageFile);
        var id = package.Manifest.Id;
        var folder = FolderOf(projectFolder, id);
        var adding = Path.Combine(Path.GetDirectoryName(folder)!, AddingPrefix + id);
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        if (Directory.Exists(adding))
        {
            Directory.Delete(adding, true);
        }

        package.ExtractTo(adding, cancel);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        Directory.Move(adding, folder);
        return new ProjectMod(id, package.Manifest.Version, sha256);
    }
}
