using System.Collections.Concurrent;
using TT_Lab.Assets.Global;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Project;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Mods;

// What an install makes is its target's: a target is asked whether its output will do and which room it needs before anything is made, then given the
// composed project with what it's made of, and what it makes and leaves out is the install's result. The disc's image is the one no other is asked for
// (ModInstallerTests)
[Collection(ProjectCollection.Name)]
public sealed class InstallTargetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
    private readonly ConcurrentQueue<string> _log = new();

    public InstallTargetTests() => Log.LineWritten += OnLine;

    private string Data => Path.Combine(_root, "Data");

    private string Library => Path.Combine(_root, "Library");

    private string Output => Path.Combine(_root, "Out", "Made up.txt");

    public void Dispose()
    {
        Log.LineWritten -= OnLine;
        ProjectContext.Reset();
        if (Directory.Exists(_root))
        {
            TT_Lab.Tools.Install.ToolFolders.DeleteTree(_root);
        }
    }

    private void OnLine(string line, Log.LogType type) => _log.Enqueue(line);

    // What the target was asked and given, and what it does when it's made
    private sealed class FakeTarget(Func<InstallRun, InstallOutcome>? make = null) : InstallTarget
    {
        public override string Name => "the made-up file";

        public string? Refusal { get; init; }

        public long Room { get; init; }

        public List<(InstallPlan Plan, string Disc, string Output)> Asked { get; } = [];

        public List<InstallRun> Runs { get; } = [];

        public override string? WhyNotOutput(InstallPlan plan, string disc, string output)
        {
            Asked.Add((plan, disc, output));
            return Refusal;
        }

        public override IReadOnlyList<(string Folder, long Bytes)> RoomNeeded(ModInstallRequest request, long discBytes) => [(Path.GetDirectoryName(request.Output)!, Room)];

        public override InstallOutcome Make(InstallRun run)
        {
            Runs.Add(run);
            return make?.Invoke(run) ?? new InstallOutcome(run.Output, []);
        }
    }

    private sealed class Phases : IProgress<InstallProgress>
    {
        public List<InstallProgress> Reports { get; } = [];

        public void Report(InstallProgress value)
        {
            lock (Reports)
            {
                Reports.Add(value);
            }
        }
    }

    // A mod of its package alone, in the library
    private void MakeMod(FakeRelease release)
    {
        using var author = new TestProject(legacy: false);
        var mod = new TestMod(author, "a.mod") { Releases = [release.Record] };
        mod.Install();
        mod.Pack(Path.Combine(Library, "a.mod.ttmod"));
    }

    private ModInstallRequest Request(FakeRelease release, InstallTarget target)
    {
        var plan = InstallPlan.Resolve(new InstallRequest { Library = ModLibrary.Read(Library), Enabled = ["a.mod"], Disc = new DiscIdentity(release.Detected, release.Record.DiscSha256) });
        return new ModInstallRequest { Plan = plan, Disc = release.Folder, Target = target, Output = Output, DataFolder = Data };
    }

    [Fact]
    public async Task ATargetIsGivenTheComposedGameAndWhatItMakesIsTheResult()
    {
        using var release = FakeRelease.Make();
        MakeMod(release);
        (bool IsComposed, bool IsOpen, List<string> Mods, bool HasText) composed = default;
        var target = new FakeTarget(run =>
        {
            run.Report(InstallPhase.Package, "Making it up", 0.5);
            composed = (run.Project.IsComposed, ReferenceEquals(run.Project, ProjectContext.Current), run.Project.LoadedMods.Select(mod => mod.Id).ToList(),
                run.Project.AssetManager.GetAllAssetsOf<TextFile>().Count > 0);
            return new InstallOutcome(Path.Combine(_root, "elsewhere.txt"), ["Mod a.mod's magic: there's none here"]);
        });
        var request = Request(release, target);
        var phases = new Phases();
        using var cancel = new CancellationTokenSource();

        var result = await new ModInstaller().RunAsync(request, phases, cancel.Token);

        Assert.Equal((request.Plan, request.Disc, request.Output), Assert.Single(target.Asked));
        var run = Assert.Single(target.Runs);
        Assert.Equal((true, true, true), (composed.IsComposed, composed.IsOpen, composed.HasText));
        Assert.Equal(["a.mod"], composed.Mods);
        Assert.Same(request.Plan, run.Plan);
        Assert.Equal(["a.mod"], run.Mods.Select(mod => mod.Id));
        Assert.True(File.Exists(Path.Combine(run.Mods[0].Root, ModManifest.FileName)));
        Assert.Equal((new RetailCache(Data).FolderOf(release.Record), release.Record), (run.Release.Folder, run.Release.Record));
        Assert.Equal(Output, run.Output);
        Assert.Equal(cancel.Token, run.Cancel);

        Assert.Equal((Path.Combine(_root, "elsewhere.txt"), release.Record), (result.Output, result.Release));
        Assert.Equal(["Mod a.mod's magic: there's none here"], result.LeftOut);
        Assert.Contains(_log, line => line.EndsWith("Left out: Mod a.mod's magic: there's none here", StringComparison.Ordinal));
        Assert.Equal([InstallPhase.Plan, InstallPhase.Release, InstallPhase.Mods, InstallPhase.Compose, InstallPhase.Checks, InstallPhase.Package, InstallPhase.Done],
            phases.Reports.Select(report => report.Phase).Distinct());
        Assert.Contains(new InstallProgress(InstallPhase.Package, "Making it up", 0.5), phases.Reports);
        Assert.Equal(new InstallProgress(InstallPhase.Done, $"Made {result.Output}", 1), phases.Reports[^1]);
        // Nothing is built for another target
        Assert.False(Directory.Exists(Path.Combine(run.Release.InstallFolder, "build", "archives")));
        Assert.Null(ProjectContext.Current);
    }

    [Fact]
    public async Task AnOutputTheTargetRefusesStopsBeforeTheCache()
    {
        using var release = FakeRelease.Make();
        MakeMod(release);
        var target = new FakeTarget { Refusal = "That isn't a place for it" };

        var refusal = await Assert.ThrowsAsync<ModInstallException>(() => new ModInstaller().RunAsync(Request(release, target)));

        Assert.Equal((InstallPhase.Plan, "That isn't a place for it"), (refusal.Phase, refusal.Message));
        Assert.Empty(target.Runs);
        Assert.False(Directory.Exists(Path.Combine(Data, "releases")));
    }

    [Fact]
    public async Task TheRoomATargetNeedsIsLookedForBeforeTheCache()
    {
        using var release = FakeRelease.Make();
        MakeMod(release);
        var target = new FakeTarget { Room = 1L << 60 };

        var refusal = await Assert.ThrowsAsync<ModInstallException>(() => new ModInstaller().RunAsync(Request(release, target)));

        Assert.Equal(InstallPhase.Plan, refusal.Phase);
        Assert.StartsWith("Installing needs about ", refusal.Message);
        Assert.Empty(target.Runs);
        Assert.False(Directory.Exists(Path.Combine(Data, "releases")));
    }

    // A target that fails fails the install in the phase it's in, and the next install goes on as if it hadn't run
    [Fact]
    public async Task ATargetsFailureIsTheInstalls()
    {
        using var release = FakeRelease.Make();
        MakeMod(release);
        var installer = new ModInstaller();
        var failing = new FakeTarget(run =>
        {
            run.Report(InstallPhase.Package, "Making it up");
            throw new InvalidOperationException("there's nothing to make up");
        });

        var failure = await Assert.ThrowsAsync<ModInstallException>(() => installer.RunAsync(Request(release, failing)));

        Assert.Equal((InstallPhase.Package, "Installing failed while making the PC port's files: there's nothing to make up"), (failure.Phase, failure.Message));
        Assert.Null(ProjectContext.Current);

        // What it says to the player itself is told as it is
        var telling = new FakeTarget(_ => throw new ModInstallException(InstallPhase.Package, "The file is taken"));
        failure = await Assert.ThrowsAsync<ModInstallException>(() => installer.RunAsync(Request(release, telling)));
        Assert.Equal("The file is taken", failure.Message);
        Assert.Equal(Output, (await installer.RunAsync(Request(release, new FakeTarget()))).Output);
    }

    [Fact]
    public async Task ACancelledTargetsFileIsSaidToBeAsItWas()
    {
        using var release = FakeRelease.Make();
        MakeMod(release);
        using var cancel = new CancellationTokenSource();
        var target = new FakeTarget(run =>
        {
            cancel.Cancel();
            run.Cancel.ThrowIfCancellationRequested();
            return new InstallOutcome(run.Output, []);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ModInstaller().RunAsync(Request(release, target), null, cancel.Token));

        Assert.Contains(_log, line => line.EndsWith("Installing was cancelled, the made-up file is as it was", StringComparison.Ordinal));
        Assert.Null(ProjectContext.Current);
    }

    [Fact]
    public void AnInstallMakesTheDiscsImageUnlessItsAskedForSomethingElse()
    {
        var plan = InstallPlan.Resolve(new InstallRequest { Library = ModLibrary.Empty });
        var disc = Path.Combine(_root, "Game.iso");
        var request = new ModInstallRequest { Plan = plan, Disc = disc, Output = Output, DataFolder = Data };

        var image = Assert.IsType<ImageTarget>(request.Target);

        Assert.Equal("the image", image.Name);
        Assert.False(image.ReadsOutput);
        Assert.Equal("Choose where the image goes", image.WhyNotOutput(plan, disc, " "));
        Assert.Equal("The image can't be written over the game's disc it's made of", image.WhyNotOutput(plan, disc, Path.Combine(_root, ".", "Game.iso")));
        Assert.Null(image.WhyNotOutput(plan, disc, Output));
        Assert.Equal([(Path.Combine(_root, "Out"), 5000L)], image.RoomNeeded(request, 5000));
    }
}
