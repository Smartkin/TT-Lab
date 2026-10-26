using System.Collections.Generic;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Install;

/// <summary>
/// The project an install builds: the release's game packages of its cache and the mods' packages in load order, put together in memory
/// with no layer of its own (<see cref="ProjectComposition"/>), its build folder the cache's install folder
/// </summary>
internal static class InstallProject
{
    public static TT_Lab.Project.Project Open(ProjectManager manager, CachedRelease release, IReadOnlyList<LoadedMod> mods)
    {
        return (TT_Lab.Project.Project)manager.OpenComposed(new ProjectComposition
        {
            Location = release.InstallFolder,
            RetailRoot = release.RetailRoot,
            Mods = mods,
            DiscFolders = new Dictionary<GamePlatform, string> { [release.Platform] = release.DiscFolder },
            Releases = [release.Record]
        });
    }
}
