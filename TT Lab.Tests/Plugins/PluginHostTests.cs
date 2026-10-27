using System.Runtime.Loader;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Commands;
using TT_Lab.Plugins;
using TT_Lab.Rendering.Providers;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Panels;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.Tests.Plugins;

// A plugin's editor part loaded the way TT Lab loads it as it starts (PluginHost): its compiled views and avares:// resources, its panel a
// singleton of the container, its scanned providers and linked fields, its editor key, what its attribute and desc set over its editors, what
// it registers its own and what TT Lab has staying TT Lab's, a failing one taken back from every registry
[Collection(PluginCollection.Name)]
public sealed class PluginHostTests(LoadedEditorPlugin plugin) : IDisposable
{
    private readonly TestPlugins.Root _root = new();

    public void Dispose() => _root.Dispose();

    [AvaloniaFact]
    public void ThePluginsViewShowsThroughTheViewLocatorWithItsResources()
    {
        var panel = Activator.CreateInstance(plugin.EditorType("TestPanelViewModel"))!;

        var view = new ViewLocator().Build(panel)!;

        Assert.Same(plugin.EditorType("TestPanelView"), view.GetType());
        Assert.IsType<PluginLoadContext>(AssemblyLoadContext.GetLoadContext(view.GetType().Assembly));
        var window = new Window { Content = view };
        window.Show();
        Assert.Equal("Hello from the test plugin's panel", view.FindControl<TextBlock>("Greeting")!.Text);
        var icon = Assert.IsType<Bitmap>(view.FindControl<Image>("Icon")!.Source);
        Assert.Equal(4, icon.PixelSize.Width);
        window.Close();
    }

    [Fact]
    public void ThePluginsPanelIsASingletonOfTheContainer()
    {
        var panelType = plugin.EditorType("TestPanelViewModel");
        using var services = plugin.Services.BuildServiceProvider();

        Assert.Same(services.GetRequiredService(panelType), services.GetRequiredService(panelType));
        Assert.Same(panelType, DockPanels.Find("tests.core/panel")!.PanelType);
        Assert.NotNull(services.GetService(plugin.EditorType("TestService")));
        Assert.Contains(ShellMenus.All, command => command is { Menu: ShellMenus.Window, Header: "Test Panel" });
    }

