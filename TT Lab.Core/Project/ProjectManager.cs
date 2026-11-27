using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project.Migration;
using TT_Lab.Util;

namespace TT_Lab.Project
{
    internal class ProjectManager
    {
        private readonly IProjectHost _host;

        private IProject? _openedProject;
        private bool _isCreatingProject;
        private bool _workableProject = false;
        private Folder? _treeRoot;
        private ProjectTreeWatcher? _treeWatcher;
        private bool _openedToRead;

        /// <summary>
        /// Asset data files written in the project, TT Lab's own writes included (<see cref="AssetFileStamps"/> tells them apart), on the UI thread
        /// </summary>
        public event Action<IReadOnlyCollection<string>>? AssetFilesChanged;

        // What the UI follows of the manager changed, by its name: OpenedProject, IsCreatingProject, WorkableProject or ProjectOpened (a
        // project is ready to work on, or closed), on the thread changing it
        public event Action<string>? StateChanged;

        // A project got created in the folder, on the creating thread before it's workable
        public event Action<string>? ProjectCreated;

        // A project created or opened is ready to work on, its tree built, on the thread that made it
        public event Action<IProject>? ProjectReady;

        // The open project is about to close, before anything of it goes
        public event Action? ProjectClosing;

        // Without a host nobody is asked anything (HeadlessProjectHost)
        public ProjectManager(IProjectHost? host = null)
        {
            _host = host ?? new HeadlessProjectHost();
            AskToMigrate = _host.AskToMigrateAsync;
            AskForRetailDiscs = _host.AskForRetailDiscsAsync;
            AskForMods = _host.AskForModsAsync;
            AskPluginConsent = _host.AskPluginConsentAsync;
            TellMigrated = _host.TellMigrated;
        }

        public IProject? OpenedProject
        {
            get => _openedProject;
            set
            {
                _openedProject = value;
                ProjectContext.Set(value, this);
                StateChanged?.Invoke(nameof(OpenedProject));
            }
        }

        public bool IsCreatingProject
        {
            get => _isCreatingProject;
            set
            {
                _isCreatingProject = value;
                StateChanged?.Invoke(nameof(IsCreatingProject));
            }
        }

        // From opening a project's file until it's open or it couldn't be
        public bool IsOpeningProject { get; private set; }

        // When the open project's tree got built after creating or opening it (UTC), none while no project is open
        public DateTime? ProjectReadyAt { get; private set; }

        public bool WorkableProject
        {
            get => _workableProject;
            set
            {
                if (value != _workableProject)
                {
                    _workableProject = value;
                    StateChanged?.Invoke(nameof(WorkableProject));
                }
            }
        }

        public bool ProjectOpened => OpenedProject != null;

        public void CreateProject(string name, string path, string? discContentPathPS2, string? discContentPathXbox, bool copyDiscContents)
        {
            Log.Clear();
            IsCreatingProject = true;
            DateTime projCreateStart = DateTime.Now;
            var ps2ContentProvided = false;
            var xboxContentProvided = false;
            if (!string.IsNullOrEmpty(discContentPathPS2))
            {
                var ps2DiscFiles = Directory.GetFiles(discContentPathPS2).Select(Path.GetFileName).Select(str => str?.ToLower()).ToArray();
                // Check for PS2 required root disc files
                if (!ps2DiscFiles.Contains("system.cnf"))
                {
                    Log.WriteLine("ERROR: Improper PS2 disc content provided!");
                    IsCreatingProject = false;
                    return;
                }
                ps2ContentProvided = true;
            }
            if (!string.IsNullOrEmpty(discContentPathXbox))
            {
                var xboxDiscFiles = Directory.GetFiles(discContentPathXbox).Select(Path.GetFileName).Select(str => str?.ToLower()).ToArray();
                // Check for XBOX required root disc files
                if (!xboxDiscFiles.Contains("default.xbe"))
                {
                    Log.WriteLine("ERROR: Improper XBox disc content provided!");
                    IsCreatingProject = false;
                    return;
                }
                xboxContentProvided = true;
            }
            if (!ps2ContentProvided && !xboxContentProvided)
            {
                Log.WriteLine("ERROR: No content was provided for creating a new project!");
                IsCreatingProject = false;
                return;
            }

            var created = new Project(name, path, discContentPathPS2, discContentPathXbox);
            OpenedProject = created;
            created.CreateProjectStructure();
            var discs = DiscsOf(discContentPathPS2, discContentPathXbox);
            Task.Factory.StartNew(() =>
            {
#if !DEBUG
                try
                {
#endif
                // What the project's mods install on, read from the game's files given before they're copied
                foreach (var release in ReadReleases(discs, [], null, CancellationToken.None).Values)
                {
                    created.RecordRelease(release);
                }

                using (RetailWrites.AllowAll())
                {
                    if (copyDiscContents)
                    {
                        Log.WriteLine("Copying disc contents to project...");
                        created.CopyDiscContents();
                    }

                    // Unpack assets
                    Directory.SetCurrentDirectory("assets");
                    Log.WriteLine("Creating base packages...");
                    created.CreateBasePackages();
                    Unpack(created, [Project.GamePlatform.PS2, Project.GamePlatform.Xbox], RetailPackages.Names.ToHashSet(), _ => false, true, null, CancellationToken.None);
                }

                Log.WriteLine("Post processing assets...");
                var assetsToPostProcess = created.AssetManager.GetAssets();
                foreach (var asset in assetsToPostProcess)
                {
                    asset.PostDeserialize();
                }

                Log.WriteLine("Making prefabs of the chunks' object instances...");
                var prefabsStart = DateTime.Now;
                var library = new Prefabs.PrefabLibrary(created);
                var (prefabs, _) = Prefabs.InstancePrefabs.Make(created, library);
                Log.WriteLine($"Made {prefabs} prefabs of the different object instances in {DateTime.Now - prefabsStart}");
                Log.WriteLine("Making prefabs of the sceneries' meshes and LODs...");
                prefabsStart = DateTime.Now;
                var (sceneryPrefabs, _) = Prefabs.SceneryPrefabs.Make(created, library);
                Log.WriteLine($"Made {sceneryPrefabs} prefabs of the different scenery meshes and LODs in {DateTime.Now - prefabsStart}");

                Log.WriteLine("Building project tree...");
                BuildProjectTree();
                ProjectReadyAt = DateTime.UtcNow;
                ProjectCreated?.Invoke(created.ProjectPath);
                WorkableProject = true;
                IsCreatingProject = false;
                StateChanged?.Invoke(nameof(ProjectOpened));
                MiscUtils.CollectReleasedMemory();
                Log.WriteLine($"Project created in {DateTime.Now - projCreateStart}");
                TellReady();
#if !DEBUG
                }
                catch (Exception ex)
                {
                    Log.WriteLine($"Error when working with assets: {ex.Message}\n{ex.StackTrace}");
                    IsCreatingProject = false;
                }
#endif
            });
        }

