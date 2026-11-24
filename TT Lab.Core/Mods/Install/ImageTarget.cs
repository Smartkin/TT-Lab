using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Discs;
using TT_Lab.Project;
using TT_Lab.Tools.Engine.Mods;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Install;

/// <summary>
/// The disc's image: the game's files built (the ones nothing changed in since the last install kept), the disc put together of the cache's
/// files and the built ones with an engine mod's executable in place of the game's, and its image written next to where it goes and moved
/// there once whole
/// </summary>
internal sealed class ImageTarget : InstallTarget
{
    public override string Name => "the image";

    public override string? WhyNotOutput(InstallPlan plan, string disc, string output)
    {
        return string.IsNullOrWhiteSpace(output) ? "Choose where the image goes" : ModInstallRequest.WhyNotOutput(disc, output);
    }

    // About the disc's room where the image goes
    public override IReadOnlyList<(string Folder, long Bytes)> RoomNeeded(ModInstallRequest request, long discBytes)
    {
        return [(Path.GetDirectoryName(Path.GetFullPath(request.Output))!, discBytes)];
    }

    public override InstallOutcome Make(InstallRun run)
    {
        var release = run.Release;
        run.Report(InstallPhase.Build, "Building the game's files");
        var files = run.Project.BuildFiles(release.Platform, run.Cancel);

        run.Report(InstallPhase.Image, "Putting the disc together");
        if (release.Platform == GamePlatform.Xbox)
        {
            run.Project.WriteXboxImage(release.DiscFolder, files, release.StageFolder, run.Output, run.Cancel);
        }
        else
        {
            run.Project.WritePs2Image(release.DiscFolder, files, release.StageFolder, run.Output, EngineExecutable(run.Plan, run.Mods, release), run.Cancel);
        }

        return new InstallOutcome(run.Output, []);
    }

    // The engine mod's executable in place of the disc's (the last of the chain's patch applied to the game's, EngineInstall): the mod's files
    // checked against its section first and the patched executable after, written into the install's build folder: none without an engine mod
    private static IReadOnlyDictionary<string, string>? EngineExecutable(InstallPlan plan, IReadOnlyList<LoadedMod> mods, CachedRelease release)
    {
        if (plan.Engine.Mod is not { Engine: { } engine } mod)
        {
            return null;
        }

        var folder = mods.Single(loaded => loaded.Id == mod.Id).Root;
        var problems = EngineInstall.Verify(mod.Name, engine, entry => File.Exists(EngineMods.FileOf(folder, entry)) ? File.OpenRead(EngineMods.FileOf(folder, entry)) : null);
        if (problems.Count > 0)
        {
            throw new ModInstallException(InstallPhase.Image, string.Join("; ", problems));
        }

        var retail = File.ReadAllBytes(DiscStaging.PathFor(release.DiscFolder, engine.RetailExecutable.Name));
        byte[] built;
        try
        {
            using var patch = File.OpenRead(EngineMods.FileOf(folder, engine.BinaryPatch.File));
            built = EngineInstall.BuildExecutable(mod.Name, engine, patch, retail);
        }
        catch (InvalidDataException exception)
        {
            throw new ModInstallException(InstallPhase.Image, exception.Message, exception);
        }

        // In the build folder: a folder named engine is a project's engine sources
        var executable = Path.Combine(release.InstallFolder, "build", "engine", engine.RetailExecutable.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllBytes(executable, built);
        Log.WriteLine($"{mod.Name}'s engine: {engine.RetailExecutable.Name} patched");
        return new Dictionary<string, string> { [engine.RetailExecutable.Name] = executable };
    }
}
