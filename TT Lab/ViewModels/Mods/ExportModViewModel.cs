using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Assets;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Mods.Install;
using TT_Lab.Project;
using TT_Lab.Tools;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Engine.Mods;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.ViewModels.Mods;

// A mod the project depends on as Export Mod lists it: the range of its versions the mod takes, checked as it's typed
public sealed class ExportDependencyRow : ReactiveObject
{
    private readonly string _version;
    private string _range;
    private string? _problem;

    internal ExportDependencyRow(LoadedMod mod, string range)
    {
        Id = mod.Id;
        _version = mod.Manifest.Version;
        Title = $"{mod.Manifest.Name} {mod.Manifest.Version} ({mod.Id})";
        _range = range;
        _problem = WhyNot(range);
    }

    public string Id { get; }

    public string Title { get; }

    public string Range
    {
        get => _range;
        set
        {
            this.RaiseAndSetIfChanged(ref _range, value);
            Problem = WhyNot(value);
        }
    }

    public string? Problem
    {
        get => _problem;
        private set => this.RaiseAndSetIfChanged(ref _problem, value);
    }

    private string? WhyNot(string range)
    {
        if (VersionRange.WhyNot(range.Trim()) is { } reason)
        {
            return reason;
        }

        return VersionRange.TryParse(range.Trim(), out var parsed) && SemVer.TryParse(_version, out var version) && !parsed.Contains(version)
            ? $"It doesn't take {_version}, the version the project has"
            : null;
    }
}

// A version of the game the mod can install on: ticked, the mod names the project's release of it
public sealed class ExportPlatformRow : ReactiveObject
{
    private bool _isIncluded;
    private bool _hasContent;

    internal ExportPlatformRow(GamePlatform platform, ReleaseRecord? release, bool isIncluded)
    {
        Platform = platform;
        Release = release == null
            ? "No release recorded: the project's game files of this version are of no release TT Lab knows, so the mod couldn't name the disc it installs on"
            : $"{release.Name}, {release.Executable} {Short(release.ExecutableSha256)}, the game's files {Short(release.DiscSha256)}";
        HasRelease = release != null;
        _isIncluded = isIncluded;
    }

    public GamePlatform Platform { get; }

    public string Title => Platform == GamePlatform.PS2 ? "PS2" : "Xbox";

    public string Release { get; }

    public bool HasRelease { get; }

    public bool IsIncluded
    {
        get => _isIncluded;
        set => this.RaiseAndSetIfChanged(ref _isIncluded, value);
    }

    // Whether the mod has something of the version: what it exports was made in the version's packages or changes their assets
    public bool HasContent
    {
        get => _hasContent;
        internal set
        {
            this.RaiseAndSetIfChanged(ref _hasContent, value);
            this.RaisePropertyChanged(nameof(Content));
        }
    }

    public string Content => HasContent ? "The mod has something of this version" : "The mod has nothing of this version";

    private static string Short(string hash) => hash.Length > 8 ? hash[..8] : hash;
}

// A package of the user's: ticked, it goes into the mod as <id>.<package>
public sealed class ExportPackageRow : ReactiveObject
{
    private bool _isIncluded;

    internal ExportPackageRow(string name, int assets, bool isIncluded)
    {
        Name = name;
        Details = assets == 1 ? "1 asset" : $"{assets} assets";
        _isIncluded = isIncluded;
    }

    public string Name { get; }

    public string Details { get; }

    public bool IsIncluded
    {
        get => _isIncluded;
        set => this.RaiseAndSetIfChanged(ref _isIncluded, value);
    }
}

// What Export picked: the plan checked last and where the mod goes
public sealed record ModExportChoice(ExportPlan Plan, string Output);

// Build > Export Mod... (the mods design's 2.1): what the project exports itself as (mod/mod.json, ModInfo), the mods it depends on with their
// ranges, the versions it installs on with their releases, the user packages it takes, the plugins and the engine changes it carries, where it
// goes, and the checks (ExportGate) made again a moment after every edit, the game's packages' check of the first one taken as it is (Check
// again makes every check). Export closes the dialogue with the plan checked last (ModExportChoice), which RunAsync writes as a busy operation
// of the project
public sealed partial class ExportModViewModel : ReactiveObject
{
    // How long after an edit the checks are made again
    internal static TimeSpan CheckDelay { get; set; } = TimeSpan.FromMilliseconds(400);