        // The game's files of the versions unpacked into the project's packages a version at a time, by creating a project and every other
        // unpack alike so the same disc gives the same files: the version's chunks and files read and resolved, the assets imported and
        // written as they come, the parts in their model files given the disc's IDs, the variants merged into the chunks' overrides. A
        // version without its disc has its packages empty and off. Then what the disc's graphics are made of is recorded, what isn't written
        // yet is written but for what's kept as it is (another version's packages), and the packages unpacked get their manifests
        private static void Unpack(Project project, IReadOnlyCollection<Project.GamePlatform> versions, IReadOnlySet<string> packages, Func<IAsset, bool> isKept,
            bool writeProjectFile, IProgress<string>? progress, CancellationToken cancel)
        {
            // Reading chunks and importing and writing assets all run in parallel, the gate keeps them within the memory budget. Each version
            // of the game is done before the next one's disc gets read. The items read from a disc take a good part of the budget until
            // their assets are written, more work starts until it's mostly used
            using var gate = new MemoryGate((long)(Preferences.GetPreference<Double>(Preferences.BuildMemoryBudget) * 1024 * 1024), 0.8);
            var writer = new CreationWriter(project.AssetManager, gate);
            foreach (var platform in new[] { Project.GamePlatform.PS2, Project.GamePlatform.Xbox }.Where(versions.Contains))
            {
                cancel.ThrowIfCancellationRequested();
                Step(progress, platform == Project.GamePlatform.PS2 ? "Unpacking PS2 assets..." : "Unpacking XBox assets...");
                if (platform == Project.GamePlatform.PS2)
                {
                    project.UnpackAssetsPS2(gate);
                }
                else
                {
                    project.UnpackAssetsXbox(gate);
                }

                writer.ImportAndWrite();
                writer.FinishVersion();
                writer.RemoveInternalAssets();
                var merged = MergeVariants(project);
                writer.WriteUnpackedCutscenes(merged);
            }

            cancel.ThrowIfCancellationRequested();
            var unpacked = project.AssetManager.GetAllAssetsOf<Package>().Where(package => packages.Contains(package.Name)).Select(package => package.URI).ToHashSet();
            RecordRetailIds(project, project.AssetManager.GetAssets().Where(asset => unpacked.Contains(asset.Package)));
            Step(progress, "Serializing assets...");
            project.Serialize(asset => isKept(asset) || writer.IsWritten(asset), writeProjectFile, packages);
            Step(progress, "Recording what the game's packages were unpacked as...");
            RetailManifest.Write(project, packages);
        }

        private static void Step(IProgress<string>? progress, string step)
        {
            Log.WriteLine(step);
            progress?.Report(step);
        }

        private static Dictionary<Project.GamePlatform, string> DiscsOf(string? ps2, string? xbox)
        {
            var discs = new Dictionary<Project.GamePlatform, string>();
            if (!string.IsNullOrEmpty(ps2))
            {
                discs[Project.GamePlatform.PS2] = ps2;
            }

            if (!string.IsNullOrEmpty(xbox))
            {
                discs[Project.GamePlatform.Xbox] = xbox;
            }

            return discs;
        }

        // The release of each version's game files (RetailReleases.Read: the executable and the files unpacking reads hashed), read before
        // anything is copied or unpacked. Files of a version the project was made from have to be its release's files, else nothing is
        // written (a ProjectException naming both); files of no release TT Lab knows give the version no record, so its mods can't be
        // exported, which the log tells
        private static Dictionary<Project.GamePlatform, Mods.ReleaseRecord> ReadReleases(IReadOnlyDictionary<Project.GamePlatform, string> discs,
            IReadOnlyCollection<Mods.ReleaseRecord> made, IProgress<string>? progress, CancellationToken cancel)
        {
            var releases = new Dictionary<Project.GamePlatform, Mods.ReleaseRecord>();
            foreach (var (platform, folder) in discs.OrderBy(pair => pair.Key))
            {
                cancel.ThrowIfCancellationRequested();
                var version = RetailAssets.Describe(platform);
                Step(progress, $"Checking the {version} game files...");
                var expected = made.FirstOrDefault(release => release.Platform == platform.ToString());
                var found = RetailReleases.TryRead(platform, folder, cancel, out var why);
                if (expected != null)
                {
                    var problem = found == null
                        ? $"The {version} game files in {folder} aren't {expected.Name}'s, which the project was made from: {why}"
                        : RetailReleases.WhyNotTheProjects(expected, found, folder);
                    if (problem != null)
                    {
                        throw new ProjectException(problem);
                    }
                }
                else if (found == null)
                {
                    Log.WriteLine($"The {version} game files in {folder} aren't a release TT Lab knows ({why}). They're unpacked, but without a release the " +
                                  $"{version} version's mods can't be exported: mods install on the release they were made from", Log.LogType.Warning);
                    continue;
                }

                Log.WriteLine($"The {version} game files in {folder} are {found!.Name}'s");
                releases[platform] = found;
            }

            return releases;
        }

        // The disc's textures, materials and skies are built with the game's IDs while they're as the disc has them
        private static void RecordRetailIds(Project project, IEnumerable<IAsset> assets)
        {
            var start = DateTime.Now;
            RetailIds.Record(assets.ToList(), project.AssetManager.GetAllAssetsOf<LevelChunk>());
            Log.WriteLine($"Recorded what the disc's graphics are made of in {DateTime.Now - start}");
        }

        // The variants of assets that only differ in values become the chunks' overrides of the first chunk's asset. Only the files of the
        // packages the unpack has get rewritten: unpacking the game's packages alone leaves a project's own as they are
        private static IReadOnlyDictionary<LabURI, LabURI> MergeVariants(Project project)
        {
            var start = DateTime.Now;
            var merger = new VariantMerger(project.AssetManager, Path.Combine(project.ProjectPath, "assets"));
            var merged = merger.Merge();
            Log.WriteLine($"Merged {merged} variants into their assets as chunks' overrides in {DateTime.Now - start}");
            return merger.Merged;
        }

        // Opens the project of the folder in the background, the open one closed first: false when the folder has no project to open
        public bool OpenProject(string path)
        {
            if (OpenedProject != null)
            {
                CloseProject();
            }

            Log.Clear();
            // Check if path even exists to begin with
            if (!Directory.Exists(path))
            {
                Log.WriteLine($"Can't open the project, {path} doesn't exist anymore", Log.LogType.Warning);
                return false;
            }

            // Check for PS2 and XBox project root files
            var projectFiles = Directory.GetFiles(path, "*.tson");
            if (projectFiles.Length == 0 && Directory.GetFiles(path, "*.xson").Length == 0)
            {
                Log.WriteLine($"Can't open the project, there's no TT Lab project in {path}", Log.LogType.Warning);
                return false;
            }

            if (projectFiles.Length != 0)
            {
                IsOpeningProject = true;
                _ = Task.Run(() => OpenProjectFileAsync(projectFiles[0]));
            }

            return true;
        }

        // Nothing observes this task, so projects TT Lab can't open have to be reported here even in debug builds
        private async Task OpenProjectFileAsync(string projectFile)
        {
            try
            {
                Log.WriteLine($"Opening project {Path.GetFileName(projectFile)}...");
                var stopwatch = new Stopwatch();
                stopwatch.Start();
                if (!await MigrateIfOlderAsync(projectFile))
                {
                    return;
                }

                // Before the game's packages: the versions of the game the mods install on are needed of them too
                if (!await ProvideMissingModsAsync(projectFile))
                {
                    return;
                }

                // Once the mods' manifests are there, before any asset file is read or the game's packages unpacked
                await CheckPluginsAsync(projectFile);
                if (!await UnpackRetailAssetsIfMissingAsync(projectFile))
                {
                    return;
                }

                RecordMissingReleases(projectFile);
                Project.Deserialize(projectFile, this);
                Log.WriteLine($"Building project tree...");
                BuildProjectTree();
                ProjectReadyAt = DateTime.UtcNow;
                WorkableProject = true;
                StateChanged?.Invoke(nameof(ProjectOpened));
                // _ogreWindowManager.AddResourceLocation(OpenedProject!.ProjectPath);
                Log.WriteLine($"Project opened in {stopwatch.Elapsed}");
                MiscUtils.CollectReleasedMemory();
                TellReady();
            }
            catch (ProjectException ex)
            {
                ReportOpeningError(ex.Message + ExplainedUnknownType(ex));
            }
            catch (Exception ex)
            {
                Log.WriteLine(ex.ToString(), Log.LogType.Debug);
                // The assets are read in parallel, an unreadable file comes wrapped
                var failure = ex is AggregateException aggregate ? aggregate.Flatten().InnerExceptions[0] : ex;
                ReportOpeningError(failure.Message + ExplainedUnknownType(failure));
            }
            finally
            {
                IsOpeningProject = false;
            }
        }

        /// <summary>
        /// What TT Lab found of the plugins, which says why one a project needs isn't loaded: the process's (TT Lab's at start-up), tests give
        /// their own
        /// </summary>
        internal Plugins.PluginCatalog? PluginCatalog { get; set; }

        internal Plugins.PluginCatalog? Catalog => PluginCatalog ?? Plugins.PluginCatalog.Current;

        private Plugins.PluginCatalog? _ownCatalog;

