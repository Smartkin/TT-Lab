using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Discs;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Pcsx2;
using Twinsanity.TwinsanityInterchange.Enumerations;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Build;

// Build ISO with engine sources (the decomp design's 4.1): the engine's normal build goes on the staged disc as SLES_525.68, built before the
// chunks, the disc folder keeping the retail executable; a project without them keeps the disc's, an engine that doesn't build makes no
// image, an executable ending past the retail one's end is warned about. Through FakeEngine and the image maker's seam
[Collection(ProjectCollection.Name)]
public sealed class EngineImageTests
{
    // The fake engine and a project of its PAL disc whose images are the lists of their folders, made on the test's own flow: the fake's
    // seams are AsyncLocals, which an async method's callers never see. A legacy project's game packages take the assets a whole build needs
    private static (FakeEngine Engine, TestProject Project, List<string> Packed) Setup(bool legacy = false)
    {
        var engine = new FakeEngine();
        var project = new TestProject(legacy: legacy);
        project.Project.DiscContentPathPS2 = engine.MakeDisc();
        var packed = new List<string>();
        project.Project.MakePs2Image = (folder, image) =>
        {
            lock (packed)
            {
                packed.Add(folder);
            }

            File.WriteAllText(image, string.Join('\n', Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)));
        };
        return (engine, project, packed);
    }

    private static async Task<EngineFolder> AddEngineAsync(FakeEngine engine, TestProject project)
    {
        engine.MakeOwnToolchain();
        engine.MakeOwnPython();
        return await EngineSetup.AddAsync(project.Project, null, CancellationToken.None);
    }

    // What the last build wrote, for the image's archive
    private static void WriteBuiltFiles(TestProject project)
    {
        var file = Path.Combine(project.Project.ProjectPath, "build", "archives", "Startup", "Default.rm2");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, [1, 2, 3]);
    }

    private static string Staged(TestProject project) => Path.Combine(project.Project.GetPs2StagingPath(), RetailExecutables.PalName);

    private static string Image(TestProject project) => Path.Combine(project.Project.ProjectPath, "build", "image", $"{project.Project.Name}.iso");

    private static int BuildRuns(FakeEngine engine, bool development = false)
    {
        return engine.CommandsOf("python").Count(command => command.Arguments.Contains("tools/build.py") && command.Arguments.Contains("--tt-lab-dev") == development);
    }

    private static List<(string Line, Log.LogType Type, Log.SourceLocation? Location)> Entries(Action run)
    {
        var entries = new List<(string, Log.LogType, Log.SourceLocation?)>();
        Action<string, Log.LogType, Log.SourceLocation?> listener = (line, type, location) =>
        {
            lock (entries)
            {
                entries.Add((line, type, location));
            }
        };
        Log.EntryWritten += listener;
        try
        {
            run();
        }
        finally
        {
            Log.EntryWritten -= listener;
        }

        return entries;
    }

    [Fact]
    public async Task TheEnginesExecutableGoesOnTheStagedDiscAndTheDiscKeepsItsOwn()
    {
        var (engine, project, packed) = Setup();
        using (engine)
        using (project)
        {
            var folder = await AddEngineAsync(engine, project);
            WriteBuiltFiles(project);

            project.Project.CreatePs2ArchivesAndIso();

            Assert.Equal(1, BuildRuns(engine));
            Assert.Equal(0, BuildRuns(engine, development: true));
            Assert.Equal(engine.NormalElf, File.ReadAllBytes(Staged(project)));
            Assert.Equal(engine.NormalElf, File.ReadAllBytes(folder.ExecutablePath(EngineTarget.Normal)));
            Assert.Equal(engine.RetailExecutable, File.ReadAllBytes(Path.Combine(project.Project.DiscContentPathPS2!, RetailExecutables.PalName)));
            Assert.Equal([project.Project.GetPs2StagingPath()], packed);
            Assert.Contains(Staged(project), File.ReadAllText(Image(project)));

            // Built again it's ninja's to say nothing changed, and the image is made again of the same executable
            project.Project.CreatePs2ArchivesAndIso();
            Assert.Equal(2, BuildRuns(engine));
            Assert.Equal(engine.NormalElf, File.ReadAllBytes(Staged(project)));
            Assert.Equal(2, packed.Count);
        }
    }

    [Fact]
    public void AProjectWithoutEngineSourcesKeepsTheDiscsExecutable()
    {
        var (engine, project, packed) = Setup();
        using (engine)
        using (project)
        {
            WriteBuiltFiles(project);

            project.Project.CreatePs2ArchivesAndIso();

            Assert.Empty(engine.Commands);
            Assert.Equal(engine.RetailExecutable, File.ReadAllBytes(Staged(project)));
            Assert.Single(packed);
            Assert.Empty(EngineExecutable.For(project.Project));
        }
    }

    [Fact]
    public async Task AnEngineThatDoesntBuildMakesNoImage()
    {
        var (engine, project, packed) = Setup();
        using (engine)
        using (project)
        {
            var folder = await AddEngineAsync(engine, project);
            WriteBuiltFiles(project);
            engine.BuildExitCode = 1;
            engine.BuildOutput.AddRange(["src/game/a.cpp:9:3: error: 'g' was not declared in this scope", "ninja: build stopped: subcommand failed."]);

            EngineSetupException refusal = null!;
            var entries = Entries(() => refusal = Assert.Throws<EngineSetupException>(() => project.Project.CreatePs2ArchivesAndIso()));

            Assert.Contains("The engine didn't build, no image is made", refusal.Message);
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Location == new Log.SourceLocation(Path.Combine(folder.Root, "src", "game", "a.cpp"), 9, 3));
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.EndsWith("The engine didn't build: 1 error, 0 warnings", StringComparison.Ordinal));
            Assert.Empty(packed);
            Assert.False(File.Exists(Image(project)));
            Assert.False(Directory.Exists(project.Project.GetPs2StagingPath()));

            // Build ISO's menu entry logs why
            var failed = Entries(() =>
            {
                project.Manager.BuildPs2Iso();
                var waited = System.Diagnostics.Stopwatch.StartNew();
                while (!project.Manager.WorkableProject && waited.Elapsed < TimeSpan.FromSeconds(30))
                {
                    Thread.Sleep(20);
                }
            });
            Assert.True(project.Manager.WorkableProject);
            Assert.Contains(failed, entry => entry.Type == Log.LogType.Error &&
                                             entry.Line.EndsWith("Error creating PS2 ISO: The engine didn't build, no image is made: its errors are in the Log", StringComparison.Ordinal));
            Assert.Empty(packed);

            // Cancelled, it's no image either
            engine.BuildExitCode = 0;
            engine.HoldsBuild = true;
            var cancelling = Task.Run(async () =>
            {
                while (!EngineBuild.IsRunning)
                {
                    await Task.Delay(10);
                }

                EngineBuild.CancelAll();
            });
            refusal = Assert.Throws<EngineSetupException>(() => project.Project.CreatePs2ArchivesAndIso());
            await cancelling;
            Assert.Contains("cancelled", refusal.Message);
            Assert.Empty(packed);
        }
    }

    // Build ISO of a project never built says so before the engine's build, which takes its time
    [Fact]
    public async Task AnImageOfNoBuiltFilesIsRefusedBeforeTheEnginesBuilt()
    {
        var (engine, project, packed) = Setup();
        using (engine)
        using (project)
        {
            await AddEngineAsync(engine, project);

            var refusal = Assert.Throws<DirectoryNotFoundException>(() => project.Project.CreatePs2ArchivesAndIso());

            Assert.Contains("the PS2 version has to be built first", refusal.Message);
            Assert.Equal(0, BuildRuns(engine));
            Assert.Empty(packed);
        }
    }

    [Fact]
    public async Task EngineSourcesOnADiscOfAnotherReleaseAreRefusedBeforeAnythingsBuilt()
    {
        var (engine, project, packed) = Setup();
        using (engine)
        using (project)
        {
            await AddEngineAsync(engine, project);
            WriteBuiltFiles(project);
            using var ntsc = new FakeDisc(GamePlatform.PS2, DiscRelease.Ps2Ntsc200);
            project.Project.DiscContentPathPS2 = ntsc.Folder;
            var builds = BuildRuns(engine);

            var refusal = Assert.Throws<EngineSetupException>(() => project.Project.CreatePs2ArchivesAndIso());

            Assert.Contains("this project's disc is NTSC 2.00", refusal.Message);
            Assert.Equal(builds, BuildRuns(engine));
            Assert.Empty(packed);
        }
    }

    [Fact]
    public async Task AnExecutableEndingPastTheRetailOnesEndWarnsOfTheSmallerHeap()
    {
        var (engine, project, _) = Setup();
        using (engine)
        using (project)
        {
            await AddEngineAsync(engine, project);
            WriteBuiltFiles(project);
            var quiet = Entries(() => project.Project.CreatePs2ArchivesAndIso());
            Assert.DoesNotContain(quiet, entry => entry.Line.Contains("heap", StringComparison.Ordinal));

            engine.NormalElf = TestElf.Make(new Dictionary<string, uint> { ["main"] = TestElf.LoadAddress, ["_end"] = 0x3E0000 });
            var entries = Entries(() => project.Project.CreatePs2ArchivesAndIso());

            var warning = Assert.Single(entries, entry => entry.Type == Log.LogType.Warning && entry.Line.Contains("heap", StringComparison.Ordinal));
            Assert.EndsWith("The engine's executable ends at 0x3E0000, 0x4E00 bytes past the retail one's 0x3DB200: the game's heap, which starts where the " +
                            "executable ends, gets 19.5 KB smaller", warning.Line);
            Assert.Equal(engine.NormalElf, File.ReadAllBytes(Staged(project)));
        }

        // An executable of no _end ends with its last segment
        var unnamed = ElfFile.Parse(TestElf.Make(new Dictionary<string, uint>(), new Dictionary<uint, uint> { [0x100200] = 1 }, symbolTable: false));
        Assert.Equal(unnamed.Segments.Max(segment => segment.Address + segment.MemorySize), EngineExecutable.EndOf(unnamed));
        Assert.Null(EngineExecutable.HeapWarning(ElfFile.Parse(TestElf.Make(new Dictionary<string, uint> { ["_end"] = EngineExecutable.RetailEnd }))));
    }

    [Fact]
    public async Task AWholeBuildBuildsTheEngineBeforeTheChunks()
    {
        var (engine, project, packed) = Setup(legacy: true);
        using (engine)
        using (project)
        {
            await AddEngineAsync(engine, project);
            var global = project.Project.GlobalPackagePS2;
            project.BuildProjectTree(Path.Combine(global.Name, "Startup"), Path.Combine(global.Name, "Language", "Code"));
            var defaultChunk = project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default");
            project.GetFolder(global, "Startup").AddChild(defaultChunk);
            var particles = project.Add(new Particles { Chunk = "startup/default" }, "Global Particles", Constants.LEVEL_PARTICLES_ITEM);
            particles.SetData(new ParticleData(particles));
            particles.Serialize(SerializationFlags.SaveData);
            defaultChunk.ChunkResources.Add(particles.URI);
            var english = project.Add(new TextFile { GlobalPath = "Language/Code" }, "English");
            english.SetData(new TextFileData(english, "Hello"));
            project.GetFolder(global, "Language", "Code").AddChild(english);
            var chunk = Path.Combine(project.Project.ProjectPath, "build", "archives", "Startup", "Default.rm2");
            var order = new List<string>();
            engine.Handle(command => command.Arguments.Contains("tools/build.py"), process =>
            {
                order.Add(File.Exists(chunk) ? "engine after the chunks" : "engine");
                var elf = Path.Combine(process.Command.WorkingDirectory!, "build", "SLES_525.68.elf");
                Directory.CreateDirectory(Path.GetDirectoryName(elf)!);
                File.WriteAllBytes(elf, engine.NormalElf);
                return Task.FromResult(0);
            });
            var made = project.Project.MakePs2Image;
            project.Project.MakePs2Image = (folder, image) =>
            {
                order.Add(File.Exists(chunk) ? "image" : "image without the chunks");
                made(folder, image);
            };

            project.Project.PackAssetsPS2();

            Assert.Equal(["engine", "image"], order);
            Assert.Equal(engine.NormalElf, File.ReadAllBytes(Staged(project)));
            Assert.Single(packed);
        }
    }
}
