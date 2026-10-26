using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Overrides;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Mods.Install;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Plugins;

// The core parts of plugins mods carry: what an export takes of a loaded plugin (ModProviders.PluginParts) and carries, what opening a project
// needing them does (the user asked once per part, a part allowed copied into the plugins folder, checked and loaded from the copy, a plugin
// of the plugins folder meeting the need used without asking), adding a mod of another version of one loaded, a shared project's missing
// mod's part loaded before its files are checked, and what an install loads of them. Each test's plugins are staged under IDs of their own:
// a plugin loaded stays loaded for the process
[Collection(PluginCollection.Name)]
public sealed class CarriedPluginsTests(LoadedTestPlugin plugin) : IDisposable
{
    private const string Opening = "Error opening project: ";

    private readonly TestPlugins.Root _root = new();
    private readonly TestPlugins.Root _sources = new();
    private readonly List<ProjectManager> _managers = [];
    private readonly ConcurrentQueue<PluginConsent> _asked = new();
    private TestProject? _project;
    private PluginCatalog? _catalog;

    public void Dispose()
    {
        foreach (var manager in _managers)
        {
            manager.StopTreeWatcher();
        }

        _project?.Dispose();
        _root.Dispose();
        _sources.Dispose();
    }

    private TestProject Project
    {
        get
        {
            if (_project == null)
            {
                _project = new TestProject(legacy: false);
                _project.Project.RecordRelease(TestMod.Ps2Pal);
            }

            return _project;
        }
    }

    // The plugins folder of the test's own, where parts are copied and consents kept
    private PluginCatalog Catalog => _catalog ??= TestPlugins.Catalog(_root.Path);

    private PluginConsentStore Consents => new(Path.Combine(_root.Path, PluginConsentStore.FileName));

    // The test plugin's quiet core part as a plugin of its own, staged where nothing loads it
    private string Source(string id, string version = "1.0.0", string? folder = null) => TestPlugins.Stage(folder ?? _sources.Path, id, manifest =>
    {
        TestPlugins.Entry("QuietCore")(manifest);
        manifest["Version"] = version;
    });

    // The test plugin's types are the fixture's and those of the copies earlier tests loaded (a plugin loaded stays loaded): taken back while
    // a test needs a mod's note to be of a type only the part the mod carries has, registered again after it, the fixture's first
    private List<Assembly> TakeTestNoteTypesBack()
    {
        var fixture = plugin.Core.CoreAssembly!;
        var taken = PluginLoader.All.Select(entry => entry.CoreAssembly).Prepend(fixture).OfType<Assembly>().Distinct()
            .Where(assembly => assembly.GetName().Name == fixture.GetName().Name && TypeKeys.IsRegistered(assembly)).ToList();
        foreach (var assembly in taken)
        {
            TypeKeys.Revoke(assembly);
        }

        Assert.Null(TypeKeys.Resolve("TestPlugin.Core.TestNote"));
        return taken;
    }

    private static void RegisterAgain(List<Assembly> taken)
    {
        foreach (var assembly in taken)
        {
            TypeKeys.Register(assembly);
        }
    }

    // A mod of the project carrying the part, installed into its mods folder and listed in its file
    private ModPlugin InstallCarrier(string modId, string pluginFolder)
    {
        var mod = new TestMod(Project, modId);
        var carried = CarriedPlugins.Carry(mod, pluginFolder);
        mod.Install();
        Project.Project.WriteProjectFile();
        return carried;
    }

