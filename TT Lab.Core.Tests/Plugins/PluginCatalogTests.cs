using System.IO.Compression;
using Newtonsoft.Json.Linq;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;
using TT_Lab.Util;

namespace TT_Lab.Tests.Plugins;

// The catalog's folders: what plugins.json disables and uninstalls, updates waiting in .pending, development copies, installing zips and
// folders, and the hash of a core part. Nothing here is loaded: the plugins are made-up assemblies or the test plugin's copies only checked
public sealed class PluginCatalogTests : IDisposable
{
    private readonly TestPlugins.Root _root = new();
    private readonly TestPlugins.Root _development = new();

    public void Dispose()
    {
        _root.Dispose();
        _development.Dispose();
    }

    private PluginCatalog Discover(params string[] development)
    {
        var catalog = TestPlugins.Catalog(_root.Path, development: development);
        catalog.Discover();
        return catalog;
    }

    [Fact]
    public void ADisabledPluginIsntLoaded()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.disabled", "MadeUp");
        var catalog = Discover();
        catalog.SetDisabled("tests.disabled", true);

        catalog = Discover();

        var entry = catalog.Find("tests.disabled")!;
        Assert.Equal(PluginState.Disabled, entry.State);
        Assert.True(catalog.Settings.IsDisabled("tests.disabled"));
        catalog.LoadCores();
        Assert.Null(entry.CoreAssembly);

