using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Discs;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Mods;

// The Mods window's changes of a project's mods: adding, updating, removing and reordering them check everything before the project closes,
// then close it, put the mods' folders in place, write the project's file and its own package's dependencies and open it again. A shared
// project missing a mod has what's given checked before anything is extracted
[Collection(ProjectCollection.Name)]
public sealed class ProjectModsTests : IDisposable
{
    private readonly TestProject _project = new(legacy: false);
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public ProjectModsTests()
    {
        _project.Project.RecordRelease(TestMod.Ps2Pal);
    }

    public void Dispose()
    {
        _project.Dispose();
        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }
    }

    private ProjectManager Manager => _project.Manager;

    private TT_Lab.Project.Project Opened => (TT_Lab.Project.Project)Manager.OpenedProject!;

    private string Folder => Opened.ProjectPath;

    private GameObject AddObject(string name, UInt32 id, Package package, Action<GameObjectData>? fill = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package);
        var data = new GameObjectData(gameObject) { Name = name.ToUpperInvariant(), ExitPointCount = 1, IntProperties = [0, 255] };
        fill?.Invoke(data);
        gameObject.SetData(data);
        return gameObject;
    }

    private string Pack(TestMod mod, Action<string>? change = null) => mod.PackAndTakeOut(Path.Combine(_elsewhere, $"{mod.Id}-{mod.Version}.ttmod"), change);

    private async Task OpenAgainAsync()
    {
        var folder = Manager.OpenedProject!.ProjectPath;
        Manager.CloseProject();
        Assert.True(await Manager.OpenProjectAsync(folder));
    }

    // What the project's mods folder has, nothing without one
    private IEnumerable<string?> InModsFolder() =>
        Directory.Exists(Path.Combine(Folder, "mods")) ? Directory.GetFileSystemEntries(Path.Combine(Folder, "mods")).Select(Path.GetFileName).Order() : [];

    private JObject ProjectFile => JObject.Parse(File.ReadAllText(Path.Combine(Folder, "Test.tson")));

    private List<string> OwnDependencies() =>
        JObject.Parse(File.ReadAllText(Path.Combine(Folder, "assets", "Test", "Test.json")))["Dependencies"]!.Select(link => (string)link["_uri"]!).ToList();

    private static ModPackageFile Read(string package) => ModPackageFile.Read(package);

    // A package of the user's, which the project's own package depends on like on every package made in the project
    private void AddUsersPackage(string name)
    {
        var package = new Package(name);
        package.RegenerateLinks();
        package.AddDependency(RetailPackages.UriOf(GamePlatform.PS2, false));
        Opened.AssetManager.AddAsset(package);
        package.Serialize();
        Opened.BasePackage.AddDependency(package.URI);
        Opened.BasePackage.Serialize();
    }

    [Fact]
    public async Task AModWithoutItsDependencyIsRefusedNamingIt()
    {
        var second = new TestMod(_project, "b.second") { Dependencies = [new ModDependency("a.first", "^1.0.0")] };
        var package = Pack(second);
        await OpenAgainAsync();
        var tson = File.ReadAllText(Path.Combine(Folder, "Test.tson"));

        var problems = ProjectMods.WhyNotAdd(Opened, [Read(package)]);
        var change = await ProjectMods.AddAsync(Manager, [Read(package)]);

        Assert.Contains(problems, problem => problem.Contains("a.first") && problem.Contains("^1.0.0"));
        Assert.True(change.IsRefused);
        Assert.Equal(problems, change.Problems);
        Assert.Equal(tson, File.ReadAllText(Path.Combine(Folder, "Test.tson")));
        Assert.Empty(InModsFolder());
    }

    // Each change reopens the project, its file lists the mods in their order and its own package depends on their packages, the mods' last
    [Fact]
    public async Task AddingUpdatingAndRemovingReopenTheProjectWithTheChange()
    {
        var mod = new TestMod(_project, "a.first");
        AddObject("Crab", 0x10, mod.Package());
        var first = Pack(mod);
        mod = new TestMod(_project, "a.first", "More") { Version = "1.1.0" };
        AddObject("Crab", 0x10, mod.Package());
        AddObject("Lobster", 0x11, mod.Package("More"));
        var second = Pack(mod);
        await OpenAgainAsync();
        var before = Opened;

        var added = await ProjectMods.AddAsync(Manager, [Read(first)]);

        Assert.True(added.Done, string.Join("; ", added.Problems));
        Assert.NotSame(before, Opened);
        Assert.Equal([new ProjectMod("a.first", "1.0.0", FileListing.Sha256OfFile(first))], Opened.Mods);
        Assert.Equal("1.0.0", (string)ProjectFile["Mods"]![0]!["Version"]!);
        Assert.Equal("res://a.first", OwnDependencies()[^1]);
        Assert.Contains(Opened.AssetManager.GetAllAssetsOf<GameObject>(), crab => crab.Alias == "Crab" && crab.Package == new LabURI("res://a.first"));
        Assert.Equal(["a.first"], InModsFolder());

        Assert.Contains(ProjectMods.WhyNotAdd(Opened, [Read(second)]), problem => problem.Contains("Update takes 1.1.0"));
        var updated = await ProjectMods.UpdateAsync(Manager, Read(second));

        Assert.True(updated.Done, string.Join("; ", updated.Problems));
        Assert.Equal([new ProjectMod("a.first", "1.1.0", FileListing.Sha256OfFile(second))], Opened.Mods);
        Assert.Equal(["res://a.first", "res://a.first.More"], OwnDependencies()[^2..]);
        Assert.Contains(Opened.AssetManager.GetAllAssetsOf<GameObject>(), lobster => lobster.Alias == "Lobster");
        Assert.Equal(["a.first"], InModsFolder());
        Assert.Contains(ProjectMods.WhyNotUpdate(Opened, Read(second)), problem => problem.Contains("has already"));

        Assert.Empty(await ProjectMods.WhyNotRemoveAsync(Opened, "a.first"));
        var removed = await ProjectMods.RemoveAsync(Manager, "a.first", false);

        Assert.True(removed.Done, string.Join("; ", removed.Problems));
        Assert.Empty(Opened.Mods);
        Assert.Empty((JArray)ProjectFile["Mods"]!);
        Assert.DoesNotContain(OwnDependencies(), dependency => dependency.StartsWith("res://a.first"));
        Assert.Empty(InModsFolder());
        Assert.DoesNotContain(Opened.AssetManager.GetAllAssetsOf<GameObject>(), crab => crab.Alias == "Crab");
    }

    // A package of the user's may be named like a mod's, its ID and a name after a dot: a change of the mods takes the mods' packages out of
    // the project's own package's dependencies and puts them at the end again, the user's stays where it is
    [Fact]
    public async Task AUsersPackageNamedLikeAModsStaysADependencyOfTheProject()
    {
        var mod = new TestMod(_project, "a.first");
        AddObject("Crab", 0x10, mod.Package());
        var package = Pack(mod);
        AddUsersPackage("a.first.Fixes");
        await OpenAgainAsync();
        var users = OwnDependencies();
        Assert.Contains("res://a.first.Fixes", users);

        Assert.True((await ProjectMods.AddAsync(Manager, [Read(package)])).Done);
        Assert.Equal([..users, "res://a.first"], OwnDependencies());

        Assert.True((await ProjectMods.RemoveAsync(Manager, "a.first", false)).Done);
        Assert.Equal(users, OwnDependencies());
    }

    // A shared project's missing mod given in another version than its file lists: the packages of the version listed, whose manifest
    // nothing has any more, leave the project's own package's dependencies, the user's package named like them stays
    [Fact]
    public async Task AMissingModGivenInAnotherVersionTakesTheOldVersionsPackagesOutOfTheDependencies()
    {
        var newer = new TestMod(_project, "a.first") { Version = "1.1.0" };
        AddObject("Crab", 0x10, newer.Package());
        var package = Pack(newer);
        var listed = new TestMod(_project, "a.first", "More");
        AddObject("Crab", 0x10, listed.Package());
        AddObject("Lobster", 0x11, listed.Package("More"));
        AddUsersPackage("a.first.Fixes");
        TestMod.InstallAll(listed);
        _project.Project.WriteProjectFile();
        Directory.Delete(listed.Root, true);
        Assert.Contains("res://a.first.More", OwnDependencies());
        var folder = Folder;
        Manager.CloseProject();
        Manager.AskForMods = _ => Task.FromResult<IReadOnlyList<string>?>([package]);

        Assert.True(await Manager.OpenProjectAsync(folder));

        Assert.Equal([new ProjectMod("a.first", "1.1.0", FileListing.Sha256OfFile(package))], Opened.Mods);
        var dependencies = OwnDependencies();
        Assert.Contains("res://a.first.Fixes", dependencies);
        Assert.DoesNotContain("res://a.first.More", dependencies);
        Assert.Equal("res://a.first", dependencies[^1]);
    }

    // A package of the user's depending on the mod or assets of the user's linking to its assets keep it; the project's own overrides of
    // its assets don't, they go with it when asked
    [Fact]
    public async Task RemovingIsRefusedWhileTheUsersPackagesDependOnOrLinkTheMod()
    {
        var mod = new TestMod(_project, "a.first");
        var crab = AddObject("Crab", 0x10, mod.Package());
        var package = Pack(mod);
        await OpenAgainAsync();
        Assert.True((await ProjectMods.AddAsync(Manager, [Read(package)])).Done);

        var extras = new Package("Extras");
        extras.RegenerateLinks();
        extras.AddDependency(RetailPackages.UriOf(GamePlatform.PS2, false));
        extras.AddDependency(new LabURI("res://a.first"));
        Opened.AssetManager.AddAsset(extras);
        extras.Serialize();
        await OpenAgainAsync();

        var problems = await ProjectMods.WhyNotRemoveAsync(Opened, "a.first");
        Assert.Contains(problems, problem => problem.Contains("The package Extras depends on Mod a.first"));
        Assert.True((await ProjectMods.RemoveAsync(Manager, "a.first", true)).IsRefused);
        Assert.Single(Opened.Mods);

        extras = Opened.AssetManager.GetAsset<Package>(extras.URI);
        extras.RemoveDependency(new LabURI("res://a.first"));
        extras.Serialize();
        var spawner = new GameObject { Package = extras.URI, InvariantName = "Spawner", Alias = "Spawner", Variation = string.Empty, ID = 0x20 };
        spawner.RegenerateUri();
        spawner.SetData(new GameObjectData(spawner) { Name = "SPAWNER", ExitPointCount = 1, IntProperties = [0, 255], ObjectSlots = [crab.URI] });
        Opened.AssetManager.AddAsset(spawner);
        spawner.Serialize(SerializationFlags.SaveData);
        await OpenAgainAsync();

        problems = await ProjectMods.WhyNotRemoveAsync(Opened, "a.first");
        Assert.Contains(problems, problem => problem.Contains("link to Mod a.first's") && problem.Contains("Spawner (Extras)"));

        // Gone, removing it goes ahead, and the project's override of its asset goes with it when told
        Opened.AssetManager.GetAsset(spawner.URI).Delete();
        await OpenAgainAsync();
        var opened = Opened.AssetManager.GetAsset<GameObject>(crab.URI);
        opened.Alias = "Project crab";
        opened.Serialize();
        Assert.Equal(1, ProjectMods.OwnFilesOf(Opened, "a.first"));
        Assert.Empty(await ProjectMods.WhyNotRemoveAsync(Opened, "a.first"));

        Assert.True((await ProjectMods.RemoveAsync(Manager, "a.first", true)).Done);
        Assert.False(Directory.Exists(Path.Combine(Folder, "assets", "Test", "a.first")));
        Assert.Empty(InModsFolder());
    }

    // Independent mods go in any order, a mod never above one it depends on
    [Fact]
    public async Task ReorderingKeepsWhatAModDependsOnAboveIt()
    {
        var packages = new[]
        {
            Pack(new TestMod(_project, "a.first")),
            Pack(new TestMod(_project, "c.third")),
            Pack(new TestMod(_project, "b.second") { Dependencies = [new ModDependency("a.first", "^1.0.0")] })
        };
        await OpenAgainAsync();
        Assert.True((await ProjectMods.AddAsync(Manager, packages.Select(Read).ToList())).Done);
        Assert.Equal(["a.first", "c.third", "b.second"], Opened.Mods.Select(mod => mod.Id));

        Assert.Contains(ProjectMods.WhyNotReorder(Opened, ["b.second", "a.first", "c.third"]), problem => problem.Contains("comes after it"));
        var move = ProjectMods.Move(Opened, Opened.Mods.Select(mod => mod.Id).ToList(), "b.second", 0);
        Assert.Equal(["a.first", "b.second", "c.third"], move.Order);
        Assert.Contains(move.Reasons, reason => reason.Contains("goes below"));

        var reordered = await ProjectMods.ReorderAsync(Manager, ["c.third", "a.first", "b.second"]);

        Assert.True(reordered.Done, string.Join("; ", reordered.Problems));
        Assert.Equal(["c.third", "a.first", "b.second"], Opened.Mods.Select(mod => mod.Id));
        Assert.Equal(["res://c.third", "res://a.first", "res://b.second"], OwnDependencies()[^3..]);
    }

    // What the extracted files have is checked before the project closes: a chunk at the path of one the project has, a mod's file TT Lab
    // doesn't read. Refused, nothing of the mod is left
    [Fact]
    public async Task WhatTheModsFilesHaveIsCheckedBeforeTheProjectCloses()
    {
        _project.Add(new LevelChunk { AdditionalPath = "levels/earth/crabland" }, "crabland", 0, _project.Project.Ps2Package);
        var mod = new TestMod(_project, "a.first");
        _project.Add(new LevelChunk { AdditionalPath = "levels/Earth/crabland" }, "crabland", 0, mod.Package());
        var chunked = Pack(mod);
        mod = new TestMod(_project, "b.second");
        AddObject("Crab", 0x10, mod.Package());
        var broken = Pack(mod, root =>
        {
            var crab = Directory.GetFiles(root, "Crab.json", SearchOption.AllDirectories).Single();
            var json = JObject.Parse(File.ReadAllText(crab));
            json["Package"]!["_uri"] = "res://elsewhere";
            File.WriteAllText(crab, json.ToString());
        });
        await OpenAgainAsync();
        var project = Opened;

        var change = await ProjectMods.AddAsync(Manager, [Read(chunked)]);

        Assert.True(change.IsRefused);
        Assert.Contains(change.Problems, problem => problem.Contains("Mod a.first's chunk crabland") && problem.Contains("like the game's crabland"));
        Assert.Same(project, Opened);
        Assert.Empty(InModsFolder());

        change = await ProjectMods.AddAsync(Manager, [Read(broken)]);
        Assert.Contains(change.Problems, problem => problem.StartsWith("Mod b.second: ") && problem.Contains("says it's of the package res://elsewhere"));
        Assert.Same(project, Opened);
        Assert.Empty(InModsFolder());
    }

    // A mod whose files pass the checks but that the project still doesn't open with is taken back: the project opens as it was
    [Fact]
    public async Task AChangeTheProjectDoesntOpenWithIsTakenBack()
    {
        var mod = new TestMod(_project, "a.first");
        AddObject("Crab", 0x10, mod.Package());
        var package = Pack(mod, root =>
        {
            var crab = Directory.GetFiles(root, "Crab.json", SearchOption.AllDirectories).Single();
            var json = JObject.Parse(File.ReadAllText(crab));
            json["ID"] = "sixteen";
            File.WriteAllText(crab, json.ToString());
        });
        await OpenAgainAsync();
        var tson = File.ReadAllText(Path.Combine(Folder, "Test.tson"));
        var dependencies = OwnDependencies();

        var change = await ProjectMods.AddAsync(Manager, [Read(package)]);

        Assert.True(change.IsRefused);
        Assert.Contains("didn't open with the change", change.Problems.Single());
        Assert.NotNull(Manager.OpenedProject);
        Assert.Empty(Opened.Mods);
        Assert.Equal(tson, File.ReadAllText(Path.Combine(Folder, "Test.tson")));
        Assert.Equal(dependencies, OwnDependencies());
        Assert.Empty(InModsFolder());
    }

    // What adding checks of a package's manifest: another release than the project's, engine changes while the project has engine sources of
    // its own, the ID the project's own mod is exported as, packages the project has
    [Fact]
    public async Task AModOfAnotherReleaseOrClashingWithTheProjectIsRefused()
    {
        _project.WriteRetail();
        await OpenAgainAsync();
        ModPackageFile Made(ModManifest manifest) => new(Path.Combine(_elsewhere, $"{manifest.Id}.ttmod"), manifest, new string('9', 64));

        var ntsc = new ReleaseRecord("PS2", DiscRelease.Ps2Ntsc100, "PS2 NTSC 1.00", "SLUS_209.09", new string('c', 64), new string('d', 64));
        Assert.Contains(ProjectMods.WhyNotAdd(Opened, [Made(PlanMods.Mod("a.first", releases: [ntsc]))]),
            problem => problem == "a.first needs PS2 NTSC 1.00, the project's PS2 version is made from PS2 PAL 1.01");
        Assert.Contains(ProjectMods.WhyNotAdd(Opened, [Made(PlanMods.Mod("a.first", releases: [PlanMods.XboxPal]))]),
            problem => problem == "a.first installs on Xbox PAL, the project is made from PS2 PAL 1.01");
        var otherFiles = TestMod.Ps2Pal with { DiscSha256 = new string('e', 64) };
        Assert.Contains(ProjectMods.WhyNotAdd(Opened, [Made(PlanMods.Mod("a.first", releases: [otherFiles]))]), problem => problem.Contains("other game files of PS2 PAL 1.01"));

        Directory.CreateDirectory(Path.Combine(Folder, "engine"));
        var engine = PlanMods.Mod("a.first", releases: [TestMod.Ps2Pal], engine: PlanMods.Engine('1'));
        Assert.Contains(ProjectMods.WhyNotAdd(Opened, [Made(engine)]), problem => problem.Contains("has engine changes, and the project has engine sources of its own"));
        Directory.Delete(Path.Combine(Folder, "engine"));

        Directory.CreateDirectory(Path.Combine(Folder, "mod"));
        File.WriteAllText(Path.Combine(Folder, "mod", "mod.json"), "{\"Id\": \"a.first\"}");
        Assert.Contains(ProjectMods.WhyNotAdd(Opened, [Made(PlanMods.Mod("a.first", releases: [TestMod.Ps2Pal]))]), problem => problem.Contains("the ID the project's own mod is exported as"));
        File.Delete(Path.Combine(Folder, "mod", "mod.json"));

        Directory.CreateDirectory(Path.Combine(Folder, "assets", "a.first"));
        Assert.Contains(ProjectMods.WhyNotAdd(Opened, [Made(PlanMods.Mod("a.first", releases: [TestMod.Ps2Pal]))]), problem => problem.Contains("which the project has too"));
    }

    // What refuses a change is found before the editors close: their unsaved changes aren't asked about, and discarded edits lost, for a
    // change that doesn't happen
    [Fact]
    public async Task AChangeIsCheckedBeforeTheEditorsClose()
    {
        _project.Add(new LevelChunk { AdditionalPath = "levels/earth/crabland" }, "crabland", 0, _project.Project.Ps2Package);
        var mod = new TestMod(_project, "a.first");
        _project.Add(new LevelChunk { AdditionalPath = "levels/Earth/crabland" }, "crabland", 0, mod.Package());
        var chunked = Pack(mod);
        var other = Pack(new TestMod(_project, "b.second"));
        await OpenAgainAsync();
        var editors = new ClosingEditors();
        EditorHost.Current = editors;
        try
        {
            var refused = await ProjectMods.AddAsync(Manager, [Read(chunked)]);

            Assert.True(refused.IsRefused);
            Assert.Equal(0, editors.Closed);

            Assert.True((await ProjectMods.AddAsync(Manager, [Read(other)])).Done);
            Assert.True(editors.Closed > 0);
        }
        finally
        {
            EditorHost.Current = null;
        }
    }

    // A shared project's missing mod given in another version is checked the way the Mods window checks an update: its chunk at the path of
    // one the project has refuses it, nothing extracted or written, and the next opening asks again
    [Fact]
    public async Task AMissingModsUpdateIsCheckedLikeAnUpdate()
    {
        var newer = new TestMod(_project, "a.first") { Version = "1.1.0" };
        _project.Add(new LevelChunk { AdditionalPath = "levels/Earth/crabland" }, "crabland", 0, newer.Package());
        var package = Pack(newer);
        _project.Add(new LevelChunk { AdditionalPath = "levels/earth/crabland" }, "crabland", 0, _project.Project.Ps2Package);
        var listed = new TestMod(_project, "a.first");
        TestMod.InstallAll(listed);
        _project.Project.WriteProjectFile();
        Directory.Delete(listed.Root, true);
        var folder = _project.Project.ProjectPath;
        var tson = File.ReadAllText(Path.Combine(folder, "Test.tson"));
        var asked = 0;
        Manager.CloseProject();
        Manager.AskForMods = _ =>
        {
            asked++;
            return Task.FromResult<IReadOnlyList<string>?>([package]);
        };

        var errors = new List<string>();
        void Listen(string line, Log.LogType type)
        {
            if (type == Log.LogType.Error)
            {
                lock (errors)
                {
                    errors.Add(line);
                }
            }
        }

        Log.LineWritten += Listen;
        try
        {
            Assert.False(await Manager.OpenProjectAsync(folder));
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        Assert.Contains(errors, error => error.Contains("Mod a.first's chunk crabland is at levels/Earth/crabland of the PS2 version, like the game's crabland: the build writes one of them"));
        Assert.Equal(tson, File.ReadAllText(Path.Combine(folder, "Test.tson")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(folder, "mods")));
        Assert.False(await Manager.OpenProjectAsync(folder));
        Assert.Equal(2, asked);
    }

    // A shared project missing a mod gets what's given checked first: a version the other mods don't take extracts nothing and writes nothing,
    // and the next opening asks again
    [Fact]
    public async Task AMissingModsVersionIsCheckedBeforeAnythingIsExtracted()
    {
        var first = new TestMod(_project, "a.first");
        var second = new TestMod(_project, "b.second") { Dependencies = [new ModDependency("a.first", "^1.0.0")] };
        TestMod.InstallAll(first, second);
        _project.Project.WriteProjectFile();
        first.Version = "2.0.0";
        File.WriteAllBytes(Path.Combine(first.Root, ModManifest.FileName), first.Manifest.ToBytes());
        var newer = first.Pack(Path.Combine(_elsewhere, "a.first-2.0.0.ttmod"));
        first.Version = "1.0.0";
        File.WriteAllBytes(Path.Combine(first.Root, ModManifest.FileName), first.Manifest.ToBytes());
        var listed = first.Pack(Path.Combine(_elsewhere, "a.first-1.0.0.ttmod"));
        Directory.Delete(first.Root, true);
        var folder = _project.Project.ProjectPath;
        var tson = File.ReadAllText(Path.Combine(folder, "Test.tson"));
        var asked = new List<MissingModsRequest>();
        Manager.CloseProject();
        Manager.AskForMods = request =>
        {
            asked.Add(request);
            return Task.FromResult<IReadOnlyList<string>?>([newer]);
        };

        Assert.False(await Manager.OpenProjectAsync(folder));

        Assert.Equal(tson, File.ReadAllText(Path.Combine(folder, "Test.tson")));
        Assert.Equal(["b.second"], Directory.GetFileSystemEntries(Path.Combine(folder, "mods")).Select(Path.GetFileName));

        Manager.AskForMods = request =>
        {
            asked.Add(request);
            return Task.FromResult<IReadOnlyList<string>?>([listed]);
        };
        Assert.True(await Manager.OpenProjectAsync(folder));
        Assert.Equal(2, asked.Count);
        Assert.Equal(["a.first", "b.second"], Opened.Mods.Select(mod => mod.Id));
        Assert.Equal(["a.first", "b.second"], Directory.GetFileSystemEntries(Path.Combine(folder, "mods")).Select(Path.GetFileName).Order());
    }

    // A shared project's missing mod given in the version its file lists was in the project with its engine sources and the ID its own mod is
    // exported as, which only an update is checked against: an update of the base of the engine mods the sources are built on (engine.json's
    // BasedOn is the chain's last) is refused, the version listed opens, and so does a mod of the project's own mod's ID
    [Fact]
    public async Task AMissingModOfTheVersionListedIsntCheckedAgainstWhatTheProjectHadWithIt()
    {
        var first = new TestMod(_project, "a.first") { Engine = PlanMods.Engine('1') };
        var second = new TestMod(_project, "b.second")
        {
            Dependencies = [new ModDependency("a.first", "^1.0.0")],
            Engine = PlanMods.Engine('2', new EngineBase("a.first", "1.0.0", TestMods.Hash('1')))
        };
        foreach (var mod in new[] { first, second })
        {
            foreach (var file in mod.Engine!.Files)
            {
                mod.Entries[file] = "made up"u8.ToArray();
            }
        }

        TestMod.InstallAll(first, second);
        _project.Project.WriteProjectFile();
        first.Version = "1.1.0";
        File.WriteAllBytes(Path.Combine(first.Root, ModManifest.FileName), first.Manifest.ToBytes());
        var update = first.Pack(Path.Combine(_elsewhere, "a.first-1.1.0.ttmod"));
        first.Version = "1.0.0";
        File.WriteAllBytes(Path.Combine(first.Root, ModManifest.FileName), first.Manifest.ToBytes());
        var listed = first.Pack(Path.Combine(_elsewhere, "a.first-1.0.0.ttmod"));
        Directory.Delete(first.Root, true);
        var folder = _project.Project.ProjectPath;
        var engine = Path.Combine(folder, EngineFolder.FolderName);
        Directory.CreateDirectory(engine);
        new EngineInfo
        {
            BaseCommit = second.Engine.BaseCommit,
            RetailExecutable = second.Engine.RetailExecutable,
            BasedOn = new EngineBase("b.second", "1.0.0", second.Engine.SourcePatch.Sha256),
            Setup = EngineSetupState.Complete
        }.Write(Path.Combine(engine, EngineInfo.FileName));
        Directory.CreateDirectory(Path.Combine(folder, "mod"));
        File.WriteAllText(Path.Combine(folder, "mod", "mod.json"), "{\"Id\": \"a.first\"}");
        Manager.CloseProject();
        var errors = new List<string>();
        void Listen(string line, Log.LogType type)
        {
            if (type == Log.LogType.Error)
            {
                lock (errors)
                {
                    errors.Add(line);
                }
            }
        }

        Manager.AskForMods = _ => Task.FromResult<IReadOnlyList<string>?>([update]);
        Log.LineWritten += Listen;
        try
        {
            Assert.False(await Manager.OpenProjectAsync(folder));
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        Assert.Contains(errors, error => error.Contains("Mod a.first has engine changes, and the project has engine sources of its own") &&
                                         error.Contains("Mod a.first is a.first, the ID the project's own mod is exported as"));
        Assert.Equal(["b.second"], Directory.GetFileSystemEntries(Path.Combine(folder, "mods")).Select(Path.GetFileName));

        Manager.AskForMods = _ => Task.FromResult<IReadOnlyList<string>?>([listed]);
        Assert.True(await Manager.OpenProjectAsync(folder));

        Assert.Equal(["a.first", "b.second"], Opened.Mods.Select(mod => mod.Id));
        Assert.Equal(["a.first", "b.second"], Directory.GetFileSystemEntries(Path.Combine(folder, "mods")).Select(Path.GetFileName).Order());
    }

    // A shared project's missing base of a chain of engine mods given in another version than the one the mods built on it were built on breaks
    // the chain, which the Mods window refuses as an update: the project had the version listed with them, which the chain is weighed against
    // (it wasn't: the mods built on it are on no chain without it). Refused, nothing extracted, and the version listed opens
    [Fact]
    public async Task AMissingEngineModGivenInAnotherVersionKeepsTheChain()
    {
        var first = new TestMod(_project, "a.first") { Engine = PlanMods.Engine('1') };
        var second = new TestMod(_project, "b.second")
        {
            Dependencies = [new ModDependency("a.first", "^1.0.0")],
            Engine = PlanMods.Engine('2', new EngineBase("a.first", "1.0.0", TestMods.Hash('1')))
        };
        foreach (var mod in new[] { first, second })
        {
            foreach (var file in mod.Engine!.Files)
            {
                mod.Entries[file] = "made up"u8.ToArray();
            }
        }

        TestMod.InstallAll(first, second);
        _project.Project.WriteProjectFile();
        first.Version = "1.1.0";
        File.WriteAllBytes(Path.Combine(first.Root, ModManifest.FileName), first.Manifest.ToBytes());
        var update = first.Pack(Path.Combine(_elsewhere, "a.first-1.1.0.ttmod"));
        first.Version = "1.0.0";
        File.WriteAllBytes(Path.Combine(first.Root, ModManifest.FileName), first.Manifest.ToBytes());
        var listed = first.Pack(Path.Combine(_elsewhere, "a.first-1.0.0.ttmod"));
        Directory.Delete(first.Root, true);
        var folder = _project.Project.ProjectPath;
        var tson = File.ReadAllText(Path.Combine(folder, "Test.tson"));
        Manager.CloseProject();
        var errors = new List<string>();
        void Listen(string line, Log.LogType type)
        {
            if (type == Log.LogType.Error)
            {
                lock (errors)
                {
                    errors.Add(line);
                }
            }
        }

        Manager.AskForMods = _ => Task.FromResult<IReadOnlyList<string>?>([update]);
        Log.LineWritten += Listen;
        try
        {
            Assert.False(await Manager.OpenProjectAsync(folder));
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        Assert.Contains(errors, error => error.Contains("Mod b.second's engine changes are built on Mod a.first 1.0.0's, Mod a.first 1.1.0 is installed with it"));
        Assert.Equal(tson, File.ReadAllText(Path.Combine(folder, "Test.tson")));
        Assert.Equal(["b.second"], Directory.GetFileSystemEntries(Path.Combine(folder, "mods")).Select(Path.GetFileName));

        Manager.AskForMods = _ => Task.FromResult<IReadOnlyList<string>?>([listed]);
        Assert.True(await Manager.OpenProjectAsync(folder));

        Assert.Equal(["a.first", "b.second"], Opened.Mods.Select(mod => mod.Id));
        Assert.Equal("1.0.0", Opened.Mods[0].Version);
    }

    // Counts the closings of the open editors, which have no unsaved changes
    private sealed class ClosingEditors : IEditorHost
    {
        public int Closed { get; private set; }

        public Task<bool> CloseEditorsReferencing(IReadOnlySet<LabURI> assets)
        {
            Closed++;
            return Task.FromResult(true);
        }

        public void ForgetDeletedAssets(IReadOnlySet<LabURI> assets)
        {
        }

        public void FollowMovedAssets(IReadOnlyDictionary<LabURI, LabURI> moved)
        {
        }

        public IReadOnlyList<string> UnsavedEditorsReferencing(IReadOnlySet<LabURI> assets) => [];

        public bool? TryEdit(LabURI asset, string nodePath, Func<object?, object?> change) => null;

        public bool TryAddDependency(LabURI package, LabURI dependency) => false;

        public bool IsShown(LabURI asset) => false;

        public Task ShowChangedAssets(IReadOnlyCollection<IAsset> assets) => Task.CompletedTask;

        public IReadOnlySet<string> LinksKeptByHistory(IReadOnlySet<string> links) => new HashSet<string>();
    }
}