        // Where the core parts mods carry are copied and loaded through: the catalog's, the user's plugins folder in a program that loaded none
        private Plugins.PluginCatalog CarriedCatalog => Catalog ?? LazyInitializer.EnsureInitialized(ref _ownCatalog, () => Plugins.PluginCatalog.ForUser());

        /// <summary>
        /// Asks whether a plugin's core part a mod carries may run, the host's question (the headless host never allows one), tests answer it
        /// themselves
        /// </summary>
        internal Func<PluginConsent, Task<bool>> AskPluginConsent { get; set; }

        /// <summary>
        /// The consents remembered to run the core parts of the plugins mods carry, the plugins folder's (consents.json), tests give their own
        /// </summary>
        internal Plugins.PluginConsentStore? PluginConsents { get; set; }

        private Plugins.PluginConsentStore Consents => PluginConsents ?? new Plugins.PluginConsentStore(Path.Combine(CarriedCatalog.Root, Plugins.PluginConsentStore.FileName));

        // A project needing plugins this process hasn't loaded doesn't open, naming each with why (ProjectPlugins); what its mods carry of them
        // loads once the user allows it to run, asked once per part (the plugin's ID, version and the part's SHA-256)
        private async Task CheckPluginsAsync(string projectFile)
        {
            var stored = Project.ReadProjectFile(projectFile);
            if (stored.Version != Project.CURRENT_VERSION)
            {
                return;
            }

            if (ProjectPlugins.WhyNotOpenable(stored, Catalog) is { } why)
            {
                throw new ProjectException(why);
            }

            var mods = ProjectPlugins.CarryingModsOf(stored);
            var carried = ProjectPlugins.CarriedFor(ProjectPlugins.NeedsOf(stored, mods), mods);
            if ((await AskPluginConsentsAsync(stored.Name, carried, AskedAgainWhenOpened).ConfigureAwait(false) ?? LoadCarriedPlugins(stored.Name, carried)) is { } refused)
            {
                throw new ProjectException(refused);
            }
        }

        // What a part not allowed to run says of the next time
        internal const string AskedAgainWhenOpened = "opening the project again asks again";

        /// <summary>
        /// Asks whether the carried parts the user hasn't allowed yet may run (<see cref="ProjectPlugins.AskConsentsAsync"/>): why one doesn't
        /// load, with what asks again, none when every one may
        /// </summary>
        internal async Task<string?> AskPluginConsentsAsync(string projectName, IReadOnlyList<CarriedNeed> carried, string askedAgain)
        {
            return carried.Count > 0 && await ProjectPlugins.AskConsentsAsync(carried, Consents, AskPluginConsent).ConfigureAwait(false) is { } declined
                ? $"{projectName} needs plugins its mods carry: {declined}, {askedAgain}"
                : null;
        }

        /// <summary>
        /// Loads the carried parts the user allowed to run (<see cref="ProjectPlugins.LoadCarried"/>): why the ones that didn't load didn't,
        /// none when they all did
        /// </summary>
        internal string? LoadCarriedPlugins(string projectName, IReadOnlyList<CarriedNeed> carried)
        {
            var failed = ProjectPlugins.LoadCarried(carried, CarriedCatalog);
            return failed.Count == 0 ? null : $"{projectName} needs plugins its mods carry, which didn't load: {string.Join("; ", failed)}";
        }

