using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TT_Lab.Controls;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Plugins;

namespace TT_Lab.Tests.Plugins;

// Tools > Plugins...: every plugin with where it's from, its state, why it isn't loaded and what it adds; installing, enabling, disabling and
// uninstalling write the plugins folder for the next start, which the window says
[Collection(PluginCollection.Name)]
public sealed class PluginsWindowTests(LoadedEditorPlugin plugin) : IDisposable
{
    private readonly TestPlugins.Root _root = new();
    private readonly TestPlugins.Root _sources = new();
    private readonly Func<string, string, Task<bool>> _confirm = PluginsViewModel.Confirm;
    private readonly List<string> _asked = [];

    public void Dispose()
    {
        PluginsViewModel.Confirm = _confirm;
        _root.Dispose();
        _sources.Dispose();
    }

    private PluginsViewModel Window(PluginCatalog catalog, bool answer = true)
    {
        PluginsViewModel.Confirm = (title, question) =>
        {
            _asked.Add($"{title}: {question}");
            return Task.FromResult(answer);
        };
        return new PluginsViewModel(catalog);
    }

    [AvaloniaFact]
    public void ALoadedPluginsRowSaysWhatItAdds()
    {
        var window = Window(plugin.Catalog);

        var row = window.Rows.Single(row => row.Id == TestPlugins.CoreId);

        Assert.Equal("Test plugin", row.Name);
        Assert.Equal("Loaded", row.StateText);
        Assert.Equal("tests.core 1.0.0 · plugin API 1 · installed · core and editor parts", row.Details);
        Assert.False(row.HasReason);
        Assert.Contains("asset type TestNote", row.Adds);
        Assert.Contains("editor tests.core/note", row.Adds);
        Assert.Contains("panel Test Panel", row.Adds);
        Assert.Contains("menu item Tools > Hello from the test plugin", row.Adds);
        Assert.Contains("link extractor tests.core/notes", row.Adds);
        Assert.Contains("build step Notes", row.Adds);
        Assert.Contains("importer Note text", row.Adds);
        Assert.Contains("exporter Note text", row.Adds);
        Assert.False(window.NeedsRestart);
    }

    [AvaloniaFact]
    public void RowsSayWhyAPluginIsntLoaded()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.windowdisabled", "Disabled");
        TestPlugins.StageMadeUp(_root.Path, "tests.windownewer", "Newer", pluginApi: PluginApi.Version + 1);
        PluginsFile.Update(_root.Path, file => file with { Disabled = ["tests.windowdisabled"] });
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();

        var window = Window(catalog);