    private readonly ProjectManager _manager;
    private readonly IProject _project;
    private readonly string? _lastVersion;
    private readonly string _exportedId;
    private readonly CancellationTokenSource _close = new();
    private byte[]? _preview;
    private bool _platformsChosen;
    private bool _idFollowsAuthor;
    private bool _outputPicked;
    private bool _quiet;
    private int _edits;
    private int _checkedEdits = -1;
    private int _delays;
    private int _checks;
    // The check whose progress shows, none once it's done: its reports can come after it's done (the game's packages' check reports through the
    // thread pool), and the end of a check can come in a job of its own
    private int _reporting;
    private bool _running;
    private bool _fullWanted = true;
    private Task _runner = Task.CompletedTask;
    private RetailCheck? _retail;
    private ExportPlan? _plan;
    private string _id = string.Empty;
    private string _name = string.Empty;
    private string _version = string.Empty;
    private string _authors = string.Empty;
    private string _description = string.Empty;
    private string _output = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isIdReadOnly;

    [Reactive(SetModifier = AccessModifier.Private)]
    private Bitmap? _previewImage;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _previewProblem;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _outputProblem;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isChecking;

    [Reactive(SetModifier = AccessModifier.Private)]
    private double? _checkProgress;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _checkStatus = "Checking...";

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _contents = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canExport;

