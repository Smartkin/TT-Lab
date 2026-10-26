using System.IO;
using System.Threading;
using TT_Lab.Project;
using TT_Lab.Tools.Install;
using TT_Lab.Util;

namespace TT_Lab.Mods;

/// <summary>
/// A project's mods folder: a mod the project depends on is its package extracted into <c>mods/&lt;id&gt;</c>, read-only
/// </summary>
public static class ProjectModFolders
{
    public static string FolderOf(string projectFolder, string id) => Path.Combine(projectFolder, TT_Lab.Project.Project.ModsFolder, id);

    /// <summary>
    /// Whether the project's mods folder has the mod's files
    /// </summary>
    public static bool Has(string projectFolder, string id) => File.Exists(Path.Combine(FolderOf(projectFolder, id), ModManifest.FileName));

    /// <summary>
    /// Extracts a mod package into the project's mods folder in place of what's there of the mod, what the project's file lists it as
    /// (its version and the package's SHA-256). Extracted next to its place first (<see cref="ToolFolders.Replace"/>: <c>mods/&lt;id&gt;.installing</c>,
    /// no mod's ID has two dots), a mod package that can't be extracted leaves the folder as it was (<see cref="ModPackageException"/> and
    /// <see cref="SafeExtraction"/>'s refusals)
    /// </summary>
    public static ProjectMod Extract(string projectFolder, string packageFile, CancellationToken cancel = default)
    {
        var sha256 = FileListing.Sha256OfFile(packageFile);
        using var package = ModPackage.Open(packageFile);
        var id = package.Manifest.Id;
        ToolFolders.Replace(FolderOf(projectFolder, id), folder => package.ExtractTo(folder, cancel));
        return new ProjectMod(id, package.Manifest.Version, sha256);
    }
}
