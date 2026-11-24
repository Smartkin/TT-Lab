using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TT_Lab.Mods.Install;
using TT_Lab.Pc;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Converting;

// The game's assets as the PC port's package and levels (TT Lab.Pc): Resources.zip with every different content once, the levels' files next to it
internal static class PackageStep
{
    public sealed record Result(StepResult Step, IReadOnlyDictionary<string, int> Counts, IReadOnlyList<string> Warnings, string? IndexHash);

    public static Result Run(ConvertSource source, OutputFolder output, MemoryGate gate, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        var warnings = new List<string>();
        var tables = GameBinary.TablesOf(source, warnings);
        var request = new PcPackageSource
        {
            Project = source.Project,
            Factory = source.Project.CreateFactory(GamePlatform.PS2),
            SpoolFile = output.PathToWrite(OutputFolder.SpoolFile),
            ReleaseId = source.Summary.ReleaseId,
            Tables = tables,
            IsUsersProject = source.Summary.Kind == "project"
        };
        try
        {
            using var package = PcPackager.Make(request, gate, new InlineProgress<PcProgress>(step => progress?.Report(new ConvertProgress(ConvertStep.Assets, step.Message, step.Fraction))), cancel);
            foreach (var (level, content) in package.Levels)
            {
                cancel.ThrowIfCancellationRequested();
                output.WriteBytes($"{PcFormat.LevelsFolder}/{level}.json", package.Store.Read(content));
            }

            progress?.Report(new ConvertProgress(ConvertStep.Index, $"Writing {PcFormat.PackageFile}"));
            package.Write(output.PathToWrite(PcFormat.PackageFile), cancel);
            return new Result(StepOf(package), package.Counts, [..warnings, ..package.Warnings], package.IndexContent.Hash);
        }
        finally
        {
            output.Release(OutputFolder.SpoolFile);
        }
    }

    private static StepResult StepOf(PcPackage package)
    {
        var made = $"{package.Entries.Count} entries, {package.Levels.Count} levels";
        return package.Problems.Count == 0
            ? new StepResult(OutputState.AssetsStep, StepState.Done, made, package.Entries.Count)
            : new StepResult(OutputState.AssetsStep, StepState.Failed, $"{package.Problems.Count} of the package's contents didn't convert ({made})", package.Entries.Count, package.Problems);
    }
}
