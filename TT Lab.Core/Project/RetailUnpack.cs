using System.Collections.Generic;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project;

/// <summary>
/// The game's packages <see cref="ProjectManager.UnpackRetail"/> unpacks and where to: the ones a project lacks, or a fresh unpack of the
/// game's files in a folder of its own (to compare a project's packages with, to build mods on)
/// </summary>
public sealed class RetailUnpack
{
    /// <summary>
    /// What unpacking writes. Unpacking a disc again gives the same files, unpacked with another version of TT Lab only while this is the
    /// same: a change of what unpacking writes bumps it, and unpacks kept of an older one are made again
    /// </summary>
    public const int FormatVersion = 4;

    /// <summary>
    /// The folder unpacked into, a project's folder: the packages go into its assets folder, the game's files copied into its disc folder
    /// </summary>
    public required string Destination { get; init; }

    /// <summary>
    /// The versions whose packages are made: unpacked from their folder of the game's files, empty and off without one
    /// </summary>
    public required IReadOnlyCollection<GamePlatform> Versions { get; init; }

    /// <summary>
    /// Each version's folder of the game's files, where creating a project takes them from
    /// </summary>
    public IReadOnlyDictionary<GamePlatform, string> DiscFolders { get; init; } = new Dictionary<GamePlatform, string>();

    /// <summary>
    /// Whether the game's files are copied into the destination's disc folder and unpacked from there: not when they're there already (a
    /// project's own disc folder), nor for an unpack of its own
    /// </summary>
    public bool CopyDisc { get; init; }
}

/// <summary>
/// What <see cref="ProjectManager.UnpackRetail"/> made
/// </summary>
/// <param name="Packages">The names of the packages made, each with its <see cref="RetailManifest"/></param>
/// <param name="DiscFolders">Where each unpacked version's game files are, the destination's disc folder when they were copied there</param>
public sealed record RetailUnpacked(IReadOnlyList<string> Packages, IReadOnlyDictionary<GamePlatform, string> DiscFolders);
