using System;

namespace TT_Lab.Mods.Install;

/// <summary>
/// The phases of an install, in the order they come (<see cref="ModInstaller"/>), the ones after <see cref="Checks"/> its target's
/// (<see cref="InstallTarget"/>)
/// </summary>
internal enum InstallPhase
{
    /// <summary>
    /// The plan checked: the mods, the disc, free space
    /// </summary>
    Plan,

    /// <summary>
    /// The release's cache: the disc's files copied and the game's packages unpacked of them, once per release
    /// </summary>
    Release,

    /// <summary>
    /// The mods extracted, once per version and package, and their files checked (once their plugins are loaded)
    /// </summary>
    Mods,

    /// <summary>
    /// The core parts of the plugins the mods carry loaded, the ones the player allowed to run
    /// </summary>
    Plugins,

    /// <summary>
    /// The game's packages and the mods' put together into a project
    /// </summary>
    Compose,

    /// <summary>
    /// What the mods do to each other, and what keeps them from being installed together
    /// </summary>
    Checks,

    /// <summary>
    /// The game's files built, the ones nothing changed in since the last install kept
    /// </summary>
    Build,

    /// <summary>
    /// The disc put together of the game's files and the built ones, and its image written
    /// </summary>
    Image,

    /// <summary>
    /// What the mods change made into the PC port's files and written, in place of building the game's and the image
    /// </summary>
    Package,

    /// <summary>
    /// What the target makes is made
    /// </summary>
    Done
}

/// <summary>
/// How an install goes: its phase, what it's doing and how far it got in the phase (0 to 1, none when it can't tell)
/// </summary>
internal sealed record InstallProgress(InstallPhase Phase, string Step, double? Fraction = null)
{
    /// <summary>
    /// How the phase is told to the player
    /// </summary>
    public static string NameOf(InstallPhase phase) => phase switch
    {
        InstallPhase.Plan => "Checking the mods",
        InstallPhase.Release => "Preparing the game's files",
        InstallPhase.Mods => "Extracting the mods",
        InstallPhase.Plugins => "Loading the mods' plugins",
        InstallPhase.Compose => "Putting the mods together",
        InstallPhase.Checks => "Checking what the mods change",
        InstallPhase.Build => "Building the game's files",
        InstallPhase.Image => "Making the image",
        InstallPhase.Package => "Making the PC port's files",
        _ => "Done"
    };
}

// Reports on the thread reporting, in order: Progress<T> posts each report to the thread pool, where they come in any order
internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