        catalog.SetDisabled("tests.disabled", false);
        Assert.Equal(PluginState.Ready, Discover().Find("tests.disabled")!.State);
    }

    [Fact]
    public void APendingUpdateTakesThePlaceOfTheInstalledCopyAtTheNextStart()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.updated", "MadeUp");
        TestPlugins.StageMadeUp(Path.Combine(_root.Path, PluginCatalog.PendingFolder), "tests.updated", "MadeUp", types: "MadeUp.NewThing");
        var pending = Path.Combine(_root.Path, PluginCatalog.PendingFolder, "tests.updated", PluginManifest.FileName);
        File.WriteAllText(pending, File.ReadAllText(pending).Replace("\"1.0.0\"", "\"1.0.1\""));

        var catalog = Discover();

        Assert.Equal("1.0.1", catalog.Find("tests.updated")!.Manifest!.Version);
        Assert.False(Directory.Exists(Path.Combine(_root.Path, PluginCatalog.PendingFolder, "tests.updated")));
        Assert.False(catalog.IsPending("tests.updated"));
    }

    [Fact]
    public void AnUninstalledPluginIsDeletedAtTheNextStart()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.uninstalled", "MadeUp");
        PluginsFile.Update(_root.Path, file => file with { Remove = ["tests.uninstalled"] });

        var catalog = Discover();

        Assert.Null(catalog.Find("tests.uninstalled"));
        Assert.False(Directory.Exists(Path.Combine(_root.Path, "tests.uninstalled")));
        Assert.Empty(catalog.Settings.Remove);
    }

    // TT Lab changes its current folder, a development folder is a full path: a relative one is left out, named in a warning
    [Fact]
    public void ARelativeDevelopmentFolderIsLeftOutWithAWarning()
    {
        var relative = Path.Combine("plugins", $"relative-{Guid.NewGuid():N}");
        var warnings = new List<string>();
        void Listen(string line, Log.LogType type)
        {
            if (type == Log.LogType.Warning && line.Contains(relative))
            {
                lock (warnings)
                {
                    warnings.Add(line);
                }
            }
        }

        Log.LineWritten += Listen;
        try
        {
            Assert.Equal([_development.Path], PluginLocations.DevelopmentFolders($"{relative}{Path.PathSeparator}{_development.Path}"));
            Assert.Equal([_development.Path], PluginLocations.DevelopmentFolders($"{_development.Path}{Path.PathSeparator}{relative}"));
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        Assert.Contains(PluginLocations.DevelopmentVariable, Assert.Single(warnings));
    }

    // A plugin that isn't loaded goes at once
    [Fact]
    public void UninstallingAPluginThatIsntLoadedDeletesIt()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.gone", "MadeUp");
        var catalog = Discover();

        catalog.Uninstall("tests.gone");

        Assert.False(Directory.Exists(Path.Combine(_root.Path, "tests.gone")));
        Assert.Empty(catalog.Settings.Remove);
    }

    // A copy in a folder named otherwise than its ID (unzipped by hand, an install that stopped) is that folder, the plugin of the ID stays;
    // a folder named after its plugin is the plugin's uninstall
    [Fact]
    public void UninstallingAFolderUninstallsWhatItHolds()
    {
        var copy = TestPlugins.StageMadeUp(_root.Path, "tests.kept", "MadeUp");
        var unzipped = Path.Combine(_root.Path, "tests.kept-1.0.0");
        Directory.Move(copy, unzipped);
        var stopped = Path.Combine(_root.Path, PluginCatalog.PendingFolder, "tests.kept.installing");
        TestPlugins.StageMadeUp(Path.Combine(_root.Path, PluginCatalog.PendingFolder), "tests.kept", "MadeUp");
        Directory.Move(Path.Combine(_root.Path, PluginCatalog.PendingFolder, "tests.kept"), stopped);
        var kept = TestPlugins.StageMadeUp(_root.Path, "tests.kept", "MadeUp");
        var gone = TestPlugins.StageMadeUp(_root.Path, "tests.gone", "MadeUp");
        var catalog = Discover();

        catalog.UninstallFolder(unzipped);
        catalog.UninstallFolder(stopped);
        catalog.UninstallFolder(gone);

        Assert.False(Directory.Exists(unzipped));
        Assert.False(Directory.Exists(stopped));
        Assert.False(Directory.Exists(gone));
        Assert.True(Directory.Exists(kept));
        Assert.Empty(catalog.Settings.Remove);
        Assert.Throws<ArgumentException>(() => catalog.UninstallFolder(_development.Path));
        Assert.Throws<ArgumentException>(() => catalog.UninstallFolder(Path.Combine(_root.Path, PluginCatalog.PendingFolder)));
        Assert.True(Directory.Exists(_development.Path));
    }

    [Fact]
    public void ADevelopmentCopyWinsOverAnInstalledOne()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.developed", "MadeUp");
        var development = TestPlugins.StageMadeUp(_development.Path, "tests.developed", "MadeUp");

        var catalog = Discover(_development.Path);

        var entries = catalog.Plugins.Where(entry => entry.Id == "tests.developed").ToList();
        Assert.Equal(2, entries.Count);
        Assert.Equal(PluginState.Ready, entries.Single(entry => entry.Source == PluginSource.Development).State);
        Assert.Equal($"another copy of it is loaded, from {development}", entries.Single(entry => entry.Source == PluginSource.Installed).Reason);
        // A development folder can be the plugin's own
        Assert.Equal(PluginSource.Development, Discover(development).Find("tests.developed")!.Source);
    }

    [Fact]
    public void AnInstalledPluginIsInAFolderNamedAfterItsId()
    {
        var folder = TestPlugins.StageMadeUp(_root.Path, "tests.named", "MadeUp");
        Directory.Move(folder, Path.Combine(_root.Path, "tests.renamed"));

        Assert.Equal("its folder tests.renamed isn't named after its ID tests.named", Discover().Plugins.Single().Reason);
    }

    [Fact]
    public void APluginInAProjectsFolderIsRefused()
    {
        var project = Path.Combine(_development.Path, "Project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "Project.tson"), "{}");
        TestPlugins.StageMadeUp(Path.Combine(project, "plugins"), "tests.inproject", "MadeUp");

        var entry = Discover(Path.Combine(project, "plugins")).Find("tests.inproject")!;

        Assert.Equal(PluginState.Skipped, entry.State);
        Assert.Contains("in a project's folder", entry.Reason);
    }

    // The plugins folder's link into a project leads to a project's folder, which is what counts
    [Fact]
    public void ALinkIntoAProjectIsRefused()
    {
        var plugin = TestPlugins.StageMadeUp(Path.Combine(_development.Path, "Project", "plugins"), "tests.linked", "MadeUp");
        File.WriteAllText(Path.Combine(_development.Path, "Project", "Project.tson"), "{}");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_root.Path, "tests.linked"), plugin);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Windows makes links only with a privilege
            return;
        }

        var entry = Discover().Find("tests.linked")!;

        Assert.Equal(PluginState.Skipped, entry.State);
        Assert.Contains($"in a project's folder ({Path.Combine(_development.Path, "Project")})", entry.Reason);
    }

    [Fact]
    public void APluginOutsideThePluginsFoldersIsRefused()
    {
        var elsewhere = TestPlugins.StageMadeUp(_development.Path, "tests.elsewhere", "MadeUp");

        Assert.Contains("isn't in the plugins folder or a development folder", PluginLocations.WhyNot(elsewhere, [_root.Path]));
        Assert.Null(PluginLocations.WhyNot(elsewhere, [_development.Path]));
    }

    [Fact]
    public void AZipIsInstalledFromItsRootOrItsOneTopFolder()
    {
        var source = TestPlugins.StageMadeUp(_development.Path, "tests.zipped", "MadeUp");
        var flat = Path.Combine(_development.Path, "flat.zip");
        ZipFile.CreateFromDirectory(source, flat, CompressionLevel.Fastest, includeBaseDirectory: false);
        var nested = Path.Combine(_development.Path, "nested.zip");
        ZipFile.CreateFromDirectory(source, nested, CompressionLevel.Fastest, includeBaseDirectory: true);
        var catalog = Discover();

        var package = PluginPackage.Inspect(nested);
        Assert.Equal("tests.zipped", package.Manifest.Id);
        Assert.Equal(PluginPackage.Inspect(source).CorePartSha256, package.CorePartSha256);
        Assert.Equal(Path.Combine(_root.Path, "tests.zipped"), catalog.Install(package));
        Assert.Equal(PluginState.Ready, Discover().Find("tests.zipped")!.State);

        Assert.Equal(package.CorePartSha256, PluginPackage.Inspect(flat).CorePartSha256);
        catalog.Install(PluginPackage.Inspect(flat));
        Assert.True(File.Exists(Path.Combine(_root.Path, "tests.zipped", "core", "MadeUp.dll")));
    }

    // Zips go through the safe extraction: a name leaving the folder refuses the whole zip, nothing of it stays
    [Fact]
    public void AZipLeavingItsFolderIsRefused()
    {
        var source = TestPlugins.StageMadeUp(_development.Path, "tests.escaping", "MadeUp");
        var zip = Path.Combine(_development.Path, "escaping.zip");
        ZipFile.CreateFromDirectory(source, zip, CompressionLevel.Fastest, includeBaseDirectory: false);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            using var writer = new StreamWriter(archive.CreateEntry("../outside.txt").Open());
            writer.Write("Not here");
        }

        var package = PluginPackage.Inspect(zip);
        var refused = Assert.Throws<ExtractionRefusedException>(() => Discover().Install(package));

        Assert.Equal(ExtractionRefusal.LeavesFolder, refused.Reason);
        Assert.False(Directory.Exists(Path.Combine(_root.Path, "tests.escaping")));
        Assert.False(File.Exists(Path.Combine(_root.Path, "outside.txt")));
    }

    [Fact]
    public void AnInvalidPackageIsRefusedBeforeAnythingIsCopied()
    {
        var source = TestPlugins.StageMadeUp(_development.Path, "tests.invalid", "MadeUp");
        var manifest = JObject.Parse(File.ReadAllText(Path.Combine(source, PluginManifest.FileName)));
        manifest.Remove("Core");
        File.WriteAllText(Path.Combine(source, PluginManifest.FileName), manifest.ToString());

        Assert.Contains("it has no part", Assert.Throws<InvalidDataException>(() => PluginPackage.Inspect(source)).Message);
    }

    // The hash goes by what the files are: not their order, nor the editor part
    [Fact]
    public void TheCorePartsHashIsWhatItsFilesAre()
    {
        var first = TestPlugins.StageMadeUp(_development.Path, "tests.first", "MadeUp");
        var manifest = PluginManifest.Read(first);
        var second = Path.Combine(_development.Path, "second");
        Directory.CreateDirectory(Path.Combine(second, "core"));
        File.WriteAllBytes(Path.Combine(second, "core", "Extra.dll"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(first, "core", "Extra.dll"), [1, 2, 3]);
        File.Copy(Path.Combine(first, "core", "MadeUp.dll"), Path.Combine(second, "core", "MadeUp.dll"));
        var hash = PluginPackage.CorePartSha256Of(first, manifest);

        Assert.Equal(hash, PluginPackage.CorePartSha256Of(second, manifest));
        var withEditor = new PluginManifest
        {
            Id = manifest.Id, Name = manifest.Name, Version = manifest.Version, Core = manifest.Core, Editor = new PluginPart("editor/E.dll", "E.Entry")
        };
        Assert.Equal(hash, PluginPackage.CorePartSha256Of(second, withEditor));
        File.WriteAllBytes(Path.Combine(second, "core", "Extra.dll"), [1, 2, 4]);
        Assert.NotEqual(hash, PluginPackage.CorePartSha256Of(second, manifest));
        // The listing's lines: plugin.json's core part, then core/ by path
        Assert.Equal(FileListing.Sha256(FileListing.OfFolder(first).Where(file => file.Path.StartsWith("core/"))
            .Append((PluginManifest.FileName, manifest.CorePartBytes().Length, FileListing.Sha256Of(new MemoryStream(manifest.CorePartBytes()))))), hash);
    }
}