        // An asset file of a type TT Lab doesn't make assets of, told with the plugin TT Lab found that defines it: a project's file that
        // doesn't record the plugin (its assets copied in), which the needs' check passed
        private string ExplainedUnknownType(Exception exception)
        {
            for (var inner = exception; inner != null; inner = inner.InnerException)
            {
                if (inner is UnknownAssetTypeException unknown)
                {
                    return ProjectPlugins.Explained(unknown, Catalog);
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Asks whether a project an older TT Lab made gets migrated to open it, the host's question, tests answer it themselves
        /// </summary>
        internal Func<string, Task<bool>> AskToMigrate { get; set; }

        // A project of a version TT Lab can bring to its own is migrated once the user agrees, false when they don't. Versions it can't
        // migrate are left to the project's reading, which says why it can't open them
        private async Task<bool> MigrateIfOlderAsync(string projectFile)
        {
            var version = ProjectMigration.ReadVersion(projectFile);
            if (version == Project.CURRENT_VERSION || !ProjectMigration.CanMigrate(version))
            {
                return true;
            }

            var name = Path.GetFileNameWithoutExtension(projectFile);
            var question = $"{name} was made with TT Lab {version}. Migrate it to TT Lab {Project.CURRENT_VERSION} to open it?\n\n" +
                           $"Every file the migration changes is kept as it was in a backup in the project's folder. TT Lab {version} can't open the project once it's migrated.";
            // The opening goes on in the background whatever thread the host answers on (TT Lab's dialogues answer on the UI thread), here and
            // when it asks for the game's files
            if (!await AskToMigrate(question).ConfigureAwait(ConfigureAwaitOptions.ForceYielding))
            {
                Log.WriteLine($"Didn't open {name}, it's of TT Lab {version} and wasn't migrated", Log.LogType.Warning);
                return false;
            }

            TellMigrated(MigrationSummary(name, ProjectMigration.Migrate(projectFile)));
            return true;
        }

        /// <summary>
        /// Asks for the folders of the game's files a project without the game's packages is unpacked from, the host's question, tests answer
        /// it themselves
        /// </summary>
        internal Func<RetailDiscsRequest, Task<IReadOnlyDictionary<Project.GamePlatform, string>?>> AskForRetailDiscs { get; set; }

        /// <summary>
        /// Asks for the mod packages of the mods a project depends on whose files aren't in its mods folder, the host's question, tests answer
        /// it themselves
        /// </summary>
        internal Func<MissingModsRequest, Task<IReadOnlyList<string>?>> AskForMods { get; set; }

        // A project shared without its mods (their folders, which a repository may leave out) gets the files of the mods it doesn't have
        // asked for and extracted into its mods folder. A file has to be one of those mods', a file of another version is the update the
        // host confirmed, which the project's file then lists. Everything given is checked before anything is extracted or written
        // (ProjectMods.ProvideMissingAsync): a version the other mods don't take was extracted and listed before, and the project failed to open
        // without ever asking again. False when they aren't given
        private async Task<bool> ProvideMissingModsAsync(string projectFile)
        {
            var stored = Project.ReadProjectFile(projectFile);
            if (stored.Version != Project.CURRENT_VERSION)
            {
                return true;
            }

            var missing = stored.Mods.Where(mod => !ProjectModFolders.Has(stored.ProjectPath, mod.Id)).ToList();
            if (missing.Count == 0)
            {
                return true;
            }

            var answer = await AskForMods(new MissingModsRequest(stored.Name, stored.ProjectPath, missing)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            if (answer == null)
            {
                Log.WriteLine($"Didn't open {stored.Name}, its mods folder doesn't have {string.Join(", ", missing.Select(mod => $"{mod.Id} {mod.Version}"))}", Log.LogType.Warning);
                return false;
            }

            await ProjectMods.ProvideMissingAsync(this, stored, answer, missing);
            return true;
        }

        /// <summary>
        /// Where the preferences have each version's game files, tests give their own
        /// </summary>
        internal Func<Project.GamePlatform, string?> PreferredDiscFolder { get; set; } = platform =>
            Preferences.GetPreference<string>(platform == Project.GamePlatform.Xbox ? Preferences.XboxDiscContentPath : Preferences.Ps2DiscContentPath);

        // A project shared without the game's assets (its own packages without the game's, which a repository can't have) gets the versions
        // of the game its packages use unpacked from the game's files again, from the preferences' folders when they have them and without
        // asking then. False when it doesn't open without them
        private async Task<bool> UnpackRetailAssetsIfMissingAsync(string projectFile)
        {
            var stored = Project.ReadProjectFile(projectFile);
            // The reading of a project TT Lab doesn't open says why, 1.x named the game's packages after the project and they'd look missing
            if (stored.Version != Project.CURRENT_VERSION)
            {
                return true;
            }

            var check = RetailAssets.Of(projectFile, stored.Name, stored.Releases, stored.Mods);
            if (check.Problem != null)
            {
                throw new ProjectException(check.Problem);
            }

            if (!check.IsMissingAny)
            {
                return true;
            }

            var folders = RetailAssets.FromPreferences(check, PreferredDiscFolder);
            if (!RetailAssets.Suffice(check, folders))
            {
                var answer = await AskForRetailDiscs(new RetailDiscsRequest(check, folders)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                if (answer == null)
                {
                    Log.WriteLine($"Didn't open {stored.Name}, it doesn't have the game's packages and they weren't unpacked", Log.LogType.Warning);
                    return false;
                }

                folders = answer.ToDictionary(pair => pair.Key, pair => pair.Value);
            }

            var missing = check.Versions.Where(version => version.Missing).Select(version => version.Platform).ToList();
            Log.WriteLine($"{stored.Name} doesn't have the game's packages, unpacking {string.Join(" and ", folders.Keys.Select(RetailAssets.Describe))} assets from "
                          + string.Join(" and ", folders.Values));
            var unpacked = UnpackRetail(new RetailUnpack
            {
                Destination = stored.ProjectPath, Versions = missing, DiscFolders = folders, CopyDisc = true, Releases = stored.Releases
            });
            // The project's own packages and its file stay as they are, but for where the game's files are now and their releases, which a
            // project made before they were recorded gets
            foreach (var release in unpacked.Releases.Values)
            {
                stored.RecordRelease(release);
            }

            foreach (var (platform, folder) in unpacked.DiscFolders)
            {
                if (platform == Project.GamePlatform.Xbox)
                {
                    stored.DiscContentPathXbox = folder;
                }
                else
                {
                    stored.DiscContentPathPS2 = folder;
                }
            }

            stored.WriteProjectFile();
            return true;
        }

        // A project made before its releases were recorded gets them from the game's files it has (its disc folders, which builds never write),
        // a version's once: game files of no release TT Lab knows are told again at every opening
        private static void RecordMissingReleases(string projectFile)
        {
            var stored = Project.ReadProjectFile(projectFile);
            if (stored.Version != Project.CURRENT_VERSION)
            {
                return;
            }

            var discs = DiscsOf(stored.DiscContentPathPS2, stored.DiscContentPathXbox)
                .Where(pair => stored.ReleaseOf(pair.Key) == null && Directory.Exists(pair.Value))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            if (discs.Count == 0)
            {
                return;
            }

            var found = ReadReleases(discs, [], null, CancellationToken.None);
            if (found.Count == 0)
            {
                return;
            }

            foreach (var release in found.Values)
            {
                stored.RecordRelease(release);
            }

            // A project file that can't be written (read only) opens all the same, without its records
            try
            {
                stored.WriteProjectFile();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"The releases {stored.Name} is made of couldn't be recorded in its file: {exception.Message}", Log.LogType.Warning);
                return;
            }

            Log.WriteLine($"Recorded the release{(found.Count > 1 ? "s" : "")} {stored.Name} is made of: {string.Join(" and ", found.Values.Select(release => release.Name))}");
        }

        /// <summary>
        /// Unpacks the game's packages of the versions into the destination's assets folder the way creating a project does, without the
        /// project's own package: the versions of a folder of the game's files read from it (copied into the destination's disc folder first
        /// when asked), the others made empty and off. The releases of the game's files are read first, before anything is written, and
        /// files of another release than the request names (or other files of it) are refused with a <see cref="ProjectException"/> naming
        /// both. The packages' folders are made anew and get their manifests. A failure takes out what was made of them. The project open
        /// before is the opened one again after, nothing else of it is touched meanwhile
        /// </summary>
        /// <param name="progress">The steps of the unpack as the log tells them</param>
        /// <param name="cancel">Stops the unpack between its steps, what was made of the packages goes</param>
        public RetailUnpacked UnpackRetail(RetailUnpack request, IProgress<string>? progress = null, CancellationToken cancel = default)
        {
            var start = DateTime.Now;
            var destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.Destination));
            var versions = new[] { Project.GamePlatform.PS2, Project.GamePlatform.Xbox }.Where(request.Versions.Contains).ToList();
            var made = versions.SelectMany(platform => new[] { RetailPackages.NameOf(platform, true), RetailPackages.NameOf(platform, false) }).ToHashSet();
            var discs = request.DiscFolders.Where(pair => versions.Contains(pair.Key) && !string.IsNullOrEmpty(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value);
            var releases = ReadReleases(discs, request.Releases, progress, cancel);
            var project = new Project(Path.GetFileName(destination), Path.GetDirectoryName(destination) ?? destination, null, null) { Location = destination };
            var previousProject = OpenedProject;
            var previousDirectory = Directory.GetCurrentDirectory();
            IsCreatingProject = true;
            OpenedProject = project;
            try
            {
                using (RetailWrites.AllowAll())
                {
                    project.CreateProjectStructure();
                    foreach (var package in made.Select(name => Path.Combine(destination, "assets", name)).Where(Directory.Exists))
                    {
                        Directory.Delete(package, true);
                    }

                    CopyDiscs(project, discs, request.CopyDisc, progress);
                    Directory.SetCurrentDirectory(Path.Combine(destination, "assets"));
                    project.CreateRetailPackages();
                    Unpack(project, versions, made, asset => asset is Package package && !made.Contains(package.Name), false, progress, cancel);
                }
            }
            catch (Exception)
            {
                // What was made of the game's packages goes, a project's next opening unpacks them again
                foreach (var package in made.Select(name => Path.Combine(destination, "assets", name)).Where(Directory.Exists))
                {
                    Directory.Delete(package, true);
                }

                throw;
            }
            finally
            {
                OpenedProject = previousProject;
                IsCreatingProject = false;
                if (Directory.Exists(previousDirectory))
                {
                    Directory.SetCurrentDirectory(previousDirectory);
                }
            }

            MiscUtils.CollectReleasedMemory();
            Log.WriteLine($"Unpacked the game's assets in {DateTime.Now - start}");
            var unpacked = new Dictionary<Project.GamePlatform, string>();
            foreach (var platform in discs.Keys)
            {
                unpacked[platform] = (platform == Project.GamePlatform.Xbox ? project.DiscContentPathXbox : project.DiscContentPathPS2)!;
            }

            return new RetailUnpacked(made.Order(StringComparer.Ordinal).ToList(), unpacked, releases);
        }

        // Each version's game files, copied into the destination's disc folder when asked but where they're there already: copying a folder
        // over itself empties its files
        private static void CopyDiscs(Project project, IReadOnlyDictionary<Project.GamePlatform, string> discs, bool copy, IProgress<string>? progress)
        {
            var copied = discs.Where(pair => copy && !IsSameFolder(pair.Value, Path.Combine(project.ProjectPath, "disc", pair.Key == Project.GamePlatform.Xbox ? "xbox" : "ps2")))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            project.DiscContentPathPS2 = copied.GetValueOrDefault(Project.GamePlatform.PS2);
            project.DiscContentPathXbox = copied.GetValueOrDefault(Project.GamePlatform.Xbox);
            if (copied.Count > 0)
            {
                Step(progress, "Copying disc contents to project...");
                project.CopyDiscContents();
            }

            project.DiscContentPathPS2 ??= discs.GetValueOrDefault(Project.GamePlatform.PS2);
            project.DiscContentPathXbox ??= discs.GetValueOrDefault(Project.GamePlatform.Xbox);
        }

        private static bool IsSameFolder(string first, string second)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), comparison);
        }

        /// <summary>
        /// Tells what migrating a project did and left to the user, the host's notice, tests take it themselves
        /// </summary>
        internal Action<string> TellMigrated { get; set; }

        // The first few of what the migration left to the user, the log has every one
        internal static string MigrationSummary(string name, MigrationResult result)
        {
            const int shownNotes = 6;
            var summary = new StringBuilder($"{name} is migrated from TT Lab {result.From} to {Project.CURRENT_VERSION}: {result.Changed} files changed");
            summary.Append(result.Backup != null ? $", kept as they were in {Path.GetFileName(result.Backup)} in the project's folder." : ".");
            foreach (var note in result.Notes.Take(shownNotes))
            {
                summary.Append("\n\n• ").Append(note);
            }

            if (result.Notes.Count > shownNotes)
            {
                summary.Append($"\n\n{result.Notes.Count - shownNotes} more are in the log.");
            }

            return summary.ToString();
        }

