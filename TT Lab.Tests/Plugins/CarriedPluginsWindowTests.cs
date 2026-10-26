using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TT_Lab.Controls;
using TT_Lab.Mods;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Plugins;

namespace TT_Lab.Tests.Plugins;

// What TT Lab shows of the plugins mods carry: the question whether one may run, the Plugins window's row of a part loaded and its Forget,
// and marks only of plugins with a core part
[Collection(PluginCollection.Name)]
public sealed class CarriedPluginsWindowTests(LoadedEditorPlugin plugin) : IDisposable
{
    private static readonly PluginConsent Water = new("x.water", "1.0.0", new string('a', 64), ["Beach Remix"]);

    private readonly TestPlugins.Root _root = new();
    private readonly Func<string, string, Task<bool>> _confirm = PluginsViewModel.Confirm;

    public void Dispose()
    {
        PluginsViewModel.Confirm = _confirm;
        _root.Dispose();
    }

    private PluginsViewModel Window(PluginCatalog catalog)
    {
        PluginsViewModel.Confirm = (_, _) => Task.FromResult(true);
        return new PluginsViewModel(catalog);
    }

    // The question says what runs, carried by what, by which part, and only Allow allows it: closing it doesn't
    [AvaloniaFact]
    public async Task TheQuestionAllowsOnlyWhatItsAllowButtonDoes()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            Assert.True(await Answer(owner, "AllowButton"));
            Assert.False(await Answer(owner, "DontAllowButton"));
            Assert.False(await Answer(owner, null));
        }
        finally
        {
            owner.Close();
        }
    }

    private static async Task<bool> Answer(Window owner, string? button)
    {
        var answered = PluginConsentDialogue.Ask(Water, owner);
        Dispatcher.UIThread.RunJobs();
        var dialogue = Assert.IsType<PluginConsentDialogue>(Assert.Single(owner.OwnedWindows));
        Assert.Contains("Beach Remix carries the plugin x.water 1.0.0, whose core part runs code on this computer", dialogue.FindControl<TextBlock>("Message")!.Text);
        Assert.Equal($"Its core part's SHA-256: {Water.CorePartSha256}", dialogue.FindControl<SelectableTextBlock>("Hash")!.Text);
        if (button == null)
        {
            dialogue.Close();
        }
        else
        {
            dialogue.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        Dispatcher.UIThread.RunJobs();
        return await answered;
    }

    // The plugins of mods allowed to run are said and forgotten together, the copies of their parts no start loaded deleted
    [AvaloniaFact]
    public async Task ThePluginsOfModsAllowedAreForgotten()
    {
        var consents = new PluginConsentStore(Path.Combine(_root.Path, PluginConsentStore.FileName));
        consents.Allow(Water);
        var copy = Path.Combine(_root.Path, PluginCatalog.CarriedFolder, "x.water", "1.0.0-aaaaaaaaaaaa");
        Directory.CreateDirectory(copy);
        await File.WriteAllTextAsync(Path.Combine(copy, PluginManifest.FileName), "{}");
        var window = Window(TestPlugins.Catalog(_root.Path));
        Assert.True(window.HasConsents);
        Assert.Equal("1 plugin a mod carries is allowed to run", window.ConsentsText);

        await window.ForgetConsentsAsync();

        Assert.Empty(consents.Allowed);
        Assert.False(Directory.Exists(copy));
        Assert.Equal("1 plugin of a mod is asked about again, 1 copy of their parts deleted", window.Summary);
        Assert.False(window.HasConsents);
    }

    // A part a mod carries, loaded: its row names the mods carrying it, and it isn't uninstalled from the plugins folder nor enabled or disabled
    // for the next start, it loads when a project needs it
    [AvaloniaFact]
    public void ACarriedPartsRowNamesItsMods()
    {
        var catalog = TestPlugins.Catalog(_root.Path);
        var folder = Path.Combine(_root.Path, PluginCatalog.CarriedFolder, "x.water", "1.0.0-aaaaaaaaaaaa");
        var manifest = new PluginManifest { Id = "x.water", Name = "Water", Version = "1.0.0", Core = new PluginPart("core/Water.dll", "Water.Entry") };
        catalog.AddCarried(new PluginEntry(folder, PluginSource.Mod)
        {
            Manifest = manifest, Info = new PluginInfo("x.water", "Water", "1.0.0", 1, folder, PluginSource.Mod), State = PluginState.Loaded, CarriedBy = ["Beach Remix"]
        });

        var row = Window(catalog).Rows.Single(row => row.Id == "x.water");

        Assert.Equal("carried by Beach Remix", row.Source);
        Assert.Equal("x.water 1.0.0 · plugin API 1 · carried by Beach Remix · core part", row.Details);
        Assert.False(row.CanUninstall);
        Assert.False(row.CanToggle);
    }

    // A project needs core parts: a loaded plugin of an editor part alone can't be marked as needed, the test plugin can
    [AvaloniaFact]
    public void OnlyPluginsWithACorePartAreMarkedAsNeeded()
    {
        var folder = Path.Combine(_root.Path, "tests.windoweditor");
        TestPlugins.WriteAssembly(Path.Combine(folder, "editor", "WindowEditor.dll"), "WindowEditor", new Version(1, 0, 0, 0), types: ["WindowEditor.Entry"]);
        var manifest = new PluginManifest { Id = "tests.windoweditor", Name = "Editor only", Version = "1.0.0", Editor = new PluginPart("editor/WindowEditor.dll", "WindowEditor.Entry") };
        File.WriteAllBytes(Path.Combine(folder, PluginManifest.FileName), manifest.ToBytes());
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        // As the host has it once its editor part loaded
        catalog.Find("tests.windoweditor")!.State = PluginState.Loaded;
        using var project = new TestProject();

        var window = Window(catalog);

        var editorOnly = window.Rows.Single(row => row.Id == "tests.windoweditor");
        Assert.True(editorOnly.HasProject);
        Assert.False(editorOnly.CanMarkNeeded);
        Assert.Contains("no core part", editorOnly.MarkNeededHint);
        var withCore = Window(plugin.Catalog).Rows.Single(row => row.Id == TestPlugins.CoreId);
        Assert.True(withCore.CanMarkNeeded);
    }
}
