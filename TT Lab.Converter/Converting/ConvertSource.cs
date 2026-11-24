using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Pc;
using TT_Lab.Project;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Converting;

// What a conversion's input is, before anything is unpacked: a project's folder has a .tson, anything else is the game's disc
internal enum InputKind
{
    Disc,
    Project
}

// What's said of an input: the release or project found under it, or why it can't be converted
internal sealed record InputCheck(InputKind Kind, string Description, ReleaseRecord? Release, string? Problem)
{
    public bool IsUsable => Problem == null;
}

// The game a conversion reads, open: a project read through the asset API whatever made it. A disc is unpacked into a release's cache of the
// ModManager's data folder (a player with both programs unpacks once) and opened as a project of no mods, its lock held until the conversion is
// over. A cache this conversion made goes at the end, before the lock does, unless it's kept: one that was there when it got the lock stays
internal sealed class ConvertSource : IDisposable
{
    private const string ProjectExtension = "*.tson";

    private readonly ProjectManager _manager;
    private readonly string? _directory;
    private RetailCache? _cache;
    private IDisposable? _held;
    private ReleaseRecord? _madeCache;

    private ConvertSource(ProjectManager manager, string directory)
    {
        _manager = manager;
        _directory = directory;
    }

    public TT_Lab.Project.Project Project { get; private set; } = null!;

    public SourceSummary Summary { get; private set; } = null!;

    // Where the music and the videos are: the cache's copy of the disc, a project's disc folder
    public string? DiscFolder { get; private set; }

    public static bool IsProject(string input) => Directory.Exists(input) && Directory.GetFiles(input, ProjectExtension).Length > 0;

    // Says what's under the input, which release of the game with its files checked when it's a disc: a disc's fingerprint is read off every file
    // of the game
    public static InputCheck Check(string input, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (IsProject(input))
        {
            return CheckProject(input);
        }

        try
        {
            using var disc = DiscSource.Open(input);
            var release = DiscRelease.Detect(disc);
            if (release.Platform != GamePlatform.PS2)
            {
                return new InputCheck(InputKind.Disc, release.Name, null, $"{release.Name}: the Xbox version can't be converted yet, give a PS2 disc");
            }

            var fingerprint = DiscFingerprint.Compute(disc, release.Platform, progress, cancel);
            var record = new ReleaseRecord(release.Platform.ToString(), release.Id, release.Name, release.Executable, release.ExecutableSha256, fingerprint);
            return new InputCheck(InputKind.Disc, $"{release.Name} ({Path.GetFileName(release.Executable)}), checked", record, null);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new InputCheck(InputKind.Disc, string.Empty, null, exception.Message);
        }
    }

    private static InputCheck CheckProject(string folder)
    {
        try
        {
            var project = TT_Lab.Project.Project.ReadProjectFile(Directory.GetFiles(folder, ProjectExtension)[0]);
            if (project.Version != TT_Lab.Project.Project.CURRENT_VERSION)
            {
                return new InputCheck(InputKind.Project, project.Name, null, $"{project.Name} is a project of TT Lab {project.Version}: open it in TT Lab {TT_Lab.Project.Project.CURRENT_VERSION} first");
            }

            // A version of game files of no release TT Lab knows has none recorded, a project made without its disc none either
            var release = project.ReleaseOf(GamePlatform.PS2);
            if (release == null && project.ReleaseOf(GamePlatform.Xbox) != null && string.IsNullOrEmpty(project.DiscContentPathPS2))
            {
                return new InputCheck(InputKind.Project, project.Name, null, $"{project.Name} has no PS2 version: the Xbox version can't be converted yet");
            }

            return new InputCheck(InputKind.Project, $"Project {project.Name} ({release?.Name ?? "PS2"})", release, null);
        }
        catch (Exception exception) when (exception is ProjectException or IOException or UnauthorizedAccessException)
        {
            return new InputCheck(InputKind.Project, string.Empty, null, exception.Message);
        }
    }

