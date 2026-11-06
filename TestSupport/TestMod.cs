using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Project;

namespace TT_Lab.Tests.Support;

/// <summary>
/// A mod made up in a test project, laid out the way extracting its package (.ttmod) lays it out. Its packages (its own, the mod's ID, then
/// &lt;id&gt;.&lt;name&gt;) are made as the project's for the test to put assets in, and its overrides of other packages' assets are added
/// as values; <see cref="Install"/> writes the project, moves the packages into the project's mods folder (mods/&lt;id&gt;) with the
/// overrides and the manifest and lists the mod in the project's file, <see cref="Pack"/> zips that folder into a mod package
/// </summary>
public sealed class TestMod
{
    // A release record of the PS2 PAL release whose files are made up: what a mod installs on in a test where the disc doesn't matter
    internal static readonly ReleaseRecord Ps2Pal = new("PS2", DiscRelease.Ps2Pal101, "PS2 PAL 1.01", "SLES_525.68", new string('a', 64), new string('b', 64));

    private readonly TestProject _project;
    private readonly List<(LabURI Asset, Type Type, OverrideDelta Delta, string? DataFile, byte[]? Data)> _overrides = [];
    private readonly List<(LabURI Chunk, LabURI Asset, Type Type, OverrideDelta Delta)> _chunkEntries = [];
    private readonly List<(LabURI Chunk, Func<string, AddedElement> Element)> _chunkAdditions = [];

    public TestMod(TestProject project, string id, params string[] packages)
    {
        _project = project;
        Id = id;
        Packages = [id, ..packages.Select(package => $"{id}.{package}")];
        foreach (var name in Packages)
        {
            var package = new Package(name);
            package.RegenerateLinks();
            // The mod's own package was its author's project's, which depends on the game's packages; the others on the PS2 version's
            var dependencies = name == id ? RetailPackages.Names.Select(retail => new LabURI($"res://{retail}")) : [RetailPackages.UriOf(TT_Lab.Project.Project.GamePlatform.PS2, false)];
            foreach (var dependency in dependencies)
            {
                package.AddDependency(dependency);
            }

            project.AssetManager.AddAsset(package);
            project.Project.BasePackage.AddDependency(package.URI);
        }
    }

    public string Id { get; }

    public IReadOnlyList<string> Packages { get; }

    public string Version { get; set; } = "1.0.0";

    internal IReadOnlyList<ModDependency> Dependencies { get; set; } = [];

    internal IReadOnlyList<ReleaseRecord> Releases { get; set; } = [Ps2Pal];

    // The variation the author's project gave what it made, its package's ID
    public string? NewAssetVariation { get; set; }

    // The SHA-256 the project's file lists the mod's package by
    public string Sha256 { get; set; } = new('c', 64);

    internal EngineManifest? Engine { get; set; }

    // The plugins its manifest says it carries (their parts aren't written, nothing loads them)
    internal IReadOnlyList<ModPlugin> Plugins { get; set; } = [];

    // The package's entries outside its packages (the engine's files), written into the mod's folder and packed with it
    public Dictionary<string, byte[]> Entries { get; } = new(StringComparer.Ordinal);