    // Opens the project's folder the way TT Lab does, with the test's plugins folder and consents, answering the question of a part with the
    // answer: the error it reported, none when it opened
    private async Task<string?> OpenAsync(bool allows, Action<ProjectManager>? setUp = null)
    {
        var manager = new ProjectManager
        {
            PluginCatalog = Catalog,
            PluginConsents = Consents,
            AskPluginConsent = consent =>
            {
                _asked.Enqueue(consent);
                return Task.FromResult(allows);
            }
        };
        setUp?.Invoke(manager);
        _managers.Add(manager);
        var errors = new ConcurrentQueue<string>();
        void Listen(string line, Log.LogType type)
        {
            if (line.Contains(Opening, StringComparison.Ordinal))
            {
                errors.Enqueue(line[(line.IndexOf(Opening, StringComparison.Ordinal) + Opening.Length)..]);
            }
        }

        Log.LineWritten += Listen;
        try
        {
            Assert.True(manager.OpenProject(Project.Project.ProjectPath));
            for (var waited = 0; waited < 30000 && manager.IsOpeningProject; waited += 20)
            {
                await Task.Delay(20);
            }

            Assert.False(manager.IsOpeningProject);
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        return manager.WorkableProject ? null : Assert.Single(errors);
    }

    // What an export carries of a plugin: its plugin.json without the editor part and the files under core/, by the SHA-256 of both
    [Fact]
    public void FindGivesTheCorePartWithoutTheEditorPart()
    {
        var folder = TestPlugins.Stage(_root.Path, "tests.parts", manifest =>
        {
            TestPlugins.Entry("QuietCore")(manifest);
            manifest["Editor"] = new JObject { ["Assembly"] = "editor/Parts.Editor.dll", ["Entry"] = "Parts.Editor.Entry" };
        });
        TestPlugins.WriteAssembly(Path.Combine(folder, "editor", "Parts.Editor.dll"), "Parts.Editor", new Version(1, 0, 0, 0), types: ["Parts.Editor.Entry"]);
        Assert.Equal(PluginState.Loaded, TestPlugins.Load(_root.Path, "tests.parts").State);

        var part = ModProviders.PluginParts!.Find("tests.parts", "1.0.0")!;

        Assert.Equal(("tests.parts", "1.0.0", PluginApi.Version), (part.Id, part.Version, part.PluginApi));
        var json = JObject.Parse(part.PluginJson);
        Assert.Null(json["Editor"]);
        Assert.Equal("core/TestPlugin.Core.dll", (string?)json["Core"]!["Assembly"]);
        Assert.NotEmpty(part.Files);
        Assert.All(part.Files, file => Assert.StartsWith("core/", file.Path));
        Assert.Contains(part.Files, file => file.Path == "core/TestPlugin.Core.dll");
        Assert.DoesNotContain(part.Files, file => file.Path.Contains("Editor", StringComparison.Ordinal));
        // The hash worked out again of what the part has: plugin.json and its files by their paths, a FileListing
        var jsonBytes = Encoding.UTF8.GetBytes(part.PluginJson);
        var listed = part.Files.Select(file => (file.Path, new FileInfo(file.Source).Length, FileListing.Sha256OfFile(file.Source)))
            .Prepend((PluginManifest.FileName, jsonBytes.LongLength, Convert.ToHexString(SHA256.HashData(jsonBytes)).ToLowerInvariant()));
        Assert.Equal(FileListing.Sha256(listed), part.Sha256);
        // What installing it shows of it
        Assert.Equal(PluginPackage.Inspect(folder).CorePartSha256, part.Sha256);
        Assert.Null(ModProviders.PluginParts.Find("tests.parts", "1.1.0"));
        Assert.Null(ModProviders.PluginParts.Find("tests.absent", "1.0.0"));
    }

    // The plugins an export carries: the ones of the assets the project has (what its file records of assets it no longer has isn't) and the
    // marked ones, at the version loaded (a mod's plugins too, AcceptingCopiesChecksAndLoadsThePart), and one it needs that isn't loaded at the
    // version it needs, which the export's gate refuses (ModExportTests)
    [Fact]
    public void AnExportNeedsThePluginsOfTheProjectsAssetsAndMarks()
    {
        TestPlugins.Stage(_root.Path, "tests.marked", TestPlugins.Entry("QuietCore"));
        Assert.Equal(PluginState.Loaded, TestPlugins.Load(_root.Path, "tests.marked").State);
        var note = Project.Add((SerializableAsset)Activator.CreateInstance(plugin.Core.CoreAssembly!.GetType("TestPlugin.Core.TestNote")!)!, "Wumpa note", 0x10,
            Project.Project.BasePackage);
        Assert.Equal([(TestPlugins.CoreId, "1.0.0")], ModProviders.PluginParts!.Required(Project.Project));

        ProjectPlugins.Mark(Project.Project, "tests.marked", true);

        Assert.Equal([(TestPlugins.CoreId, "1.0.0"), ("tests.marked", "1.0.0")], ModProviders.PluginParts.Required(Project.Project));
        Project.AssetManager.RemoveAsset(note);
        Assert.Equal([("tests.marked", "1.0.0")], ModProviders.PluginParts.Required(Project.Project));
    }

    // A project needs core parts, which its mods carry and its builds run: a plugin of an editor part alone isn't marked as needed
    [Fact]
    public void APluginWithoutACorePartIsntMarkedAsNeeded()
    {
        var folder = Path.Combine(_root.Path, "tests.editoronly");
        Directory.CreateDirectory(folder);
        var manifest = new PluginManifest { Id = "tests.editoronly", Name = "Editor only", Version = "1.0.0", Editor = new PluginPart("editor/Only.dll", "Only.Entry") };
        var entry = new PluginEntry(folder, PluginSource.Installed)
        {
            Manifest = manifest, Info = new PluginInfo(manifest.Id, manifest.Name, manifest.Version, manifest.PluginApi, folder, PluginSource.Installed), State = PluginState.Loaded
        };
        Assert.True(PluginLoader.Claim(entry, out _));
        try
        {
            var refusal = Assert.Throws<InvalidOperationException>(() => ProjectPlugins.Mark(Project.Project, "tests.editoronly", true));
            Assert.Contains("Editor only has no core part", refusal.Message);
            Assert.Empty(Project.Project.Plugins);
        }
        finally
        {
            PluginLoader.Forget(entry);
        }
    }

    // A part not allowed to run keeps the project from opening, nothing of it copied or loaded; it's asked about again next time
    [Fact]
    public async Task DecliningRefusesTheProject()
    {
        var carried = InstallCarrier("a.carrier", Source("tests.carrydecline"));

        var error = await OpenAsync(false);

        Assert.NotNull(error);
        Assert.Contains("Test needs plugins its mods carry: tests.carrydecline (tests.carrydecline 1.0.0; the mod Mod a.carrier carries it): running the part " +
                        "Mod a.carrier carries wasn't allowed, opening the project again asks again", error);
        var asked = Assert.Single(_asked);
        Assert.Equal((carried.Id, carried.Version, carried.Sha256), (asked.Id, asked.Version, asked.CorePartSha256));
        Assert.Equal(["Mod a.carrier"], asked.CarriedBy);
        Assert.Null(PluginLoader.Find("tests.carrydecline"));
        Assert.False(Directory.Exists(Path.Combine(_root.Path, PluginCatalog.CarriedFolder, "tests.carrydecline")));
        Assert.False(Consents.IsAllowed(asked));

        Assert.NotNull(await OpenAsync(false));
        Assert.Equal(2, _asked.Count);
    }

    // Allowed, the part is copied into the plugins folder (its core part alone, a copy left there before made again), checked and loaded from
    // there as a mod's; the consent is remembered and a project opened again doesn't ask
    [Fact]
    public async Task AcceptingCopiesChecksAndLoadsThePart()
    {
        var carried = InstallCarrier("a.carrier", Source("tests.carryaccept"));
        var copy = CarriedParts.FolderOf(_root.Path, carried);
        Directory.CreateDirectory(copy);
        await File.WriteAllTextAsync(Path.Combine(copy, PluginManifest.FileName), "{}");

        Assert.Null(await OpenAsync(true));

        Assert.Single(_asked);
        var entry = PluginLoader.Find("tests.carryaccept")!;
        Assert.Equal((PluginState.Loaded, PluginSource.Mod), (entry.State, entry.Source));
        Assert.Equal(copy, entry.Folder);
        Assert.Equal(["Mod a.carrier"], entry.CarriedBy);
        Assert.Contains(Catalog.Plugins, listed => ReferenceEquals(listed, entry));
        var copied = PluginManifest.Read(copy);
        Assert.Null(copied.Editor);
        Assert.Equal(carried.Sha256, PluginPackage.CorePartSha256Of(copy, copied));
        Assert.True(Consents.IsAllowed(CarriedParts.ConsentOf(carried, ["Mod a.carrier"])));
        Assert.Equal("the mod Mod a.carrier carries it", ProjectPlugins.WhyNeeded(ProjectContext.Current!, "tests.carryaccept"));
        // An export of the project carries the part it was made with too, the same part: an install loads the newest version its mods carry
        Assert.Contains(("tests.carryaccept", "1.0.0"), ModProviders.PluginParts!.Required(ProjectContext.Current!));
        Assert.Equal(carried.Sha256, ModProviders.PluginParts.Find("tests.carryaccept", "1.0.0")!.Sha256);

        Assert.Null(await OpenAsync(false));
        Assert.Single(_asked);
    }

    // A copy a program has loaded holds its marker open, which keeps every program's cleanup of the copies (Forget consent) from deleting it:
    // on Linux its files went from under the program that loaded it. What no program holds goes
    [Fact]
    public async Task ACopyAProgramHasLoadedIsntDeleted()
    {
        var carried = InstallCarrier("a.carrier", Source("tests.carryheld"));
        Assert.Null(await OpenAsync(true));
        var copy = CarriedParts.FolderOf(_root.Path, carried);
        // As another program would have it loaded: held, of an ID this one doesn't have loaded
        TestPlugins.Unload(PluginLoader.Find("tests.carryheld")!);
        var copies = Path.Combine(_root.Path, PluginCatalog.CarriedFolder, "tests.carryheld");
        var unloaded = Path.Combine(copies, "0.9.0-aaaaaaaaaaaa");
        var other = Path.Combine(copies, "0.8.0-bbbbbbbbbbbb");
        foreach (var folder in new[] { unloaded, other })
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, PluginManifest.FileName), "{}");
        }

        // Another program's hold of a copy, the way loading it holds it
        using (new FileStream(Path.Combine(other, CarriedParts.HeldMarker), FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.Equal(1, CarriedParts.DeleteUnloadedCopies(_root.Path));
            Assert.False(Directory.Exists(unloaded));
            Assert.True(File.Exists(Path.Combine(other, PluginManifest.FileName)));
        }

        Assert.Equal(1, CarriedParts.DeleteUnloadedCopies(_root.Path));
        Assert.False(Directory.Exists(other));
        Assert.True(File.Exists(Path.Combine(copy, PluginManifest.FileName)));
        Assert.True(File.Exists(Path.Combine(copy, PluginManifest.CoreFolder, "TestPlugin.Core.dll")));
    }

    // The files a mod carries have to be the part its manifest names: another part isn't asked about, nor run
    [Fact]
    public async Task APartThatIsntTheOneItsModNamesDoesntRun()
    {
        var carried = InstallCarrier("a.carrier", Source("tests.carrychanged"));
        var assembly = Path.Combine(Project.Project.ProjectPath, "mods", "a.carrier", "plugins", carried.Id, "core", "TestPlugin.Core.dll");
        await File.AppendAllTextAsync(assembly, "changed");

        var error = await OpenAsync(true);

        Assert.NotNull(error);
        Assert.Contains("(tests.carrychanged 1.0.0; the mod Mod a.carrier carries it): it isn't installed, and the mod Mod a.carrier carries it, but its part's files " +
                        "aren't the ones the mod was exported with", error);
        Assert.Empty(_asked);
        Assert.Null(PluginLoader.Find("tests.carrychanged"));
    }

    // A consent is bound to the part's SHA-256: another part of the version (another build of it) is asked about again
    [Fact]
    public async Task AChangedHashAsksAgain()
    {
        var carried = InstallCarrier("a.carrier", Source("tests.carryhash"));
        Consents.Allow(new PluginConsent(carried.Id, carried.Version, new string('e', 64), ["Mod a.carrier"]));

        Assert.NotNull(await OpenAsync(false));
        Assert.Equal(carried.Sha256, Assert.Single(_asked).CorePartSha256);

        Consents.Allow(CarriedParts.ConsentOf(carried, ["Mod a.carrier"]));
        Assert.Null(await OpenAsync(false));
        Assert.Single(_asked);
        Assert.Equal(PluginState.Loaded, PluginLoader.Find("tests.carryhash")!.State);
    }

    // The plugin of the plugins folder meets the need the mod's part does: nothing is asked or copied
    [Fact]
    public async Task ASatisfyingInstalledPluginIsUsedWithoutAsking()
    {
        InstallCarrier("a.carrier", TestPlugins.Stage(_sources.Path, project: TestPlugins.CoreProject));

        Assert.Null(await OpenAsync(false));

        Assert.Empty(_asked);
        Assert.Same(plugin.Core, PluginLoader.Find(TestPlugins.CoreId));
        Assert.False(Directory.Exists(Path.Combine(_root.Path, PluginCatalog.CarriedFolder)));
    }

    // An older version of the plugins folder is loaded, which the mod's newer part can't take the place of in this process: the project is
    // refused saying what to do
    [Fact]
    public async Task AnOlderInstalledPluginRefusesWithAHint()
    {
        InstallCarrier("a.carrier", TestPlugins.Stage(_sources.Path, change: manifest => manifest["Version"] = "1.2.0", project: TestPlugins.CoreProject));

        var error = await OpenAsync(true);

        Assert.NotNull(error);
        Assert.Contains("Test plugin (tests.core 1.2.0; the mod Mod a.carrier carries it): 1.0.0 is loaded from the plugins folder, the mod Mod a.carrier carries " +
                        "1.2.0, and a program loads one copy of a plugin until it starts again: update, disable or uninstall the plugin of the plugins folder and restart TT Lab",
            error);
        Assert.Empty(_asked);
        Assert.Same(plugin.Core, PluginLoader.Find(TestPlugins.CoreId));
    }

    // Adding a mod carrying another version of a plugin the project's mods carry, loaded from their part: a program loads one copy of a plugin,
    // so a newer one of its major is refused saying what helps (the plugins folder's copy loads before what mods carry), one of another major
    // for what no version of it opens
    [Fact]
    public async Task AddingAModOfAnotherVersionOfALoadedPluginSaysWhatHelps()
    {
        var newerMod = new TestMod(Project, "b.newer");
        CarriedPlugins.Carry(newerMod, Source("tests.carryadd", "1.2.0", Path.Combine(_sources.Path, "newer")));
        var newer = newerMod.PackAndTakeOut(Path.Combine(_sources.Path, "b.newer.ttmod"));
        var majorMod = new TestMod(Project, "c.major");
        CarriedPlugins.Carry(majorMod, Source("tests.carryadd", "2.0.0", Path.Combine(_sources.Path, "major")));
        var major = majorMod.PackAndTakeOut(Path.Combine(_sources.Path, "c.major.ttmod"));
        InstallCarrier("a.carrier", Source("tests.carryadd", "1.0.0", Path.Combine(_sources.Path, "older")));
        Assert.Null(await OpenAsync(true));
        var opened = (TT_Lab.Project.Project)ProjectContext.Current!;
        Assert.Equal(("1.0.0", PluginSource.Mod), (PluginLoader.Find("tests.carryadd")!.Manifest!.Version, PluginLoader.Find("tests.carryadd")!.Source));

        var refused = Assert.Single(ProjectMods.WhyNotAdd(opened, [ModPackageFile.Read(newer)]));

        Assert.Contains("(tests.carryadd 1.2.0; the mod Mod b.newer carries it): 1.0.0 is loaded from the part Mod a.carrier carries, the mod Mod b.newer carries 1.2.0, " +
                        "and a program loads one copy of a plugin until it starts again: install tests.carryadd 1.2.0 or newer in the plugins folder (Tools > Plugins) and " +
                        "restart TT Lab", refused);
        Assert.Equal("Mod a.carrier carries 1.0.0 of the plugin tests.carryadd, and Mod c.major 2.0.0: TT Lab loads one version of a plugin, the newest, which doesn't " +
                     "open what an older major's mods made", Assert.Single(ProjectMods.WhyNotAdd(opened, [ModPackageFile.Read(major)])));
        Assert.Single(_asked);
    }

    // A shared project's missing mod carrying a plugin: its part is asked about before anything is extracted and loaded before the mod's files
    // are checked, which are of its types; not allowed, the project is refused naming the plugin, not the mod's files of a type no one knows
    [Fact]
    public async Task AMissingModsPluginLoadsBeforeItsFilesAreChecked()
    {
        var source = Source("tests.carrynotes");
        var mod = new TestMod(Project, "a.notes");
        var note = Project.Add((SerializableAsset)Activator.CreateInstance(plugin.Core.CoreAssembly!.GetType("TestPlugin.Core.TestNote")!)!, "Crab note", 0x10, mod.Package());
        note.SetData((AbstractAssetData)Activator.CreateInstance(plugin.Core.CoreAssembly.GetType("TestPlugin.Core.TestNoteData")!, (IAsset)note)!);
        CarriedPlugins.Carry(mod, source);
        mod.Install();
        Project.Project.WriteProjectFile();
        var package = mod.Pack(Path.Combine(_sources.Path, "a.notes.ttmod"));
        Directory.Delete(mod.Root, true);
        void GivePackage(ProjectManager manager) => manager.AskForMods = _ => Task.FromResult<IReadOnlyList<string>?>([package]);
        // Nothing of the project is open while its missing mod is put into its mods folder, as when TT Lab opens it
        Project.Manager.CloseProject();
        var taken = TakeTestNoteTypesBack();
        try
        {
            var refused = await OpenAsync(false, GivePackage);

            Assert.NotNull(refused);
            Assert.Contains("The mods given for Test can't be used: Test needs plugins its mods carry: tests.carrynotes (tests.carrynotes 1.0.0; the mod Mod a.notes " +
                            "carries it): running the part Mod a.notes carries wasn't allowed", refused);
            Assert.DoesNotContain("TestNote", refused);
            Assert.False(Directory.Exists(mod.Root));

            Assert.Null(await OpenAsync(true, GivePackage));

            var loaded = PluginLoader.Find("tests.carrynotes")!;
            Assert.Same(loaded.CoreAssembly, ProjectContext.Current!.AssetManager.GetAsset(note.URI).GetType().Assembly);
            Assert.True(File.Exists(Path.Combine(mod.Root, ModManifest.FileName)));
        }
        finally
        {
            if (PluginLoader.Find("tests.carrynotes") is { } copy)
            {
                TestPlugins.Unload(copy);
            }

            RegisterAgain(taken);
        }
    }

    // A shared project's missing mod carrying an older part of a plugin than the one the project's file records: the project's need is weighed
    // first, so the part isn't asked about or run (the project wouldn't open with it), and the project is refused naming the plugin before
    // anything is extracted
    [Fact]
    public async Task AMissingModsPartOlderThanTheProjectNeedsIsntAskedAbout()
    {
        var mod = new TestMod(Project, "a.older");
        CarriedPlugins.Carry(mod, Source("tests.carryolder"));
        mod.Install();
        Project.Project.Plugins = [new ProjectPlugin("tests.carryolder", "Carried older", "1.2.0", true)];
        Project.Project.WriteProjectFile();
        var package = mod.Pack(Path.Combine(_sources.Path, "a.older.ttmod"));
        Directory.Delete(mod.Root, true);
        Project.Manager.CloseProject();
        try
        {
            var refused = await OpenAsync(true, manager => manager.AskForMods = _ => Task.FromResult<IReadOnlyList<string>?>([package]));

            Assert.NotNull(refused);
            Assert.Contains("Test needs plugins TT Lab hasn't loaded: Carried older (tests.carryolder 1.2.0; the project marks it as needed and the mod Mod a.older " +
                            "carries it): it isn't installed, and the mod Mod a.older carries 1.0.0, which doesn't meet the project's 1.2.0", refused);
            Assert.Empty(_asked);
            Assert.Null(PluginLoader.Find("tests.carryolder"));
            Assert.False(Directory.Exists(mod.Root));
        }
        finally
        {
            if (PluginLoader.Find("tests.carryolder") is { } copy)
            {
                TestPlugins.Unload(copy);
            }
        }
    }

    // An export carries the core part of a plugin the project needs as Find gives it, the editor part left out, which the mod's manifest
    // names by its SHA-256, and what's extracted of it is that part
    [Fact]
    public async Task AnExportCarriesThePluginsCorePartWithoutItsEditorPart()
    {
        var folder = TestPlugins.Stage(_root.Path, "tests.exported", manifest =>
        {
            TestPlugins.Entry("QuietCore")(manifest);
            manifest["Editor"] = new JObject { ["Assembly"] = "editor/Exported.Editor.dll", ["Entry"] = "Exported.Editor.Entry" };
        });
        TestPlugins.WriteAssembly(Path.Combine(folder, "editor", "Exported.Editor.dll"), "Exported.Editor", new Version(1, 0, 0, 0), types: ["Exported.Editor.Entry"]);
        Assert.Equal(PluginState.Loaded, TestPlugins.Load(_root.Path, "tests.exported").State);
        ProjectPlugins.Mark(Project.Project, "tests.exported", true);
        Project.WriteRetail();
        RetailManifest.Write(Project.Project, RetailPackages.Names);
        var plan = await ModExporter.PlanAsync(Project.Project, new ModInfo { Id = "smartkin.carrier", Name = "Carrier", Version = "1.0.0", Authors = ["Smartkin"] });
        Assert.True(plan.CanExport, string.Join("; ", plan.Errors));

        var result = await ModExporter.WriteAsync(plan, Path.Combine(_sources.Path, "carrier.ttmod"));

        using var package = ModPackage.Open(result.Path);
        var carried = Assert.Single(package.Manifest.Plugins);
        var part = ModProviders.PluginParts!.Find("tests.exported", "1.0.0")!;
        Assert.Equal(new ModPlugin("tests.exported", "1.0.0", PluginApi.Version, "plugins/tests.exported", part.Sha256), carried);
        var entries = package.Entries.Where(entry => entry.StartsWith("plugins/", StringComparison.Ordinal)).ToList();
        Assert.Contains("plugins/tests.exported/plugin.json", entries);
        Assert.Contains("plugins/tests.exported/core/TestPlugin.Core.dll", entries);
        Assert.DoesNotContain(entries, entry => entry.Contains("/editor/", StringComparison.Ordinal));
        Assert.Null(JObject.Parse(Encoding.UTF8.GetString(package.ReadEntry("plugins/tests.exported/plugin.json", 1 << 20)))["Editor"]);
        var extracted = Path.Combine(_sources.Path, "extracted");
        package.ExtractTo(extracted);
        Assert.Null(CarriedParts.WhyNotCarried(Path.Combine(extracted, "plugins", "tests.exported"), carried, out _));
    }

    // An install loads the newest part the mods carry (the last mod carrying it in the load order's), once the player allowed it, before
    // the mods' files are checked: a mod's note is of a type only that part has. Not allowed, nothing is installed
    [Fact]
    public async Task AnInstallLoadsTheNewestPartTheModsCarry()
    {
        using var release = FakeRelease.Make();
        var data = Path.Combine(_sources.Path, "Data");
        var library = Path.Combine(_sources.Path, "Library");
        var older = Source("tests.installed", "1.0.0", Path.Combine(_sources.Path, "older"));
        var newer = Source("tests.installed", "1.2.0", Path.Combine(_sources.Path, "newer"));
        ModPlugin? newest = null;
        using (var author = new TestProject(legacy: false))
        {
            author.WriteRetail();
            author.Manager.UnpackRetail(new RetailUnpack
            {
                Destination = author.Project.ProjectPath, Versions = [release.Platform], DiscFolders = new Dictionary<GamePlatform, string> { [release.Platform] = release.Folder },
                Releases = [release.Record]
            });
            author.Reopen();
            var first = new TestMod(author, "a.base") { Releases = [release.Record] };
            CarriedPlugins.Carry(first, older);
            var second = new TestMod(author, "b.top") { Releases = [release.Record], Dependencies = [new ModDependency("a.base", "^1.0.0")] };
            newest = CarriedPlugins.Carry(second, newer);
            var note = author.Add((SerializableAsset)Activator.CreateInstance(plugin.Core.CoreAssembly!.GetType("TestPlugin.Core.TestNote")!)!, "Crab note", 0x10,
                second.Package());
            note.SetData((AbstractAssetData)Activator.CreateInstance(plugin.Core.CoreAssembly.GetType("TestPlugin.Core.TestNoteData")!, (IAsset)note)!);
            TestMod.InstallAll(first, second);
            first.Pack(Path.Combine(library, "a.base.ttmod"));
            second.Pack(Path.Combine(library, "b.top.ttmod"));
        }

        var plan = InstallPlan.Resolve(new InstallRequest
        {
            Library = ModLibrary.Read(library), Enabled = ["b.top"], Disc = new DiscIdentity(release.Detected, release.Record.DiscSha256)
        });
        Assert.Null(plan.WhyNotReady);
        var planned = Assert.Single(plan.Plugins);
        Assert.Equal(("1.2.0", "b.top"), (planned.Version.ToString(), planned.Carrier));
        var consents = new PluginConsentStore(Path.Combine(_sources.Path, "consents.json"));
        var installer = new ModInstaller { MakePs2Image = (_, image) => File.WriteAllBytes(image, [0]) };
        ModInstallRequest Request() => new() { Plan = plan, Disc = release.Folder, Output = Path.Combine(_sources.Path, "Out", "Modded.iso"), DataFolder = data, Consents = consents };

        var refusal = await Assert.ThrowsAsync<ModInstallException>(() => installer.RunAsync(Request()));
        Assert.Equal(InstallPhase.Plugins, refusal.Phase);
        Assert.Equal("The plugin tests.installed 1.2.0 that Mod b.top carries isn't allowed to run", refusal.Message);
        Assert.Null(PluginLoader.Find("tests.installed"));

        var taken = TakeTestNoteTypesBack();
        try
        {
            consents.Allow(CarriedParts.ConsentOf(newest!, ["Mod b.top"]));
            await installer.RunAsync(Request());

            var loaded = PluginLoader.Find("tests.installed")!;
            Assert.Equal(("1.2.0", PluginSource.Mod), (loaded.Manifest!.Version, loaded.Source));
            Assert.Equal(CarriedParts.FolderOf(Path.Combine(data, "plugins"), newest!), loaded.Folder);
        }
        finally
        {
            if (PluginLoader.Find("tests.installed") is { } copy)
            {
                TestPlugins.Unload(copy);
            }

            RegisterAgain(taken);
            ProjectContext.Reset();
        }
    }
}
