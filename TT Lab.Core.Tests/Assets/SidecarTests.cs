using System.Reflection;
using System.Reflection.Emit;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// What the made-up sidecar keeps: places by name, and notes kept by their IDs, which layers add to and take out of
public sealed class SideLayout
{
    public SortedDictionary<string, int> Places { get; set; } = new(StringComparer.Ordinal);

    [OverrideList(ListOverride.ByKey, Key = nameof(SideNote.Id))]
    public List<SideNote> Notes { get; set; } = [];
}

public sealed record SideNote(string Id, string Text);

// A made-up kind of asset whose data keeps a sidecar, a .side file next to its JSON data file. Asset files and overrides name an asset's type
// by its key, which TT Lab only finds among registered assemblies and outside its own namespaces: the tests register a type of their own
// deriving from it (SidecarTests.SideType)
public abstract class SideAsset : SerializableAsset
{
    public const string Extension = ".side";

    public override UInt32 Section => 0;

    internal override IReadOnlyList<string> SidecarExtensions => [Extension];

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData!.Disposed)
        {
            AssetData = new SideData(this);
            AssetData.Load(DataLoadPath);
        }

        return AssetData!;
    }
}

public sealed class SideData(IAsset owner) : AbstractAssetData(owner), ISidecarData
{
    [JsonProperty]
    public int Value { get; set; }

    // The sidecar's, not the data file's
    public SideLayout? Layout { get; set; }

    public IReadOnlyList<string> SidecarExtensions => [SideAsset.Extension];

    public JObject? WriteSidecar(string extension) => Layout == null ? null : JObject.FromObject(Layout);

    public void ReadSidecar(string extension, JObject sidecar) => Layout = sidecar.ToObject<SideLayout>() ?? throw new InvalidDataException("No layout");

    public Type SidecarRoot(string extension) => typeof(SideLayout);

    protected override void Dispose(bool disposing)
    {
    }

    public override void Import(LabURI package, string? variant, int? layoutId)
    {
    }

    public override ITwinItem Export(ITwinItemFactory factory) => throw new NotSupportedException();
}

// An asset's sidecars (IAsset.SidecarExtensions, the data's ISidecarData) are JSON files next to its data file: saved and read with the
// data, a game's asset's changes of them a delta in the project's override of it against the layers below, written in place and recorded
// in legacy mode, taken back with the override, moved, copied and deleted with the asset, in the game's manifest, and never counted for the
// build
[Collection(ProjectCollection.Name)]
public sealed class SidecarTests : IDisposable
{
    private static readonly Type SideType = MakeSideType();

    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = AssetRelocation.Ask;
    private readonly Func<AssetRelocation.NameRequest, Task<AssetRelocation.NameAnswer?>> _askName = AssetRelocation.AskName;
    private readonly Func<ProjectManager, string, IReadOnlyCollection<GamePlatform>, string, IProgress<string>, CancellationToken, Task<bool>> _unpack = LegacyConversion.Unpack;
    private TestProject? _project;
    private UInt32 _nextId = 0x40;

    public SidecarTests()
    {
        AssetRelocation.Ask = (_, _, answers) => Task.FromResult<int?>(answers.Count == 0 ? null : answers.Count - 1);
        AssetRelocation.AskName = request => Task.FromResult<AssetRelocation.NameAnswer?>(new AssetRelocation.NameAnswer(request.Suggested, true));
    }

    public void Dispose()
    {
        AssetRelocation.Ask = _ask;
        AssetRelocation.AskName = _askName;
        AssetRelocation.BeforeRewrite = null;
        LegacyConversion.Unpack = _unpack;
        LinkIndex.Current?.Stop();
        _project?.Dispose();
    }

    private static Type MakeSideType()
    {
        var name = new AssemblyName("SidecarTests.Kinds");
        var assembly = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule(name.Name!).DefineType("SidecarTesting.Side", TypeAttributes.Public | TypeAttributes.Class, typeof(SideAsset));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        var made = type.CreateType();
        TypeKeys.Register(assembly);
        return made;
    }