        private void ReportOpeningError(string message)
        {
            Log.WriteLine($"Error opening project: {message}", Log.LogType.Error);
            _host.ReportError("Can't open the project", message);
        }

        public void BuildPs2Project()
        {
            RunBuild("Error building PS2 project", project => project.PackAssetsPS2());
        }

        public void BuildPs2Iso()
        {
            RunBuild("Error creating PS2 ISO", project => project.CreatePs2ArchivesAndIso());
        }

        public void Build(TT_Lab.Project.Build.BuildProfile profile)
        {
            RunBuild($"Error building with the {profile.Name} profile", project => project.Build(profile));
        }

        public void BuildXboxProject()
        {
            RunBuild("Error building Xbox project", project => project.PackAssetsXbox());
        }

        public void BuildXboxImage()
        {
            RunBuild("Error putting the Xbox game together", project => project.CreateXboxGame());
        }

        // Nothing observes the build's task, so a build that fails has to say so here, debug builds included: the exception went
        // nowhere and the build looked like it stopped for no reason, with the project never handed back
        internal void RunBuild(string errorMessage, Action<IProject> build)
        {
            WorkableProject = false;
            Task.Factory.StartNew(() =>
            {
                try
                {
                    build(OpenedProject!);
                }
                catch (Exception ex)
                {
                    foreach (var line in BuildFailureLines(errorMessage, ex))
                    {
                        Log.WriteLine(line, Log.LogType.Error);
                    }

                    Log.WriteLine(ex.ToString(), Log.LogType.Debug);
                }
                finally
                {
                    WorkableProject = true;
                }
            });
        }

        private const int MaxReportedBuildFailures = 5;

        // One line per failure, the chunks building in parallel each fail on their own when they share the cause
        internal static List<string> BuildFailureLines(string errorMessage, Exception exception)
        {
            var failures = exception is AggregateException aggregate ? aggregate.Flatten().InnerExceptions.ToList() : [exception];
            if (failures.Count == 1)
            {
                return [$"{errorMessage}: {failures[0].Message}"];
            }

            var lines = new List<string> { $"{errorMessage}, {failures.Count} chunks failed:" };
            lines.AddRange(failures.Take(MaxReportedBuildFailures).Select(failure => $"  {failure.Message}"));
            if (failures.Count > MaxReportedBuildFailures)
            {
                lines.Add($"  and {failures.Count - MaxReportedBuildFailures} more, all of them are in the session log");
            }

            return lines;
        }

        // What follows the manager starts on the project once its tree is built: TT Lab takes the pictures its prefabs lack
        private void TellReady()
        {
            if (OpenedProject is { } project)
            {
                ProjectReady?.Invoke(project);
                // Once what follows the project started on it, at a lower priority than the user's work: which assets link to which. The
                // project works without it
                try
                {
                    Links.LinkIndex.Start(this, project);
                }
                catch (Exception ex)
                {
                    Log.WriteLine($"The project's link index couldn't start: {ex.Message}", Log.LogType.Warning);
                }
            }
        }

        public void CloseProject()
        {
            // The log of a composed project's build (the ModManager's install) stays to be read, and a project's opened to be read (the converter's)
            var keepsLog = OpenedProject is { IsComposed: true } || _openedToRead;
            _openedToRead = false;
            ProjectClosing?.Invoke();
            StopTreeWatcher();
            AssetFileStamps.Clear();
            AssetData.Instance.Particle.ParticleSystemNames.Clear();
            _treeRoot = null;
            ProjectReadyAt = null;
            OpenedProject = null;
            WorkableProject = false;
            // Before the memory is collected, what follows the folders (TT Lab's tree) holds the project's assets
            ProjectFolders.TellCleared();
            if (!keepsLog)
            {
                Log.Clear();
            }
            MiscUtils.CollectReleasedMemory();
            StateChanged?.Invoke(nameof(WorkableProject));
            StateChanged?.Invoke(nameof(ProjectOpened));
        }

        // A project opened to be read has nothing to follow
        internal void BuildProjectTree(bool follows = true)
        {
            _mirroredChunks = null;
            var root = new Folder(OpenedProject!.Name)
            {
                Mark = FolderMark.Locked
            };
            
            var assetRoot = $"{OpenedProject!.ProjectPath}";
            var dirInfo = new DirectoryInfo(assetRoot);
            ExploreFolder(root, dirInfo, false, false);
            AddOutsidePackages(root);
            _treeRoot = root;
            ProjectFolders.TellBuilt(root);
            StopTreeWatcher();
            // What a composed project is put together of isn't its own to follow
            if (!follows || OpenedProject is Project { IsComposed: true })
            {
                return;
            }

            try
            {
                _treeWatcher = new ProjectTreeWatcher(assetRoot, SyncProjectTree, OnAssetFilesWritten, path => OpenedProject?.ChunkFiles.Knows(path) == true);
            }
            catch (Exception ex)
            {
                // Watching is a convenience, the tree and the editors stay as opened without it
                Log.WriteLine($"The project tree and the editors won't follow the file system: {ex.Message}", Log.LogType.Warning);
            }
        }

        // The packages the project reads from outside its assets folder go into its assets folder's folder all the same (their folders' URIs
        // are the ones a package's folder has, Package.GetFolderUri), each explored from its own directory and marked as not the project's
        // own: the mods' packages, a composed project's game packages and the package it has in memory alone, which has no folder
        private void AddOutsidePackages(Folder root)
        {
            var project = (Project)OpenedProject!;
            var outside = project.OutsidePackageFolders();
            if (outside.Count == 0 && !project.IsComposed)
            {
                return;
            }

            var assetManager = project.AssetManager;
            var assets = root.Children.Where(assetManager.DoesAssetExist).Select(assetManager.GetAsset).OfType<Folder>().FirstOrDefault(folder => folder.Alias == "assets");
            if (assets == null)
            {
                assets = new Folder("assets") { Parent = LabURI.Empty, Mark = FolderMark.Locked, Package = LabURI.Empty };
                assetManager.AddAsset(assets);
                root.AddChild(assets);
            }

            foreach (var folder in outside)
            {
                ExploreNewFolder(assets, new DirectoryInfo(folder), true, false, FolderMark.Mod);
            }

            if (project.IsComposed && project.BasePackage is { } install)
            {
                var folder = new Folder(install.Name)
                {
                    Parent = assets.URI, Mark = FolderMark.IsPackage | FolderMark.Locked | FolderMark.Mod, Package = install.URI
                };
                assetManager.AddAsset(folder);
                assets.AddChild(folder);
            }
        }

        // What another program wrote of the project's assets' files: the project's override files read again first (OverrideStore), the
        // game's data files it wrote told (outside legacy mode, they're read-only) or recorded (legacy mode writes them in place), then the
        // editors follow it all (AssetFilesChanged)
        internal void OnAssetFilesWritten(IReadOnlyCollection<string> paths)
        {
            if (OpenedProject is { } project)
            {
                project.Overrides.OnFilesChanged(paths);
                Assets.Chunks.EmbeddedAssets.FollowFiles(project, paths);
                var retail = paths.Where(path => File.Exists(path) && WriteGuard.RetailPackageOf(path, project) != null && !AssetFileStamps.IsAsRecorded(path)).ToList();
                if (retail.Count > 0 && project.LegacyMode)
                {
                    foreach (var path in retail)
                    {
                        LegacyWrites.RecordPath(project, path);
                    }
                }
                else if (retail.Count > 0)
                {
                    TellRetailFiles(retail);
                }
            }

            AssetFilesChanged?.Invoke(paths);
        }

        /// <summary>
        /// Tells of the game's files another program wrote while they're read-only, the host's notice by default, tests take it themselves
        /// </summary>
        internal Action<IReadOnlyCollection<string>>? TellRetailFilesChanged { get; set; }

