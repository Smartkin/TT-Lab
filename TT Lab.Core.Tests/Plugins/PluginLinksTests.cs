using System.Collections.Concurrent;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Assets.Replace;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Plugins;

// A plugin's format of its own (the test plugin's lists: a line "link <URI>" each, .links and .frozen) keeps links like TT Lab's: the index
// finds them where they are, Replace everywhere, moving and duplicating and a mod's export write them through the plugin's extractor's
// rewriter (ILinkRewriter), and a plugin without one has them left, told "<plugin> can't rewrite its files"; the index is made again for
// another version of the plugin, and its data files are followed like TT Lab's
[Collection(PluginCollection.Name)]
public sealed class PluginLinksTests : IDisposable
{
    private static readonly LinkIndexOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(20),
        MostDelay = TimeSpan.FromMilliseconds(200),
        PersistDelay = TimeSpan.FromMilliseconds(200),
        Persist = false,
    };

    private const string CantRewrite = "Test plugin can't rewrite its files";

    private readonly LoadedTestPlugin _plugin;
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = AssetRelocation.Ask;
    private readonly Func<AssetRelocation.NameRequest, Task<AssetRelocation.NameAnswer?>> _askName = AssetRelocation.AskName;
    private TestProject _project = new();
    private LinkIndex? _index;
    private UInt32 _nextId = 0x100;

    public PluginLinksTests(LoadedTestPlugin plugin)
    {
        _plugin = plugin;
        // A folder's copies named all at once, each as suggested
        AssetRelocation.Ask = (title, _, answers) => Task.FromResult<int?>(answers.Count == 0 ? null : title == "Duplicate" ? 1 : 0);
        AssetRelocation.AskName = request => Task.FromResult<AssetRelocation.NameAnswer?>(new AssetRelocation.NameAnswer(request.Suggested, false));
    }

    public void Dispose()
    {
        AssetRelocation.Ask = _ask;
        AssetRelocation.AskName = _askName;
        _index?.Stop();
        _project.Dispose();
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private Package AddPackage(string name)
    {
        var package = new Package(name);
        package.AddDependency(RetailPackages.UriOf(TT_Lab.Project.Project.GamePlatform.PS2, false));
        package.RegenerateUri();
        _project.AssetManager.AddAsset(package);
        Project.BasePackage.AddDependency(package.URI);
        package.Serialize();
        return package;
    }

    private GameObject AddObject(string name, Package package)
    {
        var gameObject = _project.Add(new GameObject(), name, _nextId++, package);
        gameObject.SetData(new GameObjectData(gameObject) { Name = name, IntProperties = [0, 255] });
        gameObject.Serialize(SerializationFlags.SaveData);
        return gameObject;
    }

    // A list of the test plugin's type (TestLinkList, or TestFrozenList), its file's lines as given
    private SerializableAsset AddList(string type, string name, Package package, string text)
    {
        var list = _project.Add((SerializableAsset)Activator.CreateInstance(_plugin.Core.CoreAssembly!.GetType($"TestPlugin.Core.{type}")!)!, name, _nextId++, package);
        list.Serialize();
        File.WriteAllText(list.FullDataPath, text);
        return list;
    }

    private async Task StartIndex()
    {
        _project.Manager.WorkableProject = true;
        _index?.Stop();
        _index = LinkIndex.Start(_project.Manager, Project, Fast);
        await _index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static string Lines(params LabURI[] links) => "# fruit\n" + string.Concat(links.Select(link => $"link {link}\n"));

    // The index has a list's links of the plugin's kinds and where each is in its file, which Find Usages lists
    [Fact]
    public async Task ThePluginsLinksAreIndexedWhereTheyAre()
    {
        var mine = AddPackage("Mine");
        var wumpa = AddObject("WUMPA", mine);
        var basket = AddList("TestLinkList", "Basket", mine, Lines(wumpa.URI, wumpa.URI));
        var freezer = AddList("TestFrozenList", "Freezer", mine, Lines(wumpa.URI));
        await StartIndex();

        var holders = await _index!.HoldersOf([wumpa.URI]);
        Assert.Equal([(freezer.URI.ToString(), "tests.core/frozen"), (basket.URI.ToString(), "tests.core/links")],
            holders.Select(link => (link.Holder, link.Kind)).Distinct().Order().ToList());
        var usages = await _index.UsagesOf([wumpa.URI]);
        var text = File.ReadAllText(basket.FullDataPath);
        var inBasket = usages.Where(usage => usage.Holder == basket.URI.ToString()).ToList();
        Assert.Equal(2, inBasket.Count);
        Assert.All(inBasket, usage => Assert.Equal(wumpa.URI.ToString(), text[usage.Location.Span!.Value.Start..usage.Location.Span.Value.End]));
    }

    // Replacing writes a list's links through the plugin's rewriter (and undoing puts them back), a frozen list's are left with the reason; a
    // move gives the list the new URI and leaves the frozen list's links as they are, telling so; a duplicate's list links the copies
    [Fact]
    public async Task ReplaceMoveAndDuplicateWriteThePluginsFormatThroughItsRewriter()
    {
        var mine = AddPackage("Mine");
        var wumpa = AddObject("WUMPA", mine);
        var apple = AddObject("APPLE_TREE", mine);
        var basket = AddList("TestLinkList", "Basket", mine, Lines(wumpa.URI, apple.URI));
        var freezer = AddList("TestFrozenList", "Freezer", mine, Lines(wumpa.URI, apple.URI));
        var frozen = File.ReadAllText(freezer.FullDataPath);
        _project.BuildProjectTree(Path.Combine(mine.Name, "Fruit"));
        await StartIndex();

        var plan = await ReplacePlan.MakeAsync(wumpa.URI, apple.URI);
        var inFreezer = Assert.Single(plan.Usages, usage => usage.Holder == freezer.URI.ToString());
        Assert.Equal((ReplaceSkip.Unsupported, CantRewrite), (inFreezer.Skip, inFreezer.Reason));
        var inBasket = Assert.Single(plan.Usages, usage => usage.Holder == basket.URI.ToString());
        Assert.Equal(apple.URI.ToString(), inBasket.Written);
        await ReplaceExecutor.RunAsync(plan, plan.Usages);
        Assert.Equal(Lines(apple.URI, apple.URI), File.ReadAllText(basket.FullDataPath));
        Assert.Equal(frozen, File.ReadAllText(freezer.FullDataPath));
        Assert.True(await ReplaceJournal.UndoAsync(Project));
        Assert.Equal(Lines(wumpa.URI, apple.URI), File.ReadAllText(basket.FullDataPath));

        var warnings = new ConcurrentQueue<string>();
        void Listen(string line, Log.LogType type)
        {
            if (type == Log.LogType.Warning)
            {
                warnings.Enqueue(line);
            }
        }

        var oldApple = apple.URI;
        Log.LineWritten += Listen;
        try
        {
            Assert.True(await AssetRelocation.MoveAsync(apple, _project.GetFolder(mine, "Fruit")));
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        Assert.NotEqual(oldApple, apple.URI);
        Assert.Equal(Lines(wumpa.URI, apple.URI), File.ReadAllText(basket.FullDataPath));
        Assert.Equal(frozen, File.ReadAllText(freezer.FullDataPath));
        Assert.Contains(warnings, warning => warning.Contains($"{CantRewrite}: Freezer keeps its links to {oldApple}"));

        // A folder of a list and what it links to duplicated: the copy's list links the copies
        var fruit = _project.GetFolder(mine, "Fruit");
        var listed = AddList("TestLinkList", "Picked", mine, Lines(apple.URI));
        Assert.True(await AssetRelocation.MoveAsync(listed, fruit));
        var copy = Assert.IsType<Folder>(await AssetRelocation.DuplicateAsync(fruit));
        var copies = copy.Children.Select(_project.AssetManager.GetAsset).ToDictionary(asset => asset.Alias);
        Assert.Equal(Lines(copies["APPLE_TREE (2)"].URI), File.ReadAllText(copies["Picked (2)"].FullDataPath));
        Assert.Equal(Lines(apple.URI), File.ReadAllText(listed.FullDataPath));
    }

    // A mod's export renames a list's links through the plugin's rewriter, and refuses a frozen list linking into a package it renames
    [Fact]
    public async Task TheExportRenamesThePluginsFormatThroughItsRewriter()
    {
        _project.Dispose();
        _project = new TestProject(legacy: false);
        Project.RecordRelease(TestMod.Ps2Pal);
        var objects = AddPackage("Objects");
        var wumpa = AddObject("WUMPA", objects);
        var basket = AddList("TestLinkList", "Basket", objects, Lines(wumpa.URI));
        var freezer = AddList("TestFrozenList", "Freezer", objects, Lines(wumpa.URI));
        _project.WriteRetail();
        RetailManifest.Write(Project, RetailPackages.Names);
        const string id = "smartkin.fruit";

        var plan = await ModExporter.PlanAsync(Project, new ModInfo { Id = id, Name = "Fruit", Version = "1.0.0", Authors = ["Smartkin"] });

        var basketFile = Assert.Single(plan.Files, file => file.Asset == basket && file.Entry.EndsWith(".links", StringComparison.Ordinal));
        Assert.Equal(ExportFileKind.PluginFormat, basketFile.Kind);
        var renamed = plan.Renamer.RenamePluginFile(LinkHolder.Of(basket, Project.ProjectPath, Project.Overrides), basketFile.Source);
        Assert.Equal(Lines(new LabURI($"res://{id}.Objects/GameObject/WUMPA")), System.Text.Encoding.UTF8.GetString(renamed));
        Assert.Contains(plan.Errors, error => error.Message.Contains($"{CantRewrite}: Freezer keeps its links to {wumpa.URI}"));
        _ = freezer;
    }

    // The index's file is made again whole for another version of a plugin owning one of its extractors
    [Fact]
    public void TheIndexsFingerprintFollowsThePluginsVersion()
    {
        var fingerprint = LinkExtractors.Fingerprint();
        Assert.Contains($"tests.core@{_plugin.Core.Info!.Version}@", fingerprint);
        Assert.Contains("tests.core/links=TestPlugin.Core.LinkListExtractor", fingerprint);
        Assert.NotEqual(PluginFingerprints.Of([("tests.core", "1.0.0", "a")]), PluginFingerprints.Of([("tests.core", "1.0.1", "a")]));

        var path = LinkIndexFile.PathOf(_project.Project.ProjectPath);
        var core = LinkIndexFile.CoreFingerprint();
        LinkIndexFile.Write(path, core, fingerprint, []);
        Assert.NotNull(LinkIndexFile.Read(path, core, fingerprint));
        Assert.Null(LinkIndexFile.Read(path, core, fingerprint.Replace($"tests.core@{_plugin.Core.Info.Version}@", "tests.core@9.9.9@")));
    }

    // The plugin's data files are what assets keep their data in: written by another program, they're handed to hot reloading
    [Fact]
    public async Task ThePluginsDataFilesAreFollowed()
    {
        Assert.True(AssetFileKinds.IsDataFile("Basket.links"));
        Assert.True(AssetFileKinds.IsDataFile("Freezer.FROZEN"));
        var mine = AddPackage("Mine");
        var basket = AddList("TestLinkList", "Basket", mine, Lines());
        var written = new ConcurrentQueue<string>();
        using var watcher = new ProjectTreeWatcher(Project.ProjectPath, () => { }, paths =>
        {
            foreach (var path in paths)
            {
                written.Enqueue(path);
            }
        });

        await File.WriteAllTextAsync(basket.FullDataPath, Lines(new LabURI("res://Mine/GameObject/WUMPA")));
        for (var i = 0; i < 100 && written.IsEmpty; i++)
        {
            await Task.Delay(50);
        }

        Assert.Contains(Path.GetFullPath(basket.FullDataPath), written.Select(Path.GetFullPath));
    }

    // What a plugin's extractor throws is told once naming the plugin and the function (PluginCallbacks) and costs that call alone: the index
    // reads the holders on, TT Lab's and the other extractors' links of them indexed, and a query lists the other extractors' places. Its
    // holders were warned of one by one without the plugin's name, and a Locate throwing more than a file's error failed the query
    [Fact]
    public async Task WhatAPluginsExtractorThrowsIsToldOnceNamingThePlugin()
    {
        var broken = new PluginInfo("tests.brokenlinks", "Broken links", "1.0.0", 1, string.Empty, PluginSource.Installed);
        var told = new List<string>();
        void Listen(string line, Log.LogType type)
        {
            if (type == Log.LogType.Error && line.Contains(broken.ToString()))
            {
                lock (told)
                {
                    told.Add(line[line.IndexOf(broken.ToString(), StringComparison.Ordinal)..]);
                }
            }
        }

        using (ExtensionLedger.EnterScope(broken))
        {
            LinkExtractors.Register("tests.brokenlinks/links", new ThrowingExtractor());
        }

        Log.LineWritten += Listen;
        try
        {
            var mine = AddPackage("Mine");
            var wumpa = AddObject("WUMPA", mine);
            var basket = AddList("TestLinkList", "Basket", mine, Lines(wumpa.URI));
            var crate = AddList("TestLinkList", "Crate", mine, Lines(wumpa.URI));
            await StartIndex();

            var usages = await _index!.UsagesOf([wumpa.URI]);

            Assert.Equal([basket.URI.ToString(), crate.URI.ToString()], usages.Select(usage => usage.Holder).Distinct().Order(StringComparer.Ordinal));
            lock (told)
            {
                Assert.Equal(["Broken links (tests.brokenlinks 1.0.0): Extract of the link extractor tests.brokenlinks/links failed: No links today",
                    "Broken links (tests.brokenlinks 1.0.0): Locate of the link extractor tests.brokenlinks/links failed: No places today"], told);
            }
        }
        finally
        {
            Log.LineWritten -= Listen;
            ExtensionLedger.Revoke(broken);
        }
    }

    private sealed class ThrowingExtractor : ILinkExtractor
    {
        public bool Reads(LinkHolder holder) => holder.Asset != null;

        public void Extract(LinkHolder holder, LinkSink sink) => throw new InvalidOperationException("No links today");

        public IEnumerable<LinkLocation> Locate(LinkHolder holder) => throw new InvalidOperationException("No places today");
    }
}