        var disabled = window.Rows.Single(row => row.Id == "tests.windowdisabled");
        Assert.Equal("Disabled", disabled.StateText);
        Assert.Equal("Enable", disabled.ToggleText);
        var newer = window.Rows.Single(row => row.Id == "tests.windownewer");
        Assert.Equal("Not loaded", newer.StateText);
        Assert.Contains("update TT Lab", newer.Reason);
        Assert.Equal(string.Empty, newer.Adds);
    }

    // With a project open a row says why the project needs the plugin, and marking it as needed records it in the project's file at once
    [AvaloniaFact]
    public void ARowSaysWhyTheOpenProjectNeedsItAndMarksIt()
    {
        using var project = new TestProject();
        var window = Window(plugin.Catalog);
        var row = window.Rows.Single(row => row.Id == TestPlugins.CoreId);
        Assert.True(row.HasProject);
        Assert.False(row.HasNeededText);
        Assert.False(row.IsMarkedNeeded);
        Assert.True(row.CanMarkNeeded);

        row.MarkNeededCommand.Execute().Subscribe();

        row = window.Rows.Single(row => row.Id == TestPlugins.CoreId);
        Assert.True(row.IsMarkedNeeded);
        Assert.Equal("Needed by Test: the project marks it as needed", row.NeededText);
        Assert.Contains(project.Project.Plugins, recorded => recorded is { Id: TestPlugins.CoreId, Explicit: true });
        Assert.Contains("\"Plugins\"", File.ReadAllText(project.ProjectFile));
        Assert.Equal("Test needs Test plugin, it doesn't open without it", window.Summary);
        row.MarkNeededCommand.Execute().Subscribe();
        row = window.Rows.Single(row => row.Id == TestPlugins.CoreId);
        Assert.False(row.IsMarkedNeeded);
        Assert.False(row.HasNeededText);
        Assert.Empty(project.Project.Plugins);
    }

    [AvaloniaFact]
    public void WithoutAProjectNothingIsMarked()
    {
        var row = Window(plugin.Catalog).Rows.Single(row => row.Id == TestPlugins.CoreId);

        Assert.False(row.HasProject);
        Assert.False(row.CanMarkNeeded);
        Assert.False(row.HasNeededText);
    }

    // Enabling and disabling are the next start's, so is a plugin installed now
    [AvaloniaFact]
    public void InstallingEnablingAndDisablingWaitForARestart()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.windowtoggled", "Toggled");
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        var window = Window(catalog);

        window.Rows.Single(row => row.Id == "tests.windowtoggled").ToggleCommand.Execute().Subscribe();

        Assert.True(catalog.Settings.IsDisabled("tests.windowtoggled"));
        var toggled = window.Rows.Single(row => row.Id == "tests.windowtoggled");
        Assert.Equal("Waiting for a restart", toggled.StateText);
        Assert.Equal("Enable", toggled.ToggleText);
        Assert.True(window.NeedsRestart);
        toggled.ToggleCommand.Execute().Subscribe();
        Assert.False(catalog.Settings.IsDisabled("tests.windowtoggled"));
        Assert.False(window.NeedsRestart);

        var source = TestPlugins.StageMadeUp(_sources.Path, "tests.windowinstalled", "Installed");
        window.InstallAsync(source).GetAwaiter().GetResult();
        Assert.Contains("Installed 1.0.0 (tests.windowinstalled), built for plugin API 1", _asked.Single());
        Assert.Contains("Plugins run code on this computer", _asked.Single());
        Assert.True(File.Exists(Path.Combine(_root.Path, "tests.windowinstalled", PluginManifest.FileName)));
        Assert.Equal("Waiting for a restart", window.Rows.Single(row => row.Id == "tests.windowinstalled").StateText);
        Assert.True(window.NeedsRestart);
    }

    // A plugin this process loaded waits in .pending for the next start, which swaps it in
    [AvaloniaFact]
    public void InstallingALoadedPluginWaitsInPending()
    {
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        var window = Window(catalog);
        var update = TestPlugins.Stage(_sources.Path, project: LoadedEditorPlugin.EditorProject);

        window.InstallAsync(update).GetAwaiter().GetResult();

        Assert.True(File.Exists(Path.Combine(_root.Path, PluginCatalog.PendingFolder, TestPlugins.CoreId, PluginManifest.FileName)));
        Assert.False(Directory.Exists(Path.Combine(_root.Path, TestPlugins.CoreId)));
        Assert.True(catalog.IsPending(TestPlugins.CoreId));
        Assert.Equal("Waiting for a restart", window.Rows.Single(row => row.Id == TestPlugins.CoreId).StateText);
    }

    [AvaloniaFact]
    public void NothingIsInstalledWithoutTheUsersYes()
    {
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        var window = Window(catalog, answer: false);

        window.InstallAsync(TestPlugins.StageMadeUp(_sources.Path, "tests.windowrefused", "Refused")).GetAwaiter().GetResult();

        Assert.False(Directory.Exists(Path.Combine(_root.Path, "tests.windowrefused")));
        window.InstallAsync(Path.Combine(_sources.Path, "nothing.zip")).GetAwaiter().GetResult();
        Assert.Contains("nothing.zip", window.Summary);
    }

    [AvaloniaFact]
    public void UninstallingDeletesAPluginThatIsntLoaded()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.windowuninstalled", "Uninstalled");
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        var window = Window(catalog);

        window.Rows.Single(row => row.Id == "tests.windowuninstalled").UninstallCommand.Execute().Subscribe();

        Assert.False(Directory.Exists(Path.Combine(_root.Path, "tests.windowuninstalled")));
        Assert.Equal("Uninstalled at the next start", window.Rows.Single(row => row.Id == "tests.windowuninstalled").StateText);
    }

    // A row is its folder's: a copy in a folder not named after its ID (unzipped by hand) is listed once, and uninstalling it deletes that
    // folder and leaves the plugin of the ID alone
    [AvaloniaFact]
    public void UninstallingACopyNamedOtherwiseDeletesItsFolderAlone()
    {
        var unzipped = Path.Combine(_root.Path, "tests.windowcopied-1.0.0");
        Directory.Move(TestPlugins.StageMadeUp(_root.Path, "tests.windowcopied", "Copied"), unzipped);
        var installed = TestPlugins.StageMadeUp(_root.Path, "tests.windowcopied", "Copied");
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        var window = Window(catalog);
        Assert.Equal(2, window.Rows.Count);
        var copy = window.Rows.Single(row => row.HasReason);
        Assert.Equal("its folder tests.windowcopied-1.0.0 isn't named after its ID tests.windowcopied", copy.Reason);

        copy.UninstallCommand.Execute().Subscribe();

        Assert.StartsWith("Uninstall: Delete the folder tests.windowcopied-1.0.0? It holds a copy of Copied (tests.windowcopied)", _asked.Single());
        Assert.False(Directory.Exists(unzipped));
        Assert.True(Directory.Exists(installed));
        Assert.False(catalog.Settings.IsRemoved("tests.windowcopied"));
        Assert.Equal("The folder tests.windowcopied-1.0.0 is deleted", window.Summary);
        Assert.Equal("Not loaded", window.Rows.Single(row => !row.HasReason).StateText);
    }

    [AvaloniaFact]
    public void TheWindowShowsItsRowsAndTheRestartNotice()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.windowshown", "Shown");
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        var model = Window(catalog);
        model.SetDisabled(model.Rows.Single(), true);
        var dialogue = new PluginsDialogue { DataContext = model };

        dialogue.Show();

        Assert.Equal(1, dialogue.FindControl<ItemsControl>("Plugins")!.ItemCount);
        Assert.True(dialogue.FindControl<TextBlock>("RestartNotice")!.IsVisible);
        Assert.Equal("Shown is disabled from the next start of TT Lab", dialogue.FindControl<TextBlock>("Summary")!.Text);
        model.CloseCommand.Execute().Subscribe();
        Assert.False(dialogue.IsVisible);
    }
}
