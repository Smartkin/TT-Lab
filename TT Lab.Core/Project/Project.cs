using Newtonsoft.Json;
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetResolvers;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project.Build;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Discs;
using TT_Lab.Extensions;
using TT_Lab.Libraries;
using TT_Lab.Mods;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox;
using Twinsanity.TwinsanityInterchange.Interfaces;
using DiscPath = TT_Lab.Tools.Pcsx2.DiscPath;

namespace TT_Lab.Project;

/// <summary>
/// TT Lab's project (<see cref="IProject"/>): public for its <see cref="GamePlatform"/>, everything else of it is TT Lab's. Plugins work with
/// <see cref="IProject"/>
/// </summary>
public partial class Project : IProject
{
    // 2.0.0 broke with 1.x without a migration: its projects are created again
    internal const string CURRENT_VERSION = "2.0.0";

    internal AssetManager AssetManager { get; private set; }

    internal Package BasePackage { get; private set; }

    internal Package GlobalPackagePS2 { get; private set; }

    internal Package GlobalPackageXbox { get; private set; }

    internal Package Ps2Package { get; private set; }

    internal Package XboxPackage { get; private set; }

    // Made once, with the project: without a setter it was never read back, every write of the project file got a new one
    [JsonProperty]
    internal Guid UUID { get; private set; }

    internal string Name { get; set; }

    internal string Path { get; set; }

    internal string? DiscContentPathPS2 { get; set; }

    internal string? DiscContentPathXbox { get; set; }

    internal DateTime LastModified { get; set; }

    internal string Version { get; private set; } = CURRENT_VERSION;

    // A project's file without it was written before the game's packages were read-only, when TT Lab wrote them in place
    internal bool LegacyMode { get; set; } = true;

    // The release of the game each version's packages were unpacked from (RetailReleases.Read of its game files, the PS2 version's first),
    // what the project's mods install on: recorded when the project is made from the game's files and when a version is unpacked again, and
    // from the game's files the project has when it was made before they were recorded. A version made of files of no release TT Lab knows
    // has none, and neither has one made without its disc
    [JsonProperty]
    internal IReadOnlyList<ReleaseRecord> Releases { get; private set; } = [];

    internal ReleaseRecord? ReleaseOf(GamePlatform platform) => Releases.FirstOrDefault(release => release.Platform == platform.ToString());

    // The version's release in place of the one it had
    internal void RecordRelease(ReleaseRecord release)
    {
        Releases = Releases.Where(recorded => recorded.Platform != release.Platform).Append(release)
            .OrderBy(recorded => recorded.Platform == GamePlatform.PS2.ToString() ? 0 : 1).ThenBy(recorded => recorded.Platform, StringComparer.Ordinal).ToList();
    }

    // The mods the project depends on as its file lists them, in the order their layers apply in (what each depends on before it), each
    // extracted read-only into mods/<id> (LoadedMods once the project is read)
    [JsonProperty]
    internal IReadOnlyList<ProjectMod> Mods { get; set; } = [];

    internal const string ModsFolder = "mods";

    // The plugins the project needs as its file records them (ProjectPlugins): the plugins of its assets' types, the ones marked as needed,
    // each at the newest version it was written with. Worked out again of the open project's assets whenever its file is written
    [JsonProperty]
    internal IReadOnlyList<ProjectPlugin> Plugins { get; set; } = [];

    // Assets are saved in parallel, the first of a plugin's type writes the project's file; marking a plugin changes what it records under it
    internal object ProjectFileLock { get; } = new();

    // What the project is put together of when it has no folder of its own (ProjectManager.OpenComposed), none for a project's
    [JsonIgnore]
    internal ProjectComposition? Composition { get; private set; }

    [JsonIgnore]
    internal bool IsComposed => Composition != null;

    // The mods' manifests and folders, read with the project. Replaced whole, assets read their paths in parallel
    [JsonIgnore]
    internal IReadOnlyList<LoadedMod> LoadedMods => _loadedMods;

    private volatile IReadOnlyList<LoadedMod> _loadedMods = [];

    // IProject is the project's plugin API (ProjectContext.Current), Project's own members are internal: an internal member doesn't implement an
    // interface's, an explicit implementation hands each through
    AssetManager IProject.AssetManager => AssetManager;
    Package IProject.BasePackage => BasePackage;
    Package IProject.GlobalPackagePS2 => GlobalPackagePS2;
    Package IProject.GlobalPackageXbox => GlobalPackageXbox;
    Package IProject.Ps2Package => Ps2Package;
    Package IProject.XboxPackage => XboxPackage;
    Guid IProject.UUID => UUID;
    string IProject.Name { get => Name; set => Name = value; }
    string IProject.Path { get => Path; set => Path = value; }
    string? IProject.DiscContentPathPS2 { get => DiscContentPathPS2; set => DiscContentPathPS2 = value; }
    string? IProject.DiscContentPathXbox { get => DiscContentPathXbox; set => DiscContentPathXbox = value; }
    DateTime IProject.LastModified { get => LastModified; set => LastModified = value; }
    string IProject.Version => Version;
    bool IProject.LegacyMode { get => LegacyMode; set => LegacyMode = value; }
    string IProject.ProjectPath => ProjectPath;
    OverrideStore IProject.Overrides => Overrides;
    TT_Lab.Assets.Chunks.ChunkFiles IProject.ChunkFiles => ChunkFiles;
    IReadOnlyList<ProjectMod> IProject.Mods => Mods;
    IReadOnlyList<LoadedMod> IProject.LoadedMods => LoadedMods;
    bool IProject.IsComposed => IsComposed;
    string IProject.PackageRoot(LabURI package) => PackageRoot(package);
    LoadedMod? IProject.ModOf(LabURI? package) => ModOf(package);
    GamePlatform IProject.VersionOf(IAsset asset) => VersionOf(asset);
    void IProject.CreateBasePackages() => CreateBasePackages();
    void IProject.CopyDiscContents() => CopyDiscContents();
    void IProject.UnpackAssetsPS2(MemoryGate gate) => UnpackAssetsPS2(gate);
    void IProject.UnpackAssetsXbox(MemoryGate gate) => UnpackAssetsXbox(gate);
    void IProject.PackChunk(LabURI chunkUri, ITwinItemFactory? itemFactory) => PackChunk(chunkUri, itemFactory);
    void IProject.PackAssetsPS2(BuildProfile? profile) => PackAssetsPS2(profile);
    void IProject.PackAssetsXbox(BuildProfile? profile) => PackAssetsXbox(profile);
    void IProject.Build(BuildProfile profile) => Build(profile);
    void IProject.CreatePs2ArchivesAndIso() => CreatePs2ArchivesAndIso();
    void IProject.CreateXboxGame() => CreateXboxGame();
    void IProject.Serialize(Func<IAsset, bool>? isWritten) => Serialize(isWritten);
    void IProject.CreateProjectStructure() => CreateProjectStructure();
    private volatile Dictionary<string, LoadedMod> _modPackages = new(StringComparer.Ordinal);

    internal LoadedMod? ModOf(LabURI? package) => package == null ? null : _modPackages.GetValueOrDefault(package.GetPackageName());

    // A package's folder: the project's own packages' in its assets folder, a mod's in its folder, a composed project's game packages in the
    // unpack it's made of. The first two are relative to the project's folder, like the paths assets keep
    internal string PackageRoot(LabURI package)
    {
        var name = package.GetPackageName();
        if (_modPackages.TryGetValue(name, out var mod))
        {
            return mod.PackageFolder(name);
        }

        return Composition is { } composition && RetailPackages.IsRetail(package)
            ? System.IO.Path.Combine(composition.RetailRoot, "assets", name)
            : System.IO.Path.Combine("assets", name);
    }

    // The manifests of the mods the project's file lists, read from their folders, and the mods checked before anything of them is read: a
    // mod whose folder has no manifest, has another version than the file lists or files TT Lab doesn't read (ModFiles), and mods whose
    // layers can't apply in their order (ModLayers) fail the opening naming them
    internal void LoadMods()
    {
        var loaded = new List<LoadedMod>();
        foreach (var mod in Mods)
        {
            var root = System.IO.Path.Combine(ModsFolder, mod.Id);
            loaded.Add(new LoadedMod(ReadModManifest(System.IO.Path.Combine(ProjectPath, root), mod), root, mod.Sha256));
        }

        var manifests = loaded.Select(mod => mod.Manifest).ToList();
        var assets = System.IO.Path.Combine(ProjectPath, "assets");
        var own = System.IO.Directory.Exists(assets) ? System.IO.Directory.GetDirectories(assets).Select(System.IO.Path.GetFileName).OfType<string>().ToList() : [];
        var problems = ModLayers.Problems(manifests, own).ToList();
        foreach (var (mod, listed) in loaded.Zip(Mods))
        {
            if (mod.Manifest.Version != listed.Version)
            {
                problems.Add($"The project depends on {listed.Id} {listed.Version}, its mods folder has {mod.Manifest.Version}");
            }

            problems.AddRange(ModFiles.Validate(System.IO.Path.Combine(ProjectPath, mod.Root), mod.Manifest, ModLayers.DependencyPackages(mod.Manifest, manifests), listed.Id)
                .Select(problem => $"{mod.Manifest.Name}: {problem}"));
        }

        if (problems.Count > 0)
        {
            throw new ProjectException($"The project's mods can't be used: {string.Join("; ", problems)}");
        }

        UseMods(loaded);
    }

    /// <summary>
    /// The manifest of a mod's folder, a <see cref="ProjectException"/> naming the mod when it has none or one that doesn't read
    /// </summary>
    internal static ModManifest ReadModManifest(string folder, ProjectMod mod)
    {
        var file = System.IO.Path.Combine(folder, ModManifest.FileName);
        if (!System.IO.File.Exists(file))
        {
            throw new ProjectException($"The project depends on the mod {mod.Id} {mod.Version}, whose files aren't in its mods folder ({folder})");
        }

        try
        {
            using var stream = System.IO.File.OpenRead(file);
            return ModManifest.Read(stream);
        }
        catch (Exception exception) when (exception is System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException)
        {
            throw new ProjectException($"The mod {mod.Id}'s {ModManifest.FileName} ({file}) can't be read: {exception.Message}", exception);
        }
    }

    private void UseMods(IReadOnlyList<LoadedMod> mods)
    {
        var packages = new Dictionary<string, LoadedMod>(StringComparer.Ordinal);
        foreach (var mod in mods)
        {
            foreach (var package in mod.Manifest.Packages)
            {
                packages.TryAdd(package, mod);
            }
        }

        _modPackages = packages;
        _loadedMods = mods;
    }

    /// <summary>
    /// The folders of the packages the project reads: its assets folder's (a composed project's game packages of its unpack) and its mods'
    /// </summary>
    internal IReadOnlyList<string> PackageFolders()
    {
        var own = Composition == null && System.IO.Directory.Exists(System.IO.Path.Combine(ProjectPath, "assets"))
            ? System.IO.Directory.GetDirectories(System.IO.Path.Combine(ProjectPath, "assets"))
            : [];
        return own.Concat(OutsidePackageFolders()).ToList();
    }

