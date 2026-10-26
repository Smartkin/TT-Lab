using System.IO;

namespace TT_Lab.Mods;

/// <summary>
/// A project's mods folder: a mod the project depends on is its package extracted into <c>mods/&lt;id&gt;</c>, read-only. What extracts them
/// there is <see cref="ProjectMods"/>
/// </summary>
internal static class ProjectModFolders
{
    public static string FolderOf(string projectFolder, string id) => Path.Combine(projectFolder, TT_Lab.Project.Project.ModsFolder, id);

    /// <summary>
    /// Whether the project's mods folder has the mod's files
    /// </summary>
    public static bool Has(string projectFolder, string id) => File.Exists(Path.Combine(FolderOf(projectFolder, id), ModManifest.FileName));
}