    public static async Task<ConvertSource> OpenAsync(ProjectManager manager, ConvertRequest request, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        var source = new ConvertSource(manager, Directory.GetCurrentDirectory());
        try
        {
            if (IsProject(request.Input))
            {
                source.OpenProject(request.Input, progress);
            }
            else
            {
                await source.OpenDiscAsync(request, progress, cancel);
            }

            return source;
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    private void OpenProject(string folder, IProgress<ConvertProgress>? progress)
    {
        var check = CheckProject(folder);
        if (check.Problem != null)
        {
            throw new ConvertException(check.Problem);
        }

        progress?.Report(new ConvertProgress(ConvertStep.Source, $"Opening {check.Description}"));
        try
        {
            Project = (TT_Lab.Project.Project)_manager.OpenToRead(folder);
        }
        catch (ProjectException exception)
        {
            throw new ConvertException(exception.Message, exception);
        }

        if (Project.AssetManager.GetAllAssetsOf<Package>().FirstOrDefault(package => PcFormat.IsReserved(package.Name)) is { } reserved)
        {
            throw new ConvertException($"The project has a package named {reserved.Name}, which would share a folder or file of the conversion's: rename it to convert the project");
        }

        DiscFolder = Project.DiscContentPathPS2;
        Summary = new SourceSummary("project", check.Release?.Id, check.Release?.Name, Project.Name);
    }

    private async Task OpenDiscAsync(ConvertRequest request, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        progress?.Report(new ConvertProgress(ConvertStep.Source, "Checking the game's files"));
        var check = Check(request.Input, new InlineProgress<double>(fraction => progress?.Report(new ConvertProgress(ConvertStep.Source, "Checking the game's files", fraction))), cancel);
        cancel.ThrowIfCancellationRequested();
        if (check.Problem != null)
        {
            throw new ConvertException(check.Problem);
        }

        var record = check.Release!;
        _cache = new RetailCache(request.DataFolder ?? UserFolders.ModManagerData);
        Report(progress, new InstallProgress(InstallPhase.Release, $"Preparing the game's files of {record.Name}"));
        _held = await _cache.LockAsync(record, new InlineProgress<InstallProgress>(step => Report(progress, step)), cancel);
        // Told with the lock held, a cache another process finished while this one waited isn't this one's. Before it's made: what a cancelled unpack
        // leaves goes too
        _madeCache = _cache.Has(record) || request.KeepUnpacked ? null : record;
        CachedRelease release;
        using (var disc = DiscSource.Open(request.Input))
        {
            try
            {
                release = _cache.Ensure(disc, record, _manager, new InlineProgress<InstallProgress>(step => Report(progress, step)), cancel);
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or ProjectException)
            {
                throw new ConvertException($"The game's files of {record.Name} couldn't be unpacked: {exception.Message}", exception);
            }
        }

        progress?.Report(new ConvertProgress(ConvertStep.Source, "Opening the game's assets"));
        Project = InstallProject.Open(_manager, release, []);
        DiscFolder = release.DiscFolder;
        Summary = new SourceSummary("disc", record.Id, record.Name, null);
    }

    private static void Report(IProgress<ConvertProgress>? progress, InstallProgress step) => progress?.Report(new ConvertProgress(ConvertStep.Source, step.Step, step.Fraction));

    public void Dispose()
    {
        if (_manager.OpenedProject != null)
        {
            _manager.CloseProject();
        }

        // Out of the cache first: Windows doesn't delete the current directory
        if (_directory != null && Directory.Exists(_directory))
        {
            Directory.SetCurrentDirectory(_directory);
        }

        if (_madeCache != null)
        {
            try
            {
                _cache!.ClearHeld(_madeCache);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"{_cache!.FolderOf(_madeCache)} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
            }

            _madeCache = null;
        }

        _held?.Dispose();
        _held = null;
    }
}
