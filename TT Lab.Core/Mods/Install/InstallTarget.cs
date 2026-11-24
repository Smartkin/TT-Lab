using System;
using System.Collections.Generic;
using System.Threading;
using TT_Lab.Project;

namespace TT_Lab.Mods.Install;

/// <summary>
/// What an install makes of the project the game's packages and the mods are put together into, once nothing keeps the mods from being
/// installed together (<see cref="ModInstaller"/> does what comes before): the disc's image (<see cref="ImageTarget"/>), or files another
/// program takes the mods from. What its last install made stays as it was until the new one is whole
/// </summary>
internal abstract class InstallTarget
{
    /// <summary>
    /// What it makes, the way sentences name it ("the image")
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// Whether <see cref="WhyNotOutput"/> reads files at the output, which takes a while: a window asks off its thread then
    /// </summary>
    public virtual bool ReadsOutput => false;

    /// <summary>
    /// Why the mods of the plan can't be installed into the output on the disc (an image or a folder of its files), none when they can
    /// </summary>
    public abstract string? WhyNotOutput(InstallPlan plan, string disc, string output);

    /// <summary>
    /// The room it needs, the bytes by the folder they go into
    /// </summary>
    /// <param name="request">The install, its output usable</param>
    /// <param name="discBytes">What the disc's files take</param>
    public abstract IReadOnlyList<(string Folder, long Bytes)> RoomNeeded(ModInstallRequest request, long discBytes);

    /// <summary>
    /// Makes it, on the install's thread. What goes wrong is a <see cref="ModInstallException"/> for the player or any other exception, which
    /// fails the install in the phase reported last
    /// </summary>
    public abstract InstallOutcome Make(InstallRun run);
}

/// <summary>
/// What a target made: the file, and what it left out of the mods, a line each for the player
/// </summary>
internal sealed record InstallOutcome(string File, IReadOnlyList<string> LeftOut);

/// <summary>
/// An install at its target: the open project composed of the game and the mods, the release's cache it's composed of (its lock is held), the
/// plan and its mods as they're extracted, the output asked for (a full path), and the progress its phases go to
/// </summary>
internal sealed record InstallRun(TT_Lab.Project.Project Project, CachedRelease Release, InstallPlan Plan, IReadOnlyList<LoadedMod> Mods, string Output,
    IProgress<InstallProgress>? Progress, CancellationToken Cancel)
{
    public void Report(InstallPhase phase, string step, double? fraction = null) => Progress?.Report(new InstallProgress(phase, step, fraction));
}
