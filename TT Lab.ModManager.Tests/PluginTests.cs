using Avalonia.Headless.XUnit;
using TT_Lab.Discs;
using TT_Lab.ModManager.Services;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.ModManager.Tests;

// The plugins mods carry in the ModManager: Build Image asks whether each part may run (once per part, the ModManager's own consents), a
// plugin not allowed turns the mods carrying it and the enabled ones depending on them off, the installer is handed the consents; the
// settings forget them; the self-test loads a plugin's core part the way an install loads what mods carry
[Collection(ModManagerCollection.Name)]
public sealed class PluginTests : IDisposable
{
    private static readonly ModPlugin Water = new("x.water", "1.0.0", PluginApi.Version, ModPlugin.FolderOf("x.water"), new string('7', 64));

    private static readonly DetectedRelease Pal = new(GamePlatform.PS2, TestEnvironment.Pal.Id, TestEnvironment.Pal.Name, TestEnvironment.Pal.Executable,
        TestEnvironment.Pal.ExecutableSha256);

    private readonly TestEnvironment _environment = new();
    private readonly LibraryTests.Dialogs _dialogs = new();
    private readonly Installer _installer = new();
    private MainViewModel? _main;

    public void Dispose()
    {
        _main?.Dispose();
        _environment.Dispose();
    }

    private sealed class Installer : IInstaller
    {
        public List<ModInstallRequest> Requests { get; } = [];

        public Task<ModInstallResult> RunAsync(ModInstallRequest request, IProgress<InstallProgress> progress, CancellationToken cancel)
        {
            Requests.Add(request);
            return Task.FromResult(new ModInstallResult(request.Output, TestEnvironment.Pal, new ModConflictReport([], [], []), TimeSpan.FromSeconds(1)));
        }
    }

    // A mod of the library carrying the plugin: its package of its package file and the part's plugin.json
    private void WriteCarrier(string id)
    {
        var manifest = TestEnvironment.Mod(id);
        manifest = new ModManifest
        {
            Id = manifest.Id, Name = manifest.Name, Version = manifest.Version, Authors = manifest.Authors, Exported = manifest.Exported, Packages = manifest.Packages,
            Releases = manifest.Releases, Plugins = [Water]
        };
        using var file = File.Create(Path.Combine(_environment.Library, $"{id}-1.0.0.ttmod"));
        using var writer = new ModPackageWriter(file, manifest);
        writer.Add(ModPackageLayout.PackageFileOf(id), "{}"u8.ToArray());
        writer.Add(ModPackageLayout.PluginFileOf(Water.Id), "{}"u8.ToArray());
        writer.Finish();
    }

    // a.one carries the plugin, b.two depends on it, c.three is on its own: b.two and c.three enabled, the disc given, the image named
    private MainViewModel Ready()
    {
        WriteCarrier("a.one");
        _environment.Write(TestEnvironment.Mod("b.two", dependencies: ["a.one ^1.0.0"]));
        _environment.Write(TestEnvironment.Mod("c.three"));
        _main = new MainViewModel(_dialogs, _installer);
        _main.Model.Enable("b.two");
        _main.Model.Enable("c.three");
        _main.Model.SetDisc(new DiscIdentity(Pal, TestEnvironment.Pal.DiscSha256));
        _main.Disc.Output = Path.Combine(_environment.Root, "Out", "Modded.iso");
        return _main;
    }

    [AvaloniaFact]
    public async Task APluginNotAllowedTurnsItsModsOff()
    {
        var main = Ready();
        Assert.Null(main.Install.WhyNotInstall);
        Assert.Equal(["a.one", "b.two", "c.three"], main.Model.Plan.Mods.Select(mod => mod.Id).Order());

        await main.Install.Install.ExecuteAsync();

        var asked = Assert.Single(_dialogs.PluginsAsked);
        Assert.Equal((Water.Id, Water.Version, Water.Sha256), (asked.Id, asked.Version, asked.CorePartSha256));
        Assert.Equal(["a.one"], asked.CarriedBy);
        Assert.Empty(_installer.Requests);
        Assert.Equal(["c.three"], main.Model.Enabled);
        Assert.Equal(["c.three"], main.Model.Plan.Mods.Select(mod => mod.Id));
        Assert.Equal("a.one is off: the plugin x.water 1.0.0 wasn't allowed to run, and so is b.two, which depends on it. Build Image makes the image without them",
            main.Install.Result);
        Assert.True(main.Install.Failed);
        Assert.False(ModManagerSettings.Consents.IsAllowed(asked));

        // Without them nothing is asked
        await main.Install.Install.ExecuteAsync();
        Assert.Single(_dialogs.PluginsAsked);
        Assert.Single(_installer.Requests);
    }

    [AvaloniaFact]
    public async Task APluginAllowedIsRememberedAndHandedToTheInstaller()
    {
        var main = Ready();
        _dialogs.AllowsPlugins = true;

        await main.Install.Install.ExecuteAsync();
        await main.Install.Install.ExecuteAsync();

        var asked = Assert.Single(_dialogs.PluginsAsked);
        Assert.Equal(2, _installer.Requests.Count);
        Assert.All(_installer.Requests, request => Assert.True(request.Consents!.IsAllowed(asked)));
        Assert.True(ModManagerSettings.Consents.IsAllowed(asked));
        Assert.StartsWith(UserFolders.ModManagerData, ModManagerSettings.Consents.File);
        Assert.Equal(["a.one", "b.two", "c.three"], main.Model.Plan.Mods.Select(mod => mod.Id).Order());
    }

    // The settings list the plugins of mods allowed to run, each forgotten at once
    [AvaloniaFact]
    public void TheSettingsForgetAPluginAllowed()
    {
        var consent = CarriedParts.ConsentOf(Water, ["Beach Remix"]);
        ModManagerSettings.Consents.Allow(consent);
        var settings = new SettingsViewModel(_dialogs);

        var row = Assert.Single(settings.Consents);
        Assert.Equal("x.water 1.0.0, carried by Beach Remix", row.Name);
        row.Forget.Execute(null);

        Assert.Empty(settings.Consents);
        Assert.False(ModManagerSettings.Consents.IsAllowed(consent));
    }

    // --self-test --plugins <folder>: the test plugin's core part carried by a mod made up for it, checked, copied and loaded from the copy
    [Fact]
    public void TheSelfTestLoadsAPluginsCorePartTheWayAnInstallDoes()
    {
        var folder = Path.Combine(_environment.Root, "self-test");
        var output = new StringWriter();
        try
        {
            Assert.Equal(0, SelfTest.CheckPlugins(output, TestPlugins.Built(TestPlugins.CoreProject), folder));

            Assert.Contains($"ok   the core part of {TestPlugins.CoreId} loads the way a mod carrying it loads it", output.ToString());
            var loaded = PluginLoader.Find(TestPlugins.CoreId)!;
            Assert.Equal((PluginState.Loaded, PluginSource.Mod), (loaded.State, loaded.Source));
            Assert.StartsWith(Path.Combine(folder, "data", "plugins", PluginCatalog.CarriedFolder), loaded.Folder);
            Assert.Equal(1, SelfTest.CheckPlugins(output, Path.Combine(_environment.Root, "nothing"), folder));
            Assert.Equal("plugins", SelfTest.PluginsOf(["--self-test", "--plugins", "plugins"]));
            Assert.Null(SelfTest.PluginsOf(["--self-test"]));
        }
        finally
        {
            if (PluginLoader.Find(TestPlugins.CoreId) is { } entry)
            {
                TestPlugins.Unload(entry);
            }
        }
    }
}
