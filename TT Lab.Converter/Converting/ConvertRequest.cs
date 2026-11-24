using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TT_Lab.Converter.Converting;

// What a conversion is asked for: the game's disc (an image or a folder of its files) or a TT Lab project's folder, the folder the PC files go
// into and which steps run
internal sealed record ConvertRequest
{
    public required string Input { get; init; }

    public required string Output { get; init; }

    public bool Assets { get; init; } = true;

    public bool Music { get; init; } = true;

    public bool Videos { get; init; } = true;

    // Keeps the disc's unpacked game in the ModManager's data folder when this conversion made it: it's deleted at the end otherwise
    public bool KeepUnpacked { get; init; }

    // twinpss in place of the one in tools/ (--twinpss, TT_LAB_TWINPSS)
    public string? Twinpss { get; init; }

    // Where the releases' caches are, the ModManager's data folder (UserFolders.ModManagerData) when none: a player with both unpacks once
    public string? DataFolder { get; init; }

    public IReadOnlyList<string> Steps => OutputState.StepsOf(Assets, Music, Videos);

    // The same request by absolute paths, twinpss found: opening the source moves the current directory, and a relative path means another place after it
    public ConvertRequest WithFullPaths()
    {
        return this with { Input = Path.GetFullPath(Input), Output = Path.GetFullPath(Output), Twinpss = VideoConverter.FindTool(Twinpss) is { } tool ? Path.GetFullPath(tool) : null };
    }
}

internal enum ConvertStep
{
    Source,
    Assets,
    Music,
    Videos,
    Index,
    Done
}

// How a conversion goes: its step, what it's doing and how far the step got (0 to 1, none when it can't tell)
internal sealed record ConvertProgress(ConvertStep Step, string Message, double? Fraction = null)
{
    public static string NameOf(ConvertStep step) => step switch
    {
        ConvertStep.Source => "Reading the game",
        ConvertStep.Assets => "Converting the assets",
        ConvertStep.Music => "Converting the music",
        ConvertStep.Videos => "Converting the videos",
        ConvertStep.Index => "Writing the package",
        _ => "Done"
    };
}

internal enum StepState
{
    Done,
    Skipped,
    Failed
}

// A step's result as manifest.json has it: Failed names why in its message and keeps going, the other steps' results stand
internal sealed record StepResult(string Name, StepState State, string Message, int Count = 0, IReadOnlyList<string>? Problems = null);

// What the source was: a disc of a release or a project
internal sealed record SourceSummary(string Kind, string? ReleaseId, string? ReleaseName, string? ProjectName);

// The package a conversion wrote: the hash of its index, what a mod package says it's made over, and what it was made of, which a later run that left the
// assets out doesn't change
internal sealed record PackageState(string Index, SourceSummary Source);

internal sealed record ConvertResult(string Output, SourceSummary Source, IReadOnlyList<StepResult> Steps, TimeSpan Elapsed)
{
    public bool Succeeded => Steps.All(step => step.State != StepState.Failed);
}

// What keeps a conversion from starting or going on at all, for the user to read
internal sealed class ConvertException(string message, Exception? inner = null) : Exception(message, inner);