    private TestProject Open(bool legacy)
    {
        LinkIndex.Current?.Stop();
        _project?.Dispose();
        _project = new TestProject(legacy);
        _project.Manager.WorkableProject = true;
        return _project;
    }

    private TestProject Project => _project!;

    private OverrideStore Store => Project.Project.Overrides;

    private string OverridePath(IAsset asset) => OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), asset.URI);

    private static SideLayout Layout(params (string Name, int Place)[] places) => Layout(places, []);

    private static SideLayout Layout((string Name, int Place)[] places, SideNote[] notes)
    {
        var layout = new SideLayout { Notes = [..notes] };
        foreach (var (name, place) in places)
        {
            layout.Places[name] = place;
        }

        return layout;
    }

    private static string TextOf(SideLayout layout) => SidecarFiles.ToText(JObject.FromObject(layout));

    private Package AddPackage(string name)
    {
        var package = new Package(name);
        package.AddDependency(Project.Project.GlobalPackagePS2.URI);
        package.RegenerateUri();
        Project.AssetManager.AddAsset(package);
        Project.Project.BasePackage.AddDependency(package.URI);
        package.Serialize();
        return package;
    }

    private SideAsset AddSide(string name, int value, SideLayout? layout, Package? package = null)
    {
        var side = Project.Add((SideAsset)Activator.CreateInstance(SideType)!, name, _nextId++, package);
        side.SetData(new SideData(side) { Value = value, Layout = layout });
        return side;
    }

    private static SideData Data(IAsset asset) => asset.GetData<SideData>();

    private static void Save(SerializableAsset asset) => asset.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);

    // Every file of the game's packages by its path, with its SHA-256
    private Dictionary<string, string> RetailFiles()
    {
        return RetailPackages.Names.Select(name => Path.Combine(Project.AssetsPath, name)).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            .ToDictionary(Path.GetFullPath, FileListing.Sha256OfFile);
    }

    private static Dictionary<string, string> FilesOf(string folder)
    {
        return Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(Path.GetFullPath, FileListing.Sha256OfFile);
    }

    private static void CopyFolder(string from, string to)
    {
        if (!Directory.Exists(from))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    // What a build reads of the project's overrides counts
    private BuildCache LoadCache() => BuildCache.Load(Project.Project.ProjectPath, Project.AssetManager, Store);

    [Fact]
    public void TheSidecarIsSavedAndReadNextToTheData()
    {
        Open(legacy: false);
        var mine = AddPackage("Mine");
        var side = AddSide("Sign", 1, Layout(("B", 2), ("A", 1)), mine);

        Save(side);

        var path = side.SidecarPath(SideAsset.Extension);
        Assert.Equal(Path.GetFullPath(Path.Combine(side.FullPath, "Sign.side")), Path.GetFullPath(path));
        // Indented with a line feed, the same layout always the same bytes
        Assert.Equal(TextOf(Layout(("A", 1), ("B", 2))), File.ReadAllText(path));
        Assert.Equal(["Sign.json", "Sign.data", "Sign.side"], AssetFiles.OwnFiles(side).Select(Path.GetFileName));
        Assert.True(AssetFileStamps.IsAsRecorded(path));
        Assert.Contains(SideAsset.Extension, AssetFileKinds.Extensions);
        Assert.Equal([SideAsset.Extension], AssetFileKinds.SidecarExtensionsOf(SideType));
        Assert.True(AssetFileKinds.IsDataFile(path));

        side.UnloadData();
        var read = Data(side);
        Assert.Equal(1, read.Value);
        Assert.Equal(["A", "B"], read.Layout!.Places.Keys);

        // Data without a layout of its own leaves the file as it is
        var text = File.ReadAllText(path);
        side.SetData(new SideData(side) { Value = 2 });
        Save(side);
        Assert.Equal(text, File.ReadAllText(path));

        // A sidecar that doesn't read is told and left as it is, the data has none of it
        File.WriteAllText(path, "{ not a layout");
        side.UnloadData();
        Assert.Null(Data(side).Layout);
        Assert.Equal(2, Data(side).Value);
        Assert.Equal("{ not a layout", File.ReadAllText(path));
    }

    // Only the project's override of the game's asset is written: what its sidecar differs in from the game's, places by their names (set
    // and unset) and notes by their IDs (taken out, added), and the game's files stay as they were
    [Fact]
    public void AGamesAssetsSidecarChangesAreItsOverride()
    {
        Open(legacy: false);
        var first = new SideNote("n1", "Waits");
        var side = AddSide("Sign", 1, Layout([("A", 1), ("B", 2)], [first, new SideNote("n2", "Runs")]));
        Project.WriteRetail();
        var retail = RetailFiles();
        var told = new List<IReadOnlyCollection<IAsset>>();
        Store.LayerChanged += told.Add;
        var baseline = Store.SidecarBaseline(side, SideAsset.Extension)!.ToString(Formatting.None);

        Data(side).Layout = Layout([("A", 5), ("C", 3)], [first, new SideNote("n3", "Jumps")]);
        side.Save();

        Assert.Equal(retail, RetailFiles());
        var written = OverrideFile.Read(OverridePath(side));
        Assert.True(written.Delta.IsEmpty);
        Assert.Null(written.Data);
        var (extension, delta) = Assert.Single(written.Sidecars);
        Assert.Equal(SideAsset.Extension, extension);
        Assert.Equal(["Places.A", "Places.C"], delta.Set.Keys);
        Assert.Equal(["Places.B"], delta.Unset);
        var notes = Assert.Single(delta.Lists);
        Assert.Equal("Notes", notes.Key);
        Assert.Equal(["n2"], notes.Value.Remove);
        Assert.Equal("n3", (string)Assert.Single(notes.Value.Add)["Id"]!);
        Assert.True(Store.HasSidecarDelta(side, SideAsset.Extension));
        Assert.True(Store.HasSidecarDelta(side));
        Assert.Equal(OverrideKinds.Layout, OverrideMarks.Of(side));
        Assert.Equal("blueprint layout", OverrideMarks.Describe(OverrideKinds.Layout));
        Assert.Same(side, Assert.Single(Assert.Single(told)));
        Assert.Equal(baseline, Store.SidecarBaseline(side, SideAsset.Extension)!.ToString(Formatting.None));

        // Its values are changed apart from its layout: the data saved changes its values, the layout's changes stay
        Data(side).Value = 7;
        side.Save();
        written = OverrideFile.Read(OverridePath(side));
        Assert.Equal(["AssetData.Value"], written.Delta.Set.Keys);
        Assert.True(written.Sidecars[SideAsset.Extension].IsSameAs(delta));
        // Saved without its data, the override keeps the sidecar's changes
        side.Alias = "Big sign";
        side.Serialize();
        Assert.True(OverrideFile.Read(OverridePath(side)).Sidecars[SideAsset.Extension].IsSameAs(delta));

        // Opened again, the data reads the game's sidecar with the layers' changes
        var opened = Project.Reopen().AssetManager.GetAsset(side.URI);
        var layout = Data(opened).Layout!;
        Assert.Equal([("A", 5), ("C", 3)], layout.Places.Select(place => (place.Key, place.Value)));
        Assert.Equal(["n1", "n3"], layout.Notes.Select(note => note.Id));
        Assert.Equal(7, Data(opened).Value);

        // Put back as the game has it, the sidecar has no changes: the override keeps the others
        Data(opened).Layout = Layout([("A", 1), ("B", 2)], [first, new SideNote("n2", "Runs")]);
        ((SerializableAsset)opened).Save();
        written = OverrideFile.Read(OverridePath(opened));
        Assert.Empty(written.Sidecars);
        Assert.False(written.Delta.IsEmpty);
        Assert.False(Project.Project.Overrides.HasSidecarDelta(opened));
    }

    // A game's asset whose sidecar the game's package has none of: the override's changes are the whole sidecar
    [Fact]
    public void ASidecarTheGameHasNoneOfIsTheOverridesWhole()
    {
        Open(legacy: false);
        var side = AddSide("Sign", 1, null);
        Project.WriteRetail();
        Assert.False(File.Exists(side.SidecarPath(SideAsset.Extension)));
        Assert.Null(Store.SidecarBaseline(side, SideAsset.Extension));

        Data(side).Layout = Layout(("A", 1));
        side.Save();

        var delta = OverrideFile.Read(OverridePath(side)).Sidecars[SideAsset.Extension];
        Assert.Equal(["Notes", "Places"], delta.Set.Keys);
        Assert.False(File.Exists(side.SidecarPath(SideAsset.Extension)));
        side.UnloadData();
        Assert.Equal(["A"], Data(side).Layout!.Places.Keys);
    }

    [Fact]
    public async Task RevertingTakesTheSidecarsChangesAway()
    {
        Open(legacy: false);
        var side = AddSide("Sign", 1, Layout(("A", 1)));
        Project.WriteRetail();
        Data(side).Value = 2;
        Data(side).Layout = Layout(("A", 9));
        side.Save();
        var told = new List<IReadOnlyCollection<IAsset>>();
        Store.LayerChanged += told.Add;

        // The sidecar's changes alone: the values stay
        Assert.True(await Store.RevertSidecarAsync(side, SideAsset.Extension));
        Assert.False(await Store.RevertSidecarAsync(side, SideAsset.Extension));

        var written = OverrideFile.Read(OverridePath(side));
        Assert.Empty(written.Sidecars);
        Assert.Equal(["AssetData.Value"], written.Delta.Set.Keys);
        Assert.Same(side, Assert.Single(Assert.Single(told)));
        Assert.Equal(1, Data(side).Layout!.Places["A"]);
        Assert.Equal(2, Data(side).Value);

        // A sidecar's changes alone: taking them back takes the override away
        Data(side).Value = 1;
        Data(side).Layout = Layout(("A", 9));
        side.Save();
        Assert.Empty(OverrideFile.Read(OverridePath(side)).Delta.Set);
        Assert.True(await Store.RevertSidecarAsync(side, SideAsset.Extension));
        Assert.False(File.Exists(OverridePath(side)));

        // Reverting the override takes the sidecar's changes with it
        Data(side).Layout = Layout(("A", 9));
        side.Save();
        Assert.True(await Store.RevertAsync(side));
        Assert.False(File.Exists(OverridePath(side)));
        Assert.Equal(1, Data(side).Layout!.Places["A"]);
    }

    // In legacy mode the game's sidecar is written in place and its asset recorded once it changed, whatever writes it; outside it the write
    // guard refuses the game's sidecar
    [Fact]
    public void LegacyModeWritesTheSidecarInPlaceAndRecordsIt()
    {
        Open(legacy: true);
        var side = AddSide("Sign", 1, Layout(("A", 1)));
        var post = AddSide("Post", 1, Layout(("A", 1)));
        Project.WriteRetail();
        Assert.Empty(LegacyWrites.Of(Project.Project));

        // Unchanged, nothing's recorded
        Data(side);
        side.Save();
        Assert.Empty(LegacyWrites.Of(Project.Project));

        Data(side).Layout = Layout(("A", 2));
        side.Save();
        Assert.Equal(TextOf(Layout(("A", 2))), File.ReadAllText(side.SidecarPath(SideAsset.Extension)));
        Assert.False(File.Exists(OverridePath(side)));
        Assert.Equal([side.URI], LegacyWrites.Of(Project.Project));

        // The data saved on its own, only its sidecar changed
        Data(post).Layout = Layout(("A", 3));
        post.AssetData!.Save(Path.Combine(post.FullPath, post.Data));
        Assert.Equal([post.URI, side.URI], LegacyWrites.Of(Project.Project).OrderBy(uri => uri.ToString(), StringComparer.Ordinal));

        Project.Project.LegacyMode = false;
        Assert.Throws<ReadOnlyPackageException>(() => WriteGuard.Check(side.SidecarPath(SideAsset.Extension)));
    }

    [Fact]
    public async Task ASidecarMovesAndIsDeletedWithItsAsset()
    {
        Open(legacy: false);
        var mine = AddPackage("Mine");
        var side = AddSide("Sign", 1, Layout(("A", 1)), mine);
        Save(side);
        Project.WriteRetail();
        Project.BuildProjectTree(Path.Combine(mine.Name, "Signs"));
        var oldSidecar = side.SidecarPath(SideAsset.Extension);
        var text = File.ReadAllText(oldSidecar);

        Assert.True(await AssetRelocation.MoveAsync(side, Project.GetFolder(mine, "Signs")));

        var sidecar = side.SidecarPath(SideAsset.Extension);
        Assert.False(File.Exists(oldSidecar));
        Assert.Equal(text, File.ReadAllText(sidecar));
        Assert.Contains($"{Path.DirectorySeparatorChar}Signs{Path.DirectorySeparatorChar}", sidecar);
        side.UnloadData();
        Assert.Equal(1, Data(side).Layout!.Places["A"]);

        Assert.True(await AssetDeletion.DeleteAsync(side));
        Assert.False(File.Exists(sidecar));
    }

    // A move failing once its files moved takes the sidecar back with the rest
    [Fact]
    public async Task AMoveFailingOnTheWayPutsTheSidecarBack()
    {
        Open(legacy: false);
        var mine = AddPackage("Mine");
        var side = AddSide("Sign", 1, Layout(("A", 1)), mine);
        Save(side);
        Project.WriteRetail();
        Project.BuildProjectTree(Path.Combine(mine.Name, "Signs"));
        var files = FilesOf(Project.AssetsPath);
        AssetRelocation.BeforeRewrite = _ => throw new IOException("The disk is full");

        Assert.False(await AssetRelocation.MoveAsync(side, Project.GetFolder(mine, "Signs")));

        Assert.Equal(files, FilesOf(Project.AssetsPath));
    }

    // A copy of the game's asset has its sidecar as the layers make it, in a file of its own
    [Fact]
    public async Task ACopyHasItsOriginalsSidecarAsTheLayersMakeIt()
    {
        Open(legacy: false);
        var side = AddSide("Sign", 1, Layout(("A", 1)), Project.Project.Ps2Package);
        Project.WriteRetail();
        Project.BuildProjectTree();
        Data(side).Layout = Layout(("A", 4), ("B", 5));
        side.Save();
        var retail = RetailFiles();

        var copyFolder = Assert.IsType<Folder>(await AssetRelocation.DuplicateAsync(Project.Project.Ps2Package.GetPackageFolder()));

        var copy = (SerializableAsset)Assert.Single(Project.AssetManager.GetAssets(), asset => asset.GetType() == SideType && asset.Package == copyFolder.Package);
        Assert.Equal(retail, RetailFiles());
        Assert.Equal(TextOf(Layout(("A", 4), ("B", 5))), File.ReadAllText(copy.SidecarPath(SideAsset.Extension)));
        Assert.Null(Store.ProjectOverrideOf(copy));
    }

    // A build goes by no sidecar: neither an asset's own file nor the sidecar's changes in an override
    [Fact]
    public void TheBuildCacheGoesByNoSidecar()
    {
        Open(legacy: false);
        var mine = AddPackage("Mine");
        var own = AddSide("Own", 1, Layout(("A", 1)), mine);
        var game = AddSide("Game", 1, Layout(("A", 1)));
        Save(own);
        Project.WriteRetail();
        Data(game).Layout = Layout(("A", 2));
        game.Save();
        own.UnloadData();
        game.UnloadData();
        var output = Path.Combine(Project.Project.ProjectPath, "build", "archives", "hub.rm2");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, "built");
        const string key = "chunk:res://Test/levels/hub";
        var cache = LoadCache();
        cache.Record(key, [own, game], [output]);
        cache.Save();
        var gameHash = OverrideFile.GameHash(OverridePath(game));

        File.WriteAllText(own.SidecarPath(SideAsset.Extension), TextOf(Layout(("A", 3))));
        Data(game).Layout = Layout(("A", 3), ("B", 1));
        game.Save();
        game.UnloadData();

        Assert.Equal(gameHash, OverrideFile.GameHash(OverridePath(game)));
        Assert.True(LoadCache().IsUpToDate(key, [output]));

        Data(game).Value = 9;
        game.Save();
        game.UnloadData();
        Assert.NotEqual(gameHash, OverrideFile.GameHash(OverridePath(game)));
        Assert.False(LoadCache().IsUpToDate(key, [output]));
    }

    // An override of nothing but a sidecar is no layer of the asset for the build, made from nothing or taken away
    [Fact]
    public async Task AnOverrideOfALayoutAloneComingAndGoingKeepsTheBuildCache()
    {
        Open(legacy: false);
        var game = AddSide("Game", 1, Layout(("A", 1)));
        Project.WriteRetail();
        game.UnloadData();
        var output = Path.Combine(Project.Project.ProjectPath, "build", "archives", "hub.rm2");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, "built");
        const string key = "chunk:res://Test/levels/hub";
        var cache = LoadCache();
        cache.Record(key, [game], [output]);
        cache.Save();

        Data(game).Layout = Layout(("A", 3));
        game.Save();
        game.UnloadData();
        var written = OverrideFile.Read(OverridePath(game));
        Assert.True(written.Delta.IsEmpty);
        Assert.Null(written.Data);
        Assert.Empty(OverrideFile.GameHash(OverridePath(game)));
        Assert.True(LoadCache().IsUpToDate(key, [output]));

        Assert.True(await Store.RevertSidecarAsync(game, SideAsset.Extension));
        Assert.False(File.Exists(OverridePath(game)));
        Assert.True(LoadCache().IsUpToDate(key, [output]));

        // An override of values made from nothing does count
        Data(game).Value = 9;
        game.Save();
        game.UnloadData();
        Assert.False(LoadCache().IsUpToDate(key, [output]));
    }

    // The game's manifest lists the sidecars unpacking wrote, a sidecar changed in place is a changed file of the package
    [Fact]
    public async Task TheGamesManifestListsItsSidecars()
    {
        Open(legacy: true);
        var side = AddSide("Sign", 1, Layout(("A", 1)));
        Project.WriteRetail();
        RetailManifest.Write(Project.Project, RetailPackages.Names);

        var listed = RetailManifest.Read(RetailManifest.PathOf(Project.Project, RetailPackages.GlobalPs2))!;
        Assert.Contains("Side/Sign.side", listed.Keys);

        Data(side).Layout = Layout(("A", 2));
        side.Save();
        var differences = await RetailManifest.VerifyAsync(Project.Project, RetailPackages.GlobalPs2);
        Assert.Equal(["Side/Sign.side"], differences.Changed);
    }

    // Switching legacy mode off makes a sidecar written in place the project's override's changes of it, diffed against the fresh unpack's
    // like JSON data
    [Fact]
    public async Task LegacyConversionMakesASidecarWrittenInPlaceTheOverridesChanges()
    {
        Open(legacy: true);
        var unpacked = Path.Combine(Project.Root, "unpacked");
        // The game's packages unpacked again are what unpacking wrote of them first
        LegacyConversion.Unpack = (_, _, versions, destination, _, _) =>
        {
            foreach (var name in versions.SelectMany(version => new[] { RetailPackages.NameOf(version, true), RetailPackages.NameOf(version, false) }))
            {
                CopyFolder(Path.Combine(unpacked, name), Path.Combine(destination, "assets", name));
            }

            return Task.FromResult(true);
        };
        var side = AddSide("Sign", 1, Layout(("A", 1), ("B", 2)));
        Project.WriteRetail();
        RetailManifest.Write(Project.Project, RetailPackages.Names);
        foreach (var name in RetailPackages.Names)
        {
            CopyFolder(Path.Combine(Project.AssetsPath, name), Path.Combine(unpacked, name));
        }

        Data(side).Layout = Layout(("A", 1), ("C", 3));
        side.Save();
        Project.Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);

        Assert.True(await LegacyConversion.TurnOffAsync(Project.Manager));

        var project = (TT_Lab.Project.Project)Project.Manager.OpenedProject!;
        var opened = project.AssetManager.GetAsset(side.URI);
        var own = project.Overrides.ProjectOverrideOf(opened)!;
        Assert.Null(own.Override.Data);
        var delta = own.Override.Sidecars[SideAsset.Extension];
        Assert.Equal(["Places.C"], delta.Set.Keys);
        Assert.Equal(["Places.B"], delta.Unset);
        Assert.Equal(TextOf(Layout(("A", 1), ("B", 2))), File.ReadAllText(((SerializableAsset)opened).SidecarPath(SideAsset.Extension)));
        Assert.Equal(["A", "C"], Data(opened).Layout!.Places.Keys);
    }

    // An override file's sidecars' changes are a section of their own by extension, written in order and read back the same, and what isn't
    // a sidecar's change is refused as it's read
    [Fact]
    public void OverrideFilesKeepTheirSidecarsSection()
    {
        var delta = new OverrideDelta();
        delta.Set["Places.A"] = 1;
        var file = new OverrideFile
        {
            Asset = new LabURI("res://PS2/Side/Sign"),
            Type = "SidecarTesting.Side",
            Sidecars = { [".side"] = delta, [".empty"] = new OverrideDelta() }
        };

        var text = file.ToText();

        Assert.False(file.IsEmpty);
        Assert.True(new OverrideFile { Asset = file.Asset, Type = file.Type, Sidecars = { [".empty"] = new OverrideDelta() } }.IsEmpty);
        Assert.Contains("\"Sidecars\": {\n    \".side\": {\n      \"Set\": {\n        \"Places.A\": 1", text);
        Assert.DoesNotContain(".empty", text);
        var read = OverrideFile.Parse(text);
        Assert.Equal(text, read.ToText());
        Assert.Equal([".side"], read.Sidecars.Keys);
        Assert.Throws<InvalidDataException>(() => OverrideFile.Parse(text.Replace("\".side\"", "\"side\"")));
        Assert.Throws<InvalidDataException>(() => OverrideFile.Parse(text.Replace("\".side\"", "\".a/b\"")));
        Assert.Throws<InvalidDataException>(() => OverrideFile.Parse("{\"Format\": 1, \"Asset\": {\"_uri\": \"res://PS2/Side/Sign\"}, \"Type\": \"T\", \"Sidecars\": []}"));
    }

    // A sidecar's layers are applied like a document's, what they can't do or set over each other a conflict of the layout, the build's
    // values' conflicts apart
    [Fact]
    public void ASidecarsLayersConflictInTheLayout()
    {
        var sidecar = JObject.FromObject(Layout([("A", 1)], [new SideNote("n1", "Waits")]));
        var rules = ListRules.For(typeof(SideLayout));
        var first = new OverrideDelta();
        first.Set["Places.A"] = 2;
        var second = new OverrideDelta();
        second.Set["Places.A"] = 3;
        var removal = new ListDelta();
        removal.Remove.Add("n9");
        second.Lists["Notes"] = removal;
        var conflicts = new OverrideConflicts();

        LayerApply.ApplySidecar(sidecar, first, rules, conflicts, "first");
        LayerApply.ApplySidecar(sidecar, second, rules, conflicts, "second");
        var document = new JObject { ["Places"] = new JObject { ["A"] = 1 } };
        LayerApply.Apply(document, first, ListRules.None, conflicts, "first");

        Assert.Equal(3, (int)sidecar["Places"]!["A"]!);
        Assert.Equal([(OverrideConflictKind.MissingKey, OverrideConflictCategory.Layout), (OverrideConflictKind.Overwritten, OverrideConflictCategory.Layout)],
            conflicts.Found.Select(conflict => (conflict.Kind, conflict.Category)).Order());
        // A document's value set by one layer and a sidecar's set by another at the same path are no conflict of each other
        Assert.Equal(2, (int)document["Places"]!["A"]!);
        Assert.Equal(2, conflicts.Found.Count);
    }
}
