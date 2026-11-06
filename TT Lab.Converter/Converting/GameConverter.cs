using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TT_Lab.Mods;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Converting;

// Turns the game's resources into the PC port's files (PC_FORMAT.md). The source opens first, then the assets, the music and the videos each run
// and report on their own, then index.json and manifest.json: an output is complete only when manifest.json is there. A step failing leaves the
// others' results standing and the manifest says which; cancelling leaves no manifest. Nothing the input has is written
internal sealed class GameConverter(ProjectManager? manager = null)
{
    public const int Format = 1;

    private readonly ProjectManager _manager = manager ?? new ProjectManager();

    // Runs on a thread of its own: its steps go to the progress, what keeps it from starting is a ConvertException, cancelling an
    // OperationCanceledException
    public Task<ConvertResult> RunAsync(ConvertRequest request, IProgress<ConvertProgress>? progress = null, CancellationToken cancel = default)
    {
        return Task.Run(() => Run(request, progress, cancel), CancellationToken.None);
    }

    private async Task<ConvertResult> Run(ConvertRequest request, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        try
        {
            return await Convert(request, progress, cancel);
        }
        catch (Exception exception) when (exception is not (ConvertException or OperationCanceledException))
        {
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            throw new ConvertException(string.Join(Environment.NewLine, ProjectManager.BuildFailureLines("The conversion failed", exception)), exception);
        }
    }

    private async Task<ConvertResult> Convert(ConvertRequest request, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        var elapsed = Stopwatch.StartNew();
        if ((OutputFolder.WhyNotOver(request.Input, request.Output) ?? OutputFolder.WhyNot(request.Output)) is { } why)
        {
            throw new ConvertException(why);
        }

        if (!File.Exists(request.Input) && !Directory.Exists(request.Input))
        {
            throw new ConvertException($"{request.Input} isn't there");
        }

        Log.WriteLine($"Converting {request.Input} into {request.Output}");
        await using var source = await ConvertSource.OpenAsync(_manager, request, progress, cancel);
        var output = new OutputFolder(request.Output);
        output.Begin();
        output.ClearForRun(request.Assets, request.Music, request.Videos);
        using var memoryGate = new MemoryGate((long)(Preferences.GetPreference<double>(Preferences.BuildMemoryBudget) * 1024 * 1024));
        // What the mods' later layers' assets are built with, none without mods
        using var givenIds = ModIds.Remap(source.Project, GamePlatform.PS2).Use();
        var context = new ConversionContext(output, source.Project.CreateFactory(GamePlatform.PS2), source.Summary.Kind == "project");
        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int>();
        var steps = new List<StepResult>();
        if (request.Assets)
        {
            progress?.Report(new ConvertProgress(ConvertStep.Assets, "Converting the assets", 0));
            var assets = AssetStep.Run(source.Project, context, memoryGate, progress, cancel);
            counts = assets.Counts;
            steps.Add(assets.Step);
        }
        else
        {
            steps.Add(new StepResult(AssetStep.StepName, StepState.Skipped, "Left out"));
        }

        if (request.Music)
        {
            progress?.Report(new ConvertProgress(ConvertStep.Music, "Converting the music", 0));
            steps.Add(MusicConverter.Run(source.DiscFolder, output, memoryGate, progress, cancel));
        }
        else
        {
            steps.Add(new StepResult("Music", StepState.Skipped, "Left out"));
        }

        if (request.Videos)
        {
            progress?.Report(new ConvertProgress(ConvertStep.Videos, "Converting the videos", 0));
            steps.Add(await VideoConverter.RunAsync(source.DiscFolder, request.Twinpss, output, progress, cancel));
        }
        else
        {
            steps.Add(new StepResult("Videos", StepState.Skipped, "Left out"));
        }

        cancel.ThrowIfCancellationRequested();
        progress?.Report(new ConvertProgress(ConvertStep.Index, "Writing the index"));
        if (request.Assets)
        {
            output.WriteJson(OutputFolder.IndexFile, context.Index.ToJson());
        }

        output.WriteJson(OutputFolder.ManifestFile, Manifest(source, counts, steps, context));
        output.Finish();
        var result = new ConvertResult(output.Root, source.Summary, steps, elapsed.Elapsed);
        Log.WriteLine($"Converted {request.Input} into {request.Output} in {elapsed.Elapsed}: " + string.Join(", ", steps.Select(step => $"{step.Name} {step.State}")));
        progress?.Report(new ConvertProgress(ConvertStep.Done, result.Succeeded ? "Done" : "Done, not everything converted", 1));
        return result;
    }

    private static JObject Manifest(ConvertSource source, IReadOnlyDictionary<string, int> counts, IReadOnlyList<StepResult> steps, ConversionContext context)
    {
        var summary = source.Summary;
        var sourceJson = new JObject { ["Kind"] = summary.Kind, ["ReleaseId"] = summary.ReleaseId, ["ReleaseName"] = summary.ReleaseName };
        if (summary.ProjectName != null)
        {
            sourceJson["Project"] = summary.ProjectName;
        }

        var stepsJson = new JObject();
        foreach (var step in steps)
        {
            var json = new JObject { ["State"] = step.State.ToString(), ["Message"] = step.Message, ["Count"] = step.Count };
            if (step.Problems is { Count: > 0 })
            {
                json["Problems"] = new JArray(step.Problems.Cast<object>().ToArray());
            }

            stepsJson[step.Name] = json;
        }

        var countsJson = new JObject();
        foreach (var (kind, count) in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            countsJson[kind] = count;
        }

        var version = typeof(GameConverter).Assembly.GetName().Version!;
        return new JObject
        {
            ["Format"] = Format,
            ["Converter"] = $"{version.Major}.{version.Minor}.{version.Build}",
            ["Source"] = sourceJson,
            ["Languages"] = new JArray(MusicConverter.BanksIn(source.DiscFolder).Where(bank => !bank.Equals("Music", StringComparison.OrdinalIgnoreCase)).Cast<object>().ToArray()),
            ["Counts"] = countsJson,
            ["Steps"] = stepsJson,
            ["Warnings"] = new JArray(context.Warnings.Distinct().Cast<object>().ToArray())
        };
    }
}
