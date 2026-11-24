using Avalonia.Headless.XUnit;
using TT_Lab.Discs;
using TT_Lab.ModManager.Services;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.ModManager.Tests;

// The library, the load order and the details as the player works them: invalid files shown, enabling pulling dependencies in, disabling one
// asking about what depends on it, dragging kept after dependencies, a mod of another release flagged
[Collection(ModManagerCollection.Name)]
public sealed class LibraryTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private readonly Dialogs _dialogs = new();
    private MainViewModel? _main;

    public void Dispose()
    {
        _main?.Dispose();
        _environment.Dispose();
    }

    private MainViewModel Main() => _main = new MainViewModel(_dialogs);

    private static ModEntryViewModel Entry(MainViewModel main, string id) => main.Library.Entries.Single(entry => entry.Id == id);

    [AvaloniaFact]
    public void TheLibraryShowsItsModsAndTheFilesThatArentMods()
    {
        _environment.Write(TestEnvironment.Mod("a.one"));
        _environment.Write(TestEnvironment.Mod("a.one", "1.1.0"));
        File.WriteAllText(Path.Combine(_environment.Library, "broken.ttmod"), "not a zip");

        var main = Main();

        Assert.Equal(["a.one", "broken.ttmod"], main.Library.Entries.Select(entry => entry.Name));
        var mod = Entry(main, "a.one");
        Assert.Equal("1.1.0", mod.Version);
        Assert.Equal(["Newest that fits", "1.1.0", "1.0.0"], mod.VersionChoices.Select(choice => choice.Text));
        var broken = Entry(main, Path.Combine(_environment.Library, "broken.ttmod"));
        Assert.False(broken.IsValid);
        Assert.Equal(["Invalid"], broken.Badges);
        Assert.Contains("isn't a mod package TT Lab reads", broken.Hint);
        broken.IsEnabled = true;
        Assert.False(broken.IsEnabled);
        Assert.Empty(main.Model.Enabled);

        main.Selected = broken;
        Assert.Contains("isn't a mod package TT Lab reads", main.Details!.Problem);
        main.Selected = mod;
        Assert.Equal("a.one 1.1.0", main.Details!.Title);
        Assert.Contains("Installs on: PS2 PAL 1.01", main.Details.Lines);
    }

    [AvaloniaFact]
    public void EnablingAModEnablesWhatItNeeds()
    {
        _environment.Write(TestEnvironment.Mod("a.one", dependencies: ["b.two ^1.0.0"]));
        _environment.Write(TestEnvironment.Mod("b.two"));
        _environment.Write(TestEnvironment.Mod("c.three"));
        var main = Main();

        Entry(main, "a.one").IsEnabled = true;

        Assert.Equal(["a.one", "b.two"], main.Model.Enabled.Order(StringComparer.Ordinal));
        Assert.True(Entry(main, "b.two").IsEnabled);
        Assert.False(Entry(main, "c.three").IsEnabled);
        Assert.Equal("Also enabled what a.one needs: b.two", main.Library.Notice);
        Assert.Equal(["b.two", "a.one"], main.LoadOrder.Items.Select(item => item.Id));
        // Kept in the settings
        Assert.Equal(["a.one", "b.two"], ModManagerSettings.List(ModManagerSettings.EnabledMods));
    }

    [AvaloniaFact]
    public async Task DisablingAModOthersNeedAsksFirst()
    {
        _environment.Write(TestEnvironment.Mod("a.one", dependencies: ["b.two"]));
        _environment.Write(TestEnvironment.Mod("b.two"));
        var main = Main();
        Entry(main, "a.one").IsEnabled = true;

        _dialogs.Confirms = false;
        await main.Library.SetEnabledAsync(Entry(main, "b.two"), false);
        Assert.Contains("a.one depends on b.two", Assert.Single(_dialogs.Asked));
        Assert.True(Entry(main, "b.two").IsEnabled);
        Assert.Equal(2, main.Model.Enabled.Count);

        _dialogs.Confirms = true;
        await main.Library.SetEnabledAsync(Entry(main, "b.two"), false);
        Assert.Empty(main.Model.Enabled);
        Assert.False(Entry(main, "a.one").IsEnabled);
        Assert.Equal("Also disabled what depends on b.two: a.one", main.Library.Notice);
        Assert.Empty(main.LoadOrder.Items);
    }

    [AvaloniaFact]
    public void DraggingKeepsAModAfterWhatItNeeds()
    {
        _environment.Write(TestEnvironment.Mod("a.one", dependencies: ["b.two"]));
        _environment.Write(TestEnvironment.Mod("b.two"));
        _environment.Write(TestEnvironment.Mod("c.three"));
        var main = Main();
        Entry(main, "c.three").IsEnabled = true;
        Entry(main, "a.one").IsEnabled = true;
        Assert.Equal(["c.three", "b.two", "a.one"], main.LoadOrder.Items.Select(item => item.Id));

        // Dropped at the top, it snaps below what it needs, which stays where it is
        main.LoadOrder.Move("a.one", 0);
        Assert.Equal(["c.three", "b.two", "a.one"], main.LoadOrder.Items.Select(item => item.Id));
        Assert.Equal("a.one depends on b.two, it goes below it", main.LoadOrder.Reasons);
        Assert.Equal("a.one", main.LoadOrder.Selected!.Id);

        main.LoadOrder.Move("b.two", 0);
        Assert.Equal(["b.two", "c.three", "a.one"], main.LoadOrder.Items.Select(item => item.Id));
        Assert.Empty(main.LoadOrder.Reasons);
        main.LoadOrder.Selected = main.LoadOrder.Items.Single(item => item.Id == "a.one");
        main.LoadOrder.MoveUp.Execute(null);
        Assert.Equal(["b.two", "a.one", "c.three"], main.LoadOrder.Items.Select(item => item.Id));
        Assert.Equal(["b.two", "a.one", "c.three"], ModManagerSettings.List(ModManagerSettings.ModOrder));
    }

    // Its row went with its file, nothing would untick it: it's off. Its dependent stays on, refused for lacking it
    [AvaloniaFact]
    public void AModWhoseFileLeftTheLibraryIsOff()
    {
        _environment.Write(TestEnvironment.Mod("a.one", dependencies: ["b.two ^1.0.0"]));
        var dependency = _environment.Write(TestEnvironment.Mod("b.two"));
        var main = Main();
        Entry(main, "a.one").IsEnabled = true;

        File.Delete(dependency);
        main.Refresh();

        Assert.Equal(["a.one"], main.Model.Enabled);
        Assert.Equal(["a.one"], ModManagerSettings.List(ModManagerSettings.EnabledMods));
        Assert.Equal("The library has no b.two: a.one needs ^1.0.0 of it", main.PlanStatus);
        Assert.Contains("The library has no b.two", Entry(main, "a.one").Hint);
    }

    // Another file of the version (Add mods... numbers one of the name) is the mod's once the file used is gone: it stays on
    [AvaloniaFact]
    public void AModStaysOnWhileAnotherFileHasItsVersion()
    {
        _environment.Write(TestEnvironment.Mod("a.one"), "a.one.ttmod");
        var used = _environment.Write(TestEnvironment.Mod("a.one"), "a.one (2).ttmod");
        var main = Main();
        Entry(main, "a.one").IsEnabled = true;

        File.Delete(used);
        main.Refresh();

        Assert.Equal(["a.one"], main.Model.Enabled);
        Assert.Equal(["a.one"], ModManagerSettings.List(ModManagerSettings.EnabledMods));
        Assert.Equal("a.one.ttmod", main.Model.Library.Newest("a.one")!.FileName);
        Assert.Equal(["a.one"], main.Library.Entries.Select(entry => entry.Name));
    }

    [AvaloniaFact]
    public void AModOfAnotherReleaseIsFlagged()
    {
        _environment.Write(TestEnvironment.Mod("a.one"));
        var main = Main();
        Entry(main, "a.one").IsEnabled = true;

        main.Model.SetDisc(new DiscIdentity(new DetectedRelease(GamePlatform.PS2, DiscRelease.Ps2Ntsc100, "PS2 NTSC 1.00", "SLUS_209.09", new string('c', 64)), null));

        var entry = Entry(main, "a.one");
        Assert.Contains("Another release", entry.Badges);
        Assert.Equal("a.one needs PS2 PAL 1.01, the disc is PS2 NTSC 1.00", entry.Hint);
        Assert.Equal("a.one needs PS2 PAL 1.01, the disc is PS2 NTSC 1.00", main.PlanStatus);
        Assert.False(main.IsReady);

        // The disc it's made for, its files worked out
        main.Model.SetDisc(new DiscIdentity(new DetectedRelease(GamePlatform.PS2, DiscRelease.Ps2Pal101, "PS2 PAL 1.01", "SLES_525.68", TestEnvironment.Pal.ExecutableSha256),
            TestEnvironment.Pal.DiscSha256));
        Assert.DoesNotContain("Another release", Entry(main, "a.one").Badges);
        Assert.Equal("Ready to make the image with 1 mod", main.PlanStatus);
        Assert.True(main.IsReady);
    }

    [AvaloniaFact]
    public void AVersionCanBePinned()
    {
        _environment.Write(TestEnvironment.Mod("a.one"));
        _environment.Write(TestEnvironment.Mod("a.one", "2.0.0"));
        var main = Main();
        var entry = Entry(main, "a.one");
        entry.IsEnabled = true;
        Assert.Equal("2.0.0", main.LoadOrder.Items.Single().Version);

        entry.PinnedVersion = entry.VersionChoices.Single(choice => choice.Version == "1.0.0");

        Assert.Equal("1.0.0", main.LoadOrder.Items.Single().Version);
        Assert.Equal("1.0.0", Entry(main, "a.one").Version);
        Assert.Equal("1.0.0", ModManagerSettings.Map(ModManagerSettings.PinnedVersions)["a.one"]);
    }

    // Mods put into the library folder show once it's read again
    [AvaloniaFact]
    public async Task AddedModsAreCopiedIntoTheLibrary()
    {
        var main = Main();
        var elsewhere = Path.Combine(_environment.Root, "Downloads");
        Directory.CreateDirectory(elsewhere);
        var downloaded = Path.Combine(elsewhere, "a.one-1.0.0.ttmod");
        File.Move(_environment.Write(TestEnvironment.Mod("a.one")), downloaded);
        main.Refresh();
        Assert.Empty(main.Library.Entries);

        _dialogs.Mods = [downloaded];
        await main.Library.AddMods.ExecuteAsync();

        Assert.True(File.Exists(Path.Combine(_environment.Library, "a.one-1.0.0.ttmod")));
        Assert.Equal(["a.one"], main.Library.Entries.Select(entry => entry.Id));
        await main.Library.AddMods.ExecuteAsync();
        Assert.Equal("The library has those mods already", main.Library.Notice);
        Assert.Single(Directory.GetFiles(_environment.Library));
    }

    internal sealed class Dialogs : IDialogs
    {
        public bool Confirms { get; set; }

        public List<string> Asked { get; } = [];

        public IReadOnlyList<string> Mods { get; set; } = [];

        public string? DiscImage { get; set; }

        public Task<string?> PickDiscImageAsync() => Task.FromResult(DiscImage);

        // What's picked for a folder, and what was asked for with where it started
        public string? Folder { get; set; }

        public List<(string Title, string? Start)> FoldersAsked { get; } = [];

        // The folder dialog open until it's done
        public Task<string?>? PickingFolder { get; set; }

        public Task<string?> PickFolderAsync(string title, string? start = null)
        {
            FoldersAsked.Add((title, start));
            return PickingFolder ?? Task.FromResult(Folder);
        }

        public Task<string?> PickOutputImageAsync(string? suggested) => Task.FromResult<string?>(null);

        public Task<IReadOnlyList<string>> PickModsAsync() => Task.FromResult(Mods);

        public string? Pcsx2 { get; set; }

        public int Pcsx2Asked { get; private set; }

        public Task<string?> PickPcsx2Async()
        {
            Pcsx2Asked++;
            return Task.FromResult(Pcsx2);
        }

        public Task<bool> ConfirmAsync(string title, string message, string yes, string no)
        {
            Asked.Add(message);
            return Task.FromResult(Confirms);
        }

        public Task<bool> EditSettingsAsync(SettingsViewModel settings) => Task.FromResult(false);

        // What the plugins' questions answer, and what they asked
        public bool AllowsPlugins { get; set; }

        public List<PluginConsent> PluginsAsked { get; } = [];

        public Task<bool> AskPluginConsentAsync(PluginConsent consent)
        {
            PluginsAsked.Add(consent);
            return Task.FromResult(AllowsPlugins);
        }

        public void OpenFolder(string folder)
        {
        }
    }
}