    public ExportModViewModel(ProjectManager manager)
    {
        _manager = manager;
        _project = manager.OpenedProject ?? throw new InvalidOperationException("No project is open");
        ModInfo? info = null;
        try
        {
            info = ModInfo.Read(_project.ProjectPath);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Notes.Add($"{ModInfo.FolderName}/{ModInfo.FileName} doesn't read ({exception.Message}): the fields are suggested anew, exporting writes it again");
        }

        info ??= ModInfo.Suggest(_project, Preferences.GetPreference<string>(UiPreferences.ModAuthor));
        info.FollowMods(_project);
        _lastVersion = info.LastVersion;
        _exportedId = info.Id;
        _idFollowsAuthor = !info.HasBeenExported;
        _isIdReadOnly = info.HasBeenExported;
        _platformsChosen = info.Platforms != null;
        _id = info.Id;
        _name = info.Name;
        _version = info.Version;
        _authors = string.Join(", ", info.Authors);
        _description = info.Description ?? string.Empty;
        SetPreview(info.Preview, false);
        foreach (var mod in _project.LoadedMods)
        {
            Dependencies.Add(Follow(new ExportDependencyRow(mod, info.Dependencies[mod.Id])));
        }

        foreach (var platform in new[] { GamePlatform.PS2, GamePlatform.Xbox })
        {
            var release = (_project as TT_Lab.Project.Project)?.ReleaseOf(platform);
            if (release != null || info.Platforms?.Contains(platform) == true)
            {
                Platforms.Add(Follow(new ExportPlatformRow(platform, release, info.Platforms?.Contains(platform) ?? true)));
            }
        }

        var excluded = info.ExcludedPackages.ToHashSet(StringComparer.Ordinal);
        var assets = _project.AssetManager.GetAssets().Where(asset => asset is not (Package or Folder) && !asset.IsInternal).ToLookup(asset => asset.Package);
        foreach (var package in UserPackages())
        {
            Packages.Add(Follow(new ExportPackageRow(package.Name, assets[package.URI].Count(), !excluded.Contains(package.Name))));
        }

        DescribePlugins();
        DescribeEngine();
        _output = ModExporter.DefaultOutput(_project, info);
        _outputProblem = WhyNotOutput(_output);
        var idle = this.WhenAnyValue(model => model.IsChecking, checking => !checking);
        ChangeIdCommand = ReactiveCommand.CreateFromTask(ChangeIdAsync, this.WhenAnyValue(model => model.IsIdReadOnly));
        PickPreviewCommand = ReactiveCommand.CreateFromTask(PickPreviewAsync);
        ClearPreviewCommand = ReactiveCommand.Create(() =>
        {
            PreviewProblem = null;
            SetPreview(null, true);
        }, this.WhenAnyValue(model => model.PreviewImage, (Bitmap? image) => image != null));
        BrowseOutputCommand = ReactiveCommand.CreateFromTask(BrowseOutputAsync);
        CheckAgainCommand = ReactiveCommand.Create(CheckAgain, idle);
        ExportCommand = ReactiveCommand.CreateFromTask(ExportAsync, this.WhenAnyValue(model => model.CanExport));
        CancelCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke());
        _runner = RunChecksAsync();
    }

    // What's asked before the ID changes and once the mod is exported, the answer's index: tests answer it
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> Ask { get; set; } = Controls.ChoiceDialogue.Ask;

    // The file manager the exported mod's folder opens in once it's asked for: tests keep it shut
    internal static Action<string> ShowInFolder { get; set; } = ExternalTools.ShowInFileManager;

    // The preview's picture and the mod package's file, which the dialogue picks with its window and tests give
    internal Func<Task<string?>> PickPicture { get; set; } = () => Task.FromResult<string?>(null);

    internal Func<string, Task<string?>> PickOutput { get; set; } = _ => Task.FromResult<string?>(null);

    public event Action? CloseRequested;

    // What Export picked, none until it's picked
    public ModExportChoice? Choice { get; private set; }

    public string Id
    {
        get => _id;
        set
        {
            if (_id == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _id, value);
            _idFollowsAuthor = false;
            FollowIdentity();
        }
    }

    public string Name
    {
        get => _name;
        set => Edit(ref _name, value);
    }

    public string Version
    {
        get => _version;
        set
        {
            if (_version == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _version, value);
            FollowIdentity();
        }
    }

    // The authors separated by commas
    public string Authors
    {
        get => _authors;
        set
        {
            if (_authors == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _authors, value);
            if (_idFollowsAuthor)
            {
                // The first export's ID follows the first author until it's typed
                this.RaiseAndSetIfChanged(ref _id, ModId.Suggest(SplitAuthors(value).FirstOrDefault(), _project.Name), nameof(Id));
                FollowIdentity();
                return;
            }

            Edited();
        }
    }

    public string Description
    {
        get => _description;
        set => Edit(ref _description, value);
    }

    public string Output
    {
        get => _output;
        set
        {
            if (_output == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _output, value);
            _outputPicked = true;
            OutputProblem = WhyNotOutput(value);
            UpdateCanExport();
        }
    }

    public string LastVersionText => _lastVersion is { } last ? $"Last exported as {last}, the version after it is suggested" : "Not exported yet";

    public string ProjectPackageText => $"The project's own package ({_project.BasePackage.Name}) always goes in, named {Id.Trim()} in the mod: its overrides of the game's and the mods' " +
                                        "assets and what it adds to their chunks";

    // Why the fields read the way they do (a mod.json that doesn't read)
    public ObservableCollection<string> Notes { get; } = [];

    public ObservableCollection<ExportDependencyRow> Dependencies { get; } = [];

    public ObservableCollection<ExportPlatformRow> Platforms { get; } = [];

    public ObservableCollection<ExportPackageRow> Packages { get; } = [];

    public ObservableCollection<string> Plugins { get; } = [];

    public ObservableCollection<string> Engine { get; } = [];

    public ObservableCollection<string> Errors { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    public bool HasDependencies => Dependencies.Count > 0;

    public bool HasPackages => Packages.Count > 0;

    public ReactiveCommand<Unit, Unit> ChangeIdCommand { get; }

    public ReactiveCommand<Unit, Unit> PickPreviewCommand { get; }

    public ReactiveCommand<Unit, Unit> ClearPreviewCommand { get; }

    public ReactiveCommand<Unit, Unit> BrowseOutputCommand { get; }

    public ReactiveCommand<Unit, Unit> CheckAgainCommand { get; }

    public ReactiveCommand<Unit, Unit> ExportCommand { get; }

    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    // The dialogue closed: its checks stop
    internal void Closed()
    {
        _close.Cancel();
        PreviewImage?.Dispose();
    }

    // The checks of the fields as they are now, made at once: Export's after an edit the delay hasn't checked yet, and the tests'
    internal async Task CheckNowAsync()
    {
        _delays++;
        if (!_running)
        {
            _runner = RunChecksAsync();
        }

        await _runner;
    }

    // What the mod is exported as, of the fields
    internal ModInfo Snapshot()
    {
        return new ModInfo
        {
            Id = Id.Trim(),
            Name = Name.Trim(),
            Version = Version.Trim(),
            LastVersion = _lastVersion,
            Authors = SplitAuthors(Authors),
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Dependencies = Dependencies.ToDictionary(row => row.Id, row => row.Range.Trim(), StringComparer.Ordinal),
            ExcludedPackages = Packages.Where(row => !row.IsIncluded).Select(row => row.Name).ToList(),
            Platforms = _platformsChosen ? Platforms.Where(row => row.IsIncluded).Select(row => row.Platform).ToList() : null,
            Preview = _preview
        };
    }

    // The export written as a busy operation of the project (WorkableProject off, the host's progress, which cancels it), mod/mod.json then
    // given the version exported, the first author remembered for the next projects' IDs, and the folder offered: none when it failed or was
    // cancelled, which the log says
    internal static async Task<ExportResult?> RunAsync(ProjectManager manager, ExportPlan plan, string output)
    {
        var info = plan.Info;
        var what = $"{info.Name} {info.Version}";
        ExportResult result;
        manager.WorkableProject = false;
        try
        {
            using (var progress = manager.ShowProgress($"Exporting {what}"))
            {
                var steps = new InlineProgress<ExportProgress>(step => progress.Report(step.Step, step.Fraction));
                result = await Task.Run(() => ModExporter.WriteAsync(plan, output, steps, progress.CancellationToken));
            }

            info.LastVersion = info.Version;
            try
            {
                info.Write(plan.Project.ProjectPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"{ModInfo.FolderName}/{ModInfo.FileName} couldn't be written, the next export suggests the fields of the last one: {exception.Message}",
                    Log.LogType.Warning);
            }

            if (info.Authors.FirstOrDefault() is { } author)
            {
                Preferences.SetPreference(UiPreferences.ModAuthor, author);
            }
        }
        catch (OperationCanceledException)
        {
            Log.WriteLine($"Exporting {what} was cancelled, nothing of its file is left", Log.LogType.Warning);
            return null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.WriteLine($"Error exporting {what}: {exception.Message}", Log.LogType.Error);
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            return null;
        }
        finally
        {
            manager.WorkableProject = true;
        }

        if (await Ask("Export Mod", $"{what} is exported into {result.Path}: {result.Files} files in {result.Took.TotalSeconds:F1} s.", ["Show in Folder"]) == 0)
        {
            ShowInFolder(result.Path);
        }

        return result;
    }

    private IEnumerable<Package> UserPackages()
    {
        var basePackage = _project.BasePackage;
        return _project.AssetManager.GetAllAssetsOf<Package>()
            .Where(package => !RetailPackages.IsRetail(package.URI) && package.URI != basePackage.URI && _project.ModOf(package.URI) == null)
            .OrderBy(package => package.Name, StringComparer.Ordinal);
    }

    private void DescribePlugins()
    {
        if (ModProviders.PluginParts is { } parts)
        {
            foreach (var (id, version) in parts.Required(_project))
            {
                Plugins.Add($"{id} {version}");
            }
        }
        else if (_project is TT_Lab.Project.Project { Plugins.Count: > 0 } own)
        {
            foreach (var plugin in own.Plugins)
            {
                Plugins.Add($"{plugin.Name} {plugin.Version} ({plugin.Id})");
            }
        }

        if (Plugins.Count == 0)
        {
            Plugins.Add("None: the project needs no plugin");
        }
    }

    private void DescribeEngine()
    {
        if (EngineFolder.OfProject(_project) is not { } folder)
        {
            Engine.Add(EngineMods.ModOf(_project) is { } engineMod
                ? $"No engine sources: the mod has no engine changes of its own, {engineMod.Manifest.Name} {engineMod.Manifest.Version}'s are installed with it"
                : "No engine sources: the mod has no engine changes");
            return;
        }

        if (folder.TryReadInfo(out var problem) is not { } info)
        {
            Engine.Add(problem!);
            return;
        }

        Engine.Add($"Made on {info.Repository}'s commit {info.BaseCommit[..Math.Min(8, info.BaseCommit.Length)]}" +
                   (info.BasedOn is { } basedOn ? $", on {basedOn.Id} {basedOn.Version}'s engine changes" : string.Empty));
        Engine.Add(EngineExport.LastBuild(folder) is { } build
            ? $"Last built {build.Built.ToLocalTime():g}, {(build.SourcesChanged ? "the sources changed since" : "nothing changed since")}: the export builds " +
              "the engine first, its patches are made of that build"
            : "Not built yet: the export builds the engine first, its patches are made of that build");
    }

    private T Follow<T>(T row) where T : ReactiveObject
    {
        row.PropertyChanged += (_, args) =>
        {
            if (_quiet || args.PropertyName is not (nameof(ExportDependencyRow.Range) or nameof(ExportPlatformRow.IsIncluded)))
            {
                return;
            }

            if (row is ExportPlatformRow)
            {
                _platformsChosen = true;
            }

            Edited();
        };
        return row;
    }

    private void Edit(ref string field, string value, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (field == value)
        {
            return;
        }

        this.RaiseAndSetIfChanged(ref field, value, property);
        Edited();
    }

    // The ID and the version name the default output and the project's package in the mod
    private void FollowIdentity()
    {
        this.RaisePropertyChanged(nameof(ProjectPackageText));
        if (!_outputPicked)
        {
            _output = ModExporter.DefaultOutput(_project, Snapshot());
            this.RaisePropertyChanged(nameof(Output));
            OutputProblem = WhyNotOutput(_output);
        }

        Edited();
    }

    private void Edited()
    {
        _edits++;
        UpdateCanExport();
        var delay = ++_delays;
        _ = CheckAfterDelayAsync(delay);
    }

    private async Task CheckAfterDelayAsync(int delay)
    {
        try
        {
            await Task.Delay(CheckDelay, _close.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // A later edit waits a delay of its own, and a check running takes the edits once it's done
        if (delay == _delays && !_running)
        {
            _runner = RunChecksAsync();
        }
    }

    // Every check made again, the game's packages' too
    internal void CheckAgain()
    {
        _fullWanted = true;
        _delays++;
        if (!_running)
        {
            _runner = RunChecksAsync();
        }
    }

    // One check at a time, again while the fields changed since the last one began, every check after the first taking its check of the game's
    // packages but Check again's
    private async Task RunChecksAsync()
    {
        _running = true;
        try
        {
            while (!_close.IsCancellationRequested && (_fullWanted || _checkedEdits != _edits))
            {
                var retail = _fullWanted ? null : _retail;
                _fullWanted = false;
                var edits = _edits;
                await CheckOnceAsync(retail);
                _checkedEdits = edits;
            }
        }
        finally
        {
            _running = false;
            IsChecking = false;
            UpdateCanExport();
        }
    }

    private async Task CheckOnceAsync(RetailCheck? retail)
    {
        var check = _reporting = ++_checks;
        IsChecking = true;
        CheckProgress = null;
        CheckStatus = retail == null ? "Checking the project and the game's packages..." : "Checking...";
        var progress = new InlineProgress<ExportProgress>(step => Dispatcher.UIThread.Post(() =>
        {
            if (check != _reporting)
            {
                return;
            }

            CheckStatus = step.Fraction is { } fraction ? $"{step.Step}: {fraction:P0}" : step.Step + "...";
            CheckProgress = step.Fraction;
        }));
        try
        {
            ExportPlan plan;
            try
            {
                plan = await ModExporter.PlanAsync(_project, Snapshot(), progress, _close.Token, retail);
            }
            finally
            {
                _reporting = 0;
            }

            _retail = plan.Retail;
            _plan = plan;
            Show(plan);
        }
        catch (OperationCanceledException) when (_close.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _plan = null;
            _retail = null;
            Errors.Clear();
            Warnings.Clear();
            Errors.Add($"The checks failed: {exception.Message}");
            CheckStatus = "The checks failed";
            Contents = string.Empty;
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
        }
        finally
        {
            CheckProgress = null;
        }
    }

    private void Show(ExportPlan plan)
    {
        Errors.Clear();
        Warnings.Clear();
        foreach (var problem in plan.Problems)
        {
            (problem.IsError ? Errors : Warnings).Add(problem.Message);
        }

        _quiet = true;
        try
        {
            foreach (var platform in plan.ContentPlatforms.Where(platform => Platforms.All(row => row.Platform != platform)))
            {
                var release = (_project as TT_Lab.Project.Project)?.ReleaseOf(platform);
                var index = platform == GamePlatform.PS2 ? 0 : Platforms.Count;
                Platforms.Insert(index, Follow(new ExportPlatformRow(platform, release, !_platformsChosen)));
            }

            foreach (var row in Platforms)
            {
                row.HasContent = plan.ContentPlatforms.Contains(row.Platform);
                if (!_platformsChosen)
                {
                    row.IsIncluded = plan.Platforms.Contains(row.Platform);
                }
            }
        }
        finally
        {
            _quiet = false;
        }

        var errors = plan.Problems.Count(problem => problem.IsError);
        var warnings = plan.Problems.Count - errors;
        CheckStatus = errors > 0
            ? $"{Count(errors, "problem")} {(errors == 1 ? "keeps" : "keep")} the mod from being exported"
            : $"Ready to export {Count(plan.Files.Count + (plan.HasPreview ? 1 : 0), "file")} of {Count(plan.Packages.Count, "package")}" +
              (warnings > 0 ? $", {Count(warnings, "warning")} below" : string.Empty);
        Contents = string.Join("; ", plan.Contents.Select(content => $"{content.Platform}: {Count(content.Contents.Overrides, "override")}, " +
                                                                     $"{Count(content.Contents.NewAssets, "new asset")}, {Count(content.Contents.Chunks.Count, "chunk")}"));
    }

    private void UpdateCanExport()
    {
        CanExport = !_running && _checkedEdits == _edits && _plan is { CanExport: true } && OutputProblem == null;
    }

    private async Task ChangeIdAsync()
    {
        var question = $"The mod was exported as {_exportedId}. Players and the mods depending on it take a mod of another ID for another mod: what installs " +
                       $"{_exportedId} goes on installing it, and the mods depending on {_exportedId} don't take this one. Change the ID anyway?";
        if (await Ask("Change the mod's ID", question, ["Change the ID"]) == 0)
        {
            IsIdReadOnly = false;
        }
    }

    private async Task PickPreviewAsync()
    {
        if (await PickPicture() is not { } file)
        {
            return;
        }

        try
        {
            var png = await Task.Run(() => ModInfo.PreviewOf(File.ReadAllBytes(file)));
            PreviewProblem = null;
            SetPreview(png, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            PreviewProblem = $"{Path.GetFileName(file)} isn't the preview: {exception.Message}";
        }
    }

    private void SetPreview(byte[]? png, bool edited)
    {
        _preview = png;
        var old = PreviewImage;
        try
        {
            using var stream = png == null ? null : new MemoryStream(png);
            PreviewImage = stream == null ? null : new Bitmap(stream);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The PNG goes into the mod all the same, what can't show it here is Avalonia's
            PreviewImage = null;
            PreviewProblem = $"The preview can't be shown: {exception.Message}";
        }

        old?.Dispose();
        if (edited)
        {
            Edited();
        }
    }

    private async Task BrowseOutputAsync()
    {
        if (await PickOutput(Path.GetFileName(Output)) is { } output)
        {
            Output = output;
        }
    }

    private async Task ExportAsync()
    {
        await CheckNowAsync();
        if (!CanExport || _plan == null)
        {
            return;
        }

        Choice = new ModExportChoice(_plan, Path.GetFullPath(Output.Trim()));
        CloseRequested?.Invoke();
    }

    private static string? WhyNotOutput(string output)
    {
        output = output.Trim();
        if (output.Length == 0)
        {
            return "Pick where the mod package goes";
        }

        if (!Path.IsPathFullyQualified(output))
        {
            return $"{output} isn't a whole path: pick where the mod package goes";
        }

        return output.EndsWith(ModPackage.Extension, StringComparison.OrdinalIgnoreCase) ? null : $"A mod package's file ends with {ModPackage.Extension}, what the ModManager's library takes";
    }

    private static List<string> SplitAuthors(string authors)
    {
        return authors.Split(',').Select(author => author.Trim()).Where(author => author.Length > 0).ToList();
    }

    private static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";
}
