using System.Collections.Generic;
using System.IO;
using TT_Lab.Mods;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project;

/// <summary>
/// A mod a project depends on as its project file lists it (<see cref="IProject.Mods"/>), in the order its layer applies in: the mods it
/// depends on before it. The SHA-256 is the mod package's (.ttmod) it was extracted from
/// </summary>
internal sealed record ProjectMod(string Id, string Version, string Sha256);

/// <summary>
/// A mod's files as a project reads them: its manifest and the folder its package (.ttmod) is extracted into, relative to the project's
/// folder for a project's own mods (mods/&lt;id&gt;) and absolute for a composed project's. Its packages are read-only
/// </summary>
internal sealed record LoadedMod(ModManifest Manifest, string Root, string Sha256 = "")
{
    public string Id => Manifest.Id;

    /// <summary>
    /// The folder of one of its packages
    /// </summary>
    public string PackageFolder(string package) => Path.Combine(Root, "assets", package);

    /// <summary>
    /// The folder of its overrides of the game's assets and of the assets of the mods it depends on: its own package's, like a project's
    /// </summary>
    public string LayerRoot => PackageFolder(Manifest.Id);
}

/// <summary>
/// A project put together of folders elsewhere, without a project file (the ModManager's install): the game's packages of an unpack of
/// the game's files (<see cref="RetailRoot"/>, the folder holding their assets folder), the mods' packages of their folders in load order,
/// and a package of its own (<see cref="InstallPackageName"/>) that only exists in memory, depending on all of them. It's opened with
/// <see cref="ProjectManager.OpenComposed"/> to be built, its build folder in <see cref="Location"/>; nothing it reads is ever written
/// </summary>
internal sealed class ProjectComposition
{
    public const string InstallPackageName = "Install";

    /// <summary>
    /// The composed project's own folder, where its build goes
    /// </summary>
    public required string Location { get; init; }

    /// <summary>
    /// The folder of the game's packages, the destination of their unpack (assets/Global PS2 and so on)
    /// </summary>
    public required string RetailRoot { get; init; }

    /// <summary>
    /// The mods in load order: what each depends on before it
    /// </summary>
    public IReadOnlyList<LoadedMod> Mods { get; init; } = [];

    /// <summary>
    /// Each version's game files the packages were unpacked from, which images are made of
    /// </summary>
    public IReadOnlyDictionary<GamePlatform, string> DiscFolders { get; init; } = new Dictionary<GamePlatform, string>();

    /// <summary>
    /// The releases the game's files are
    /// </summary>
    public IReadOnlyList<ReleaseRecord> Releases { get; init; } = [];
}