        internal void TellRetailFiles(IReadOnlyCollection<string> paths) => (TellRetailFilesChanged ?? _host.TellRetailFilesChanged)(paths);

        /// <summary>
        /// Asks what switching legacy mode off makes of what the project wrote of the game's packages in place, the host's question by
        /// default, tests answer it themselves
        /// </summary>
        internal Func<int, Task<LegacySwitchOff>>? AskLegacySwitchOff { get; set; }

        internal Task<LegacySwitchOff> AskToSwitchLegacyModeOff(int written) => (AskLegacySwitchOff ?? _host.AskLegacySwitchOffAsync)(written);

        // Why something the project needed for a change of its own didn't happen, the host's message
        internal void Tell(string title, string message)
        {
            Log.WriteLine(message, Log.LogType.Warning);
            _host.ReportError(title, message);
        }

        /// <summary>
        /// Shows how a long operation goes, the host's progress (TT Lab's dialogue, the log's lines without it)
        /// </summary>
        public IProgressSession ShowProgress(string title) => _host.ShowProgress(title);

        /// <summary>
        /// Closes the open project, the editors asked about their unsaved changes first (which can cancel it: false then, nothing done), runs
        /// the work with the project's folder while it's closed and opens the project again, whatever the work did. The work's failure is
        /// thrown once the project is open again, its steps show in the host's progress
        /// </summary>
        public async Task<bool> CloseAndReopenAsync(string title, Func<string, IProgress<string>, CancellationToken, Task> whileClosed, CancellationToken cancel = default)
        {
            // Asked before the progress shows, which takes the window's input
            if (OpenedProject == null || !await CloseEditorsAsync())
            {
                return false;
            }

            using var progress = ShowProgress(title);
            return await CloseAndReopenAsync(progress, whileClosed, cancel);
        }

        // The same with progress shown already: what closes and opens a project more than once shows one
        internal async Task<bool> CloseAndReopenAsync(IProgressSession progress, Func<string, IProgress<string>, CancellationToken, Task> whileClosed, CancellationToken cancel)
        {
            if (OpenedProject is not { } project || !await CloseEditorsAsync())
            {
                return false;
            }

            var folder = project.ProjectPath;

            progress.Report("Closing the project");
            CloseProject();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, progress.CancellationToken);
            var steps = new Progress<string>(step => progress.Report(step));
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
            try
            {
                await Task.Run(() => whileClosed(folder, steps, linked.Token), CancellationToken.None);
            }
            catch (Exception exception)
            {
                failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
            }

            progress.Report("Opening the project again");
            await OpenProjectAsync(folder);
            failure?.Throw();
            return true;
        }

        // The open editors closed, asked about their unsaved changes first: false when that was cancelled
        internal async Task<bool> CloseEditorsAsync()
        {
            return OpenedProject is not { } project || EditorHost.Current is not { } editors
                   || await editors.CloseEditorsReferencing(project.AssetManager.GetAssets().Select(asset => asset.URI).ToHashSet());
        }

        /// <summary>
        /// Opens a project put together of folders elsewhere to build it (the ModManager's install, <see cref="ProjectComposition"/>), the
        /// open one closed first: read at once on this thread, without what a project of a folder of its own gets (no migration, no check of
        /// the game's packages, no watcher, link index or prefab pictures: <see cref="ProjectReady"/> isn't raised). Nothing of it is written
        /// </summary>
        public IProject OpenComposed(ProjectComposition composition)
        {
            if (OpenedProject != null)
            {
                CloseProject();
            }

            IsOpeningProject = true;
            try
            {
                var project = Project.Compose(composition, this);
                BuildProjectTree();
                ProjectReadyAt = DateTime.UtcNow;
                WorkableProject = true;
                StateChanged?.Invoke(nameof(ProjectOpened));
                return project;
            }
            catch
            {
                if (OpenedProject != null)
                {
                    CloseProject();
                }

                throw;
            }
            finally
            {
                IsOpeningProject = false;
            }
        }

        /// <summary>
        /// Opens the project of the folder to read it (the converter's): at once on this thread, the open one closed first, and nothing of it is
        /// written. What opening a project normally does to it stays undone, so a project needing it doesn't open: a
        /// <see cref="ProjectException"/> says why (another project version, the mods it depends on or the game's packages not there, plugins this
        /// program hasn't loaded). No watcher or link index follows it and <see cref="ProjectReady"/> isn't raised
        /// </summary>
        internal IProject OpenToRead(string folder)
        {
            if (OpenedProject != null)
            {
                CloseProject();
            }

            var projectFiles = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.tson") : [];
            if (projectFiles.Length == 0)
            {
                throw new ProjectException($"There's no TT Lab project in {folder}");
            }

            IsOpeningProject = true;
            try
            {
                CheckOpensUnchanged(projectFiles[0]);
                _openedToRead = true;
                Project.Deserialize(projectFiles[0], this);
                BuildProjectTree(follows: false);
                ProjectReadyAt = DateTime.UtcNow;
                WorkableProject = true;
                StateChanged?.Invoke(nameof(ProjectOpened));
                return OpenedProject!;
            }
            catch
            {
                if (OpenedProject != null)
                {
                    CloseProject();
                }

                throw;
            }
            finally
            {
                IsOpeningProject = false;
            }
        }

        // What keeps a project from opening without anything written into it. Another project version is left to its reading, which says why
        private void CheckOpensUnchanged(string projectFile)
        {
            var stored = Project.ReadProjectFile(projectFile);
            if (stored.Version != Project.CURRENT_VERSION)
            {
                return;
            }

            var missing = stored.Mods.Where(mod => !ProjectModFolders.Has(stored.ProjectPath, mod.Id)).Select(mod => $"{mod.Id} {mod.Version}").ToList();
            if (missing.Count > 0)
            {
                throw new ProjectException($"{stored.Name} needs its mods in its mods folder, it doesn't have {string.Join(", ", missing)}: open it in TT Lab first");
            }

            if (ProjectPlugins.WhyNotOpenable(stored, Catalog) is { } why)
            {
                throw new ProjectException(why);
            }

            var check = RetailAssets.Of(projectFile, stored.Name, stored.Releases, stored.Mods);
            if (check.Problem != null)
            {
                throw new ProjectException(check.Problem);
            }

            if (check.IsMissingAny)
            {
                throw new ProjectException($"{stored.Name} doesn't have the game's packages: open it in TT Lab first, which unpacks them");
            }
        }

        // Opens the project of the folder like OpenProject and waits for it: whether it opened
        internal async Task<bool> OpenProjectAsync(string folder)
        {
            var projectFiles = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.tson") : [];
            if (projectFiles.Length == 0)
            {
                Log.WriteLine($"Can't open the project, there's no TT Lab project in {folder}", Log.LogType.Warning);
                return false;
            }

            IsOpeningProject = true;
            await Task.Run(() => OpenProjectFileAsync(projectFiles[0]));
            return OpenedProject != null;
        }

        /// <summary>
        /// What's told of the game's files another program changed while they're read-only
        /// </summary>
        public static string RetailFilesChangedNotice(IReadOnlyCollection<string> paths)
        {
            const int shown = 5;
            var named = string.Join(", ", paths.Take(shown).Select(Path.GetFileName));
            var more = paths.Count > shown ? $" and {paths.Count - shown} more" : string.Empty;
            return $"Another program changed files of the game's packages, which TT Lab keeps as the game has them: {named}{more}. What the project shows of " +
                   "those assets is no longer the game's, and a mod can't be exported until they're unpacked again. Make the change in TT Lab, which keeps it in " +
                   "the project's overrides, or switch legacy mode on to change the game's packages in place";
        }

        internal void StopTreeWatcher()
        {
            _treeWatcher?.Dispose();
            _treeWatcher = null;
        }

