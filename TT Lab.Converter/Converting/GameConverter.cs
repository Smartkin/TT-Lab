using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Mods;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Converting;

// Turns the game's resources into the PC port's files (PC_FORMAT.md). The source opens first and nothing of the output is touched until everything
// that can keep the conversion from running passed, then the assets, the music and the videos each run and report on their own, then index.json and
// manifest.json: an output is complete only when manifest.json is there. A step failing leaves the others' results standing and the manifest says
// which, a step left out keeps its files and its result; cancelling leaves no manifest once it started. Nothing the input has is written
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

    private async Task<ConvertResult> Convert(ConvertRequest asked, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        var elapsed = Stopwatch.StartNew();
        var request = asked.WithFullPaths();
        var running = request.Steps;
        if ((OutputFolder.WhyNotOver(request.Input, request.Output) ?? OutputFolder.WhyNot(request.Output, running)) is { } why)
        {
            throw new ConvertException(why);
        }

        if (!File.Exists(request.Input) && !Directory.Exists(request.Input))
        {
            throw new ConvertException($"{request.Input} isn't there");
        }

        Log.WriteLine($"Converting {request.Input} into {request.Output}");
        var before = OutputState.Read(request.Output);
        using var source = await ConvertSource.OpenAsync(_manager, request, progress, cancel);
        if (before?.WhyNotKeep(source.Summary, running) is { } mixed)
        {
            throw new ConvertException(mixed);
        }

        // Whatever can fail first goes before anything of the folder is touched
        using var memoryGate = new MemoryGate((long)(Preferences.GetPreference<double>(Preferences.BuildMemoryBudget) * 1024 * 1024));
        // What the mods' later layers' assets are built with, none without mods
        using var givenIds = ModIds.Remap(source.Project, GamePlatform.PS2).Use();
        var output = new OutputFolder(request.Output);
        var context = new ConversionContext(output, source.Project.CreateFactory(GamePlatform.PS2), source.Summary.Kind == "project");
        cancel.ThrowIfCancellationRequested();
        var state = OutputState.Starting(before, source.Summary, running);
        output.Begin(state);
        output.ClearForRun(running);
        var steps = new List<StepResult>();
        IReadOnlyDictionary<string, int>? counts = null;
        if (request.Assets)
        {
            progress?.Report(new ConvertProgress(ConvertStep.Assets, "Converting the assets", 0));
            var assets = AssetStep.Run(source.Project, context, memoryGate, progress, cancel);
            counts = assets.Counts;
            steps.Add(assets.Step);
        }

        if (request.Music)
        {
            progress?.Report(new ConvertProgress(ConvertStep.Music, "Converting the music", 0));
            steps.Add(MusicConverter.Run(source.DiscFolder, output, memoryGate, progress, cancel));
        }

        if (request.Videos)
        {
            progress?.Report(new ConvertProgress(ConvertStep.Videos, "Converting the videos", 0));
            steps.Add(await VideoConverter.RunAsync(source.DiscFolder, request.Twinpss, output, progress, cancel));
        }

        cancel.ThrowIfCancellationRequested();
        progress?.Report(new ConvertProgress(ConvertStep.Index, "Writing the index"));
        if (request.Assets)
        {
            output.WriteJson(OutputFolder.IndexFile, context.Index.ToJson());
        }

        var results = OutputState.StepNames.Select(name => steps.Find(step => step.Name == name) ?? state.LeftOut(name)).ToList();
        output.Finish(state with
        {
            Steps = results,
            Counts = counts ?? state.Counts,
            Languages = request.Music ? MusicConverter.BanksIn(source.DiscFolder).Where(bank => !bank.Equals("Music", StringComparison.OrdinalIgnoreCase)).ToList() : state.Languages,
            Warnings = request.Assets ? context.Warnings.Distinct().ToList() : state.Warnings
        });
        var result = new ConvertResult(output.Root, source.Summary, results, elapsed.Elapsed);
        Log.WriteLine($"Converted {request.Input} into {request.Output} in {elapsed.Elapsed}: " + string.Join(", ", results.Select(step => $"{step.Name} {step.State}")));
        progress?.Report(new ConvertProgress(ConvertStep.Done, result.Succeeded ? "Done" : "Done, not everything converted", 1));
        return result;
    }
}