    // Its project events come with the core part's: ready once the project's tree is built, closing before anything of it goes
    [AvaloniaFact]
    public void TheEditorPartFollowsTheProjects()
    {
        var editor = plugin.EditorType("TestEditor");
        int Count(string name) => (int)editor.GetProperty(name)!.GetValue(null)!;
        var (opened, closed) = (Count("ProjectsOpened"), Count("ProjectsClosed"));
        using var project = new TestProject();
        PluginHost.FollowProjects(project.Manager);

        typeof(TT_Lab.Project.ProjectManager).GetMethod("TellReady", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(project.Manager, null);
        Assert.Equal(opened + 1, Count("ProjectsOpened"));
        project.Manager.CloseProject();

        Assert.Equal(closed + 1, Count("ProjectsClosed"));
    }

    [Fact]
    public void TheScannedProviderAndLinkedFieldsAreFound()
    {
        var data = plugin.CoreType("TestNoteData");

        Assert.Same(plugin.EditorType("TestNoteObjects"), ViewportObjectProviders.ProviderFor(data)!.GetType());
        Assert.Contains(LinkedFields.Registered, set => set.GetType() == plugin.EditorType("TestNoteFields"));
    }

    [Fact]
    public void ThePluginsEditorKeyGivesItsDesc()
    {
        Assert.Same(plugin.EditorType("TestNoteEditorDesc"), EditorDescRegistry.TypeOf("tests.core/note"));
    }

    // Its core part's attribute captions, hints and hides the editors of the properties it's on (its applier) and its desc puts its editor's
    // caption above it, what TT Lab's appliers and descs do: the members they set are public, the plugin is built against the surface alone
    [AvaloniaFact]
    public void ThePluginsAttributeAndDescSetWhatItsEditorsShow()
    {
        using var project = new TestProject();
        var note = project.Add((SerializableAsset)Activator.CreateInstance(plugin.CoreType("TestNote"))!, "Note");
        note.SetData((AbstractAssetData)Activator.CreateInstance(plugin.CoreType("TestNoteData"), (IAsset)note)!);
        var document = new DocumentViewModel(note);
        document.Initialize();
        try
        {
            var shade = document.PropertyGraph.Find("Root.AssetData.Shade")!;
            var editor = EditorDescRegistry.GetDesc(document, shade).Construct();
            Assert.Equal("Shading", editor.Caption);
            Assert.Equal("How dark the note's marker is", editor.Hint);
            Assert.True(editor.IsVisible);
            var hidden = (EditorParamWrapperBaseAttribute)Activator.CreateInstance(plugin.CoreType("NoteRemarkAttribute"), "Hidden")!;
            hidden.GetType().GetProperty("Hidden")!.SetValue(hidden, true);
            EditorAttributeAppliers.Apply(hidden, editor);
            Assert.False(editor.IsVisible);
            Assert.Equal("Hidden", editor.Caption);

            // A model's editor shows its caption in a header, the desc's shows it above like a field's
            var desc = (EditorDesc)Activator.CreateInstance(plugin.EditorType("TestNoteEditorDesc"))!;
            var keyed = (desc with { Document = document, Node = shade }).Construct();
            Assert.True(keyed.IsCaptionVisible);
            Assert.Equal(Avalonia.Controls.Dock.Top, keyed.Orientation);
            Assert.False(new GenericEditorDesc { Document = document, Node = shade }.Construct().IsCaptionVisible);
        }
        finally
        {
            document.Close();
        }
    }

    // Everything it registered is its own, but what TT Lab has: Tools > Plugins... stays TT Lab's
    [Fact]
    public void WhatThePluginRegistersIsItsOwn()
    {
        var info = plugin.Core.Info!;
        var registries = ExtensionLedger.Of(info).Select(extension => extension.Registry).ToHashSet();

        Assert.Superset(new HashSet<string> { "TypeKeys", "LinkExtractors", "EditorKeys", "EditorAttributeAppliers", "ResourceTreeRows", "AssetIcons", "ShellMenus",
            "DockPanels", "ViewportObjectProviders", "LinkedFields", "AssetCommands", "ViewportCommands", "PropertyCommands", "AssetCreationEntries",
            "RawItemFormats" }, registries);
        Assert.Same(info, ExtensionLedger.OwnerOfKey(nameof(ShellMenus), "tests.core/hello"));
        Assert.Same(info, ExtensionLedger.OwnerOfKey(nameof(ShellMenus), "window.panels.tests.core/panel"));
        Assert.Equal("Plugins...", ShellMenus.All.Single(command => command.Id == "tt-lab.tools.plugins").Header);
        Assert.Null(ExtensionLedger.OwnerOfKey(nameof(ShellMenus), "tt-lab.tools.plugins"));
    }

    // An editor part failing fails its plugin and takes back what both parts registered, in every registry
    [Fact]
    public void AFailingEditorPartsRegistrationsAreTakenBack()
    {
        var folder = TestPlugins.Stage(_root.Path, "tests.failingeditor", manifest =>
        {
            manifest["Core"]!["Entry"] = "TestPlugin.Core.QuietCore";
            manifest["Editor"]!["Entry"] = "TestPlugin.Editor.ThrowingEditor";
        }, LoadedEditorPlugin.EditorProject);
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        catalog.LoadCores();
        var entry = catalog.Find("tests.failingeditor")!;
        var services = new ServiceCollection();

        Assert.False(PluginHost.LoadEditor(entry, services, _root.Path));

        Assert.Equal(PluginState.Failed, entry.State);
        Assert.Equal("its entry point failed: InvalidOperationException: The editor part gave up", entry.Reason);
        Assert.Empty(ExtensionLedger.Of(entry.Info!));
        Assert.Null(EditorDescRegistry.TypeOf("tests.failingeditor/note"));
        Assert.DoesNotContain(ShellMenus.All, command => command.Id.StartsWith("tests.failingeditor/") || command.Header == "Failed Panel");
        Assert.Null(DockPanels.Find("tests.failingeditor/panel"));
        Assert.DoesNotContain(AssetCreationEntries.In(AssetCreationPlace.Normal), creation => creation.AssetType.Assembly == entry.CoreAssembly);
        Assert.DoesNotContain(AssetCommands.All, command => command.Id.StartsWith("tests.failingeditor/"));
        Assert.DoesNotContain(ViewportCommands.All, command => command.Id.StartsWith("tests.failingeditor/"));
        Assert.DoesNotContain(PropertyCommands.All, command => command.Id.StartsWith("tests.failingeditor/"));
        Assert.DoesNotContain("failed", EnumMembers.HintOf(typeof(Enums.AiPathFlags), nameof(Enums.AiPathFlags.NeedsJump)) ?? string.Empty);
        Assert.Empty(ForeignPropertyAttributes.Of(typeof(Twinsanity.TwinsanityInterchange.Common.Vector2).GetProperty("X")!));
        Assert.Empty(services);
        Assert.False(TypeKeys.IsRegistered(entry.CoreAssembly!));
        Assert.True(Directory.Exists(folder));
    }

    // The API gate: an editor part older than TT Lab loads leaves its core part loaded, saying why
    [Fact]
    public void AnEditorPartOutOfRangeLeavesTheCorePartLoaded()
    {
        TestPlugins.Stage(_root.Path, "tests.oldeditor", manifest => manifest["Core"]!["Entry"] = "TestPlugin.Core.QuietCore", LoadedEditorPlugin.EditorProject);
        var catalog = TestPlugins.Catalog(_root.Path, new PluginApiRange(2, 1, 2));
        catalog.Discover();

        catalog.LoadCores();

        var entry = catalog.Find("tests.oldeditor")!;
        Assert.Equal(PluginState.Loaded, entry.State);
        Assert.False(entry.LoadsEditor);
        Assert.Null(entry.EditorAssembly);
        Assert.Contains("its editor part was built for plugin API 1, older than this TT Lab loads (2 to 2): update the plugin, its core part is loaded",
            entry.EditorReason);
        Assert.Contains("loaded but for its editor part", PluginHost.Describe(entry));
    }

    // The tests' application starts no plugins: the user's plugins folder isn't read, only what tests load is
    [Fact]
    public void TheTestApplicationLoadsNoPlugins()
    {
        Assert.Null(PluginCatalog.Current);
        Assert.All(PluginLoader.All, entry => Assert.StartsWith("tests.", entry.Id));
    }

    [Fact]
    public void TheSelfTestPassesOnlyWhenEveryPluginLoads()
    {
        var good = Path.Combine(_root.Path, "good");
        TestPlugins.Stage(good, "tests.selftest", manifest => manifest["Core"]!["Entry"] = "TestPlugin.Core.QuietCore", LoadedEditorPlugin.EditorProject);
        var output = new StringWriter();
        Assert.Equal(0, PluginSelfTest.Run(good, output));
        // What a publish can leave out, a package only TT Lab.Core references, loads first
        Assert.StartsWith("Every assembly TT Lab.Core and TwinTech reference loads", output.ToString());
        Assert.Contains("Plugin Test plugin (tests.selftest 1.0.0, plugin API 1)", output.ToString());
        Assert.Contains(": loaded", output.ToString());

        var bad = Path.Combine(_root.Path, "bad");
        TestPlugins.StageMadeUp(bad, "tests.selftestnewer", "MadeUp", pluginApi: PluginApi.Version + 1);
        output = new StringWriter();
        Assert.Equal(1, PluginSelfTest.Run(bad, output));
        Assert.Contains("skipped, it was built for plugin API", output.ToString());

        var empty = Path.Combine(_root.Path, "empty");
        Directory.CreateDirectory(empty);
        Assert.Equal(1, PluginSelfTest.Run(empty, new StringWriter()));
        Assert.Equal(2, PluginSelfTest.Run(Path.Combine(_root.Path, "nowhere"), new StringWriter()));
        // A folder that's a plugin itself
        var itself = TestPlugins.Stage(Path.Combine(_root.Path, "itself"), "tests.selftestitself", manifest => manifest["Core"]!["Entry"] = "TestPlugin.Core.QuietCore",
            LoadedEditorPlugin.EditorProject);
        Assert.Equal(0, PluginSelfTest.Run(itself, new StringWriter()));
    }
}