        /// <summary>
        /// Puts what the file system has now into the tree: assets and folders made outside TT Lab show up, deleted ones go away
        /// </summary>
        public void SyncProjectTree()
        {
            if (OpenedProject == null || _treeRoot == null)
            {
                return;
            }

            _mirroredChunks = null;
            var changed = false;
            foreach (var folderUri in _treeRoot.Children.ToList())
            {
                var folder = OpenedProject.AssetManager.GetAsset<Folder>(folderUri);
                var directory = new DirectoryInfo(Path.Combine(OpenedProject.ProjectPath, folder.Alias));
                if (!directory.Exists)
                {
                    RemoveFolderTree(folder);
                    _treeRoot.Children.Remove(folderUri);
                    ProjectFolders.TellRemoved(_treeRoot, folder);
                    changed = true;
                    continue;
                }

                changed |= SyncFolder(folder, directory);
            }

            foreach (var directory in new DirectoryInfo(OpenedProject.ProjectPath).GetDirectories().OrderBy(child => child.Name, TreeOrder))
            {
                if (!ShownRootDirectories.Contains(directory.Name, TreeOrder) || _treeRoot.Children.Any(uri => OpenedProject.AssetManager.GetAsset(uri).Alias == directory.Name))
                {
                    continue;
                }

                var folder = ExploreNewFolder(_treeRoot, directory, false, true);
                ProjectFolders.TellAdded(_treeRoot, folder);
                changed = true;
            }

            // The assets the sync read in and took out are indexed right away
            Links.LinkIndex.Synced();
            if (!changed)
            {
                return;
            }

            ProjectFolders.TellSynced();
        }

        // Whether anything under the folder changed
        private bool SyncFolder(Folder folder, DirectoryInfo directory)
        {
            var assetManager = OpenedProject!.AssetManager;
            var changed = false;
            var files = new Dictionary<LabURI, (Type Type, FileInfo File)>();
            foreach (var fileInfo in directory.GetFiles("*.json"))
            {
                if (ReadAssetHeader(fileInfo) is { } header && header.Type != typeof(Package))
                {
                    files[header.Uri] = (header.Type, fileInfo);
                }
            }

            var discFiles = folder.Mark.HasFlag(FolderMark.Disc)
                ? DiscFile.ListIn(OpenedProject.ProjectPath, directory).ToDictionary(file => file.URI)
                : new Dictionary<LabURI, DiscFile>();
            var isChunk = folder.Mark.HasFlag(FolderMark.IsChunk);
            foreach (var childUri in folder.Children.ToList())
            {
                var child = assetManager.GetAsset(childUri);
                if (child is DiscFile)
                {
                    if (discFiles.ContainsKey(childUri))
                    {
                        continue;
                    }

                    folder.Children.Remove(childUri);
                    ProjectFolders.TellRemoved(folder, child);
                    assetManager.RemoveAsset(child);
                    changed = true;
                    continue;
                }

                // A mod's folders are explored from its folder, which the project's own aren't synced with
                if (child is Folder { Mark: var mark } && mark.HasFlag(FolderMark.Mod))
                {
                    continue;
                }

                if (child is Folder childFolder)
                {
                    var childDirectory = new DirectoryInfo(Path.Combine(directory.FullName, childFolder.Alias));
                    if (childDirectory.Exists)
                    {
                        changed |= SyncFolder(childFolder, childDirectory);
                        continue;
                    }

                    if (HoldsUnsaved(childFolder))
                    {
                        continue;
                    }

                    RemoveFolderTree(childFolder);
                    folder.Children.Remove(childUri);
                    ProjectFolders.TellRemoved(folder, childFolder);
                    changed = true;
                    continue;
                }

                // Assets made in TT Lab have no file until what they were made for is saved
                if (files.ContainsKey(childUri) || child is SerializableAsset { IsUnsaved: true })
                {
                    continue;
                }

                folder.Children.Remove(childUri);
                ProjectFolders.TellRemoved(folder, child);
                // An asset whose file is in another directory only leaves this folder, the one its file is in lists it
                if (!HasFile(child))
                {
                    RemoveWithWhatsInItsFile(child);
                }

                changed = true;
            }

            foreach (var (uri, (type, fileInfo)) in files.OrderBy(file => file.Value.File.Name, TreeOrder))
            {
                if (folder.Children.Contains(uri))
                {
                    continue;
                }

                var asset = LoadAssetFile(type, fileInfo, uri);
                if (asset == null)
                {
                    continue;
                }

                if (type == typeof(LevelChunk))
                {
                    folder.Mark |= FolderMark.IsChunk;
                    isChunk = true;
                }

                folder.AddChild(uri);
                ProjectFolders.TellAdded(folder, asset);
                changed = true;
            }

            foreach (var discFile in discFiles.Values.OrderBy(file => file.Alias, TreeOrder))
            {
                if (folder.Children.Contains(discFile.URI))
                {
                    continue;
                }

                AddDiscFile(folder, discFile);
                ProjectFolders.TellAdded(folder, assetManager.GetAsset(discFile.URI));
                changed = true;
            }

            if (isChunk)
            {
                return changed;
            }

            foreach (var childDirectory in directory.GetDirectories().OrderBy(child => child.Name, TreeOrder))
            {
                if (folder.Children.Any(uri => assetManager.GetAsset(uri) is Folder existing && existing.Alias == childDirectory.Name) || IsLeftOut(folder, childDirectory))
                {
                    continue;
                }

                var newFolder = ExploreNewFolder(folder, childDirectory, true, true);
                ProjectFolders.TellAdded(folder, newFolder);
                changed = true;
            }

            return changed;
        }

        /// <summary>
        /// Reads a directory TT Lab made into the folders under the folder the way opening the project does, its folders with their marks
        /// (the copies of a folder, chunk or package)
        /// </summary>
        internal Folder AddDirectory(Folder parent, string directory)
        {
            var folder = ExploreNewFolder(parent, new DirectoryInfo(directory), true, true);
            ProjectFolders.TellAdded(parent, folder);
            ProjectFolders.TellChanged();
            return folder;
        }

        private static bool HasFile(IAsset asset)
        {
            return asset is SerializableAsset && AssetFiles.HasMetadata(asset);
        }

        private bool HoldsUnsaved(Folder folder)
        {
            var assetManager = OpenedProject!.AssetManager;
            return folder.Children.Where(assetManager.DoesAssetExist).Select(assetManager.GetAsset)
                .Any(child => child is SerializableAsset { IsUnsaved: true } || child is Folder childFolder && HoldsUnsaved(childFolder));
        }

        private void AddDiscFile(Folder folder, DiscFile discFile)
        {
            var assetManager = OpenedProject!.AssetManager;
            if (!assetManager.DoesAssetExist(discFile.URI))
            {
                assetManager.AddAsset(discFile);
            }

            folder.AddChild(discFile.URI);
        }

        // An asset file made outside TT Lab, or one it already has (its own saves raise the same events). Read like opening the project reads
        // it, with the values of its overrides when it's one of the game's assets
        private IAsset? LoadAssetFile(Type type, FileInfo fileInfo, LabURI uri)
        {
            var assetManager = OpenedProject!.AssetManager;
            if (assetManager.DoesAssetExist(uri))
            {
                return assetManager.GetAsset(uri);
            }

            try
            {
                // A chunk's file brings the assets it keeps
                var assets = AssetFiles.ReadFile(fileInfo.FullName, OpenedProject.Overrides);
                foreach (var read in assets)
                {
                    assetManager.AddAsset(read);
                    read.PostDeserialize();
                }

                return assets[0];
            }
            catch (Exception ex)
            {
                Log.WriteLine($"Couldn't load {fileInfo.FullName} into the project tree: {ex.Message}", Log.LogType.Warning);
                return null;
            }
        }

        // A chunk's file keeps assets no folder lists
        private void RemoveWithWhatsInItsFile(IAsset asset)
        {
            var assetManager = OpenedProject!.AssetManager;
            if (asset is LevelChunk chunk)
            {
                foreach (var kept in assetManager.GetAssets().Where(other => other is SerializableAsset { IsEmbedded: true } && chunk.Owns(other)).ToList())
                {
                    assetManager.RemoveAsset(kept);
                }
            }

            assetManager.RemoveAsset(asset);
        }

