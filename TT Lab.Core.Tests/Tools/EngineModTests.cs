using System.Security.Cryptography;
using System.Text;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Engine.Mods;
using TT_Lab.Tools.Engine.Patches;
using TT_Lab.Tools.Pcsx2;
using Twinsanity.AgentLab;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Tools;

// Engine mods (the decomp design's 5): a project's engine changes exported as the source patch against the pristine tree, the binary patch of
// the built executable against the retail one and engine/agentlab.json with the section of their hashes, which give the engine folder and the
// executable back; no section of an engine folder without changes of its own; an engine mod's files checked and its executable made only of
// the PAL retail one; engine sources made of an engine mod's changes, built on it; a project depending on an engine mod without engine sources
// building its disc with the mod's executable and its scripts with the mod's commands. Through FakeEngine: nothing is downloaded or run
[Collection(ProjectCollection.Name)]
public sealed class EngineModTests : IDisposable
{
    private const string Script =
        "behaviour TEST_BEHAVIOUR {\n" +
        "   state State_0() {\n" +
        "      if IsOnTheMoon(3) > 0.5 {\n" +
        "         SetMoonGravity(0.5, {instant = true, kind = 3});\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"engine_mods_{Guid.NewGuid():N}");

    public void Dispose()
    {
        ProjectContext.Reset();
        if (Directory.Exists(_root))
        {
            TT_Lab.Tools.Install.ToolFolders.DeleteTree(_root);
        }
    }

    private static FakeEngine MakeEngine()
    {
        var engine = new FakeEngine();
        engine.MakeOwnToolchain();
        engine.MakeOwnPython();
        return engine;
    }

    // The release of the fake's PAL disc, which the projects record and the mods name
    private static ReleaseRecord ReleaseOf(FakeEngine engine)
    {
        return new ReleaseRecord("PS2", DiscRelease.Ps2Pal101, "PS2 PAL 1.01", RetailExecutables.PalName, FakeEngine.Sha256(engine.RetailExecutable), new string('d', 64));
    }

    // A project of the fake's PAL disc out of legacy mode, written the way unpacking writes the game's packages with their records
    private static TestProject MakeProject(FakeEngine engine)
    {
        var project = new TestProject(legacy: false);
        project.Project.DiscContentPathPS2 = engine.MakeDisc();
        project.Project.RecordRelease(ReleaseOf(engine));
        project.WriteRetail();
        RetailManifest.Write(project.Project, RetailPackages.Names);
        return project;
    }

    // The engine folder's C++ changed (a.cpp edited, b.cpp added, a.h deleted) and its AgentLab additions written
    private static void ChangeEngine(EngineFolder folder)
    {
        File.WriteAllText(Path.Combine(folder.Root, "src", "game", "a.cpp"), "#include \"game/a.h\"\n\nint a = 2;\nint moon = 3;\n");
        File.WriteAllText(Path.Combine(folder.Root, "src", "game", "b.cpp"), "int b = 4;");
        File.Delete(Path.Combine(folder.Root, "include", "game", "a.h"));
        File.WriteAllText(folder.AgentLabPath, FakeEngine.AgentLabAdditions);
    }

    // A folder's files an engine's source patch is of: what its .gitignore doesn't ignore, by path with '/'
    private static SortedDictionary<string, string> Sources(string folder)
    {
        var ignore = IgnoreRules.Of(folder);
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/');
            if (!ignore.IsIgnored(path, false))
            {
                files[path] = File.ReadAllText(file);
            }
        }

