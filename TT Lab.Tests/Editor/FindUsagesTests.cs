using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Project.Links;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.Instance;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.ViewModels.Usages;
using TT_Lab.Views.Editors;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// Find usages lists what links to an asset in the Usages panel, from the project tree's rows, an asset's header and a link's menu: the holders
// with where each keeps its links, captioned like the inspector. Opening a link opens its holder's editor at the link's node
[Collection(ProjectCollection.Name)]
public sealed class FindUsagesTests : IDisposable
{
    private static readonly LinkIndexOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(20),
        MostDelay = TimeSpan.FromMilliseconds(200),
        PersistDelay = TimeSpan.FromMilliseconds(200),
    };

    private readonly TestProject _project = new();
    private readonly UsagesViewModel _panel = new();
    private LinkIndex? _index;

    public FindUsagesTests()
    {
        Locator.CurrentMutable.RegisterConstant(_panel);
    }

    public void Dispose()
    {
        _index?.Stop();
        Locator.CurrentMutable.UnregisterAll<UsagesViewModel>();
        _project.Dispose();
    }

    private Package Global => _project.Project.GlobalPackagePS2;

    private GameObject AddObject(string name, params LabURI[] slots)
    {
        var folder = _project.GetFolder(Global, "GameObject");
        var gameObject = (GameObject)AssetFactory.CreateAsset(typeof(GameObject), folder, name, string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<GameObject>(), created =>
        {
            var data = new GameObjectData(created) { Name = name };
            data.ObjectSlots.AddRange(slots);
            created.SetData(data);
            return AssetCreationStatus.Success;
        })!;
        gameObject.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
        return gameObject;
    }

    private async Task StartIndex()
    {
        _index = LinkIndex.Start(_project.Manager, _project.Project, Fast);
        await _index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private async Task ShowsTheCratesLink(GameObject wumpa, GameObject crate, Action find)
    {
        _panel.Holders.Clear();
        find();
        await WaitUntil(() => _panel.Holders.Count == 1 && !_panel.IsSearching);
        Assert.Equal(wumpa.URI, _panel.Target);
        Assert.Equal("Usages of Wumpa", _panel.Heading);
        var holder = Assert.Single(_panel.Holders);
        Assert.Equal((crate.URI.ToString(), "Crate", "Game Object, Global PS2"), (holder.Key, holder.Caption, holder.Detail));
        var location = Assert.Single(holder.Locations);
        Assert.Equal(("Object Slots › 0", LinkExtractors.Data), (location.Caption, location.Usage.Location.Kind));
    }

    // The tree's row, the asset header's More menu and a link's menu show what links to the asset in the panel, nothing links to an asset
    // nothing links to
    [AvaloniaFact]
    public async Task TheEntryPointsShowWhatLinksToTheAsset()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"));
        var wumpa = AddObject("Wumpa");
        var crate = AddObject("Crate", wumpa.URI);
        await StartIndex();

        var row = wumpa.GetResourceTreeElement();
        await row.CreateContextMenuAction();
        await ShowsTheCratesLink(wumpa, crate, () => row.MenuOptions.Single(option => Equals(option.Header, "Find usages")).Command!.Execute(null));

        var document = new DocumentViewModel(wumpa);
        document.Initialize();
        var window = new Window { Content = new DocumentView { ViewModel = document }, Width = 900, Height = 600 };
        window.Show();
        try
        {
            for (var i = 0; i < 10; i++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            var more = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(ToolTip.GetTip(button), DocumentModelView.MoreHint));
            Click(window, more);
            var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
            await WaitUntil(() => flyout.IsOpen);
            var find = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Find usages"));
            await ShowsTheCratesLink(wumpa, crate, () => find.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        }
        finally
        {
            window.Close();
            document.Close();
        }

        ((IAsset)crate).GetData<GameObjectData>();
        var crateDocument = new DocumentViewModel(crate);
        crateDocument.Initialize();
        try
        {
            var slot = EditorDescRegistry.GetDesc(crateDocument, crateDocument.PropertyGraph.Find("Root.AssetData.ObjectSlots[0]")!).Construct();
            slot.Activator.Activate();
            var items = PropertyMenu.Items(slot, null).OfType<MenuItem>().ToList();
            var findLinked = items.Single(item => Equals(item.Header, "Find usages of Wumpa"));
            await ShowsTheCratesLink(wumpa, crate, () => findLinked.Command!.Execute(null));
            // What isn't a link isn't offered it, the list of links either
            var slots = EditorDescRegistry.GetDesc(crateDocument, crateDocument.PropertyGraph.Find("Root.AssetData.ObjectSlots")!).Construct();
            slots.Activator.Activate();
            Assert.DoesNotContain(PropertyMenu.Items(slots, null).OfType<MenuItem>(), item => item.Header is string header && header.StartsWith("Find usages"));
        }
        finally
        {
            crateDocument.Close();
        }

        await _panel.FindAsync(crate.URI);
        Assert.Empty(_panel.Holders);
        Assert.Equal("Nothing links to Crate", _panel.Status);
    }

    // Opening a link opens its holder's editor with the link's node revealed and highlighted
    [AvaloniaFact]
    public async Task OpeningALinkOpensItsHolderAtItsNode()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"));
        var wumpa = AddObject("Wumpa");
        var crate = AddObject("Crate", LabURI.Empty, wumpa.URI);
        await StartIndex();
        using var editors = new TestEditors();

        await _panel.FindAsync(wumpa.URI);
        var location = Assert.Single(Assert.Single(_panel.Holders).Locations);
        Assert.Equal("Object Slots › 1", location.Caption);
        await _panel.OpenAsync(location);

        var tab = Assert.Single(editors.Tabs);
        Assert.Equal(crate.URI, tab.EditableResource);
        DocumentNodeViewModel? highlighted = null;
        await WaitUntil(() => (highlighted = Highlighted(tab.Document!.Root)) != null);
        Assert.Equal("Root.AssetData.ObjectSlots[1]", highlighted!.Property.Path);
    }

    // A default particle system's menu lists the scripts and command packs naming it or writing its index, each by its line (the line's text
    // its detail), and nothing else of its particles'; that what a script that doesn't parse refers to in its commands isn't known is said
    [AvaloniaFact]
    public async Task ADefaultParticleSystemsUsagesAreTheScriptsNamingIt()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"));
        _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: Global).Serialize();
        var particles = _project.Add(new DefaultParticles(), "Default Particles", 0x900, Global);
        var data = new DefaultParticleData(particles);
        data.ParticleSystems.AddRange(new[] { "CRATE_BREAK", "WATER_SPLASH" }.Select(name => new ParticleSystem { Name = name }));
        particles.SetData(data);
        particles.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        const string splash = "DoParticle({system = WATER_SPLASH}, {}, 0.0, 0.0, 0.0, 0.0);";
        var script = _project.Add(new BehaviourGraph(), "COM_SPLASH", 0x901, Global);
        script.SetData(new BehaviourGraphData(script)
        {
            Graph = $"behaviour COM_SPLASH {{\n   state S() {{\n      else {{\n         {splash}\n         DoParticle({{system = 1}}, {{}}, 0.0, 0.0, 0.0, 0.0);\n" +
                    "         DoParticle({system = CRATE_BREAK}, {}, 0.0, 0.0, 0.0, 0.0);\n      }\n   }\n}\n"
        });
        script.Serialize(SerializationFlags.SaveData);
        var shell = AddObject("Shell");
        ((IAsset)shell).GetData<GameObjectData>().BehaviourPack = splash + "\n";
        shell.Serialize(SerializationFlags.SaveData);
        var broken = _project.Add(new BehaviourGraph(), "COM_BROKEN", 0x903, Global);
        broken.SetData(new BehaviourGraphData(broken) { Graph = "behaviour COM_BROKEN {\n   state S() {\n      @\n   }\n}\n" });
        broken.Serialize(SerializationFlags.SaveData);
        await StartIndex();
        var document = new DocumentViewModel(particles);
        document.Initialize();
        try
        {
            var system = EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.AssetData.ParticleSystems[1]")!).Construct();
            system.Activator.Activate();
            var find = PropertyMenu.Items(system, null).OfType<MenuItem>().Single(item => Equals(item.Header, "Find usages of WATER_SPLASH"));
            find.Command!.Execute(null);
            await WaitUntil(() => _panel.Holders.Count == 2 && !_panel.IsSearching);
        }
        finally
        {
            document.Close();
        }

        Assert.Equal("Usages of particle system WATER_SPLASH", _panel.Heading);
        var inScript = _panel.Holders.Single(holder => holder.Key == script.URI.ToString()).Locations;
        Assert.Equal([("Line 4 › Particle system WATER_SPLASH", splash), ("Line 5 › Particle system 1, by its index", "DoParticle({system = 1}, {}, 0.0, 0.0, 0.0, 0.0);")],
            inScript.Select(location => (location.Caption, location.Detail)));
        var inPack = Assert.Single(_panel.Holders.Single(holder => holder.Key == shell.URI.ToString()).Locations);
        Assert.Equal(("Object's AgentLab Commands › Line 1 › Particle system WATER_SPLASH", splash), (inPack.Caption, inPack.Detail));
        Assert.EndsWith("1 script doesn't parse: what its commands refer to isn't known", _panel.Status);
        // Opened, the object's pack is where its reference is
        ((IAsset)shell).GetData<GameObjectData>();
        var shellDocument = new DocumentViewModel(shell);
        shellDocument.Initialize();
        try
        {
            Assert.Equal("Root.AssetData.BehaviourPack", UsageNavigation.NodeAt(shellDocument.PropertyGraph.Root, shell, inPack.Usage.Location)!.Path);
        }
        finally
        {
            shellDocument.Close();
        }
    }

    // A default system's usages are the references of its keys: its name in its particles' saved file and its index there, which the scripts
    // were written against, and the name its document gave it without saving, which a script written since names it by. Renamed and moved in
    // its document, the scripts naming its saved name, its name now and its saved index; once it's saved (the save renaming the scripts), Find
    // again looks for its name and index as they're saved now: the scripts writing its old index name another system
    [AvaloniaFact]
    public async Task ADefaultSystemsUsagesFollowItsNamesAndIndexBeforeAndAfterItsSaved()
    {
        var particles = AddDefaultParticles("CRATE_BREAK", "WATER_SPLASH");
        var saved = AddGraph("COM_SAVED", 0x901, Particle("WATER_SPLASH"), Particle("1"));
        var later = AddGraph("COM_LATER", 0x902, Particle("2"));
        await StartIndex();
        var document = new DocumentViewModel(particles);
        document.Initialize();
        try
        {
            document.PropertyGraph.Find("Root.AssetData.ParticleSystems")!.InsertElement(0, new ParticleSystem { Name = "FIRST" });
            document.PropertyGraph.Find("Root.AssetData.ParticleSystems[2].Name")!.SetValue("SPLASH");
            var now = AddGraph("COM_NOW", 0x903, Particle("SPLASH"));
            await FindUsagesOfSystem(document, 2, "SPLASH", 2);
            Assert.Equal("Usages of particle system SPLASH", _panel.Heading);
            Assert.Equal(new Dictionary<string, string[]> { [saved.URI.ToString()] = ["WATER_SPLASH", "1"], [now.URI.ToString()] = ["SPLASH"] }, Shown());

            document.Save();
            await WaitUntil(() => TestFiles.ReadShared(saved.FullDataPath).Contains("system = SPLASH"));
            await _panel.RefreshAsync();
            Assert.Equal(new Dictionary<string, string[]> { [saved.URI.ToString()] = ["SPLASH"], [now.URI.ToString()] = ["SPLASH"], [later.URI.ToString()] = ["2"] }, Shown());
        }
        finally
        {
            document.Close();
        }
    }

    // Of the systems of one name (the default chunk's four XXX), which scripts write by their indexes, a system is looked for by the index it
    // was saved at, whatever was taken out before it since; one put in since by its name alone (what a script written since names it by), one
    // taken out since by where it was saved
    [AvaloniaFact]
    public async Task ASystemIsLookedForByWhereItWasSavedAmongTheSystemsOfItsName()
    {
        var particles = AddDefaultParticles("XXX", "SPARK", "XXX", "XXX", "XXX");
        var script = AddGraph("COM_XXX", 0x901, Particle("2"), Particle("3"));
        var fire = AddGraph("COM_FIRE", 0x902, Particle("FIRE"), Particle("4"));
        await StartIndex();
        var document = new DocumentViewModel(particles);
        document.Initialize();
        try
        {
            var systems = document.PropertyGraph.Find("Root.AssetData.ParticleSystems")!;
            var first = (ParticleSystem)systems.Children[0].GetValue()!;
            systems.RemoveElement(systems.Children[0]);
            systems.InsertElement(4, new ParticleSystem { Name = "FIRE" });
            await FindUsagesOfSystem(document, 2, "XXX", 1);
            Assert.Equal(new Dictionary<string, string[]> { [script.URI.ToString()] = ["3"] }, Shown());

            var data = ((IAsset)particles).GetData<DefaultParticleData>();
            Assert.Equal(["#3"], UsagesCommands.KeysOf(data, data.ParticleSystems[2]).Order(StringComparer.Ordinal));
            Assert.Equal(["#1", "SPARK"], UsagesCommands.KeysOf(data, data.ParticleSystems[0]).Order(StringComparer.Ordinal));
            Assert.Equal(["FIRE"], UsagesCommands.KeysOf(data, data.ParticleSystems[4]).Order(StringComparer.Ordinal));
            Assert.Equal(["#0"], UsagesCommands.KeysOf(data, first).Order(StringComparer.Ordinal));
            await _panel.FindParticleSystemAsync(particles.URI, () => ("FIRE", UsagesCommands.KeysOf(data, data.ParticleSystems[4])));
            Assert.Equal(new Dictionary<string, string[]> { [fire.URI.ToString()] = ["FIRE"] }, Shown());
        }
        finally
        {
            document.Close();
        }
    }

    // Find again after the particles' changes were discarded (their data disposed, its lists emptied) looks for the system as it was saved:
    // by its saved name and index whether its names and list changed or only another of its values did, never by a name the discarded
    // changes gave it, and in the particles' data read since by its names there; a system they put in is gone with them, looked for by what
    // it was looked for by last
    [AvaloniaFact]
    public async Task FindAgainLooksForASystemOfDiscardedChangesAsItWasSaved()
    {
        var particles = AddDefaultParticles("CRATE_BREAK", "WATER_SPLASH");
        var saved = AddGraph("COM_SAVED", 0x901, Particle("WATER_SPLASH"), Particle("1"));
        var renamed = AddGraph("COM_RENAMED", 0x902, Particle("SPLASH"));
        var fire = AddGraph("COM_FIRE", 0x903, Particle("FIRE"));
        await StartIndex();
        var document = Open(particles);
        document.PropertyGraph.Find("Root.AssetData.ParticleSystems[1].GenRate")!.SetValue((Int16)5);
        await FindUsagesOfSystem(document, 1, "WATER_SPLASH", 1);
        Discard(document, particles);
        await _panel.RefreshAsync();
        Assert.Equal("Usages of particle system WATER_SPLASH", _panel.Heading);
        Assert.Equal(new Dictionary<string, string[]> { [saved.URI.ToString()] = ["WATER_SPLASH", "1"] }, Shown());

        document = Open(particles);
        document.PropertyGraph.Find("Root.AssetData.ParticleSystems[1].Name")!.SetValue("SPLASH");
        await _panel.RefreshAsync();
        Assert.Equal("Usages of particle system SPLASH", _panel.Heading);
        Assert.Equal(new Dictionary<string, string[]> { [saved.URI.ToString()] = ["WATER_SPLASH", "1"], [renamed.URI.ToString()] = ["SPLASH"] }, Shown());
        Discard(document, particles);
        await _panel.RefreshAsync();
        Assert.Equal("Usages of particle system WATER_SPLASH", _panel.Heading);
        Assert.Equal(new Dictionary<string, string[]> { [saved.URI.ToString()] = ["WATER_SPLASH", "1"] }, Shown());

        document = Open(particles);
        document.PropertyGraph.Find("Root.AssetData.ParticleSystems")!.InsertElement(2, new ParticleSystem { Name = "FIRE" });
        await FindUsagesOfSystem(document, 2, "FIRE", 1);
        Discard(document, particles);
        await _panel.RefreshAsync();
        Assert.Equal("Usages of particle system FIRE", _panel.Heading);
        Assert.Equal(new Dictionary<string, string[]> { [fire.URI.ToString()] = ["FIRE"] }, Shown());
    }

    // Saved since it was looked for (the save renaming the scripts and moving it), then another of its values changed and discarded: Find
    // again looks for the name and the place it was saved with last
    [AvaloniaFact]
    public async Task FindAgainLooksForASystemSavedAndThenDiscardedAsItWasSavedLast()
    {
        var particles = AddDefaultParticles("CRATE_BREAK", "WATER_SPLASH");
        var saved = AddGraph("COM_SAVED", 0x901, Particle("WATER_SPLASH"), Particle("1"));
        var later = AddGraph("COM_LATER", 0x902, Particle("2"));
        await StartIndex();
        var document = Open(particles);
        await FindUsagesOfSystem(document, 1, "WATER_SPLASH", 1);
        document.PropertyGraph.Find("Root.AssetData.ParticleSystems")!.InsertElement(0, new ParticleSystem { Name = "FIRST" });
        document.PropertyGraph.Find("Root.AssetData.ParticleSystems[2].Name")!.SetValue("SPLASH");
        document.Save();
        await WaitUntil(() => TestFiles.ReadShared(saved.FullDataPath).Contains("system = SPLASH"));
        document.PropertyGraph.Find("Root.AssetData.ParticleSystems[2].GenRate")!.SetValue((Int16)5);
        Discard(document, particles);
        await _panel.RefreshAsync();
        Assert.Equal("Usages of particle system SPLASH", _panel.Heading);
        Assert.Equal(new Dictionary<string, string[]> { [saved.URI.ToString()] = ["SPLASH"], [later.URI.ToString()] = ["2"] }, Shown());
    }

    // Its editors closed and its data let go of (EditorsViewModel.ReleaseUnusedAssetData) and read again, Find again looks for the system the
    // data read since has where it was saved, by its names there: a name given it since without saving too
    [AvaloniaFact]
    public async Task FindAgainFollowsASystemIntoItsParticlesReadAgain()
    {
        var particles = AddDefaultParticles("CRATE_BREAK", "WATER_SPLASH");
        var saved = AddGraph("COM_SAVED", 0x901, Particle("WATER_SPLASH"), Particle("1"));
        var renamed = AddGraph("COM_RENAMED", 0x902, Particle("SPLASH"));
        await StartIndex();
        var document = Open(particles);
        await FindUsagesOfSystem(document, 1, "WATER_SPLASH", 1);
        document.Close();
        particles.UnloadData();
        document = Open(particles);
        try
        {
            document.PropertyGraph.Find("Root.AssetData.ParticleSystems[1].Name")!.SetValue("SPLASH");
            await _panel.RefreshAsync();
            Assert.Equal("Usages of particle system SPLASH", _panel.Heading);
            Assert.Equal(new Dictionary<string, string[]> { [saved.URI.ToString()] = ["WATER_SPLASH", "1"], [renamed.URI.ToString()] = ["SPLASH"] }, Shown());
        }
        finally
        {
            document.Close();
        }
    }

    // The particles' editor and the default chunk's scene share the particles' data: the systems are kept as a save by either wrote them,
    // whichever made the change. Renamed in one and saved by the other, the system is looked for by its name and index as they're saved now
    // and the script writing its index is listed (its saved place was the one before that save, a name the saved file doesn't have)
    [AvaloniaFact]
    public async Task ASaveByTheOtherEditorOfTheParticlesKeepsTheirSystemsAsItWroteThem()
    {
        var particles = AddDefaultParticles("CRATE_BREAK", "WATER_SPLASH");
        var byIndex = AddGraph("COM_INDEX", 0x901, Particle("1"));
        await StartIndex();
        var renaming = Open(particles);
        var saving = Open(particles);
        try
        {
            renaming.PropertyGraph.Find("Root.AssetData.ParticleSystems[1].Name")!.SetValue("SPLASH");
            saving.Save();

            var data = ((IAsset)particles).GetData<DefaultParticleData>();
            Assert.Equal(("SPLASH", 1), ParticleSystemLinks.SavedPlaceOf(data, data.ParticleSystems[1]));
            Assert.Equal(["#1", "SPLASH"], UsagesCommands.KeysOf(data, data.ParticleSystems[1]).Order(StringComparer.Ordinal));
            await FindUsagesOfSystem(renaming, 1, "SPLASH", 1);
            Assert.Equal(new Dictionary<string, string[]> { [byIndex.URI.ToString()] = ["1"] }, Shown());
        }
        finally
        {
            renaming.Close();
            saving.Close();
        }
    }

    // A system renamed to another system's saved name, in a chain of renames or a swap, isn't looked for by that name: the scripts naming it
    // were written against the other system, which saving the renames names them after. They were listed under both
    [AvaloniaFact]
    public async Task ASystemRenamedToAnotherSystemsSavedNameIsntLookedForByIt()
    {
        var particles = AddDefaultParticles("CRATE_BREAK", "WATER_SPLASH");
        var crate = AddGraph("COM_CRATE", 0x901, Particle("CRATE_BREAK"));
        var splash = AddGraph("COM_SPLASH", 0x902, Particle("WATER_SPLASH"));
        await StartIndex();
        var document = Open(particles);
        try
        {
            var data = ((IAsset)particles).GetData<DefaultParticleData>();
            IEnumerable<string> Keys(int index) => UsagesCommands.KeysOf(data, data.ParticleSystems[index]).Order(StringComparer.Ordinal);
            document.PropertyGraph.Find("Root.AssetData.ParticleSystems[1].Name")!.SetValue("SPLASH");
            document.PropertyGraph.Find("Root.AssetData.ParticleSystems[0].Name")!.SetValue("WATER_SPLASH");
            Assert.Equal(["#0", "CRATE_BREAK"], Keys(0));
            Assert.Equal(["#1", "SPLASH", "WATER_SPLASH"], Keys(1));
            await FindUsagesOfSystem(document, 0, "WATER_SPLASH", 1);
            Assert.Equal(new Dictionary<string, string[]> { [crate.URI.ToString()] = ["CRATE_BREAK"] }, Shown());

            // The two names swapped
            document.PropertyGraph.Find("Root.AssetData.ParticleSystems[1].Name")!.SetValue("CRATE_BREAK");
            Assert.Equal(["#0", "CRATE_BREAK"], Keys(0));
            Assert.Equal(["#1", "WATER_SPLASH"], Keys(1));
            await FindUsagesOfSystem(document, 1, "CRATE_BREAK", 1);
            Assert.Equal(new Dictionary<string, string[]> { [splash.URI.ToString()] = ["WATER_SPLASH"] }, Shown());
        }
        finally
        {
            document.Close();
        }
    }

    // Its data loaded as opening its tab loads it, read from its file once it was let go of
    private static DocumentViewModel Open(IAsset asset)
    {
        asset.GetData<AbstractAssetData>();
        var document = new DocumentViewModel(asset);
        document.Initialize();
        return document;
    }

    // What closing its tab without saving does when no other editor uses the asset (TabbedEditorViewModel.RevertToSaved): its metadata read
    // again and its data disposed
    private static void Discard(DocumentViewModel document, SerializableAsset asset)
    {
        asset.ReadSaved();
        asset.Dispose();
        document.Close();
    }

    private DefaultParticles AddDefaultParticles(params string[] systems)
    {
        _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: Global).Serialize();
        // In the default chunk's folder, where their data is read from again once it's let go of
        var particles = _project.Add(new DefaultParticles { Chunk = "startup/default" }, "Default Particles", 0x900, Global);
        var data = new DefaultParticleData(particles);
        data.ParticleSystems.AddRange(systems.Select(name => new ParticleSystem { Name = name }));
        particles.SetData(data);
        particles.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        return particles;
    }

    private static string Particle(string system) => $"DoParticle({{system = {system}}}, {{}}, 0.0, 0.0, 0.0, 0.0);";

    private BehaviourGraph AddGraph(string name, UInt32 id, params string[] commands)
    {
        var graph = _project.Add(new BehaviourGraph(), name, id, Global);
        var body = string.Concat(commands.Select(command => $"         {command}\n"));
        graph.SetData(new BehaviourGraphData(graph) { Graph = $"behaviour {name} {{\n   state S() {{\n      else {{\n{body}      }}\n   }}\n}}\n" });
        graph.Serialize(SerializationFlags.SaveData);
        return graph;
    }

    // The menu of the system of the index has Find usages of its name, which shows the holders' usages
    private async Task FindUsagesOfSystem(DocumentViewModel document, int index, string name, int holders)
    {
        var system = EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find($"Root.AssetData.ParticleSystems[{index}]")!).Construct();
        system.Activator.Activate();
        PropertyMenu.Items(system, null).OfType<MenuItem>().Single(item => Equals(item.Header, $"Find usages of {name}")).Command!.Execute(null);
        await WaitUntil(() => _panel.Holders.Count == holders && !_panel.IsSearching);
    }

    // What the panel shows: each holder's references as they're written
    private Dictionary<string, string[]> Shown() =>
        _panel.Holders.ToDictionary(holder => holder.Key, holder => holder.Locations.Select(location => location.Usage.Location.Text).ToArray());

    private static DocumentNodeViewModel? Highlighted(DocumentNodeViewModel node)
    {
        if (node.IsHighlighted)
        {
            return node;
        }

        return node is DocumentCompositeViewModel composite ? composite.Nodes.Select(Highlighted).FirstOrDefault(found => found != null) : null;
    }

    // Clicks are hit tested by what the compositor got last (PrefabDragAndSearchTests.Render)
    private static void Click(Window window, Control control)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.True(condition());
    }
}
