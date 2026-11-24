using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using TT_Lab.Assets;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Pc.Packaging;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Pc.Mods;

// The PC port: what the mods change of the game the converter converted, as one Mods.zip in its folder. The composed project's package is made over the
// folder's and what differs from it is written, next to the last one and moved over it once whole. The output is the folder
internal sealed class PcTarget : InstallTarget
{
    private const int MostProblemsTold = 5;

    public override string Name => PcFormat.ModsFile;

    public override bool ReadsOutput => true;

    public override string? WhyNotOutput(InstallPlan plan, string disc, string output)
    {
        var release = plan.Disc?.Release;
        if (release != null && release.Platform != GamePlatform.PS2)
        {
            return $"The PC port takes the PS2 version's mods, the disc is {release.Name}";
        }

        if (string.IsNullOrWhiteSpace(output))
        {
            return "Choose the folder the game was converted into";
        }

        return ModInstallRequest.WhyNotOutput(disc, FileIn(output), PcFormat.ModsFile) ?? WhyNotOver(output, release, out _);
    }

    // The contents are in the cache until the file is made of them, which takes about what the whole game's package does. The file has about what the mods have
    public override IReadOnlyList<(string Folder, long Bytes)> RoomNeeded(ModInstallRequest request, long discBytes)
    {
        return
        [
            (Path.GetFullPath(request.DataFolder), new FileInfo(Path.Combine(request.Output, PcFormat.PackageFile)).Length),
            (Path.GetFullPath(request.Output), request.Plan.Mods.Sum(mod => mod.Source.Length))
        ];
    }

    public override InstallOutcome Make(InstallRun run)
    {
        run.Report(InstallPhase.Package, "Reading the converted game");
        // Once more, the folder could have been converted into since the install began
        if (WhyNotOver(run.Output, run.Plan.Disc!.Release, out var game) is { } why)
        {
            throw new ModInstallException(InstallPhase.Package, why);
        }

        var file = FileIn(run.Output);
        CheckReplaceable(file);
        var over = PackageBase.Read(game!.PackageFile);
        using var gate = new MemoryGate((long)(Preferences.GetPreference<double>(Preferences.BuildMemoryBudget) * 1024 * 1024));
        using var givenIds = ModIds.Remap(run.Project, GamePlatform.PS2).Use();
        using var package = PcPackager.Make(new PcPackageSource
        {
            Project = run.Project,
            Factory = run.Project.CreateFactory(GamePlatform.PS2),
            SpoolFile = Path.Combine(run.Release.InstallFolder, "build", "pc", "package.spool"),
            ReleaseId = run.Release.Record.Id,
            // The same languages as the folder's package, which spoken sounds are named by
            Tables = over.Tables,
            Base = over
        }, gate, new InlineProgress<PcProgress>(step => run.Report(InstallPhase.Package, step.Message, step.Fraction)), run.Cancel);
        CheckProblems(package.Problems);
        var unknown = package.Unknown.Select(asset => (NameOfModOf(run.Project, asset), asset.GetType().Name, PluginLoader.OwnerOf(asset.GetType())?.Info));
        var leftOut = LeftOut.Of(run.Plan, BuildSteps.PluginsOf(run.Project), unknown, package.Untaken.Select(model => (NameOfModOf(run.Project, model), model.Alias)));
        run.Report(InstallPhase.Package, $"Writing {PcFormat.ModsFile}");
        Write(package, ModsPackage.EntriesOf(package, over, run.Plan.Mods.Select(mod => mod.Manifest), leftOut), file, () => CheckSame(run, over), run.Cancel);
        return new InstallOutcome(file, leftOut);
    }

    // What the mods were made over is still what the folder has
    private static void CheckSame(InstallRun run, PackageBase over)
    {
        var why = WhyNotOver(run.Output, run.Plan.Disc!.Release, out var game);
        if (why != null || PackageBase.HashOfIndex(game!.PackageFile) != over.IndexHash)
        {
            throw new ModInstallException(InstallPhase.Package,
                $"The game was converted into the folder again while {PcFormat.ModsFile} was made: install the mods once more{(why == null ? string.Empty : $" ({why})")}");
        }
    }

    private static string FileIn(string folder) => Path.Combine(folder, PcFormat.ModsFile);

    private static string? WhyNotOver(string folder, DetectedRelease? disc, out ConvertedGame? game)
    {
        return ConvertedGame.WhyNot(folder, out game) ?? (disc == null ? null : game!.WhyNotOf(disc));
    }

    private static string NameOfModOf(TT_Lab.Project.Project project, IAsset asset) => project.ModOf(asset.Package)?.Manifest.Name ?? asset.Package.GetPackageName();

    private static void CheckProblems(IReadOnlyList<string> problems)
    {
        if (problems.Count == 0)
        {
            return;
        }

        foreach (var problem in problems)
        {
            Log.WriteLine(problem, Log.LogType.Error);
        }

        var told = problems.Take(MostProblemsTold).ToList();
        if (problems.Count > told.Count)
        {
            told.Add($"and {problems.Count - told.Count} more, see the log");
        }

        throw new ModInstallException(InstallPhase.Package, $"The mods can't be made into the PC port's files:\n{string.Join('\n', told)}");
    }

    // Windows doesn't put a file in place of one another program has open: found out before the package takes its time
    private static void CheckReplaceable(string file)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(file))
        {
            return;
        }

        try
        {
            // Opened for writing alone and closed, nothing written
            new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None).Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw NotReplaceable(file, exception);
        }
    }

    private static ModInstallException NotReplaceable(string file, Exception exception)
    {
        return new ModInstallException(InstallPhase.Package, $"{file} can't be replaced ({exception.Message}): is the game running?", exception);
    }

    private static void Write(PcPackage package, IEnumerable<KeyValuePair<string, Content>> entries, string file, Action check, CancellationToken cancel)
    {
        var part = file + ".part";
        try
        {
            package.Write(part, entries, cancel);
            check();
            cancel.ThrowIfCancellationRequested();
            Replace(part, file);
        }
        catch
        {
            ResourceZip.Delete(part);
            throw;
        }
    }

    private static void Replace(string part, string file)
    {
        try
        {
            File.Move(part, file, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw NotReplaceable(file, exception);
        }
    }
}
