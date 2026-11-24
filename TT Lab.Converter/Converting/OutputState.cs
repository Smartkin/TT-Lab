using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Pc;

namespace TT_Lab.Converter.Converting;

// What a folder has of a conversion, one state in two files: manifest.json of a conversion that ended, the mark of one that didn't, which also says
// what was running. Where it came from, each step's result, what's counted, and the names at the top of the folder a conversion wrote, all a later
// run takes out. A step left out of a run keeps its entry, so a manifest always says what the folder has. Read back the record has to make sense:
// what doesn't can't be trusted to delete by, and the folder is refused
internal sealed record OutputState
{
    public const string AssetsStep = "Assets";
    public const string MusicStep = "Music";
    public const string VideosStep = "Videos";

    public static readonly IReadOnlyList<string> StepNames = [AssetsStep, MusicStep, VideosStep];

    public SourceSummary? Source { get; init; }

    public IReadOnlyList<StepResult> Steps { get; init; } = [];

    // The format its files are in, another converter's can be another
    public int Format { get; init; } = GameConverter.Format;

    public PackageState? Package { get; init; }

    public IReadOnlyDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();

    public IReadOnlyList<string> Languages { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IReadOnlyList<string> Folders { get; init; } = [];

    public IReadOnlyList<string> Running { get; init; } = [];

    public static IReadOnlyList<string> StepsOf(bool assets, bool music, bool videos)
    {
        return new[] { (AssetsStep, assets), (MusicStep, music), (VideosStep, videos) }.Where(step => step.Item2).Select(step => step.Item1).ToList();
    }

    // Whose a name at the top of the folder is
    public static string StepOf(string name)
    {
        if (name.Equals(OutputFolder.AudioFolder, StringComparison.OrdinalIgnoreCase))
        {
            return MusicStep;
        }

        return name.Equals(OutputFolder.VideoFolder, StringComparison.OrdinalIgnoreCase) ? VideosStep : AssetsStep;
    }

    // Whether the folder has files of the step
    public bool HasFilesOf(string step) => Folders.Any(name => StepOf(name) == step);

    // The folder's state, none when it has nothing of a conversion. A manifest goes first: both files are only there for a moment around a start or a
    // finish, when nothing has been cleared yet. A ConvertException when the record can't be trusted
    public static OutputState? Read(string folder)
    {
        var manifest = ReadManifest(Path.Combine(folder, OutputFolder.ManifestFile));
        if (manifest != null)
        {
            return Parse(manifest, folder, OutputFolder.ManifestFile);
        }

        var mark = Path.Combine(folder, OutputFolder.InProgressFile);
        if (!File.Exists(mark))
        {
            return null;
        }

        JObject json;
        try
        {
            json = JObject.Parse(File.ReadAllText(mark));
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            throw Untrusted(folder, OutputFolder.InProgressFile, exception.Message);
        }

        return json[nameof(Running)] == null ? throw Untrusted(folder, OutputFolder.InProgressFile, $"it has no {nameof(Running)}") : Parse(json, folder, OutputFolder.InProgressFile);
    }

    // A manifest of the converter's, other programs' folders have files of the name too
    private static JObject? ReadManifest(string file)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            var json = JObject.Parse(File.ReadAllText(file));
            return json["Converter"] != null && json[nameof(Steps)] != null && json[nameof(Folders)] != null ? json : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static OutputState Parse(JObject json, string folder, string file)
    {
        try
        {
            return new OutputState
            {
                Source = json[nameof(Source)] is JObject source ? ParseSource(source) : null,
                Format = (int?)json[nameof(Format)] ?? 0,
                Package = json[nameof(Package)] is JObject package ? ParsePackage(package) : null,
                Steps = ParseSteps(json[nameof(Steps)]),
                Counts = json[nameof(Counts)] is JObject counts ? counts.Properties().ToDictionary(count => count.Name, count => (int)count.Value) : new Dictionary<string, int>(),
                Languages = json[nameof(Languages)] is { } languages ? Strings(languages) : [],
                Warnings = json[nameof(Warnings)] is { } warnings ? Strings(warnings) : [],
                Folders = Names(json[nameof(Folders)]),
                Running = json[nameof(Running)] is { } running ? Known(running) : []
            };
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or FormatException or InvalidCastException or OverflowException)
        {
            throw Untrusted(folder, file, exception.Message);
        }
    }

    private static ConvertException Untrusted(string folder, string file, string why)
    {
        return new ConvertException($"{folder} can't take a conversion: its {file} can't be trusted ({why}), so what's a conversion's in it can't be told. Nothing was deleted, give another folder");
    }

    private static SourceSummary ParseSource(JObject source)
    {
        return new SourceSummary((string?)source["Kind"] ?? string.Empty, (string?)source["ReleaseId"], (string?)source["ReleaseName"], (string?)source["Project"]);
    }

    private static PackageState? ParsePackage(JObject package)
    {
        return (string?)package["Index"] is { } index && package[nameof(Source)] is JObject source ? new PackageState(index, ParseSource(source)) : null;
    }

    private static List<StepResult> ParseSteps(JToken? token)
    {
        var steps = new List<StepResult>();
        foreach (var name in StepNames)
        {
            if (token?[name] is JObject step)
            {
                steps.Add(new StepResult(name, Enum.Parse<StepState>((string?)step["State"] ?? string.Empty), (string?)step["Message"] ?? string.Empty, (int?)step["Count"] ?? 0,
                    step["Problems"] is { } problems ? Strings(problems) : null));
            }
        }

        return steps;
    }

    private static List<string> Strings(JToken? token)
    {
        return token is JArray array && array.All(item => item.Type == JTokenType.String) ? array.Select(item => (string)item!).ToList() : throw new InvalidDataException("a list isn't a list of texts");
    }

    private static List<string> Names(JToken? token)
    {
        var names = Strings(token);
        return names.FirstOrDefault(name => !OutputFolder.IsPlainName(name)) is { } bad ? throw new InvalidDataException($"it lists \"{bad}\"") : names;
    }

    private static List<string> Known(JToken token)
    {
        var steps = Strings(token);
        return steps.FirstOrDefault(step => !StepNames.Contains(step)) is { } bad ? throw new InvalidDataException($"it lists \"{bad}\" as a step") : steps;
    }

    // Why a run can't leave steps out of what it runs, none when it can: what's in another format isn't this converter's, and what didn't finish is
    // anything, it has to run again
    public string? WhyNotLeaveOut(IReadOnlyCollection<string> running)
    {
        if (Format != GameConverter.Format && StepNames.Any(step => !running.Contains(step) && HasFilesOf(step)))
        {
            return $"The folder was converted into format {Format}, this converter makes format {GameConverter.Format}: convert everything, or give another folder";
        }

        var unfinished = Running.Where(step => !running.Contains(step)).ToList();
        return unfinished.Count == 0 ? null : $"The last conversion into this folder didn't finish its {string.Join(", ", unfinished)}: convert it too, or give another folder";
    }

    // Why what the steps left out have in the folder can't stay next to what the source gives, none when it can: one game in the folder
    public string? WhyNotKeep(SourceSummary source, IReadOnlyCollection<string> running)
    {
        var kept = StepNames.Where(step => !running.Contains(step) && HasFilesOf(step)).ToList();
        if (kept.Count == 0 || Source?.ReleaseId == source.ReleaseId)
        {
            return null;
        }

        return $"The folder's {string.Join(", ", kept)} are of {NameOf(Source)} and this is {NameOf(source)}: convert them too, or give another folder";
    }

    private static string NameOf(SourceSummary? source) => source?.ReleaseName ?? source?.ReleaseId ?? "a game of no known release";

    // A run starting: the steps left out keep what they have. Every name of the folder stays until it's been cleared
    public static OutputState Starting(OutputState? before, SourceSummary source, IReadOnlyCollection<string> running) => new()
    {
        Source = source,
        Steps = before?.Steps.Where(step => !running.Contains(step.Name)).ToList() ?? [],
        Package = !running.Contains(AssetsStep) ? before?.Package : null,
        Counts = !running.Contains(AssetsStep) && before != null ? before.Counts : new Dictionary<string, int>(),
        Languages = !running.Contains(MusicStep) && before != null ? before.Languages : [],
        Warnings = !running.Contains(AssetsStep) && before != null ? before.Warnings : [],
        Folders = before?.Folders ?? [],
        Running = running.ToList()
    };

    // The result of a step this run left out: Skipped only for a step that has nothing
    public StepResult LeftOut(string step) => Steps.FirstOrDefault(kept => kept.Name == step) ?? new StepResult(step, StepState.Skipped, "Left out");

    // The manifest's JSON, the mark's has what was running
    public JObject ToJson(bool isMark = false)
    {
        var version = typeof(GameConverter).Assembly.GetName().Version!;
        var json = new JObject
        {
            [nameof(Format)] = GameConverter.Format,
            ["Converter"] = $"{version.Major}.{version.Minor}.{version.Build}",
            [nameof(Source)] = Source == null ? null : SourceToJson(Source),
            [nameof(Package)] = Package == null ? null : new JObject { ["File"] = PcFormat.PackageFile, ["Index"] = Package.Index, [nameof(Source)] = SourceToJson(Package.Source) },
            [nameof(Languages)] = new JArray(Languages.Cast<object>().ToArray()),
            [nameof(Counts)] = new JObject(Counts.OrderBy(count => count.Key, StringComparer.Ordinal).Select(count => new JProperty(count.Key, count.Value))),
            [nameof(Steps)] = new JObject(Steps.Select(step => new JProperty(step.Name, StepToJson(step)))),
            [nameof(Warnings)] = new JArray(Warnings.Cast<object>().ToArray()),
            [nameof(Folders)] = new JArray(Folders.Cast<object>().ToArray())
        };
        if (isMark)
        {
            json[nameof(Running)] = new JArray(Running.Cast<object>().ToArray());
        }

        return json;
    }

    private static JObject SourceToJson(SourceSummary source)
    {
        var json = new JObject { ["Kind"] = source.Kind, ["ReleaseId"] = source.ReleaseId, ["ReleaseName"] = source.ReleaseName };
        if (source.ProjectName != null)
        {
            json["Project"] = source.ProjectName;
        }

        return json;
    }

    private static JObject StepToJson(StepResult step)
    {
        var json = new JObject { ["State"] = step.State.ToString(), ["Message"] = step.Message, ["Count"] = step.Count };
        if (step.Problems is { Count: > 0 })
        {
            json["Problems"] = new JArray(step.Problems.Cast<object>().ToArray());
        }

        return json;
    }
}
