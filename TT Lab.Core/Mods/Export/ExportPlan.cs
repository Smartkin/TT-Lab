using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Export;

internal enum ExportProblemSeverity
{
    // Export stays refused while there's one
    Error,
    Warning
}

// What keeps the project from being exported as a mod, or what the export is told it leaves out (the mods design's 2.2)
internal sealed record ExportProblem(ExportProblemSeverity Severity, string Message)
{
    public bool IsError => Severity == ExportProblemSeverity.Error;

    public static ExportProblem Error(string message) => new(ExportProblemSeverity.Error, message);

    public static ExportProblem Warning(string message) => new(ExportProblemSeverity.Warning, message);

    public override string ToString() => Message;
}

// How a file of the export is written into the mod (PackageRenamer)
internal enum ExportFileKind
{
    // A package's file: its URIs renamed, its name, alias and ID the mod's, its links to packages left out dropped
    PackageFile,
    // An asset's metadata: its URIs renamed, an ID made of its URI made of the new one
    Metadata,
    // JSON data (an asset's .data, a blueprint's .blab): its URIs renamed as text
    Json,
    // A TT Lab model file: its JSON's URIs renamed, its binary data as it is
    Model,
    // An AgentLab script: its references renamed
    Script,
    // An override file: its values and keys renamed, its sidecars' changes as they are
    Override,
    // Copied as it is: pictures, sounds, texts, raw items' formats, plugins' formats without links
    Copy,
    // A file of a plugin's format its links are in: their URIs renamed by the plugin's extractor's rewriter (ILinkRewriter)
    PluginFormat
}

// A file of the project the export writes into the mod: where it goes in the package, where it is, how it's written, the version of the game
// it's of (none for a package's file) and the asset it's of (the asset an override is of)
internal sealed record ExportFile(string Entry, string Source, ExportFileKind Kind, GamePlatform? Platform, IAsset? Asset)
{
    // A script taking the place of the game's or a mod's graph's: names of what isn't the game's are written as URIs (decision 19)
    public IAsset? LayeredOwner { get; init; }

    // An override written without its data file, which is what it replaces
    public bool DropsData { get; init; }

    // A package file's alias in the mod
    public string? PackageAlias { get; init; }
}

// The export as it will be made (the mods design's 2.7): the files with their entries, the packages and what they're named, what's left out
// and why, the manifest's fields but the engine's and the plugins' (made as it's written), and the gate's problems (ExportGate)
internal sealed class ExportPlan
{
    internal ExportPlan(IProject project, ModInfo info, PackageRenamer renamer)
    {
        Project = project;
        Info = info;
        Renamer = renamer;
    }

    public IProject Project { get; }

    // What it's exported as, the dialogue's fields
    public ModInfo Info { get; }

    public PackageRenamer Renamer { get; }

    public IReadOnlyList<ExportFile> Files { get; internal set; } = [];

    // The packages of the mod as its manifest lists them: its ID, then <id>.<package> of the user packages exported
    public IReadOnlyList<string> Packages { get; internal set; } = [];

    // The user packages left out
    public IReadOnlyList<string> LeftOutPackages { get; internal set; } = [];

    // The user packages exported that have no asset
    public IReadOnlyList<string> EmptyPackages { get; internal set; } = [];

    // The versions the project's exported files are of
    public IReadOnlyList<GamePlatform> ContentPlatforms { get; internal set; } = [];

    // The versions the mod names releases for: the ones chosen, else every version it has something of
    public IReadOnlyList<GamePlatform> Platforms { get; internal set; } = [];

    public IReadOnlyList<ReleaseRecord> Releases { get; internal set; } = [];

    public IReadOnlyList<ModDependency> Dependencies { get; internal set; } = [];

    public IReadOnlyList<(string Platform, ModContents Contents)> Contents { get; internal set; } = [];

    // The variation the project gave what it made, its own package's ID
    public string? NewAssetVariation { get; internal set; }

    // Overrides whose data file is what it replaces: written without it, or not at all when that's all they had
    public int IdenticalReplacements { get; internal set; }

    // Overrides of the game's or mods' packages themselves (whether they're enabled): the author's settings, never exported
    public int PackageOverrides { get; internal set; }

    // Files in the exported packages' folders that are no asset's or override's, told at Debug
    public IReadOnlyList<string> Unowned { get; internal set; } = [];

    // The assets of the exported packages, by their URIs in the project
    public IReadOnlyCollection<LabURI> ExportedAssets { get; internal set; } = [];

    // The game's and mods' assets the project's overrides exported change
    public IReadOnlyCollection<LabURI> OverriddenAssets { get; internal set; } = [];

    public bool HasPreview => Info.Preview != null;

    // The game's packages' check (RetailState.WhyNotExportableAsync), which hashes their files: given to PlanAsync, an earlier plan's is taken
    // as it is (Export Mod's checks after an edit)
    public RetailCheck? Retail { get; internal set; }

    public IReadOnlyList<ExportProblem> Problems { get; internal set; } = [];

    public IEnumerable<ExportProblem> Errors => Problems.Where(problem => problem.IsError);

    public IEnumerable<ExportProblem> Warnings => Problems.Where(problem => !problem.IsError);

    public bool CanExport => !Problems.Any(problem => problem.IsError);

    // The manifest of the plan exported at the time with the engine's changes and the plugins' parts it carries
    public ModManifest ManifestAt(DateTimeOffset exported, EngineManifest? engine = null, IReadOnlyList<ModPlugin>? plugins = null)
    {
        return new ModManifest
        {
            Id = Info.Id,
            Name = Info.Name,
            Version = Info.Version,
            Authors = Info.Authors.ToList(),
            Description = string.IsNullOrWhiteSpace(Info.Description) ? null : Info.Description,
            Preview = HasPreview ? ModPackageLayout.PreviewEntry : null,
            Exported = exported,
            NewAssetVariation = NewAssetVariation,
            Packages = Packages,
            Releases = Releases,
            Dependencies = Dependencies,
            Plugins = plugins ?? [],
            Engine = engine,
            Contents = Contents
        };
    }
}

// What the game's packages' check found: why they keep the project from being exported, none when they don't
internal sealed record RetailCheck(string? Problem);

// How an export goes: its step and how far it got (0 to 1, none when it can't tell)
internal sealed record ExportProgress(string Step, double? Fraction = null);

// The mod package an export wrote: its file, its manifest, how many files it has and how long it took
internal sealed record ExportResult(string Path, ModManifest Manifest, int Files, TimeSpan Took);

// An export that couldn't be made: the gate's errors, or what failed while it was written (nothing is left of its file)
internal sealed class ModExportException : Exception
{
    public ModExportException(string message, IReadOnlyList<string>? problems = null, Exception? inner = null) : base(message, inner)
    {
        Problems = problems ?? [];
    }

    public IReadOnlyList<string> Problems { get; }
}