        private void RemoveFolderTree(Folder folder)
        {
            var assetManager = OpenedProject!.AssetManager;
            foreach (var childUri in folder.Children)
            {
                if (!assetManager.DoesAssetExist(childUri))
                {
                    continue;
                }

                var child = assetManager.GetAsset(childUri);
                if (child is Folder childFolder)
                {
                    RemoveFolderTree(childFolder);
                }

                RemoveWithWhatsInItsFile(child);
            }

            folder.Children.Clear();
            assetManager.RemoveAsset(folder);
        }

        // The paths of the game's chunks under the game's packages' names, worked out once per build or sync of the tree
        private HashSet<string>? _mirroredChunks;

        // The project's package keeps its overrides of the game's assets and what it adds to the game's chunks under the game's packages'
        // names: a game's chunk's folder there is no folder of the tree (the chunk's row shows what it has, its taken out instances), nor
        // one holding nothing but overrides and chunks' folders. What the project made there for the game's assets (Blender's materials,
        // placeholders) shows
        private bool IsLeftOut(Folder parent, DirectoryInfo directory)
        {
            if (OpenedProject?.BasePackage is not { } own || parent.Package != own.URI || AssetRelocation.PathInPackage(parent) is not { } path)
            {
                return false;
            }

            var relative = path.Length == 0 ? directory.Name : $"{path}/{directory.Name}";
            var top = relative.Split('/')[0];
            if (!RetailPackages.Names.Any(name => name.Equals(top, StringComparison.OrdinalIgnoreCase)) && !IsModPackageName(top))
            {
                return false;
            }

            return MirroredChunks().Contains(relative) || !HoldsAssets(directory, relative);
        }

        private bool HoldsAssets(DirectoryInfo directory, string relative)
        {
            return directory.EnumerateFiles("*.json").Any() || directory.EnumerateDirectories()
                .Any(child => !MirroredChunks().Contains($"{relative}/{child.Name}") && HoldsAssets(child, $"{relative}/{child.Name}"));
        }

        // The project's package keeps its overrides of a mod's assets under the mod's package's name too
        private bool IsModPackageName(string name)
        {
            return OpenedProject is Project project && project.LoadedMods.Any(mod => mod.Manifest.Packages.Any(package => package.Equals(name, StringComparison.OrdinalIgnoreCase)));
        }

        private HashSet<string> MirroredChunks()
        {
            return _mirroredChunks ??= OpenedProject!.AssetManager.GetAllAssetsOf<LevelChunk>()
                .Where(chunk => (RetailPackages.IsRetail(chunk.Package) || PackageAccess.IsMod(chunk.Package, OpenedProject)) && !string.IsNullOrEmpty(chunk.AdditionalPath))
                .Select(chunk => $"{chunk.Package.GetPackageName()}/{chunk.AdditionalPath!.Replace('\\', '/')}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private static readonly string[] _reservedLockedDirectories = ["assets", "disc", "build"];
        private const string DiscDirectory = "disc";
        // The tree shows the project's assets and the disc's files. The rest of the project's folder isn't the tree's: what builds write, the
        // prefabs (the Prefabs panel's), the build profiles and whatever a repository keeps next to them (.git, sources)
        internal static readonly string[] ShownRootDirectories = ["assets", DiscDirectory];

        // Folders and assets in the order of their names, the file system's order looked random
        internal static readonly StringComparer TreeOrder = StringComparer.OrdinalIgnoreCase;

        // Only asset files matter (a URI and the key of a type TT Lab makes assets of), anything else like build outputs can live in the
        // project's folders too
        private static (Type Type, LabURI Uri)? ReadAssetHeader(FileInfo fileInfo)
        {
            try
            {
                if (ReadAssetKey(fileInfo) is not var (typeKey, assetUri))
                {
                    return null;
                }

                if (TypeKeys.ResolveAsset(typeKey) is { } assetType)
                {
                    return (assetType, assetUri);
                }

                // The file of a type TT Lab knows but makes no assets of (an abstract one, a helper) is a broken asset file
                if (TypeKeys.Resolve(typeKey) != null)
                {
                    Log.WriteLine($"Couldn't load {fileInfo.FullName} into the project tree: {typeKey} is no type TT Lab makes assets of", Log.LogType.Warning);
                }

                return null;
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                return null;
            }
        }

        // What an asset's file says it is, read up to there: a chunk's file has the assets it keeps after its own metadata
        private static (string Type, LabURI Uri)? ReadAssetKey(FileInfo fileInfo)
        {
            using var reader = new JsonTextReader(new StreamReader(fileInfo.FullName)) { DateParseHandling = DateParseHandling.None };
            if (!reader.Read() || reader.TokenType != JsonToken.StartObject)
            {
                return null;
            }

            string? type = null;
            LabURI? uri = null;
            while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
            {
                var name = (string)reader.Value!;
                reader.Read();
                if (name == "Type" && reader.TokenType == JsonToken.String)
                {
                    type = (string)reader.Value!;
                }
                else if (name == "URI" && reader.TokenType == JsonToken.StartObject)
                {
                    uri = JToken.ReadFrom(reader).ToObject<LabURI>();
                }
                else
                {
                    reader.Skip();
                }

                if (type != null && uri != null)
                {
                    return (type, uri);
                }
            }

            return null;
        }

        private Folder ExploreNewFolder(Folder folder, DirectoryInfo directory, bool setFolderAsParent, bool loadAssets, FolderMark outside = 0)
        {
            var mark = _reservedLockedDirectories.Contains(directory.Name) ? FolderMark.Locked : FolderMark.Normal;
            if (setFolderAsParent ? folder.Mark.HasFlag(FolderMark.Disc) : directory.Name == DiscDirectory)
            {
                mark |= FolderMark.Disc;
            }

            // A mod's folders are its own all the way down
            mark |= outside | (setFolderAsParent ? folder.Mark & FolderMark.Mod : 0);

            var newFolder = new Folder(directory.Name)
            {
                Parent = setFolderAsParent ? folder.URI : LabURI.Empty,
                Mark = mark,
                Package = setFolderAsParent ? folder.Package : LabURI.Empty,
            };
            OpenedProject!.AssetManager.AddAsset(newFolder);
            folder.AddChild(newFolder);
            ExploreFolder(newFolder, directory, true, loadAssets);
            return newFolder;
        }

        // Opening a project has every asset loaded before the tree gets built, folders that turn up later load theirs
        private void ExploreFolder(Folder folder, DirectoryInfo directory, bool setFolderAsParent, bool loadAssets)
        {
            var hasChunk = false;
            // The project's own folder only has the folders the tree shows
            var files = setFolderAsParent ? directory.GetFiles("*.json") : [];
            foreach (var fileInfo in files.OrderBy(file => file.Name, TreeOrder))
            {
                if (ReadAssetHeader(fileInfo) is not var (assetType, assetUri))
                {
                    continue;
                }
                if (assetType == typeof(Package))
                {
                    folder.Mark |= FolderMark.IsPackage;
                    folder.Mark |= FolderMark.Locked;
                    folder.Mark &= ~FolderMark.Normal;
                    folder.Package = assetUri;
                    continue;
                }

                if (loadAssets && LoadAssetFile(assetType, fileInfo, assetUri) == null)
                {
                    continue;
                }


                if (assetType == typeof(LevelChunk))
                {
                    hasChunk = true;
                    folder.Mark |= FolderMark.IsChunk;
                }
                folder.AddChild(assetUri);
            }

            if (folder.Mark.HasFlag(FolderMark.Disc))
            {
                foreach (var discFile in DiscFile.ListIn(OpenedProject!.ProjectPath, directory).OrderBy(file => file.Alias, TreeOrder))
                {
                    AddDiscFile(folder, discFile);
                }
            }

            if (hasChunk)
            {
                return;
            }
            
            foreach (var assetDirectory in directory.GetDirectories().OrderBy(child => child.Name, TreeOrder))
            {
                var directoryName = assetDirectory.Name;
                if (!setFolderAsParent && !ShownRootDirectories.Contains(directoryName, TreeOrder) || IsLeftOut(folder, assetDirectory))
                {
                    continue;
                }

                ExploreNewFolder(folder, assetDirectory, setFolderAsParent, loadAssets);
            }
        }
    }
}