    /// <summary>
    /// The folders of the packages the project reads from outside its assets folder, which its tree shows in it all the same: its mods'
    /// packages, and a composed project's game packages before them
    /// </summary>
    internal IReadOnlyList<string> OutsidePackageFolders()
    {
        var folders = new List<string>();
        if (Composition is { } composition)
        {
            folders.AddRange(RetailPackages.Names.Select(name => System.IO.Path.Combine(composition.RetailRoot, "assets", name)).Where(System.IO.Directory.Exists));
        }

        foreach (var mod in LoadedMods)
        {
            folders.AddRange(mod.Manifest.Packages.Select(package => System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectPath, mod.PackageFolder(package))))
                .Where(System.IO.Directory.Exists));
        }

        return folders;
    }

    // New projects keep what they change of the game's assets in their overrides, the game's packages read-only
    internal const bool NewProjectsAreLegacy = false;

    // Where the project is when that isn't where it was made (copied, moved, cloned under another name): its file only says where it was made
    [JsonIgnore]
    internal string? Location { get; set; }

    internal string ProjectPath => Location ?? System.IO.Path.Combine(Path, Name);

    internal OverrideStore Overrides { get; }

    internal TT_Lab.Assets.Chunks.ChunkFiles ChunkFiles { get; } = new();

    private ProjectAgentLab? _agentLab;

    // The AgentLab definitions of the project's scripts, the PS2 version's with what its engine sources add
    internal ProjectAgentLab AgentLab => LazyInitializer.EnsureInitialized(ref _agentLab, () => new ProjectAgentLab(this));

    internal Project()
    {
        LastModified = DateTime.Now;
        UUID = Guid.NewGuid();
        AssetManager = MakeAssetManager();
        Overrides = new OverrideStore(this);
    }

    internal Project(string name, string path, string? discContentPathPS2, string? discContentPathXbox) : this()
    {
        Name = name;
        Path = path;
        DiscContentPathPS2 = discContentPathPS2;
        DiscContentPathXbox = discContentPathXbox;
        LegacyMode = NewProjectsAreLegacy;
    }

    internal void CreateProjectStructure()
    {
        System.IO.Directory.CreateDirectory(ProjectPath);
        System.IO.Directory.SetCurrentDirectory(ProjectPath);
        System.IO.Directory.CreateDirectory("assets");
        System.IO.Directory.CreateDirectory("disc");
    }

    /// <summary>
    /// Writes the project's file, not its assets. The open project's records the plugins of its assets and the asset written (which a new
    /// asset is before it's the project's) and its marked ones (ProjectPlugins); a project's file read alone keeps what it has
    /// </summary>
    internal void WriteProjectFile(IAsset? written = null)
    {
        if (IsComposed)
        {
            throw new InvalidOperationException("A project put together of other folders has no file of its own");
        }

        lock (ProjectFileLock)
        {
            if (ReferenceEquals(ProjectContext.Current, this))
            {
                Plugins = ProjectPlugins.Recompute(this, written);
            }

            LastModified = DateTime.Now;
            var json = JsonConvert.SerializeObject(this, Formatting.Indented);
            using System.IO.FileStream fs = new(System.IO.Path.Combine(ProjectPath, Name + ".tson"), System.IO.FileMode.Create, System.IO.FileAccess.Write);
            using System.IO.BinaryWriter writer = new(fs);
            writer.Write(json.ToCharArray());
        }
    }

    internal void Serialize(Func<IAsset, bool>? isWritten = null) => Serialize(isWritten, true, null);

    /// <param name="isWritten">Assets written already, which are left as they are</param>
    /// <param name="writeProjectFile">Whether the project's file is written too</param>
    /// <param name="tidiedPackages">The packages whose empty folders go, every package's when none are given</param>
    internal void Serialize(Func<IAsset, bool>? isWritten, bool writeProjectFile, IReadOnlySet<string>? tidiedPackages)
    {
        if (IsComposed)
        {
            throw new InvalidOperationException("A project put together of other folders is never written");
        }

        var path = ProjectPath;

        System.IO.Directory.SetCurrentDirectory(path);
        if (writeProjectFile)
        {
            WriteProjectFile();
        }

        // Serialize all the assets, every asset writes to its own absolute path so they can all be written in parallel. The mods' are their
        // files, what the project changes of them its documents save into its overrides
        System.IO.Directory.SetCurrentDirectory("assets");
        var assetsToSerialize = AssetManager.GetAssets().Where(asset => !asset.IsInternal && isWritten?.Invoke(asset) != true && ModOf(asset.Package) == null).ToList();
        var startAsset = DateTime.Now;
        // A chunk's assets go into its file together
        using (TT_Lab.Assets.Chunks.ChunkWriteBatch.Begin())
        {
            Parallel.ForEach(assetsToSerialize, asset =>
            {
#if !DEBUG
                try
                {
#endif
                asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
#if !DEBUG
                }
                catch (Exception ex)
                {
                    Log.WriteLine($"Error serializing {asset.Name}: {ex.Message}");
                }
#endif
            });
        }

        Log.WriteLine($"Serialized assets in {(DateTime.Now - startAsset)}");
        
        // Data is kept until everything is written since exporting an asset can read the data of the ones it references
        var startUnload = DateTime.Now;
        Log.WriteLine($"Unloading all the loaded data...");
        // References are worked out of the data, read again where it isn't loaded, which can read the data of what it's made of (an OGI's of the
        // materials it's drawn with): none is let go of while another can be reading it
        Parallel.ForEach(assetsToSerialize, asset => asset.Serialize(SerializationFlags.FixReferences | SerializationFlags.PreserveData));
        Parallel.ForEach(assetsToSerialize.OfType<SerializableAsset>(), asset => asset.LetGoOfData());

        // Internal assets were either temporary import assets that are merged into their owners by now or were recreated by loading
        // their owners above. They're never serialized so a reopened project doesn't have them either
        var internalAssets = AssetManager.GetAssets().Where(asset => asset.IsInternal).ToList();
        foreach (var internalAsset in internalAssets)
        {
            AssetManager.RemoveAsset(internalAsset);
        }
        Log.WriteLine($"Finished unloading the data in {(DateTime.Now - startUnload)}, removed {internalAssets.Count} internal assets");
        
        Log.WriteLine("Deleting empty folders...");
        System.IO.Directory.SetCurrentDirectory(path);
        System.IO.Directory.SetCurrentDirectory("assets");
        var dirInfo = new System.IO.DirectoryInfo($"{path}/assets");
        // A read-only package's folders stay as they are
        foreach (var packageDirectory in dirInfo.GetDirectories().Where(directory => (tidiedPackages?.Contains(directory.Name) ?? true) && WriteGuard.CanWrite(directory.FullName)))
        {
            DeleteEmptyFolders(packageDirectory);
        }

        Log.WriteLine("Finished deleting empty folders...");
        
        System.IO.Directory.SetCurrentDirectory(path);
    }

    // Folders of the kinds of assets that ended up internal (models, skins and meshes are kept in the files of what they're parts of) are
    // left empty. Their folders go first, a folder that only had empty folders is empty then too. Packages' folders have their package's file
    internal static void DeleteEmptyFolders(System.IO.DirectoryInfo directory)
    {
        foreach (var child in directory.GetDirectories())
        {
            DeleteEmptyFolders(child);
            if (!child.EnumerateFileSystemInfos().Any())
            {
                child.Delete();
            }
        }
    }

    /// <summary>
    /// The project's file, the project where the file is: a project copied or cloned somewhere else has the folder it was made in in its
    /// file, and the game's files copied into it are in its own disc folder wherever it is
    /// </summary>
    internal static Project ReadProjectFile(string projectPath)
    {
        Project? pr;
        using (System.IO.FileStream fs = new(projectPath, System.IO.FileMode.Open, System.IO.FileAccess.Read))
        using (System.IO.BinaryReader reader = new(fs))
        {
            var prText = new string(reader.ReadChars((Int32)fs.Length));
            try
            {
                pr = JsonConvert.DeserializeObject<Project>(prText);
            }
            catch (JsonException ex)
            {
                throw new ProjectException($"Failed to read the project file: {ex.Message}", ex);
            }
        }
        if (pr == null)
        {
            throw new ProjectException("Failed to deserialize the project!");
        }

        var location = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(projectPath))!;
        string[]? madeIn = string.IsNullOrEmpty(pr.Path) || string.IsNullOrEmpty(pr.Name) ? null : [..FoldersOf(pr.Path), pr.Name];
        pr.DiscContentPathPS2 = Rebased(pr.DiscContentPathPS2, madeIn, location);
        pr.DiscContentPathXbox = Rebased(pr.DiscContentPathXbox, madeIn, location);
        pr.Path = System.IO.Path.GetDirectoryName(location) ?? location;
        pr.Location = location;
        return pr;
    }

    // A folder that was in the project's folder where it was made is in it where it is now, whichever system made it: Linux took a
    // Windows path (a drive letter, backslashes) for the name of one file and kept it, and the disc folders of a project made there were lost
    private static string? Rebased(string? path, string[]? madeIn, string location)
    {
        if (string.IsNullOrEmpty(path) || madeIn == null)
        {
            return path;
        }

        // Windows doesn't tell names apart by case, the paths it wrote can differ in it
        var comparer = OperatingSystem.IsWindows() || IsWindowsPath(path) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var folders = FoldersOf(path);
        if (madeIn.SequenceEqual(FoldersOf(location), comparer) || folders.Length <= madeIn.Length || !madeIn.SequenceEqual(folders[..madeIn.Length], comparer))
        {
            return path;
        }

        return System.IO.Path.Combine([location, ..folders[madeIn.Length..]]);
    }

    // The folders of a path the project's file has, a path of this system or the other's
    private static string[] FoldersOf(string path)
    {
        var full = System.IO.Path.IsPathFullyQualified(path) ? System.IO.Path.GetFullPath(path) : path;
        return full.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool IsWindowsPath(string path) => path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' || path.StartsWith(@"\\");

    // The manager opening it, else the one that opened the last project; without either the project is only the context's
    internal static void Deserialize(string projectPath, ProjectManager? manager = null)
    {
        var pr = ReadProjectFile(projectPath);
        if (pr.Version != CURRENT_VERSION)
        {
            throw new ProjectException($"The project was made with project version {pr.Version} but this version of TT Lab only opens version {CURRENT_VERSION}. " +
                                       "Create the project again from the game's files to use it with this version.");
        }

        pr.LoadMods();
        System.IO.Directory.SetCurrentDirectory(System.IO.Path.GetDirectoryName(projectPath)!);
        MakeOpened(pr, manager);
        var assets = pr.ReadAssets();
        pr.BasePackage = PackageAt(assets, new LabURI($"res://{pr.Name}"));
        pr.TakeRetailPackages(assets);
    }

    /// <summary>
    /// Opens a project put together of folders elsewhere (<see cref="ProjectComposition"/>): the game's packages of the composition's unpack
    /// and its mods' packages, read like a project's, and a package of its own in memory depending on the game's packages and then on every
    /// mod's in load order. Its overrides' layers are the mods', none of its own: nothing of it is written
    /// </summary>
    internal static Project Compose(ProjectComposition composition, ProjectManager? manager)
    {
        var location = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(composition.Location));
        System.IO.Directory.CreateDirectory(location);
        var pr = new Project(ProjectComposition.InstallPackageName, System.IO.Path.GetDirectoryName(location) ?? location,
            composition.DiscFolders.GetValueOrDefault(GamePlatform.PS2), composition.DiscFolders.GetValueOrDefault(GamePlatform.Xbox))
        {
            Location = location,
            Composition = composition,
            Mods = composition.Mods.Select(mod => new ProjectMod(mod.Id, mod.Manifest.Version, mod.Sha256)).ToList(),
            Releases = composition.Releases
        };
        // The mods' files were checked once as they were extracted (ModStore), their order is checked here
        if (ModLayers.Problems(composition.Mods.Select(mod => mod.Manifest).ToList(), []) is { Count: > 0 } problems)
        {
            throw new ProjectException($"The mods can't be put together: {string.Join("; ", problems)}");
        }

        pr.UseMods(composition.Mods);
        System.IO.Directory.SetCurrentDirectory(location);
        MakeOpened(pr, manager);
        var assets = pr.ReadAssets();
        // An unpack of one version has its packages alone (the ModManager's cache of a release): the other version's are there in memory,
        // empty and off
        foreach (var name in RetailPackages.Names.Where(name => !assets.ContainsKey(new LabURI($"res://{name}"))))
        {
            var empty = new Package(name) { Enabled = false };
            empty.RegenerateLinks();
            pr.AssetManager.AddAsset(empty);
            assets[empty.URI] = empty;
        }

        var install = new Package(ProjectComposition.InstallPackageName);
        install.RegenerateLinks();
        foreach (var (platform, global) in new[] { (GamePlatform.PS2, true), (GamePlatform.Xbox, true), (GamePlatform.PS2, false), (GamePlatform.Xbox, false) })
        {
            install.AddDependency(RetailPackages.UriOf(platform, global));
        }

        foreach (var package in composition.Mods.SelectMany(mod => mod.Manifest.Packages))
        {
            install.AddDependency(new LabURI($"res://{package}"));
        }

        pr.AssetManager.AddAsset(install);
        pr.BasePackage = install;
        pr.TakeRetailPackages(assets);
        return pr;
    }

    // The manager opening it, else the one that opened the last project; without either the project is only the context's
    private static void MakeOpened(Project pr, ProjectManager? manager)
    {
        if ((manager ?? ProjectContext.Manager) is { } opening)
        {
            opening.OpenedProject = pr;
        }
        else
        {
            ProjectContext.Set(pr, null);
        }
    }

    // The assets of every package folder the project reads, with the values of its overrides' layers, into a new asset manager
    private Dictionary<LabURI, IAsset> ReadAssets()
    {
        // The overrides of the game's assets are read first, the assets are read with their values
        Overrides.Scan();
        // Let's not kill user's CPUs here
        const int taskLimit = 4;
        var taskList = new List<Task<Dictionary<LabURI, IAsset>>>();
        var completedTasks = new List<Task<Dictionary<LabURI, IAsset>>>();
        // Deserialize assets
        foreach (var dir in PackageFolders())
        {
            Log.WriteLine($"Opening {dir}...");
            var assetFiles = System.IO.Directory.GetFiles(dir, "*.json", System.IO.SearchOption.AllDirectories);
            taskList.Add(AssetDeserializerFactory.GetAssets(assetFiles, Overrides));
            if (taskList.Count < taskLimit)
            {
                continue;
            }
            
            Task.WaitAll(taskList.Cast<Task>().ToArray());
            completedTasks.AddRange(taskList);
            taskList.Clear();
        }
        
        Task.WaitAll(taskList.Cast<Task>().ToArray());
        completedTasks.AddRange(taskList);
        taskList.Clear();
        
        foreach (var task in completedTasks.ToArray())
        {
            task.Dispose();
        }
        Log.WriteLine("Finished opening assets...");
        Dictionary<LabURI, IAsset> assets = new();
        AssetManager = MakeAssetManager();
        foreach (var assetsList in completedTasks)
        {
            foreach (var asset in assetsList.Result)
            {
                if (!assets.TryAdd(asset.Key, asset.Value))
                {
                    Log.WriteLine($"{asset.Key} is in two folders of the project's assets, {asset.Value.Name} of the second is left out", Log.LogType.Warning);
                }
            }
        }

        ReadAdditions(assets);
        AssetManager.AddAllAssets(assets);
        Overrides.CheckAssets(AssetManager);
        Log.WriteLine("Post processing the assets...");
        foreach (var asset in assets)
        {
            asset.Value.PostDeserialize();
        }

        return assets;
    }

    // What the layers added to chunks, kept in their overrides of the chunks: assets of their packages like any other
    private void ReadAdditions(Dictionary<LabURI, IAsset> assets)
    {
        foreach (var added in Overrides.Added)
        {
            // What's loaded of them is what the file has, like what's read of a data file
            AssetFileStamps.Record(added.FilePath);
            var path = assets.GetValueOrDefault(added.Chunk) is LevelChunk { AdditionalPath: { } chunkPath } ? chunkPath : ChunkPathOf(added.Chunk);
            var asset = AssetFiles.ReadAdded(added with { Element = added.Element with { Chunk = path } }, Overrides);
            if (!assets.TryAdd(asset.URI, asset))
            {
                Log.WriteLine($"{asset.URI} is in the project twice, what {added.FilePath} added is left out", Log.LogType.Warning);
            }
        }
    }

    // A chunk's path of its URI
    private static string ChunkPathOf(LabURI chunk) => chunk.GetFilePathInPackage();

    // The game's packages are found by their URIs whatever folders they're in
    private void TakeRetailPackages(IReadOnlyDictionary<LabURI, IAsset> assets)
    {
        GlobalPackagePS2 = PackageAt(assets, RetailPackages.UriOf(GamePlatform.PS2, true));
        GlobalPackageXbox = PackageAt(assets, RetailPackages.UriOf(GamePlatform.Xbox, true));
        Ps2Package = PackageAt(assets, RetailPackages.UriOf(GamePlatform.PS2, false));
        XboxPackage = PackageAt(assets, RetailPackages.UriOf(GamePlatform.Xbox, false));
    }

    private static Package PackageAt(IReadOnlyDictionary<LabURI, IAsset> assets, LabURI uri)
    {
        return assets.GetValueOrDefault(uri) as Package ?? throw new ProjectException($"The project has no package {uri.GetPackageName()}");
    }

    internal void CopyDiscContents()
    {
        if (!string.IsNullOrEmpty(DiscContentPathPS2))
        {
            DiscContentPathPS2 = CopyDisc(DiscContentPathPS2, "ps2");
        }

        if (!string.IsNullOrEmpty(DiscContentPathXbox))
        {
            DiscContentPathXbox = CopyDisc(DiscContentPathXbox, "xbox");
        }
    }

    // The disc's files copied into the project's disc folder by their place on the disc. The PS2 disc's paths kept the separator after the
    // disc's folder when it was given without one at its end, its folders went to the root of the file system ("/Crash6")
    private string CopyDisc(string disc, string name)
    {
        var destination = System.IO.Path.Combine(ProjectPath, "disc", name);
        System.IO.Directory.CreateDirectory(destination);
        foreach (var directory in System.IO.Directory.GetDirectories(disc, "*", System.IO.SearchOption.AllDirectories))
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(destination, System.IO.Path.GetRelativePath(disc, directory)));
        }

        foreach (var file in System.IO.Directory.GetFiles(disc, "*", System.IO.SearchOption.AllDirectories))
        {
            System.IO.File.Copy(file, System.IO.Path.Combine(destination, System.IO.Path.GetRelativePath(disc, file)), true);
        }

        return $"{ProjectPath}/disc/{name}";
    }

    // The game's packages have the same names in every project, the project's own package is named after the project
    internal void CreateBasePackages()
    {
        CreateProjectPackage();
        CreateRetailPackages();
    }

    /// <summary>
    /// The project's own package, named after the project, depending on the game's packages
    /// </summary>
    internal void CreateProjectPackage()
    {
        if (RetailPackages.WhyNotPackageName(Name) is { } why)
        {
            throw new ProjectException($"A project can't be named {Name}: {why}");
        }

        BasePackage = new Package(Name);
        BasePackage.RegenerateLinks();
        AssetManager.AddAsset(BasePackage);
        foreach (var (platform, global) in new[] { (GamePlatform.PS2, true), (GamePlatform.Xbox, true), (GamePlatform.PS2, false), (GamePlatform.Xbox, false) })
        {
            BasePackage.AddDependency(RetailPackages.UriOf(platform, global));
        }
    }

    /// <summary>
    /// The game's packages, a version's own on its global one. Unpacking a version turns its packages on, the Xbox version's are off until
    /// then, and a version unpacked without its disc has them off: they stay out of builds and of what new packages depend on
    /// </summary>
    internal void CreateRetailPackages()
    {
        GlobalPackagePS2 = new Package(RetailPackages.GlobalPs2);
        GlobalPackagePS2.RegenerateLinks();
        GlobalPackageXbox = new Package(RetailPackages.GlobalXbox)
        {
            Enabled = false
        };
        GlobalPackageXbox.RegenerateLinks();
        Ps2Package = new Package(RetailPackages.Ps2);
        Ps2Package.RegenerateLinks();
        Ps2Package.AddDependency(GlobalPackagePS2.URI);
        XboxPackage = new Package(RetailPackages.Xbox)
        {
            Enabled = false
        };
        XboxPackage.RegenerateLinks();
        XboxPackage.AddDependency(GlobalPackageXbox.URI);
        AssetManager.AddAsset(GlobalPackagePS2);
        AssetManager.AddAsset(GlobalPackageXbox);
        AssetManager.AddAsset(Ps2Package);
        AssetManager.AddAsset(XboxPackage);
    }

    internal void UnpackAssetsPS2(MemoryGate gate)
    {
        // A version's packages are on when it's unpacked and off without its disc, whatever they were: each version's files are made of its
        // disc alone
        GlobalPackagePS2.Enabled = Ps2Package.Enabled = !string.IsNullOrEmpty(DiscContentPathPS2);
        if (string.IsNullOrEmpty(DiscContentPathPS2))
        {
            Log.WriteLine("No PS2 assets provided, skipped...");
            return;
        }

        // PAL's archive is Crash6/Crash.BD, NTSC's CRASH6/CRASH.BD, wherever the disc's files were copied
        var headerPath = DiscPath.Find(DiscContentPathPS2, "Crash6", "Crash.BH") ?? throw new ProjectException($"The PS2 game files in {DiscContentPathPS2} have no Crash6/Crash.BH");
        var archivePath = DiscPath.Find(DiscContentPathPS2, "Crash6", "Crash.BD") ?? throw new ProjectException($"The PS2 game files in {DiscContentPathPS2} have no Crash6/Crash.BD");
        Log.WriteLine("Reading game archives...");
        // Files are read from the archive when they're needed, all of it at once takes as much memory as the disc
        var records = PS2BD.ReadRecords(headerPath);
        UnpackAssets(GamePlatform.PS2, records.Select(record => new DiscFile(record.Path, () => PS2BD.ReadFile(archivePath, record))).ToList(), GlobalPackagePS2, Ps2Package, gate);
    }

    internal void UnpackAssetsXbox(MemoryGate gate)
    {
        GlobalPackageXbox.Enabled = XboxPackage.Enabled = !string.IsNullOrEmpty(DiscContentPathXbox);
        if (string.IsNullOrEmpty(DiscContentPathXbox))
        {
            Log.WriteLine("No XBox assets provided, skipped...");
            return;
        }

        // The cutscenes are loose in a folder of their own, which the PS2 version's archive has like any other
        UnpackAssets(GamePlatform.Xbox, [..GetXboxDiscFiles(DiscContentPathXbox), ..CutsceneResolver.LooseParts(DiscContentPathXbox)], GlobalPackageXbox, XboxPackage, gate);
    }

    /// <summary>
    /// The Xbox version keeps its files loose on the disc, the folders the PS2 version packs into its archive hold the game's data, read in the
    /// archive's order: the startup's files first. The chunk an item is first found in has its asset, the other contents later chunks have
    /// of it are its variants, and the default chunk shares items with levels: sorted all together the levels came first, and an Xbox project
    /// had the default chunk's graphs and objects in the Xbox package where a PS2 project has them in the global one. The folders are found
    /// whatever their case and named as the game's are (STARTUP\x is Startup\x, like Windows found it), what's in them keeps the disc's names.
    /// A folder's files go by their paths with '/' between their folders on every system, the order Linux had
    /// </summary>
    internal static List<DiscFile> GetXboxDiscFiles(string discPath)
    {
        return XboxDataFolders.Select(folder => (Name: folder, Path: DiscPath.Find(discPath, folder)))
            .Where(folder => folder.Path != null && System.IO.Directory.Exists(folder.Path))
            .SelectMany(folder => System.IO.Directory.EnumerateFiles(folder.Path!, "*", System.IO.SearchOption.AllDirectories)
                .Select(file => (Path: folder.Name + '/' + System.IO.Path.GetRelativePath(folder.Path!, file).Replace(System.IO.Path.DirectorySeparatorChar, '/'), File: file))
                .OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ThenBy(file => file.Path, StringComparer.Ordinal))
            .Select(file => new DiscFile(file.Path.Replace('/', '\\'), () => System.IO.File.ReadAllBytes(file.File)))
            .ToList();
    }

    private static readonly String[] XboxDataFolders = ["Startup", "Levels", "Extras", "Language"];

    internal readonly record struct DiscFile(string Path, Func<Byte[]> Read);

    /// <summary>
    /// A version of the game
    /// </summary>
    public enum GamePlatform
    {
        /// <summary>
        /// The PlayStation 2 version (PAL 1.01, NTSC 1.00 and 2.00 releases), its files in the disc's Crash6 archive
        /// </summary>
        PS2,
        /// <summary>
        /// The Xbox version (PAL and NTSC), its files loose on the disc
        /// </summary>
        Xbox
    }

    private void UnpackAssets(GamePlatform platform, List<DiscFile> files, Package globalPackage, Package platformPackage, MemoryGate gate)
    {
        ResolverManager.Start();

        Dictionary<LabURI, IAsset> assets = new();
        var (resourceExtension, sceneryExtension) = platform == GamePlatform.PS2 ? (".rm2", ".sm2") : (".rmx", ".smx");
        MakeStartupFolder(files.Select(file => file.Path), globalPackage, resourceExtension);

        // The starters of every chunk's graphs: a graph gets its own chunk's, else the first one of another chunk's of the same script (the
        // game only has a starter in the chunks whose objects list it). Chunks are read for their starters in parallel and dropped, all of
        // the game's chunks read at once take gigabytes. Resolving below reads them again one after another
        Log.WriteLine("Creating behaviour starter map...");
        var resourceFiles = files.Where(file => file.Path.ToLower().EndsWith(resourceExtension)).ToList();
        var chunkStarters = new List<(TwinBehaviourStarter Starter, String Graph)>[resourceFiles.Count];
        // Bounded like the writes: reads waiting at the gate made the pool add threads
        Parallel.For(0, resourceFiles.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            gate.Enter();
            try
            {
                chunkStarters[i] = UnpackedScripts.StartersOf(ReadChunk(platform, resourceFiles[i].Path, resourceFiles[i].Read()));
            }
            finally
            {
                gate.Exit();
            }
        });

        var scripts = new UnpackedScripts();
        foreach (var starters in chunkStarters)
        {
            scripts.Add(starters);
        }

        Log.WriteLine("Reading chunks...");
        var chunks = new ChunkReader(platform, files.Where(file => IsChunkPath(file.Path, resourceExtension, sceneryExtension)).ToList(), gate);
        // Read through the gate when they're needed, never held
        var cutscenes = new CutsceneResolver(gate);
        foreach (var part in files.Where(file => CutsceneResolver.IsPart(file.Path, out _, out _)))
        {
            cutscenes.AddPart(part.Path, part.Read);
        }

        var gameObjectResolver = new GameObjectResolver(scripts);
        var behaviourResolver = new BehaviourResolver(scripts);
        var behaviourSequenceResolver = new BehaviourSequenceResolver();
        var skydomeResolver = new SkydomeResolver();
        
        var chunkResolvers = new List<IAssetResolver>();

        // Unpack all assets from chunks
        foreach (var file in files)
        {
            var path = file.Path.Replace('\\', System.IO.Path.DirectorySeparatorChar);
            var pathLow = path.ToLower();
            var isRm = pathLow.EndsWith(resourceExtension);
            var isSm = pathLow.EndsWith(sceneryExtension);
            var isDefault = pathLow.EndsWith("default" + resourceExtension);
            var isTxt = pathLow.EndsWith(".txt");
            var isFrontend = pathLow.EndsWith("frontend.bin");
            var isPsm = pathLow.EndsWith(".psm");
            var isFont = pathLow.EndsWith(".psf");
            var isPtc = pathLow.EndsWith(".ptc");
            var isIco = pathLow.EndsWith(".ico");
            if (isTxt || isFont || isPsm || isPtc || isFrontend || isIco)
            {
                Log.WriteLine($"Unpacking {System.IO.Path.GetFileName(pathLow)}...");
                var data = file.Read();
                using System.IO.MemoryStream ms = new(data);
                var resourceName = System.IO.Path.GetFileName(path)[..^4];
                path = path[..^4];
                var otherFolders = path.Split(System.IO.Path.DirectorySeparatorChar);
                var resourcePath = string.Join(System.IO.Path.DirectorySeparatorChar, otherFolders[..^1]);

                // Check for text files
                if (isTxt)
                {
                    using System.IO.BinaryReader textReader = new(ms, Encoding.Latin1);
                    var text = textReader.ReadChars((int)ms.Length);
                    var textFile = new TextFile(globalPackage.URI, true, pathLow, resourceName, new String(text))
                    {
                        GlobalPath = resourcePath
                    };
                    textFile.RegenerateLinks();
                    assets.Add(textFile.URI, textFile);
                    continue;
                }

                using System.IO.BinaryReader globalReader = new(ms);

                // Check for fonts
                if (isFont)
                {
                    ITwinPSF font = platform == GamePlatform.PS2 ? new PS2PSF() : new XboxPSF();
                    font.Read(globalReader, (Int32)globalReader.BaseStream.Length);
                    var fontAsset = new Font(globalPackage.URI, true, pathLow, resourceName, font)
                    {
                        GlobalPath = resourcePath
                    };
                    fontAsset.RegenerateLinks();
                    assets.Add(fontAsset.URI, fontAsset);
                    continue;
                }

                // Check for PSM
                if (isPsm)
                {
                    ITwinPSM psm = platform == GamePlatform.PS2 ? new PS2PSM() : new XboxPSM();
                    psm.Read(globalReader, (Int32)globalReader.BaseStream.Length);
                    var psmAsset = new PSM(globalPackage.URI, true, pathLow, resourceName, psm)
                    {
                        GlobalPath = resourcePath
                    };
                    psmAsset.RegenerateLinks();
                    assets.Add(psmAsset.URI, psmAsset);
                    continue;
                }

                // Check for PTC
                if (isPtc)
                {
                    ITwinPTC ptc = platform == GamePlatform.PS2 ? new PS2PTC() : new XboxPTC();
                    ptc.Read(globalReader, (Int32)globalReader.BaseStream.Length);
                    var ptcAsset = new PTC(globalPackage.URI, true, pathLow, resourceName, ptc)
                    {
                        GlobalPath = resourcePath
                    };
                    ptcAsset.RegenerateLinks();
                    assets.Add(ptcAsset.URI, ptcAsset);
                    continue;
                }

                // Check for Save Icon
                if (isIco)
                {
                    var ico = new SaveIcon(globalPackage.URI, false, "", resourceName, data)
                    {
                        GlobalPath = resourcePath
                    };
                    ico.RegenerateLinks();
                    assets.Add(ico.URI, ico);
                    continue;
                }

                // Check for frontend (UI sound effects library)
                if (isFrontend)
                {
                    ITwinSection frontend = platform == GamePlatform.PS2 ? new PS2Frontend() : new XboxFrontend();
                    frontend.Read(globalReader, (Int32)globalReader.BaseStream.Length);
                    var uiLibrary = new UiSoundLibrary(globalPackage.URI, false, "", "Frontend", frontend)
                    {
                        Alias = "UI Sound Library",
                        GlobalPath = resourcePath
                    };
                    uiLibrary.RegenerateLinks();
                    assets.Add(uiLibrary.URI, uiLibrary);
                    continue;
                }
            }

            // Check for chunk file
            if (!isRm && !isSm)
            {
                continue;
            }

            Log.WriteLine($"Unpacking {System.IO.Path.GetFileName(pathLow)}...");
            var chunk = chunks.Take(file.Path);
            IAssetResolver? assetResolver = null;
            if (isDefault)
            {
                assetResolver = new DefaultChunkResolver(gameObjectResolver, behaviourResolver, behaviourSequenceResolver);
            }
            else if (isRm)
            {
                assetResolver = new ResourceChunkResolver(gameObjectResolver, behaviourResolver, behaviourSequenceResolver);
            }
            else if (isSm)
            {
                assetResolver = new SceneryChunkResolver(skydomeResolver);
            }

            ResolverManager.PerformResolve(isDefault ? globalPackage : platformPackage, pathLow[..^4], chunk, assetResolver!);
            if (isRm)
            {
                cutscenes.AddScripts(pathLow[..^4], chunk, gameObjectResolver, isDefault);
            }

            // For default, we just gonna dump everything instantly because it can't cross-reference resources
            if (isDefault)
            {
                assetResolver!.FinalizeResolve();
            }
            else
            {
                chunkResolvers.Add(assetResolver!);
            }
        }

        Log.WriteLine("Adding unpacked assets into asset manager...");
        skydomeResolver.FinalizeResolve();
        
        foreach (var chunkResolver in chunkResolvers)
        {
            chunkResolver.FinalizeResolve();
        }
        
        behaviourSequenceResolver.FinalizeResolve();
        behaviourResolver.FinalizeResolve();
        gameObjectResolver.FinalizeResolve();
        // In the scripts' scope before they're decompiled: they name the cutscenes they queue
        foreach (var cutscene in cutscenes.MakeAssets(globalPackage, platformPackage))
        {
            assets.Add(cutscene.URI, cutscene);
        }

        AssetManager.AddAllAssets(assets);
        
        ResolverManager.Stop();
    }

    // The default chunk's folder in the global package, named like the disc's. The default chunk's path is lower case like every chunk's
    // while the startup folder's other files keep the disc's case: Windows made one folder of both, named after whichever got written
    // first, and Linux one of each. Made before anything is written, it's one folder named like the disc's everywhere, which the default
    // chunk's assets find (DirectoryCase)
    internal void MakeStartupFolder(IEnumerable<string> discPaths, Package globalPackage, string resourceExtension)
    {
        var defaultChunk = discPaths.Select(path => path.Replace('\\', '/').Trim('/'))
            .FirstOrDefault(path => path.EndsWith("default" + resourceExtension, StringComparison.OrdinalIgnoreCase));
        if (defaultChunk == null || !defaultChunk.Contains('/'))
        {
            return;
        }

        var folder = defaultChunk[..defaultChunk.LastIndexOf('/')].Replace('/', System.IO.Path.DirectorySeparatorChar);
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(ProjectPath, "assets", globalPackage.Name, folder));
    }

    // Reads the chunks in the order they get resolved, a few of them ahead in the background, and lets go of each once it's taken
    private sealed class ChunkReader(GamePlatform platform, List<DiscFile> files, MemoryGate gate)
    {
        private readonly int _ahead = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        private readonly Task<ITwinSection>?[] _reads = new Task<ITwinSection>?[files.Count];
        private int _started;

        public ITwinSection Take(string path)
        {
            var index = files.FindIndex(file => file.Path == path);
            while (_started < files.Count && _started <= index + _ahead)
            {
                var file = files[_started];
                _reads[_started] = Task.Run(() =>
                {
                    gate.Enter();
                    try
                    {
                        return ReadChunk(platform, file.Path, file.Read());
                    }
                    finally
                    {
                        gate.Exit();
                    }
                });
                _started++;
            }

            var chunk = _reads[index]!.Result;
            _reads[index] = null;
            return chunk;
        }
    }

    private static bool IsChunkPath(string path, string resourceExtension, string sceneryExtension)
    {
        var pathLow = path.ToLower();
        return pathLow.EndsWith(resourceExtension) || pathLow.EndsWith(sceneryExtension);
    }

    private static ITwinSection ReadChunk(GamePlatform platform, string path, Byte[] data)
    {
        var pathLow = path.ToLower();
        ITwinSection chunk = platform switch
        {
            GamePlatform.PS2 => pathLow.EndsWith("default.rm2") ? new PS2Default() : pathLow.EndsWith(".rm2") ? new PS2AnyTwinsanityRM2() : new PS2AnyTwinsanitySM2(),
            _ => pathLow.EndsWith("default.rmx") ? new XboxDefault() : pathLow.EndsWith(".rmx") ? new XboxAnyTwinsanityRMX() : new XboxAnyTwinsanitySMX()
        };
        using var ms = new System.IO.MemoryStream(data);
        using var reader = new System.IO.BinaryReader(ms);
        try
        {
            chunk.Read(reader, (Int32)ms.Length);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new ProjectException($"{path} can't be read: {ex.Message}", ex);
        }

        return chunk;
    }

    internal void PackChunk(LabURI chunkUri, ITwinItemFactory? itemFactory = null)
    {
        var chunk = AssetManager.GetAsset<LevelChunk>(chunkUri);
        var platform = VersionOf(chunk);
        // The game tells assets apart by their IDs: a later layer's of an ID an earlier layer's has is built with another (M12)
        using var givenIds = ModIds.Remap(this, platform).Use();
        var factory = itemFactory ?? CreateFactory(platform);
        factory.GlobalPackage = GetGlobalPackage(platform);
        var archivesPath = GetBuildFilesPath(platform);
        var run = StartRun(factory, platform, archivesPath, chunk);
        var cache = LoadCache(factory, run);
        ForgetAnimationsNoChunkHas(cache, factory.AnimationIds);

        var succeeded = false;
        try
        {
            BuildSteps.Starting(run);
            if (chunk.Name == "default")
            {
                BuildChunk(factory, cache, chunk, System.IO.Path.Combine(archivesPath, "Startup"), true, platform);
            }
            else
            {
                BuildChunk(factory, cache, chunk, System.IO.Path.Combine([archivesPath, "Levels", ..LevelFoldersOf(chunk.AdditionalPath!)]), false, platform);
            }

            succeeded = true;
        }
        finally
        {
            cache.Save();
            factory.AnimationIds.Save();
            BuildSteps.Finished(run, succeeded);
        }
    }

    // A build of the version's files with the steps the project's build runs (BuildSteps), which its factory's chunks go by
    private BuildRun StartRun(ITwinItemFactory factory, GamePlatform platform, string filesPath, LevelChunk? chunk = null, CancellationToken ct = default)
    {
        var run = new BuildRun(this, platform, filesPath, BuildSteps.For(this), chunk, ct);
        factory.Run = run;
        return run;
    }

    // The cache the build's chunks are kept by: the IDs the factory gives animations and the steps' fingerprints of the chunks
    private BuildCache LoadCache(ITwinItemFactory factory, BuildRun run)
    {
        var cache = BuildCache.Load(ProjectPath, AssetManager);
        cache.AnimationIds = factory.AnimationIds;
        BuildSteps.Track(cache, run.Steps, run.Platform, AssetManager);
        // A PS2 chunk is built again once the definitions its scripts compile with are others
        cache.TrackValues(ProjectAgentLab.CachePrefix, platform => platform == nameof(GamePlatform.PS2) ? AgentLab.DefinitionsHash(GamePlatform.PS2) : null);
        // And once a collision surface or default particle system its scripts name compiles to another value
        ScriptReferences.TrackValues(cache);
        return cache;
    }

    // The folders of the game's Levels folder a chunk is in: the first folder of its path is the levels folder and the last one is the chunk's
    // own. The path has the separators of the system the project was made on, split by this system's alone a chunk of the other's was built
    // into Levels itself
    internal static string[] LevelFoldersOf(string chunkPath)
    {
        return chunkPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Skip(1).SkipLast(1).ToArray();
    }

    // The project's asset manager goes by its versions, its own package's variation of what it makes and the scope of what's kept in its
    // package: what it added to the game's chunks and its overrides of the game's assets, not while the game's packages are unpacked
    private AssetManager MakeAssetManager() => new()
    {
        VersionOf = GetPlatform,
        NewAssetVariation = () => BasePackage?.ID.ToString(),
        ModVariationOf = package => ModOf(package)?.Manifest.NewAssetVariation,
        ExtendedScopeOf = asset => BasePackage != null && !RetailWrites.AreAllowed && (asset.Extends != null || PackageAccess.SavesIntoOverride(asset, this))
            ? BasePackage.URI
            : null,
    };

    /// <summary>
    /// The version of the game an asset is of: its home package's (<see cref="HomePackages.HomePackage"/>), the game's package an asset the
    /// project added to one of the game's chunks extends
    /// </summary>
    internal GamePlatform VersionOf(IAsset asset) => GetPlatform(asset.HomePackage());

    // A package is the version of the game's packages it was made on: the one its first dependency is (of the packages TT Lab makes, the
    // version's own), that one's and so on down to the game's packages, every other one is the PS2 version's. The dependencies after the
    // first are what it uses of other packages, which can be the other version's (AssetVersions): it was the Xbox version's only while it
    // was related to nothing of the PS2 version's
    internal GamePlatform GetPlatform(LabURI? package)
    {
        var visited = new HashSet<LabURI>();
        for (var current = package; current != null && visited.Add(current); current = AssetManager.FirstDependencyOf(current))
        {
            if (current == GlobalPackageXbox?.URI || current == XboxPackage?.URI)
            {
                return GamePlatform.Xbox;
            }

            if (current == GlobalPackagePS2?.URI || current == Ps2Package?.URI)
            {
                return GamePlatform.PS2;
            }
        }

        return GamePlatform.PS2;
    }

    /// <summary>
    /// Behaviour commands of the version of the game the asset belongs to, the PS2 version's with what the open project's engine sources add
    /// (<see cref="ProjectAgentLab"/>): the only way editors and builds get them
    /// </summary>
    internal static string GetActionDefinitionsFile(IAsset? asset)
    {
        if (ProjectContext.Current is not Project project)
        {
            return ProjectAgentLab.GamePs2;
        }

        return project.AgentLab.DefinitionsFor(asset != null ? project.VersionOf(asset) : GamePlatform.PS2);
    }

    private Package GetGlobalPackage(GamePlatform platform) => platform == GamePlatform.Xbox ? GlobalPackageXbox : GlobalPackagePS2;

    // An animation no chunk the cache knows has can lose its ID, the ones the build folder's chunks have keep theirs. A cache that knows
    // none of them can't tell, then a build of every chunk lets go of them
    private static void ForgetAnimationsNoChunkHas(BuildCache cache, AnimationIds animationIds)
    {
        if (!cache.IsReset)
        {
            animationIds.KeepOnly(cache.RecordedAnimations());
        }
    }

    // The animations' IDs are the ones the version's builds gave them, every chunk of the version has to have the same
    internal ITwinItemFactory CreateFactory(GamePlatform platform)
    {
        var animationIds = AnimationIds.Load(ProjectPath, platform, AssetManager.GetAllAssetsOf<OGI>(), ogi => VersionOf(ogi) == platform);
        return platform == GamePlatform.Xbox
            ? new XboxItemFactory { GlobalPackage = GlobalPackageXbox, AnimationIds = animationIds }
            : new PS2ItemFactory { GlobalPackage = GlobalPackagePS2, AnimationIds = animationIds, ActionDefinitions = AgentLab.DefinitionsFor(GamePlatform.PS2) };
    }

    // The PS2 version's files get packed into its archive, the Xbox version's are written as they're on the disc
    internal string GetBuildFilesPath(GamePlatform platform)
    {
        return platform == GamePlatform.Xbox
            ? System.IO.Path.Combine(ProjectPath, "build", "xbox", "files")
            : System.IO.Path.Combine(ProjectPath, "build", "archives");
    }

    private static string[] GetChunkOutputs(LevelChunk chunk, string outputDirectory, bool isDefault, GamePlatform platform)
    {
        var (resourceExtension, sceneryExtension) = platform == GamePlatform.PS2 ? (".rm2", ".sm2") : (".rmx", ".smx");
        var rm2Path = System.IO.Path.Combine(outputDirectory, isDefault ? StringExtensions.CapitalizeFirstChar($"{chunk.Name}{resourceExtension}") : $"{chunk.Name}{resourceExtension}");
        return isDefault ? [rm2Path] : [rm2Path, System.IO.Path.Combine(outputDirectory, $"{chunk.Name}{sceneryExtension}")];
    }

    // Keeps the chunk's archives from a previous build when nothing they were made from changed
    private void BuildChunk(ITwinItemFactory buildFactory, BuildCache cache, LevelChunk chunk, string outputDirectory, bool isDefault, GamePlatform platform)
    {
        var outputs = GetChunkOutputs(chunk, outputDirectory, isDefault, platform);
        buildFactory.Run?.Wrote(outputs);
        var cacheKey = $"chunk:{chunk.URI}";
        if (cache.IsUpToDate(cacheKey, outputs))
        {
            Log.WriteLine($"{chunk.Alias} didn't change since the last build, keeping it");
            return;
        }

        WriteChunk(buildFactory, cache, chunk, outputs, isDefault);
    }

    // Chunks build in parallel. Each gets a factory of its own, which keeps track of what went into the chunk, and a scope for
    // the asset data it loads, which is released once the chunk is written
    internal void WriteChunk(ITwinItemFactory buildFactory, BuildCache cache, LevelChunk chunk, string[] outputs, bool isDefault)
    {
        try
        {
            WriteChunkFiles(buildFactory, cache, chunk, outputs, isDefault);
        }
        catch (Exception ex) when (ex is not BuildException)
        {
            throw new BuildException(chunk.Alias, ex);
        }
    }

    private void WriteChunkFiles(ITwinItemFactory buildFactory, BuildCache cache, LevelChunk chunk, string[] outputs, bool isDefault)
    {
        Log.WriteLine($"Writing {chunk.Alias}...");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outputs[0])!);
        var factory = FactoryForChunk(buildFactory, chunk, isDefault);
        var steps = factory.Run?.Steps ?? [];
        var accessedAssets = new System.Collections.Concurrent.ConcurrentDictionary<IAsset, byte>();
        accessedAssets.TryAdd(chunk, 0);
        using (AssetManager.RecordAccessedAssets(accessedAssets))
        using (new AssetDataScope())
        {
            ResolveChunk(factory, chunk, build =>
            {
                ChunkSlots.Apply(build);
                // Still recording: what the steps read is in the chunk's entry of the cache like what its resources read
                BuildSteps.ChunkResolved(steps, build);
                ((BaseTwinSection)build.Resources).ChangeItemPosition(Constants.LEVEL_COLLISION_ITEM, 2);
                ((BaseTwinSection)build.Resources).ChangeItemPosition(Constants.LEVEL_PARTICLES_ITEM, 2);
                // Written before the scope ends, the items can still use the data they were made from
                WriteSection(build.Resources, outputs[0]);
                if (!isDefault)
                {
                    ((BaseTwinSection)build.Scenery!).ChangeItemPosition(Constants.SCENERY_SCENERY_ITEM, 1);
                    WriteSection(build.Scenery, outputs[1]);
                }
            });
        }

        cache.Record($"chunk:{chunk.URI}", accessedAssets.Keys, outputs, factory.LinkedChunks, factory.Resolution.Animations, ChunkValues(steps, chunk, factory));
        Log.WriteLine($"Finished writing {chunk.Alias}");
    }

    private static ITwinItemFactory FactoryForChunk(ITwinItemFactory buildFactory, LevelChunk chunk, bool isDefault)
    {
        var factory = buildFactory.ForChunk();
        factory.ChunkPath = chunk.AdditionalPath!;
        factory.IsDefaultResolution = isDefault;
        return factory;
    }

    // Resolves what the chunk has into its files' sections, what a build and a listing of it (ListChunk) both do, then does what's done with
    // them while its own values and its layout elements' places are still the flow's
    private void ResolveChunk(ITwinItemFactory factory, LevelChunk chunk, Action<ChunkBuild> resolved)
    {
        // References to objects and sounds that differ between chunks get this chunk's versions
        factory.ChunkVersions = chunk.ItemVersions.Where(AssetManager.DoesAssetExist).Select(AssetManager.GetAsset)
            .GroupBy(IdRemap.ItemOf).ToDictionary(group => group.Key, group => group.First().URI);
        var lister = factory.Resolution.Lister;
        factory.Overrides = new ChunkOverrides(chunk.Overrides, lister == null ? null : ChunkLister.IsLeaf);
        using var overrides = factory.Overrides.Use();
        using var layoutIndexes = new LayoutIndexes(chunk.Alias, chunk.ChunkResources.Select(AssetManager.GetAsset)).Use();
        var isDefault = factory.IsDefaultResolution;
        var build = new ChunkBuild(chunk, isDefault, factory.Platform, isDefault ? factory.GenerateDefault() : factory.GenerateRM(), isDefault ? null : factory.GenerateSM(), factory);
        factory.Chunk = build;
        // Each file has its graphics, the disc has a texture of an ID in both
        var retailIds = (Rm2: new RetailIds(), Sm2: new RetailIds());
        foreach (var asset in chunk.ChunkResources.Select(AssetManager.GetAsset))
        {
            if (lister == null)
            {
                Log.WriteLine($"Writing {asset.Name} of {chunk.Alias}...", Log.LogType.Debug);
            }

            try
            {
                ResolveChunkResource(build, asset, retailIds);
                lister?.Resolved(factory, asset);
            }
            catch (Exception ex) when (ex is not BuildException)
            {
                throw new BuildException($"{asset.Name} of {chunk.Alias}", ex);
            }
        }

        resolved(build);
    }

    // What a chunk's file depends on besides assets: the build steps' fingerprints of it, for the PS2 version's the AgentLab definitions
    // its scripts compiled with, and the values of the collision surfaces and default particle systems its scripts name
    private static Dictionary<string, string> ChunkValues(IReadOnlyList<BuildStep> steps, LevelChunk chunk, ITwinItemFactory factory)
    {
        var values = new Dictionary<string, string>(BuildSteps.Fingerprints(steps, chunk, factory.Platform), StringComparer.Ordinal);
        if (factory is PS2ItemFactory ps2 && factory.Platform == GamePlatform.PS2)
        {
            values[ProjectAgentLab.CachePrefix + nameof(GamePlatform.PS2)] = Tools.Engine.EngineAgentLab.KeyOf(ps2.DefinitionsName);
        }

        foreach (var (key, value) in factory.Resolution.ReferenceValues())
        {
            values[key] = value;
        }

        return values;
    }

    private void ResolveChunkResource(ChunkBuild build, IAsset asset, (RetailIds Rm2, RetailIds Sm2) retailIds)
    {
        var factory = build.Factory;
        var rm2 = build.Resources;
        if (!build.IsDefault && asset is Scenery or ChunkLinks)
        {
            var sm2 = build.Scenery!;
            if (asset is Scenery && factory.Resolution.Lister != null)
            {
                // A leaf: what it's made of is in its own file but for the sky, which is the chunk's
                if (build.Chunk.Skydome != LabURI.Empty)
                {
                    AssetManager.GetAsset(build.Chunk.Skydome).ResolveChunkResources(factory, sm2);
                }
            }
            else if (asset is Scenery scenery)
            {
                var sceneryData = ((IAsset)scenery).GetData<SceneryData>();
                sceneryData.SkydomeID = build.Chunk.Skydome;

                var collision = AssetManager.GetAsset(sceneryData.Collision);
                using (retailIds.Rm2.Use())
                {
                    collision.ResolveChunkResources(factory, rm2);
                }
            }

            using (retailIds.Sm2.Use())
            {
                asset.ResolveChunkResources(factory, sm2);
            }
        }
        else if (asset is SoundEffect)
        {
            asset.ResolveChunkResources(factory, rm2.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>(asset.Section));
        }
        else
        {
            using (retailIds.Rm2.Use())
            {
                asset.ResolveChunkResources(factory, rm2);
            }
        }
    }

    private static void WriteSection(ITwinSection section, string path)
    {
        using var file = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write);
        using var writer = new System.IO.BinaryWriter(file);
        section.Write(writer);
    }

    internal void PackAssetsPS2(BuildProfile? profile = null)
    {
        var total = Stopwatch.StartNew();
        // The engine first: its compile errors stop the build before the chunks and the long packing
        var replacements = Tools.Engine.EngineExecutable.For(this);
        if (PackAssets(GamePlatform.PS2, profile))
        {
            CreatePs2Image(replacements);
        }

        Log.WriteLine($"The PS2 build took {total.Elapsed}");
    }

    internal void PackAssetsXbox(BuildProfile? profile = null)
    {
        var total = Stopwatch.StartNew();
        if (PackAssets(GamePlatform.Xbox, profile))
        {
            CreateXboxGame();
        }

        Log.WriteLine($"The Xbox build took {total.Elapsed}");
    }

    internal void Build(BuildProfile profile)
    {
        if (profile.Platform == GamePlatform.Xbox)
        {
            PackAssetsXbox(profile);
        }
        else
        {
            PackAssetsPS2(profile);
        }
    }

    /// <summary>
    /// Writes the version's files (its chunks and global files) into its build folder, the ones nothing they're made of changed in since
    /// the last build kept, and gives the folder: the PS2 version's are packed into its archive, the Xbox version's go onto its disc as
    /// they are. What the folder has of chunks and files the project no longer has (an install's of other mods) is taken out before the
    /// steps see the files. Cancelling stops before the next chunk or file
    /// </summary>
    internal string BuildFiles(GamePlatform platform, CancellationToken ct)
    {
        if (!PackAssets(platform, null, ct, removesStaleFiles: true))
        {
            throw new InvalidOperationException($"{GetGlobalPackage(platform).Name} has to be enabled to build the game");
        }

        return GetBuildFilesPath(platform);
    }

    // Writes the platform's chunks and global files, the files that didn't change since the last build are kept. Every path is
    // absolute: saving a chunk while the build ran changed the current directory, and the global files went somewhere else or nowhere
    private bool PackAssets(GamePlatform platform, BuildProfile? profile = null, CancellationToken ct = default, bool removesStaleFiles = false)
    {
        var globalPackage = GetGlobalPackage(platform);
        if (!globalPackage.Enabled)
        {
            Log.WriteLine($"{globalPackage.Name} package MUST be enabled to compile the project", Log.LogType.Error);
            return false;
        }

        ct.ThrowIfCancellationRequested();
        // The game tells assets apart by their IDs: a later layer's of an ID an earlier layer's has is built with another (M12), what refers
        // to it following
        var remap = ModIds.Remap(this, platform);
        using var givenIds = remap.Use();
        foreach (var given in remap.Given)
        {
            Log.WriteLine(given.Description);
        }

        var excludedChunks = profile?.ExcludedChunkUris() ?? [];
        if (profile != null)
        {
            Log.WriteLine($"Building with the {profile.Name} profile, {excludedChunks.Count} chunks left out");
        }

        var factory = CreateFactory(platform);
        factory.ExcludedChunks = excludedChunks;
        var filesPath = GetBuildFilesPath(platform);
        var run = StartRun(factory, platform, filesPath, null, ct);
        var succeeded = false;
        try
        {
            BuildSteps.Starting(run);
            PackFiles(platform, globalPackage, factory, run, excludedChunks, ct, removesStaleFiles);
            if (removesStaleFiles)
            {
                RemoveStaleFiles(run);
            }

            BuildSteps.FilesWritten(run);
            succeeded = true;
            return true;
        }
        finally
        {
            BuildSteps.Finished(run, succeeded);
        }
    }

    // A build that takes out what the project no longer has (keepsOnlyItsChunks) keeps only the IDs its own chunks' animations got
    private void PackFiles(GamePlatform platform, Package globalPackage, ITwinItemFactory factory, BuildRun run, IReadOnlySet<LabURI> excludedChunks,
        CancellationToken ct, bool keepsOnlyItsChunks = false)
    {
        using var memoryGate = new MemoryGate((long)(Preferences.GetPreference<Double>(Preferences.BuildMemoryBudget) * 1024 * 1024));

        Log.WriteLine("Creating build directories...");
        var filesPath = run.FilesFolder;
        System.IO.Directory.CreateDirectory(filesPath);
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(ProjectPath, "build", "image"));

        Log.WriteLine("Building archives...");
        foreach (var folder in new[] { "Extras", "Language", "Levels", "Startup" })
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(filesPath, folder));
        }

        UInt32 totalGlobals = 0;
        UInt32 currentGlobalsCount = 0;
        Log.WriteLine("Writing Levels...");
        var phaseTimer = Stopwatch.StartNew();
        var chunksFolder = GetLevelsFolders(platform);

        var cache = LoadCache(factory, run);
        cache.ExcludedChunks = excludedChunks;
        ForgetAnimationsNoChunkHas(cache, factory.AnimationIds);
        var levelsPath = System.IO.Path.Combine(filesPath, "Levels");
        var jobs = new List<(LevelChunk Chunk, string[] Outputs)>();
        var createdDirectories = new List<string>();
        var leftOut = new LeftOutChunks(excludedChunks, platform, filesPath, platform == GamePlatform.PS2 ? Ps2ArchiveFolders() : []);
        var claimedOutputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var collected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in chunksFolder)
        {
            CollectChunks(run, cache, folder, levelsPath, platform, jobs, createdDirectories, leftOut, claimedOutputs, collected);
        }

        // What the cache recorded of chunks the project no longer has (another install's mods') would keep the IDs their animations got, and
        // the IDs the next animations get would depend on what was built before: a build of what the project has goes by its own chunks
        IReadOnlySet<string>? ownChunks = null;
        if (keepsOnlyItsChunks)
        {
            collected.Add($"chunk:{DefaultChunkOf(platform).URI}");
            ownChunks = collected;
            factory.AnimationIds.KeepOnly(cache.RecordedAnimations(ownChunks));
        }

        try
        {
            WriteChunks(factory, cache, jobs, memoryGate, ct);
        }
        finally
        {
            // The chunks written before one failed are kept for the next build, with the IDs their animations got
            cache.Save();
            factory.AnimationIds.Save();
            // Chunk folders only held their chunk's own assets, levels are written next to them
            foreach (var directory in Enumerable.Reverse(createdDirectories).Where(directory => !System.IO.Directory.EnumerateFileSystemEntries(directory).Any()))
            {
                System.IO.Directory.Delete(directory);
            }
        }

        Log.WriteLine($"Finished writing Levels in {phaseTimer.Elapsed}");
        foreach (var globalFolder in new[] { "Extras", "Language" })
        {
            Log.WriteLine($"Writing {globalFolder}...");
            phaseTimer.Restart();
            WriteGlobalFolder(factory, cache, globalPackage, globalFolder, filesPath, ref totalGlobals, ref currentGlobalsCount, ct);
            Log.WriteLine($"Finished writing {globalFolder} in {phaseTimer.Elapsed}");
        }

        ct.ThrowIfCancellationRequested();
        Log.WriteLine("Writing Startup...");
        phaseTimer.Restart();
        var startupPath = System.IO.Path.Combine(filesPath, "Startup");
        BuildChunk(factory, cache, DefaultChunkOf(platform), startupPath, true, platform);
        cache.Save();
        // Every chunk of the version is built, the IDs of the animations none of them has anymore can be given to others. Chunks the profile
        // left out keep the files they had, which a cache that was reset knows nothing of
        if (!cache.IsReset || excludedChunks.Count == 0)
        {
            factory.AnimationIds.KeepOnly(cache.RecordedAnimations(ownChunks));
        }

        factory.AnimationIds.Save();
        WriteStartupFiles(factory, cache, globalPackage, startupPath, ref totalGlobals, ref currentGlobalsCount, ct);
        cache.Save();

        Log.WriteLine($"Finished writing Startup in {phaseTimer.Elapsed}");
        phaseTimer.Restart();
        try
        {
            TT_Lab.Assets.Cutscenes.CutsceneFiles.Write(this, platform, factory, cache, filesPath, ct);
        }
        finally
        {
            cache.Save();
        }

        Log.WriteLine($"Finished writing the cutscenes in {phaseTimer.Elapsed}");
        Log.WriteLine("Finished writing main archive files!");
    }

    /// <summary>
    /// Writes the version's files the game reads besides its levels, but for the Extras menu's pictures: the language's files, the default
    /// chunk, the startup's other files and the cutscenes. Playing a chunk builds them with it, the game reads the default chunk and the startup's files
    /// only as it boots
    /// </summary>
    internal void PackStartupAndLanguage(GamePlatform platform, ITwinItemFactory factory)
    {
        using var givenIds = ModIds.Remap(this, platform).Use();
        var globalPackage = GetGlobalPackage(platform);
        factory.GlobalPackage = globalPackage;
        var filesPath = GetBuildFilesPath(platform);
        var run = StartRun(factory, platform, filesPath);
        var cache = LoadCache(factory, run);
        ForgetAnimationsNoChunkHas(cache, factory.AnimationIds);
        UInt32 total = 0;
        UInt32 written = 0;
        var succeeded = false;
        try
        {
            BuildSteps.Starting(run);
            WriteGlobalFolder(factory, cache, globalPackage, "Language", filesPath, ref total, ref written);
            var startupPath = System.IO.Path.Combine(filesPath, "Startup");
            BuildChunk(factory, cache, DefaultChunkOf(platform), startupPath, true, platform);
            WriteStartupFiles(factory, cache, globalPackage, startupPath, ref total, ref written);
            // The game reads a cutscene's parts when a script queues it, whichever chunk plays
            TT_Lab.Assets.Cutscenes.CutsceneFiles.Write(this, platform, factory, cache, filesPath);
            succeeded = true;
        }
        finally
        {
            cache.Save();
            factory.AnimationIds.Save();
            BuildSteps.Finished(run, succeeded);
        }
    }

    /// <summary>
    /// The version's default chunk, which the game reads once as it boots
    /// </summary>
    internal LevelChunk DefaultChunkOf(GamePlatform platform)
    {
        var chunk = StartupFoldersOf(GetGlobalPackage(platform)).Select(folder => folder.FindChild<LevelChunk>("default")).First(uri => uri != LabURI.Empty);
        return AssetManager.GetAsset<LevelChunk>(chunk);
    }

    // Startup and startup are one folder on Windows and in projects made since its folder is made first, projects made on Linux before have
    // one of each
    private List<Folder> StartupFoldersOf(Package globalPackage)
    {
        return globalPackage.GetPackageFolder().Children.Select(AssetManager.GetAsset).OfType<Folder>()
            .Where(folder => folder.Name.Equals("Startup", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    // A folder of the global package, written into the build's folder of its name
    private void WriteGlobalFolder(ITwinItemFactory factory, BuildCache cache, Package globalPackage, string name, string filesPath, ref UInt32 total, ref UInt32 current,
        CancellationToken ct = default)
    {
        var folderUri = globalPackage.GetPackageFolder().FindChild<Folder>(name);
        if (folderUri == LabURI.Empty)
        {
            return;
        }

        var directory = System.IO.Path.Combine(filesPath, name);
        System.IO.Directory.CreateDirectory(directory);
        ResolveGlobalAssets(factory, cache, AssetManager.GetAsset<Folder>(folderUri).Children, directory, ref total, ref current, ct);
    }

    // Startup's files but the default chunk. They were always exported right after the default chunk, which leaves the factory resolving for it
    private void WriteStartupFiles(ITwinItemFactory factory, BuildCache cache, Package globalPackage, string startupPath, ref UInt32 total, ref UInt32 current,
        CancellationToken ct = default)
    {
        factory.IsDefaultResolution = true;
        System.IO.Directory.CreateDirectory(startupPath);
        var files = StartupFoldersOf(globalPackage).SelectMany(folder => folder.Children).Where(e => !e.GetUri().EndsWith("/default")).ToList();
        ResolveGlobalAssets(factory, cache, files, startupPath, ref total, ref current, ct);
    }

    /// <summary>
    /// Puts the Xbox game together in the build folder (<see cref="GetXboxGamePath"/>) of the disc's files and the ones the last build wrote,
    /// and makes its image
    /// </summary>
    internal void CreateXboxGame()
    {
        if (string.IsNullOrEmpty(DiscContentPathXbox) || !System.IO.Directory.Exists(DiscContentPathXbox))
        {
            Log.WriteLine("The Xbox disc content wasn't found, the game can't be put together", Log.LogType.Error);
            return;
        }

        WriteXboxImage(DiscContentPathXbox, GetBuildFilesPath(GamePlatform.Xbox), GetXboxGamePath(), System.IO.Path.Combine(ProjectPath, "build", "image", $"{Name} (Xbox).iso"));
    }

    internal string GetXboxGamePath() => System.IO.Path.Combine(ProjectPath, "build", "xbox", "game");

    /// <summary>
    /// Where the PS2 version's disc is put together for its image: the disc folder stays the game's
    /// </summary>
    internal string GetPs2StagingPath() => System.IO.Path.Combine(ProjectPath, "build", "ps2", "disc");

    /// <summary>
    /// Packs the last build's files into the PS2 version's archive and makes its image, staged in <see cref="GetPs2StagingPath"/>: with
    /// engine sources the engine is built first and its executable goes on the disc
    /// </summary>
    internal void CreatePs2ArchivesAndIso()
    {
        if (!HasPs2DiscContent())
        {
            return;
        }

        // Before the engine's build, which takes its time
        var archivesFolder = GetBuildFilesPath(GamePlatform.PS2);
        if (!System.IO.Directory.Exists(archivesFolder))
        {
            throw NoBuiltFiles(archivesFolder);
        }

        CreatePs2Image(Tools.Engine.EngineExecutable.For(this));
    }

    private void CreatePs2Image(IReadOnlyDictionary<string, string> replacements)
    {
        if (HasPs2DiscContent())
        {
            WritePs2Image(DiscContentPathPS2, GetBuildFilesPath(GamePlatform.PS2), GetPs2StagingPath(), System.IO.Path.Combine(ProjectPath, "build", "image", $"{Name}.iso"),
                replacements);
        }
    }

    private static System.IO.DirectoryNotFoundException NoBuiltFiles(string archivesFolder)
    {
        return new System.IO.DirectoryNotFoundException($"There are no built files in {archivesFolder} to pack, the PS2 version has to be built first");
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(DiscContentPathPS2))]
    private bool HasPs2DiscContent()
    {
        if (!string.IsNullOrEmpty(DiscContentPathPS2) && System.IO.Directory.Exists(DiscContentPathPS2))
        {
            return true;
        }

        Log.WriteLine("The PS2 disc content wasn't found, the image can't be made", Log.LogType.Error);
        return false;
    }

    // The folders a PS2 archive (Crash6/Crash.BH and BD) is read from, the newest first: the one the last build made, in its staging folder,
    // then the game's own in the disc folder
    internal IReadOnlyList<string> Ps2ArchiveFolders()
    {
        return string.IsNullOrEmpty(DiscContentPathPS2) ? [GetPs2StagingPath()] : [GetPs2StagingPath(), DiscContentPathPS2];
    }

    // The folder of the newest PS2 archive there is, the last build's or the game's own: the disc folder when neither is there
    internal string? Ps2ArchiveFolder() => Ps2ArchiveFolders().FirstOrDefault(DiscArchive.IsIn) ?? DiscContentPathPS2;

    /// <summary>
    /// Makes the PS2 version's disc image of the disc's files with the archive of the build's files (<paramref name="archivesFolder"/>,
    /// Crash6/Crash.BH and BD in the disc's case) and the replacements (a path on the disc to the file put there) in their place, put
    /// together in <paramref name="stagingFolder"/>, the disc's executable with the recorded cutscenes' fixes when the build has cutscenes
    /// and nothing replaces it (<see cref="Tools.Pcsx2.CutscenePatch.ForImage"/>). The disc's folder isn't written
    /// </summary>
    internal void WritePs2Image(string discFolder, string archivesFolder, string stagingFolder, string imagePath, IReadOnlyDictionary<string, string>? replacements = null,
        CancellationToken ct = default)
    {
        if (!System.IO.Directory.Exists(archivesFolder))
        {
            throw NoBuiltFiles(archivesFolder);
        }

        var phaseTimer = Stopwatch.StartNew();
        var header = OnDisc(discFolder, "Crash6/Crash.BH");
        var data = OnDisc(discFolder, "Crash6/Crash.BD");
        // A build with recorded cutscenes plays them with the retail executable's fixes, unless an engine's executable takes its place
        replacements = Tools.Pcsx2.CutscenePatch.ForImage(discFolder, archivesFolder, stagingFolder, replacements);
        var replaced = replacements.Select(replacement => (Path: OnDisc(discFolder, replacement.Key), File: replacement.Value)).ToList();
        // Before the archive and the image, which take their time
        var missing = replaced.FirstOrDefault(replacement => !System.IO.File.Exists(replacement.File));
        if (missing.File != null)
        {
            throw new System.IO.FileNotFoundException($"{missing.File} isn't there to be put in place of {missing.Path}", missing.File);
        }

        CheckImageReplaceable(imagePath);

        Log.WriteLine("Putting the PS2 disc together...");
        var staged = DiscStaging.Sync(discFolder, stagingFolder, [header, data, ..replaced.Select(replacement => replacement.Path)], ct);
        Log.WriteLine($"Linked {staged.Linked} files of the disc, copied {staged.Copied} and removed {staged.Removed} in {phaseTimer.Elapsed}");

        phaseTimer.Restart();
        Log.WriteLine("Packing into BD/BH archives...");
        // The header is moved in last, once the files it tells of are in
        DiscStaging.Write(stagingFolder, header, bh => DiscStaging.Write(stagingFolder, data, bd => PS2BD.WriteArchive(archivesFolder, bh, bd)));
        foreach (var (path, file) in replaced)
        {
            DiscStaging.Replace(stagingFolder, path, file);
        }

        Log.WriteLine($"Finished packing the archives in {phaseTimer.Elapsed}");
        ct.ThrowIfCancellationRequested();
        BuildSteps.RunImageStaging(this, GamePlatform.PS2, stagingFolder);
        phaseTimer.Restart();
        Log.WriteLine("Creating PS2 ISO image...");
        WriteImage(imagePath, image => MakePs2Image(stagingFolder, image), ct);
        Log.WriteLine($"Finished creating the ISO in {phaseTimer.Elapsed}! Check the {System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(imagePath))} folder!");
    }

    /// <summary>
    /// Puts the Xbox version's game together in <paramref name="stagingFolder"/> of the disc's files and the build's
    /// (<paramref name="filesFolder"/>, laid out like the disc) in place of theirs, the disc's default.xbe with the recorded cutscenes' fixes
    /// when the build has cutscenes (<see cref="Tools.Xbox.XboxCutscenePatch.ForImage"/>), and makes its disc image. The disc's folder isn't
    /// written
    /// </summary>
    internal void WriteXboxImage(string discFolder, string filesFolder, string stagingFolder, string imagePath, CancellationToken ct = default)
    {
        CheckImageReplaceable(imagePath);
        var phaseTimer = Stopwatch.StartNew();
        Log.WriteLine("Putting the Xbox game together...");
        // The Xbox's file system doesn't tell names apart by case, a built file takes the place of the disc's of its name in any case
        var built = System.IO.Directory.Exists(filesFolder)
            ? System.IO.Directory.EnumerateFiles(filesFolder, "*", System.IO.SearchOption.AllDirectories)
                .Select(file => (Path: OnDisc(discFolder, System.IO.Path.GetRelativePath(filesFolder, file)), File: file)).ToList()
            : [];
        // A build with recorded cutscenes plays them with the retail executable's fixes
        if (Tools.Xbox.XboxCutscenePatch.ForImage(discFolder, filesFolder, stagingFolder) is { } executable)
        {
            built.Add((OnDisc(discFolder, executable.DiscPath), executable.File));
        }

        var staged = DiscStaging.Sync(discFolder, stagingFolder, built.Select(file => file.Path).ToList(), ct);
        var replaced = 0;
        foreach (var (path, file) in built)
        {
            ct.ThrowIfCancellationRequested();
            replaced += DiscStaging.Replace(stagingFolder, path, file) ? 1 : 0;
        }

        Log.WriteLine($"Linked {staged.Linked} files of the disc, copied {staged.Copied}, removed {staged.Removed} and put {replaced} built files in place in {phaseTimer.Elapsed}. The game is in {stagingFolder}");

        ct.ThrowIfCancellationRequested();
        BuildSteps.RunImageStaging(this, GamePlatform.Xbox, stagingFolder);
        phaseTimer.Restart();
        Log.WriteLine("Creating Xbox ISO image...");
        var reported = new ProgressTenths();
        WriteImage(imagePath, image => XboxImageMaker.Make(stagingFolder, image, progress =>
        {
            ct.ThrowIfCancellationRequested();
            reported.Report(progress);
        }), ct);
        Log.WriteLine($"Finished creating the ISO in {phaseTimer.Elapsed}! Check the {System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(imagePath))} folder!");
    }

    // The path of a file of the disc in the disc's own case, folder by folder as far as the disc has them
    private static string OnDisc(string discFolder, string path) => System.IO.Path.GetRelativePath(discFolder, DiscStaging.PathFor(discFolder, path));

    // The image is written next to where it goes and moved there once it's whole: the last one stays until then. Linux puts it in place of an
    // image PCSX2 plays, which goes on reading its own; Windows doesn't while a program has it open (PCSX2 shares no deletion), so a made
    // image that can't take its place is kept for the user to put there
    private static void WriteImage(string imagePath, Action<string> make, CancellationToken ct)
    {
        var image = System.IO.Path.GetFullPath(imagePath);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(image)!);
        var part = image + ".part";
        try
        {
            make(part);
            ct.ThrowIfCancellationRequested();
        }
        catch
        {
            try
            {
                System.IO.File.Delete(part);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"{part} couldn't be deleted: {ex.Message}", Log.LogType.Warning);
            }

            throw;
        }

        try
        {
            System.IO.File.Move(part, image, true);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            throw new System.IO.IOException($"The image is made, as {part}, but it couldn't take the place of {image} ({ex.Message}): close what has it open and put it there", ex);
        }
    }

    // Windows doesn't put a file in place of one another program has open (PCSX2 playing the image): found out before the image takes its time
    private static void CheckImageReplaceable(string imagePath)
    {
        var image = System.IO.Path.GetFullPath(imagePath);
        if (!OperatingSystem.IsWindows() || !System.IO.File.Exists(image))
        {
            return;
        }

        try
        {
            // Opened for writing and closed, nothing written
            new System.IO.FileStream(image, System.IO.FileMode.Open, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete).Dispose();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            throw new System.IO.IOException($"{image} can't be made again, nothing can take its place ({ex.Message}): is it open in another program, an emulator playing it?", ex);
        }
    }

    // Writes the PS2 image of a folder: PS2ImageMaker's native packer, which tests stand in for (their output has no native libraries)
    internal Action<string, string> MakePs2Image { get; set; } = MakePs2ImageNatively;

    // An image growing past what the folder's files make stops with an error (Ps2ImagePacker)
    private static void MakePs2ImageNatively(string folder, string imagePath)
    {
        var reported = new ProgressTenths();
        Ps2ImagePacker.Native.Pack(folder, imagePath, progress => reported.Report(progress));
    }

    // Every tenth of the way is enough to see it moving
    private sealed class ProgressTenths
    {
        private int _reported;

        public void Report(double progress)
        {
            var tenth = (Int32)(progress * 10);
            if (tenth > _reported)
            {
                _reported = tenth;
                Log.WriteLine($"ISO creating progress {progress * 100:F0}%...");
            }
        }
    }

    // Writes the assets' files into the directory, a folder's into a directory of its own in it
    internal void ResolveGlobalAssets(ITwinItemFactory factory, BuildCache cache, List<LabURI> assets, string directory, ref UInt32 totalGlobals, ref UInt32 currentGlobalsCount,
        CancellationToken ct = default)
    {
        var assetManager = AssetManager.Get();
        totalGlobals += (UInt32)assets.Select(assetManager.GetAsset).Count(a => a is not Folder && !a.SkipExport);
        foreach (var item in assets)
        {
            ct.ThrowIfCancellationRequested();
            var asset = assetManager.GetAsset(item);
            // Assets embedded in others (a PSM's PTCs) are written by their owner
            if (asset is not Folder && asset.SkipExport)
            {
                continue;
            }

            if (asset is not Folder folder)
            {
                currentGlobalsCount++;
                var output = System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, asset.ExportFileName));
                factory.Run?.Wrote([output]);
                var cacheKey = $"file:{asset.URI}";
                if (cache.IsUpToDate(cacheKey, [output]))
                {
                    Log.WriteLine($"({currentGlobalsCount}/{totalGlobals}) {asset.Name} didn't change since the last build, keeping it", Log.LogType.Debug);
                    continue;
                }

                Log.WriteLine($"Writing ({currentGlobalsCount}/{totalGlobals}) {asset.Name}...");
                var accessedAssets = new System.Collections.Concurrent.ConcurrentDictionary<IAsset, byte>();
                accessedAssets.TryAdd(asset, 0);
                using (assetManager.RecordAccessedAssets(accessedAssets))
                using (new AssetDataScope())
                using (new RetailIds().Use())
                {
                    try
                    {
                        asset.ExportToFile(factory, directory);
                    }
                    catch (Exception ex) when (ex is not BuildException)
                    {
                        throw new BuildException(asset.Name, ex);
                    }
                }

                cache.Record(cacheKey, accessedAssets.Keys, [output]);
                continue;
            }

            if (asset.Name == "PSM" || asset.Name.Contains("ptc") || asset.Name.Contains("Playstation font") || asset.Name.Contains("SoundEffect"))
            {
                continue;
            }

            var subdirectory = System.IO.Path.Combine(directory, asset.Name);
            System.IO.Directory.CreateDirectory(subdirectory);
            ResolveGlobalAssets(factory, cache, folder.Children, subdirectory, ref totalGlobals, ref currentGlobalsCount, ct);
        }
    }

    // What the build folder has that the build neither wrote nor kept goes, with the folders that leaves empty: the files of chunks the project
    // doesn't have any more, which the PS2 archive would be made of and the Xbox game would take in place of the disc's
    private static void RemoveStaleFiles(BuildRun run)
    {
        var folder = System.IO.Path.GetFullPath(run.FilesFolder);
        var stale = System.IO.Directory.EnumerateFiles(folder, "*", System.IO.SearchOption.AllDirectories).Where(file => !run.HasWritten(file)).ToList();
        foreach (var file in stale)
        {
            System.IO.File.Delete(file);
            Log.WriteLine($"Took {System.IO.Path.GetRelativePath(folder, file)} out of the build, nothing of the project writes it", Log.LogType.Debug);
            // The build folder's own folders (Levels, Startup) stay, a folder below them goes once it's empty
            var directory = System.IO.Path.GetDirectoryName(file)!;
            while (System.IO.Path.GetDirectoryName(directory) is { } parent && parent.Length > folder.Length && !System.IO.Directory.EnumerateFileSystemEntries(directory).Any())
            {
                System.IO.Directory.Delete(directory);
                directory = parent;
            }
        }

        if (stale.Count > 0)
        {
            Log.WriteLine($"Took {stale.Count} files out of the build that nothing of the project writes any more");
        }
    }

    // The levels folders at the root of the version's enabled packages, the other version's chunks are built for it. The project's own
    // package's after the ones it depends on: chunks are made in the levels folder of any package, and the ones made in it were never built
    internal List<Folder> GetLevelsFolders(GamePlatform platform)
    {
        return (from package in BuiltPackages(platform)
                let folder = package.GetPackageFolder().Children.Where(AssetManager.DoesAssetExist).Select(AssetManager.GetAsset).OfType<Folder>()
                    .FirstOrDefault(child => child.Alias == Folder.LevelsFolderName)
                where folder != null
                select folder).ToList();
    }

    /// <summary>
    /// The packages a build of the version takes, in its order: the ones the project's own package depends on and that one, enabled, of the
    /// version. Their levels are built (<see cref="GetLevelsFolders"/>) and their cutscenes
    /// </summary>
    internal List<Package> BuiltPackages(GamePlatform platform)
    {
        return (from packageUri in BasePackage.Dependencies.Append(BasePackage.URI).Distinct()
                where GetPlatform(packageUri) == platform
                let package = AssetManager.GetAsset<Package>(packageUri)
                where package.Enabled
                select package).ToList();
    }

    // The chunks that changed since the last build with the files they're written to (jobs), and every chunk the build has by its cache key
    // (collected). A level is written next to its chunk's folder
    private void CollectChunks(BuildRun run, BuildCache cache, Folder currentFolder, string directory, GamePlatform platform, List<(LevelChunk Chunk, string[] Outputs)> jobs,
        List<string> createdDirectories, LeftOutChunks leftOut, ISet<string> claimedOutputs, ISet<string> collected)
    {
        foreach (var item in currentFolder.Children)
        {
            var asset = AssetManager.GetAsset(item);
            if (asset is LevelChunk chunk)
            {
                var outputs = GetChunkOutputs(chunk, System.IO.Path.GetDirectoryName(directory)!, false, platform);
                // The game has one file for a path, two packages' chunks at it would be written over each other
                if (!claimedOutputs.Add(outputs[0]))
                {
                    Log.WriteLine($"{chunk.Alias} of {AssetManager.GetAsset(chunk.Package).Name} is at the same place as a chunk of another package, only the first one is built",
                        Log.LogType.Warning);
                    break;
                }

                run.Wrote(outputs);
                collected.Add($"chunk:{chunk.URI}");
                if (leftOut.Contains(chunk))
                {
                    if (!leftOut.Keep(chunk, outputs))
                    {
                        jobs.Add((chunk, outputs));
                    }
                }
                else if (cache.IsUpToDate($"chunk:{chunk.URI}", outputs))
                {
                    Log.WriteLine($"{chunk.Alias} didn't change since the last build, keeping it");
                }
                else
                {
                    jobs.Add((chunk, outputs));
                }

                // Only one level chunk file can exist per folder
                break;
            }

            if (asset is Folder innerFolder)
            {
                var innerDirectory = System.IO.Path.Combine(directory, innerFolder.Name);
                System.IO.Directory.CreateDirectory(innerDirectory);
                createdDirectories.Add(innerDirectory);
                CollectChunks(run, cache, innerFolder, innerDirectory, platform, jobs, createdDirectories, leftOut, claimedOutputs, collected);
            }
        }
    }

    // Chunks a build profile leaves out aren't written. The Xbox game takes the disc's files of the ones the build folder doesn't have,
    // the PS2 archive is made of the build folder alone, so a left out chunk that was never built gets its files from the first of the
    // archives that has them (Ps2ArchiveFolders: the last build's, then the game's own) and is only written when none has them
    internal sealed class LeftOutChunks(IReadOnlySet<LabURI> excluded, GamePlatform platform, string filesPath, IReadOnlyList<string> archiveFolders)
    {
        private List<DiscArchive>? _archives;

        public bool Contains(LevelChunk chunk) => excluded.Contains(chunk.URI);

        // Whether the chunk's files are taken care of, false when it has to be written
        public bool Keep(LevelChunk chunk, string[] outputs)
        {
            if (platform == GamePlatform.Xbox || outputs.All(System.IO.File.Exists))
            {
                Log.WriteLine($"{chunk.Alias} is left out by the build profile, keeping its files");
                return true;
            }

            _archives ??= archiveFolders.Select(DiscArchive.Open).OfType<DiscArchive>().ToList();
            var files = outputs.Select(output => (System.IO.Path.GetRelativePath(filesPath, output), output)).ToList();
            if (_archives.FirstOrDefault(archive => archive.TryCopy(files)) is { } source)
            {
                Log.WriteLine($"{chunk.Alias} is left out by the build profile and was never built, taking its files from {source.DataPath}");
                return true;
            }

            Log.WriteLine($"{chunk.Alias} is left out by the build profile but neither the build nor an archive has it, writing it so the archive has it");
            return false;
        }
    }

    // Chunks build in parallel while the build stays within its memory budget, only writing their files waits on the disk. Cancelled, the
    // chunks started are finished and no other starts
    private void WriteChunks(ITwinItemFactory factory, BuildCache cache, List<(LevelChunk Chunk, string[] Outputs)> jobs, MemoryGate gate, CancellationToken ct)
    {
        var started = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct };
        // Chunks take them one at a time, the heavy ones would otherwise end up waiting behind each other
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(jobs, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), options, job =>
        {
            gate.Enter();
            try
            {
                Log.WriteLine($"Level ({Interlocked.Increment(ref started)}/{jobs.Count}) {job.Chunk.Name}...");
                WriteChunk(factory, cache, job.Chunk, job.Outputs, false);
            }
            finally
            {
                gate.Exit();
            }
        });
    }
}