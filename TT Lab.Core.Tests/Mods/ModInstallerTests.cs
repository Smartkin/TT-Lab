using System.Security.Cryptography;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Overrides;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Patching;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using CollisionSurface = TT_Lab.Assets.Instance.CollisionSurface;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Mods;

// Installing mods on a release's disc into a new image: the release's cache made once, the mods extracted, put together with the game's
// packages and built, the disc put together of the cache's files and the built ones, an engine mod's executable patched, nothing the install
// reads written and the image as it was when it fails or is cancelled
[Collection(ProjectCollection.Name)]
public sealed class ModInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    private string Data => Path.Combine(_root, "Data");

    private string Library => Path.Combine(_root, "Library");

    private string Output => Path.Combine(_root, "Out", "Modded.iso");

    public void Dispose()
    {
        ProjectContext.Reset();
        if (Directory.Exists(_root))
        {
            TT_Lab.Tools.Install.ToolFolders.DeleteTree(_root);
        }
    }

    private sealed class Phases : IProgress<InstallProgress>
    {
        public List<InstallProgress> Reports { get; } = [];

        public Action<InstallProgress>? Then { get; init; }

        public void Report(InstallProgress value)
        {
            lock (Reports)
            {
                Reports.Add(value);
            }

            Then?.Invoke(value);
        }
    }

    // The mods made in an author's project of the release's game packages and packed into the library: a.base puts its text in the language
    // text's place, b.top depends on it and puts its own there. More is the test's to add to them before they're packed
    private void MakeMods(FakeRelease release, Action<TestProject, TestMod, TestMod>? more = null)
    {
        using var author = new TestProject(legacy: false);
        author.WriteRetail();
        author.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = author.Project.ProjectPath, Versions = [release.Platform], DiscFolders = new Dictionary<GamePlatform, string> { [release.Platform] = release.Folder },
            Releases = [release.Record]
        });
        author.Reopen();
        var text = author.AssetManager.GetAllAssetsOf<TextFile>().Single(file => file.FullDataPath.Replace('\\', '/').Contains("/Language/English/"));
        var first = new TestMod(author, "a.base") { Releases = [release.Record] }.Override(text.URI, typeof(TextFile), new OverrideDelta(), "Text.txt", "Base's"u8.ToArray());
        var second = new TestMod(author, "b.top") { Releases = [release.Record], Dependencies = [new ModDependency("a.base", "^1.0.0")] }
            .Override(text.URI, typeof(TextFile), new OverrideDelta(), "Text.txt", "Top's"u8.ToArray());
        more?.Invoke(author, first, second);
        TestMod.InstallAll(first, second);
        first.Pack(Path.Combine(Library, "a.base.ttmod"));
        second.Pack(Path.Combine(Library, "b.top.ttmod"));
    }

    private InstallPlan Plan(FakeRelease release, params string[] enabled)
    {
        return InstallPlan.Resolve(new InstallRequest { Library = ModLibrary.Read(Library), Enabled = enabled, Disc = new DiscIdentity(release.Detected, release.Record.DiscSha256) });
    }

    private ModInstallRequest Request(FakeRelease release, InstallPlan plan) => new() { Plan = plan, Disc = release.Folder, Output = Output, DataFolder = Data };

    // The tests' PS2 packer, PS2ImageMaker's native library being the ModManager's: an ISO 9660 image of the folder's files
    private static void MakeIso(string folder, string image)
    {
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(file => (Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'), File.ReadAllBytes(file)));
        File.WriteAllBytes(image, TinyIso.Make(files).Bytes);
    }

    private static Dictionary<string, DateTime> WriteTimes(string folder)
    {
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(file => file, File.GetLastWriteTimeUtc);
    }

    private static byte[] Read(IDiscSource disc, string path)
    {
        using var stream = disc.Open(disc.Find(path) ?? throw new FileNotFoundException(path));
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    // A file of the image's PS2 archive (Crash6/Crash.BH and BD)
    private byte[] FromArchive(IDiscSource image, string path, out IReadOnlyList<string> paths)
    {
        var folder = Path.Combine(_root, "Archive");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "Crash.BH"), Read(image, "Crash6/Crash.BH"));
        File.WriteAllBytes(Path.Combine(folder, "Crash.BD"), Read(image, "Crash6/Crash.BD"));
        var records = PS2BD.ReadRecords(Path.Combine(folder, "Crash.BH"));
        paths = records.Select(record => record.Path).ToList();
        return PS2BD.ReadFile(Path.Combine(folder, "Crash.BD"), records.Single(record => record.Path.Equals(path, StringComparison.OrdinalIgnoreCase)));
    }

    // Two mods, one depending on the other: the image's archive has the built files, the text the last mod's; the disc and the cache stay as
    // they were, and a second install builds nothing again
    [Fact]
    public async Task ModsAreInstalledOnAPs2Disc()
    {
        using var release = FakeRelease.Make();
        MakeMods(release);
        var disc = TestFolders.Files(release.Folder);
        var plan = Plan(release, "b.top");
        Assert.Null(plan.WhyNotReady);
        var phases = new Phases();
        var installer = new ModInstaller { MakePs2Image = MakeIso };

        var result = await installer.RunAsync(Request(release, plan), phases);

        Assert.Equal(Output, result.Image);
        using (var image = DiscSource.Open(Output))
        {
            Assert.Equal("Top's"u8.ToArray(), FromArchive(image, "Language\\English\\Text.txt", out var paths));
            Assert.Contains("Startup\\Default.rm2", paths);
            Assert.Contains(paths, path => path.StartsWith("Levels\\", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(File.ReadAllBytes(Path.Combine(release.Folder, release.Record.Executable)), Read(image, release.Record.Executable));
        }

        Assert.Equal([InstallPhase.Plan, InstallPhase.Release, InstallPhase.Mods, InstallPhase.Compose, InstallPhase.Checks, InstallPhase.Build, InstallPhase.Image, InstallPhase.Done],
            phases.Reports.Select(report => report.Phase).Distinct());
        var replaced = Assert.Single(result.Conflicts.Conflicts);
        Assert.Equal((ModConflictKind.Replaced, "Mod b.top"), (replaced.Kind, replaced.Winner));
        Assert.Equal(disc, TestFolders.Files(release.Folder));
        var cached = new RetailCache(Data).FolderOf(release.Record);
        var cache = TestFolders.Files(Path.Combine(cached, "disc"));
        var retail = TestFolders.Files(Path.Combine(cached, "retail"));
        Assert.False(Directory.Exists(Path.Combine(cached, "stage")));
        Assert.True(await RetailCache.VerifyAsync(new CachedRelease(cached, release.Record)));
        var built = WriteTimes(Path.Combine(cached, "install", "build", "archives"));

        await installer.RunAsync(Request(release, plan));

        Assert.Equal(built, WriteTimes(Path.Combine(cached, "install", "build", "archives")));
        Assert.Equal(cache, TestFolders.Files(Path.Combine(cached, "disc")));
        Assert.Equal(retail, TestFolders.Files(Path.Combine(cached, "retail")));
        Assert.Equal(disc, TestFolders.Files(release.Folder));
        Assert.Null(ProjectContext.Current);
        // The settings list the cache and clear it, the next install makes it again
        var listed = Assert.Single(new RetailCache(Data).List());
        Assert.Equal((cached, RetailUnpack.FormatVersion), (listed.Folder, listed.UnpackFormat));
        Assert.True(listed.Record!.Matches(release.Record));
        Assert.True(listed.Bytes > 0);
        await new RetailCache(Data).ClearAsync(cached);
        Assert.Empty(new RetailCache(Data).List());
        await installer.RunAsync(Request(release, plan));
        Assert.Equal(retail.Keys, TestFolders.Files(Path.Combine(cached, "retail")).Keys);
    }

    // A mod's own level is built into the image like the game's: its chunk read from the mod's folder, its collision on the game's surface.
    // The next install without the mod has nothing of it, though the release's build folder is the last install's
    [Fact]
    public async Task AModsOwnLevelIsInTheImageWhileTheModIs()
    {
        using var release = FakeRelease.Make();
        MakeMods(release, (author, first, _) =>
            new TestChunks(author, release.Platform).MakeLevel("levels/mods/crabland", first.Package(), author.AssetManager.GetAllAssetsOf<CollisionSurface>().Single()));
        var installer = new ModInstaller { MakePs2Image = MakeIso };

        await installer.RunAsync(Request(release, Plan(release, "b.top")));

        using (var image = DiscSource.Open(Output))
        {
            FromArchive(image, "Language\\English\\Text.txt", out var paths);
            Assert.Contains(paths, path => path.Equals("Levels\\mods\\crabland.rm2", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(paths, path => path.Equals("Levels\\earth\\beach.rm2", StringComparison.OrdinalIgnoreCase));
        }

        await installer.RunAsync(Request(release, Plan(release)));

        using (var image = DiscSource.Open(Output))
        {
            Assert.NotEqual("Top's"u8.ToArray(), FromArchive(image, "Language\\English\\Text.txt", out var paths));
            Assert.DoesNotContain(paths, path => path.StartsWith("Levels\\mods\\", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(paths, path => path.Equals("Levels\\earth\\beach.rm2", StringComparison.OrdinalIgnoreCase));
        }

        Assert.False(Directory.Exists(Path.Combine(new RetailCache(Data).FolderOf(release.Record), "install", "build", "archives", "Levels", "mods")));
    }

    // On the Xbox version the built files take the place of the disc's in the image
    [Fact]
    public async Task ModsAreInstalledOnAnXboxDisc()
    {
        using var release = FakeRelease.Make(GamePlatform.Xbox);
        MakeMods(release);

        await new ModInstaller().RunAsync(Request(release, Plan(release, "b.top")));

        using var image = DiscSource.Open(Output);
        Assert.IsType<XdvdfsImage>(image);
        Assert.Equal("Top's"u8.ToArray(), Read(image, "Language/English/Text.txt"));
        Assert.NotNull(image.Find("Startup/Default.rmx"));
        Assert.NotNull(image.Find("default.xbe"));
    }

    // An engine mod's patch is applied to the game's executable and checked, the patched one goes in its place
    [Fact]
    public async Task AnEngineModsExecutableTakesTheGamesPlace()
    {
        using var release = FakeRelease.Make();
        var retail = File.ReadAllBytes(Path.Combine(release.Folder, release.Record.Executable));
        var patched = retail.ToArray();
        patched[100] ^= 0x5A;
        patched = [..patched, 1, 2, 3, 4];
        var patch = BinaryPatch.Create(retail, patched);
        MakeMods(release, (_, first, _) =>
        {
            first.Engine = new EngineManifest
            {
                BaseCommit = new string('4', 40),
                BaseTreeSha256 = new string('d', 64),
                Release = release.Record.Id,
                RetailExecutable = new EngineRetailExecutable(release.Record.Executable, retail.Length, Convert.ToHexString(SHA1.HashData(retail)).ToLowerInvariant(),
                    release.Record.ExecutableSha256),
                Executable = new EngineBuiltExecutable(patched.Length, Hex(SHA256.HashData(patched))),
                SourcePatch = new EngineSourcePatch(EngineManifest.SourcePatchFile, Hex(SHA256.HashData("patch"u8)), 1),
                BinaryPatch = new EngineBinaryPatch(EngineManifest.BinaryPatchFileOf(release.Record.Executable), EngineManifest.BinaryPatchFormat, Hex(SHA256.HashData(patch)))
            };
            first.Entries[EngineManifest.SourcePatchFile] = "patch"u8.ToArray();
            first.Entries[EngineManifest.BinaryPatchFileOf(release.Record.Executable)] = patch;
        });
        var plan = Plan(release, "b.top");
        Assert.Equal("a.base", plan.Engine.Mod?.Id);

        await new ModInstaller { MakePs2Image = MakeIso }.RunAsync(Request(release, plan));

        using var image = DiscSource.Open(Output);
        Assert.Equal(patched, Read(image, release.Record.Executable));
        Assert.Equal(retail, File.ReadAllBytes(Path.Combine(release.Folder, release.Record.Executable)));
    }

    // Cancelled while it builds, the image the last install made stays as it was
    [Fact]
    public async Task ACancelledInstallLeavesTheImageAlone()
    {
        using var release = FakeRelease.Make();
        MakeMods(release);
        Directory.CreateDirectory(Path.GetDirectoryName(Output)!);
        File.WriteAllText(Output, "the last image");
        using var cancel = new CancellationTokenSource();
        var phases = new Phases { Then = report => { if (report.Phase == InstallPhase.Build) cancel.Cancel(); } };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ModInstaller { MakePs2Image = MakeIso }.RunAsync(Request(release, Plan(release, "b.top")), phases, cancel.Token));

        Assert.Equal("the last image", File.ReadAllText(Output));
        Assert.False(File.Exists(Output + ".part"));
        Assert.Null(ProjectContext.Current);
    }

    // A plan that refuses the install stops it before anything is made
    [Fact]
    public async Task APlanProblemStopsBeforeTheCache()
    {
        using var release = FakeRelease.Make();
        MakeMods(release);
        var plan = Plan(release, "b.top", "z.gone");
        Assert.NotNull(plan.WhyNotReady);

        var refusal = await Assert.ThrowsAsync<ModInstallException>(() => new ModInstaller().RunAsync(Request(release, plan)));

        Assert.Equal(InstallPhase.Plan, refusal.Phase);
        Assert.Contains("z.gone", refusal.Message);
        Assert.False(Directory.Exists(Path.Combine(Data, "releases")));
        Assert.False(File.Exists(Output));
    }

    // The image is never written over the disc it's made of or into its folder
    [Fact]
    public async Task TheImageNeverGoesOverTheDisc()
    {
        using var release = FakeRelease.Make();
        MakeMods(release);
        var plan = Plan(release, "b.top");
        var into = Path.Combine(release.Folder, "Modded.iso");

        var refusal = await Assert.ThrowsAsync<ModInstallException>(() => new ModInstaller().RunAsync(new ModInstallRequest { Plan = plan, Disc = release.Folder, Output = into, DataFolder = Data }));

        Assert.Equal((InstallPhase.Plan, "The image can't be written into the folder of the game's files it's made of"), (refusal.Phase, refusal.Message));
        Assert.False(File.Exists(into));
        Assert.False(Directory.Exists(Path.Combine(Data, "releases")));
        var image = Path.Combine(_root, "Game.iso");
        Assert.Equal("The image can't be written over the game's disc it's made of", ModInstallRequest.WhyNotOutput(image, Path.Combine(_root, ".", "Game.iso")));
        Assert.Null(ModInstallRequest.WhyNotOutput(image, Output));
    }

    private static string Hex(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();
}