    internal ModManifest Manifest => new()
    {
        Id = Id,
        Name = $"Mod {Id}",
        Version = Version,
        Authors = ["Tester"],
        Exported = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero),
        NewAssetVariation = NewAssetVariation,
        Packages = Packages,
        Releases = Releases,
        Dependencies = Dependencies,
        Plugins = Plugins,
        Engine = Engine
    };

    /// <summary>
    /// One of the mod's packages: its own without a name
    /// </summary>
    public Package Package(string? name = null) => _project.AssetManager.GetAsset<Package>(new LabURI($"res://{(name == null ? Id : $"{Id}.{name}")}"));

    /// <summary>
    /// The mod's override of another package's asset (the game's, a mod's it depends on), and the data file in place of the asset's
    /// </summary>
    internal TestMod Override(LabURI asset, Type type, OverrideDelta delta, string? dataFile = null, byte[]? data = null)
    {
        _overrides.Add((asset, type, delta, dataFile, data));
        return this;
    }

    /// <summary>
    /// The mod's override of an asset the chunk's file keeps, an entry of its override of the chunk
    /// </summary>
    internal TestMod OverrideInChunk(LabURI chunk, LabURI asset, Type type, OverrideDelta delta)
    {
        _chunkEntries.Add((chunk, asset, type, delta));
        return this;
    }

    /// <summary>
    /// What the mod adds to the chunk, an element of its override of the chunk: made of the mod's own package's URI
    /// </summary>
    internal TestMod AddToChunk(LabURI chunk, Func<string, AddedElement> element)
    {
        _chunkAdditions.Add((chunk, element));
        return this;
    }

    /// <summary>
    /// The mod's folder once it's installed in the project
    /// </summary>
    public string Root => Path.Combine(_project.Project.ProjectPath, TT_Lab.Project.Project.ModsFolder, Id);

    /// <summary>
    /// Writes the project (its packages the way unpacking writes them), moves the mod's packages into its folder of the project's mods
    /// folder with its overrides and manifest, and lists it last in the project's file. The project is to be opened again to read it
    /// </summary>
    public string Install()
    {
        InstallAll(this);
        return Root;
    }

    /// <summary>
    /// Installs the mods the way <see cref="Install"/> does, the project written once before any of them moves: until the project is opened
    /// again its assets of a mod moved are still where they were written, and writing the project again wrote them back there
    /// </summary>
    public static void InstallAll(params TestMod[] mods)
    {
        if (mods.Length == 0)
        {
            return;
        }

        var project = mods[0]._project;
        project.WriteRetail();
        foreach (var mod in mods)
        {
            mod.MoveIntoModsFolder();
        }

        project.Project.BasePackage.Serialize();
    }

    private void MoveIntoModsFolder()
    {
        var root = Root;
        foreach (var package in Packages)
        {
            var destination = Path.Combine(root, "assets", package);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Directory.Move(Path.Combine(_project.AssetsPath, package), destination);
        }

        WriteOverrides(root);
        foreach (var (entry, content) in Entries)
        {
            var file = Path.Combine(root, entry.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, content);
        }

        File.WriteAllBytes(Path.Combine(root, ModManifest.FileName), Manifest.ToBytes());
        _project.Project.Mods = [.._project.Project.Mods, new ProjectMod(Id, Version, Sha256)];
    }

    /// <summary>
    /// A mod package of the installed mod's folder, its files as the folder has them
    /// </summary>
    public string Pack(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var file = File.Create(path))
        using (var writer = new ModPackageWriter(file, Manifest))
        {
            foreach (var entry in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var name = Path.GetRelativePath(Root, entry).Replace('\\', '/');
                if (name != ModManifest.FileName)
                {
                    writer.AddFile(name, entry);
                }
            }

            writer.Finish();
        }

        return path;
    }

    /// <summary>
    /// A mod package of the mod made up in the project (<see cref="Install"/>, its folder changed first when asked, then <see cref="Pack"/>), and
    /// the mod taken out of the project again: its folder, its assets, its place in the project's file and its own package's dependencies. What
    /// a test adds to the project then, once the project is opened again
    /// </summary>
    public string PackAndTakeOut(string path, Action<string>? change = null)
    {
        Install();
        change?.Invoke(Root);
        var package = Pack(path);
        Directory.Delete(Root, true);
        var project = _project.Project;
        project.Mods = project.Mods.Where(listed => listed.Id != Id).ToList();
        var packages = Packages.Select(name => new LabURI($"res://{name}")).ToHashSet();
        foreach (var asset in project.AssetManager.GetAssets().Where(asset => packages.Contains(asset.Package) || packages.Contains(asset.URI)).ToList())
        {
            project.AssetManager.RemoveAsset(asset);
        }

        foreach (var name in packages)
        {
            project.BasePackage.RemoveDependency(name);
        }

        project.BasePackage.Serialize();
        project.WriteProjectFile();
        return package;
    }

    private void WriteOverrides(string root)
    {
        var layer = new OverrideLayer(Id, new LabURI($"res://{Id}"), Path.Combine(root, "assets", Id), false);
        foreach (var (asset, type, delta, dataFile, data) in _overrides)
        {
            var path = OverrideStore.PathOf(layer, asset);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            OverrideReplacement? replacement = null;
            if (dataFile != null && data != null)
            {
                File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(path)!, dataFile), data);
                replacement = new OverrideReplacement(dataFile, new string('d', 64));
            }

            new OverrideFile { Asset = asset, Type = TypeKeys.KeyOf(type), Delta = delta, Data = replacement }.Write(path);
        }

        foreach (var chunk in _chunkEntries.Select(entry => entry.Chunk).Concat(_chunkAdditions.Select(addition => addition.Chunk)).Distinct())
        {
            var file = new OverrideFile { Asset = chunk, Type = TypeKeys.KeyOf(typeof(LevelChunk)) };
            foreach (var (_, asset, type, delta) in _chunkEntries.Where(entry => entry.Chunk == chunk))
            {
                file.Resources[asset.ToString()] = new OverrideFile { Asset = asset, Type = TypeKeys.KeyOf(type), Delta = delta };
            }

            file.Added.AddRange(_chunkAdditions.Where(addition => addition.Chunk == chunk).Select(addition => addition.Element($"res://{Id}")));
            var path = OverrideStore.PathOf(layer, chunk);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            file.Write(path);
        }
    }
}