        return files;
    }

    private string Staging(string name)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static Stream? Open(string folder, string entry)
    {
        var path = EngineMods.FileOf(folder, entry);
        return File.Exists(path) ? File.OpenRead(path) : null;
    }

    private async Task<string> ExportAsync(TestProject project, string id)
    {
        var plan = await ModExporter.PlanAsync(project.Project, new ModInfo { Id = id, Name = $"Mod {id}", Version = "1.0.0", Authors = ["Smartkin"] });
        Assert.True(plan.CanExport, string.Join("; ", plan.Errors));
        return (await ModExporter.WriteAsync(plan, Path.Combine(_root, $"{id}.ttmod"))).Path;
    }

    [Fact]
    public async Task AnEnginesChangesAreItsPatchesWhichGiveTheFolderAndTheExecutableBack()
    {
        using var engine = MakeEngine();
        using var project = MakeProject(engine);
        var folder = await EngineSetup.AddAsync(project.Project, null, CancellationToken.None);
        ChangeEngine(folder);
        var staging = Staging("export");

        var section = await new EngineExport().CreateAsync(project.Project, staging, null, CancellationToken.None);

        Assert.NotNull(section);
        Assert.Equal(FakeEngine.Commit, section!.BaseCommit);
        Assert.Equal(engine.TreeSha256, section.BaseTreeSha256);
        Assert.Equal(DiscRelease.Ps2Pal101, section.Release);
        Assert.Equal(RetailExecutables.Pal, section.RetailExecutable);
        Assert.Equal(new EngineBuiltExecutable(engine.NormalElf.Length, FakeEngine.Sha256(engine.NormalElf)), section.Executable);
        Assert.Null(section.BasedOn);
        Assert.Equal(["engine/source.patch", "engine/SLES_525.68.ttpatch", "engine/agentlab.json"], section.Files);
        foreach (var (entry, sha256) in new[] { (section.SourcePatch.File, section.SourcePatch.Sha256), (section.BinaryPatch.File, section.BinaryPatch.Sha256), (section.AgentLab!.File, section.AgentLab.Sha256) })
        {
            Assert.Equal(sha256, FakeEngine.Sha256(File.ReadAllBytes(EngineMods.FileOf(staging, entry))));
        }

        var patch = File.ReadAllText(EngineMods.FileOf(staging, section.SourcePatch.File));
        Assert.Equal(["agentlab.json", "include/game/a.h", "src/game/a.cpp", "src/game/b.cpp"], SourcePatch.Summary(patch).Select(file => file.Path));
        Assert.Equal(4, section.SourcePatch.Files);
        Assert.Equal(FakeEngine.AgentLabAdditions, File.ReadAllText(EngineMods.FileOf(staging, section.AgentLab.File)));

        // The pristine tree with the source patch is the engine folder, the retail executable with the binary patch the built one
        var pristine = Staging("pristine");
        foreach (var (path, text) in engine.PristineFiles)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(pristine, path))!);
            File.WriteAllText(Path.Combine(pristine, path), text);
        }

        SourcePatch.Apply(patch, pristine);
        Assert.Equal(Sources(folder.Root), Sources(pristine));
        var binary = File.ReadAllBytes(EngineMods.FileOf(staging, section.BinaryPatch.File));
        Assert.Equal(engine.NormalElf, TT_Lab.Patching.BinaryPatch.Apply(engine.RetailExecutable, binary));

        // The mod's files are checked against the section, and its executable is made of the PAL retail one alone
        Assert.Empty(EngineInstall.Verify("Moon", section, entry => Open(staging, entry)));
        using (var stream = new MemoryStream(binary))
        {
            Assert.Equal(engine.NormalElf, EngineInstall.BuildExecutable("Moon", section, stream, engine.RetailExecutable));
        }

        // What the patch makes is checked against the section's executable
        var other = new EngineManifest
        {
            BaseCommit = section.BaseCommit, BaseTreeSha256 = section.BaseTreeSha256, Release = section.Release, RetailExecutable = section.RetailExecutable,
            Executable = new EngineBuiltExecutable(section.Executable.Size, new string('e', 64)), SourcePatch = section.SourcePatch, BinaryPatch = section.BinaryPatch
        };
        using (var stream = new MemoryStream(binary))
        {
            Assert.Equal("Moon's engine patch makes another executable than the one it was built of",
                Assert.Throws<InvalidDataException>(() => EngineInstall.BuildExecutable("Moon", other, stream, engine.RetailExecutable)).Message);
        }

        var ntsc = TestElf.Make(new Dictionary<string, uint> { ["main"] = TestElf.LoadAddress }, crc: GameRelease.Ntsc100.Crc);
        using (var stream = new MemoryStream(binary))
        {
            var refusal = Assert.Throws<InvalidDataException>(() => EngineInstall.BuildExecutable("Moon", section, stream, ntsc));
            Assert.Equal("Moon's engine changes install on PS2 PAL 1.01 (SLES-52568) only; this disc's SLES_525.68 is NTSC 1.00's", refusal.Message);
        }

        File.AppendAllText(EngineMods.FileOf(staging, section.AgentLab.File), "\n");
        Assert.Equal("Moon's engine/agentlab.json isn't the one its manifest names (its SHA-256 differs)", Assert.Single(EngineInstall.Verify("Moon", section, entry => Open(staging, entry))));
        File.Delete(EngineMods.FileOf(staging, section.SourcePatch.File));
        Assert.Contains("Moon has no engine/source.patch, which its engine changes name", EngineInstall.Verify("Moon", section, entry => Open(staging, entry)));
    }

    // Engine sources without changes of their own export no section and aren't built for it; a file a patch can't have (binary) is refused
    // before anything's built, by the gate too, so the export isn't offered
    [Fact]
    public async Task AnEngineFolderWithoutChangesHasNoSectionAndOneThatCantGoInIsRefused()
    {
        using var engine = MakeEngine();
        using var project = MakeProject(engine);
        var folder = await EngineSetup.AddAsync(project.Project, null, CancellationToken.None);
        var staging = Staging("export");
        var export = new EngineExport();

        Assert.Null(export.WhyNotExportable(project.Project));
        Assert.Null(await export.CreateAsync(project.Project, staging, null, CancellationToken.None));
        Assert.Empty(Directory.EnumerateFileSystemEntries(staging));
        Assert.Equal(0, BuildRuns(engine));

        var binary = Path.Combine(folder.Root, "src", "game", "moon.bin");
        File.WriteAllBytes(binary, [0x4D, 0x4F, 0x4F, 0x4E, 0x00, 0x01]);
        const string Refusal = "The project's engine changes can't go into the mod: src/game/moon.bin is a binary file, engine patches only have text files";
        Assert.Equal(Refusal, export.WhyNotExportable(project.Project));
        Assert.Equal(Refusal, (await Assert.ThrowsAsync<EngineSetupException>(() => export.CreateAsync(project.Project, staging, null, CancellationToken.None))).Message);
        var plan = await ModExporter.PlanAsync(project.Project, new ModInfo { Id = "smartkin.moon", Name = "Moon", Version = "1.0.0", Authors = ["Smartkin"] });
        Assert.Contains(plan.Errors, error => error.Message == Refusal);
        Assert.Equal(0, BuildRuns(engine));
        File.Delete(binary);

        // Engine changes install on the PS2 version alone
        var xbox = await ModExporter.PlanAsync(project.Project, new ModInfo { Id = "smartkin.moon", Name = "Moon", Version = "1.0.0", Authors = ["Smartkin"], Platforms = [GamePlatform.Xbox] });
        Assert.Contains(xbox.Errors, error => error.Message == "The project's engine changes install on the PS2 version's PAL 1.01 release: tick the PS2 version");

        // Additions that don't merge, a setup that didn't finish and an engine that doesn't build keep the changes out
        File.WriteAllText(folder.AgentLabPath, "{ \"CommandMap\": { \"645\": { \"Name\": \"TakeOver\" } } }");
        Assert.StartsWith("engine/agentlab.json:1:", export.WhyNotExportable(project.Project));
        File.Delete(folder.AgentLabPath);
        File.AppendAllText(Path.Combine(folder.Root, "src", "game", "a.cpp"), "int more;\n");
        engine.BuildExitCode = 1;
        var failed = await Assert.ThrowsAsync<EngineSetupException>(() => export.CreateAsync(project.Project, staging, null, CancellationToken.None));
        Assert.Contains("didn't build", failed.Message);
        engine.BuildExitCode = 0;
        (folder.ReadInfo()! with { Setup = EngineSetupState.Splitting }).Write(folder.InfoPath);
        Assert.Contains("didn't finish", export.WhyNotExportable(project.Project));
    }

    private static int BuildRuns(FakeEngine engine)
    {
        return engine.CommandsOf("python").Count(command => command.Arguments.Contains("tools/build.py") && !command.Arguments.Contains("--tt-lab-dev"));
    }

    // The export builds the engine first, so its patches are never of a build older than the sources: an engine whose sources changed since
    // its last build is built again, and one that doesn't build keeps the mod from being written
    [Fact]
    public async Task AnExportBuildsTheEngineAndOneThatDoesntBuildIsntExported()
    {
        using var engine = MakeEngine();
        using var project = MakeProject(engine);
        var folder = await EngineSetup.AddAsync(project.Project, null, CancellationToken.None);
        ChangeEngine(folder);
        Assert.Null(EngineExport.LastBuild(folder));
        await ExportAsync(project, "smartkin.moon");
        Assert.Equal(1, BuildRuns(engine));
        Assert.False(EngineExport.LastBuild(folder)!.Value.SourcesChanged);

        File.AppendAllText(Path.Combine(folder.Root, "src", "game", "b.cpp"), "\nint d = 6;\n");
        File.SetLastWriteTimeUtc(Path.Combine(folder.Root, "src", "game", "b.cpp"), DateTime.UtcNow.AddMinutes(1));
        Assert.True(EngineExport.LastBuild(folder)!.Value.SourcesChanged);
        engine.BuildExitCode = 1;
        var plan = await ModExporter.PlanAsync(project.Project, new ModInfo { Id = "smartkin.moon", Name = "Moon", Version = "1.0.1", Authors = ["Smartkin"] });
        Assert.True(plan.CanExport, string.Join("; ", plan.Errors));
        var output = Path.Combine(_root, "stale.ttmod");

        var refusal = await Assert.ThrowsAsync<EngineSetupException>(() => ModExporter.WriteAsync(plan, output));

        Assert.Contains("didn't build", refusal.Message);
        Assert.Equal(2, BuildRuns(engine));
        Assert.False(File.Exists(output));
        Assert.False(File.Exists(output + ".part"));
    }

    // Exported through Export Mod the package carries the engine's files and its manifest the section; another project depending on the mod
    // makes engine sources of its changes, built on it, and without engine sources builds its disc with the mod's executable and its scripts
    // with the mod's commands
    [Fact]
    public async Task AnEngineModsChangesGoToTheProjectsDependingOnIt()
    {
        using var engine = MakeEngine();
        string package;
        SortedDictionary<string, string> sources;
        using (var author = MakeProject(engine))
        {
            var folder = await EngineSetup.AddAsync(author.Project, null, CancellationToken.None);
            ChangeEngine(folder);
            package = await ExportAsync(author, "smartkin.moon");
            sources = Sources(folder.Root);
            using var opened = ModPackage.Open(package);
            var section = opened.Manifest.Engine!;
            Assert.Equal(section.Files.Order(StringComparer.Ordinal), opened.Entries.Where(entry => entry.StartsWith("engine/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
            Assert.Equal(section.Executable.Sha256, FakeEngine.Sha256(engine.NormalElf));
        }

        using var player = MakeProject(engine);
        var change = await ProjectMods.AddAsync(player.Manager, [ModPackageFile.Read(package)]);
        Assert.True(change.Done, string.Join("; ", change.Problems));
        var project = (TT_Lab.Project.Project)player.Manager.OpenedProject!;
        Assert.Equal("smartkin.moon", EngineMods.ModOf(project)?.Id);

        // Without engine sources: the disc gets the mod's executable, the PS2 scripts the mod's commands
        var replacements = await EngineExecutable.ForAsync(project);
        var executable = Assert.Single(replacements);
        Assert.Equal(RetailExecutables.PalName, executable.Key);
        Assert.Equal(engine.NormalElf, File.ReadAllBytes(executable.Value));
        Assert.Equal(engine.RetailExecutable, File.ReadAllBytes(Path.Combine(project.DiscContentPathPS2!, RetailExecutables.PalName)));
        var definitions = project.AgentLab.DefinitionsFor(GamePlatform.PS2);
        Assert.NotEqual(ProjectAgentLab.GamePs2, definitions);
        Assert.False(AgentLabCompiler.Check(Script, definitions).IsError);
        Assert.True(AgentLabCompiler.Check(Script, ProjectAgentLab.GamePs2).IsError);

        // Engine sources made of the mod's changes are built on it, and have no changes of their own until the project makes some
        var made = await EngineSetup.AddAsync(project, null, CancellationToken.None);
        Assert.Equal(sources, Sources(made.Root));
        var info = made.ReadInfo()!;
        using (var opened = ModPackage.Open(package))
        {
            Assert.Equal(new EngineBase("smartkin.moon", "1.0.0", opened.Manifest.Engine!.SourcePatch.Sha256), info.BasedOn);
        }

        Assert.Equal(EngineSetupState.Complete, info.Setup);
        var export = new EngineExport();
        Assert.Null(export.WhyNotExportable(project));
        var builds = BuildRuns(engine);
        Assert.Null(await export.CreateAsync(project, Staging("own"), null, CancellationToken.None));
        Assert.Equal(builds, BuildRuns(engine));
        Assert.Equal(definitions, project.AgentLab.DefinitionsFor(GamePlatform.PS2));
        await Assert.ThrowsAsync<EngineSetupException>(() => EngineFolder.CreateFromModAsync(project, EngineMods.FolderOf(project, EngineMods.ModOf(project)!), null, CancellationToken.None));

        File.AppendAllText(Path.Combine(made.Root, "src", "game", "b.cpp"), "\nint c = 5;\n");
        var own = await export.CreateAsync(project, Staging("own changes"), null, CancellationToken.None);
        Assert.Equal(info.BasedOn, own?.BasedOn);
        Assert.Contains(SourcePatch.Summary(File.ReadAllText(EngineMods.FileOf(Staging("own changes"), own!.SourcePatch.File))), file => file.Path == "src/game/b.cpp");
    }
}
