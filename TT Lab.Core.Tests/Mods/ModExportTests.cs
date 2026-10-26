using System.Text;
using Newtonsoft.Json.Linq;
using SkiaSharp;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Overrides;
using TT_Lab.Blueprints;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Blender;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Mods;

// Export Mod's core: the project's own package and the user packages named after the mod in every kind of file (metadata, JSON data,
// model files, scripts, override files), IDs made of URIs made of the new ones, a layered script's names of what isn't the game's written as
// URIs, what's left out (identical data files, packages' own overrides), the manifest, and what the gate refuses
[Collection(ProjectCollection.Name)]
public sealed class ModExportTests : IDisposable
{
    private const string Id = "smartkin.beach";

    private readonly TestProject _project = new(legacy: false);
    private readonly string _out = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"export_{Guid.NewGuid():N}");

    public ModExportTests()
    {
        Project.RecordRelease(TestMod.Ps2Pal);
    }

    public void Dispose()
    {
        EditorHost.Current = null;
        _project.Dispose();
        if (Directory.Exists(_out))
        {
            Directory.Delete(_out, true);
        }
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private string ProjectLayer => Path.Combine(_project.AssetsPath, "Test");

    // A package of the user's, which the project's own package depends on like on every package made in the project
    private Package AddUsersPackage(string name)
    {
        var package = new Package(name);
        package.RegenerateLinks();
        package.AddDependency(RetailPackages.UriOf(GamePlatform.PS2, false));
        Project.AssetManager.AddAsset(package);
        Project.BasePackage.AddDependency(package.URI);
        return package;
    }

    private GameObject AddObject(string name, UInt32 id, Package? package = null, Action<GameObjectData>? fill = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package);
        var data = new GameObjectData(gameObject) { Name = name.ToUpperInvariant(), ExitPointCount = 1, IntProperties = [0, 255] };
        fill?.Invoke(data);
        gameObject.SetData(data);
        return gameObject;
    }

    private BehaviourGraph AddGraph(string name, UInt32 id, string script, Package? package = null)
    {
        var graph = _project.Add(new BehaviourGraph(), name, id, package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script });
        return graph;
    }

    private const string Walk = "behaviour COM_WALK\n{\n   state Idle()\n   {\n   }\n\n   state Fall()\n   {\n   }\n}\n";

    private static BehaviourGraphData Graph(IAsset graph) => graph.GetData<BehaviourGraphData>();

    // The project written the way unpacking writes the game's packages, with their records, which an export checks them against
    private void WriteGame()
    {
        _project.WriteRetail();
        RetailManifest.Write(Project, RetailPackages.Names);
    }

    private static ModInfo Info(string id = Id) => new()
    {
        Id = id, Name = "Beach Remix", Version = "1.2.0", Authors = ["Smartkin"], Description = "Crabs everywhere"
    };

    private async Task<ExportPlan> PlanAsync(ModInfo? info = null)
    {
        var plan = await ModExporter.PlanAsync(Project, info ?? Info());
        return plan;
    }

    private async Task<string> ExportAsync(ModInfo? info = null)
    {
        var plan = await PlanAsync(info);
        Assert.True(plan.CanExport, string.Join("; ", plan.Errors));
        var result = await ModExporter.WriteAsync(plan, Path.Combine(_out, "mod.ttmod"));
        Assert.True(File.Exists(result.Path));
        Assert.False(File.Exists(result.Path + ".part"));
        return result.Path;
    }

    private static string Text(ModPackage package, string entry) => Encoding.UTF8.GetString(package.ReadEntry(entry, 16 << 20));

    // A model file's bytes: its header, its JSON padded to 4 bytes and its binary data
    private static byte[] ModelFile(string json, byte[] binary)
    {
        var text = Encoding.UTF8.GetBytes(json);
        var padding = -text.Length & 3;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write("TLM\0"u8.ToArray());
            writer.Write(2);
            writer.Write(text.Length + padding);
            writer.Write(text);
            for (var i = 0; i < padding; i++)
            {
                writer.Write((byte)' ');
            }

            writer.Write(binary);
        }

        return stream.ToArray();
    }

    private static readonly byte[] Binary = [0x52, 0x65, 0x73, 0x3A, 0x2F, 0x2F, 0x00, 0xFF, 1, 2, 3, 4];

    [Fact]
    public async Task EveryKindOfFileIsNamedAfterTheMod()
    {
        var objects = AddUsersPackage("Objects");
        var helper = AddGraph("COM_HELPER", 0x21, "behaviour COM_HELPER {}", objects);
        var lobsterGraph = AddGraph("COM_LOBSTER", 0x23,
            "behaviour COM_LOBSTER\n{\n   state Start(\"res://Objects/BehaviourGraph/COM_HELPER\")\n   {\n   }\n\n   state Other(COM_HELPER)\n   {\n   }\n}\n", objects);
        var lobster = AddObject("Lobster", 0x22, objects, data => data.BehaviourSlots.Add(lobsterGraph.URI));
        var material = _project.Add(new Material(), "Shell", 0, objects);
        material.SetData(new MaterialData(material) { Name = "Shell" });
        var crab = AddObject("Crab", 0x10);
        WriteGame();
        // A model's own files, which reading wouldn't take: the export never reads a model, only its file's JSON
        var model = new OGI { Package = objects.URI, InvariantName = "Shell", Alias = "Shell", Variation = string.Empty, ID = 0x30 };
        model.RegenerateUri();
        Directory.CreateDirectory(model.FullPath);
        File.WriteAllText(Path.Combine(model.FullPath, "Shell.json"), Newtonsoft.Json.JsonConvert.SerializeObject(model, Newtonsoft.Json.Formatting.Indented));
        File.WriteAllBytes(model.FullDataPath, ModelFile($"{{\"materials\":[{{\"uri\":\"{material.URI}\",\"name\":\"Shell\"}}]}}", Binary));
        Project.AssetManager.AddAsset(model);
        // The project's override of the game's crab links to the user's graph
        ((IAsset)crab).GetData<GameObjectData>().BehaviourSlots.Add(helper.URI);
        crab.Save();
        var info = Info();
        info.Preview = ModInfo.PreviewOf(Png(4, 2));

        using var package = ModPackage.Open(await ExportAsync(info));

        var assetEntries = package.Entries.Where(entry => entry.StartsWith("assets/", StringComparison.Ordinal)).ToList();
        Assert.All(assetEntries, entry => Assert.True(entry.StartsWith($"assets/{Id}/", StringComparison.Ordinal) || entry.StartsWith($"assets/{Id}.Objects/", StringComparison.Ordinal),
            entry));
        Assert.Contains($"assets/{Id}/{Id}.json", assetEntries);
        Assert.Contains($"assets/{Id}.Objects/{Id}.Objects.json", assetEntries);
        Assert.Contains($"assets/{Id}/Global PS2/GameObject/Crab.override", assetEntries);
        Assert.Contains($"assets/{Id}.Objects/GameObject/Lobster.data", assetEntries);
        Assert.Contains($"assets/{Id}.Objects/OGI/Shell.tlm", assetEntries);
        Assert.Contains(ModPackageLayout.PreviewEntry, package.Entries);
        foreach (var entry in assetEntries.Where(entry => !entry.EndsWith(".tlm", StringComparison.Ordinal)))
        {
            var text = Text(package, entry);
            Assert.DoesNotContain("res://Objects", text);
            Assert.DoesNotContain("\"res://Test\"", text);
            Assert.DoesNotContain("res://Test/", text);
        }

        Assert.Contains($"\"res://{Id}.Objects/BehaviourGraph/COM_LOBSTER\"", Text(package, $"assets/{Id}.Objects/GameObject/Lobster.data"));
        var script = Text(package, $"assets/{Id}.Objects/BehaviourGraph/COM_LOBSTER.lab");
        Assert.Contains($"state Start(\"res://{Id}.Objects/BehaviourGraph/COM_HELPER\")", script);
        Assert.Contains("state Other(COM_HELPER)", script);
        var crabOverride = OverrideFile.Parse(Text(package, $"assets/{Id}/Global PS2/GameObject/Crab.override"));
        Assert.Equal(crab.URI, crabOverride.Asset);
        Assert.Contains($"res://{Id}.Objects/BehaviourGraph/COM_HELPER", crabOverride.Delta.ToString());
        var shell = package.ReadEntry($"assets/{Id}.Objects/OGI/Shell.tlm", 1 << 20);
        Assert.Equal(Binary, shell[^Binary.Length..]);
        Assert.Contains($"res://{Id}.Objects/Material/Shell", Encoding.UTF8.GetString(shell));
        var lobsterMetadata = JObject.Parse(Text(package, $"assets/{Id}.Objects/GameObject/Lobster.json"));
        Assert.Equal($"res://{Id}.Objects/GameObject/Lobster", (string)lobsterMetadata["URI"]!["_uri"]!);
        Assert.Equal($"res://{Id}.Objects", (string)lobsterMetadata["Package"]!["_uri"]!);
        Assert.Equal(0x22, (int)lobsterMetadata["ID"]!);

        var own = JObject.Parse(Text(package, $"assets/{Id}/{Id}.json"));
        Assert.Equal(Id, (string)own["InvariantName"]!);
        Assert.Equal("Beach Remix", (string)own["Alias"]!);
        Assert.Equal(SerializableAsset.HashOf($"res://{Id}"), (UInt32)own["ID"]!);
        Assert.Contains($"res://{Id}.Objects", own["Dependencies"]!.Select(link => (string)link["_uri"]!));
        var users = JObject.Parse(Text(package, $"assets/{Id}.Objects/{Id}.Objects.json"));
        Assert.Equal($"{Id}.Objects", (string)users["InvariantName"]!);
        Assert.Equal("Beach Remix: Objects", (string)users["Alias"]!);

        var manifest = package.Manifest;
        Assert.Equal((Id, "Beach Remix", "1.2.0"), (manifest.Id, manifest.Name, manifest.Version));
        Assert.Equal(["Smartkin"], manifest.Authors);
        Assert.Equal("Crabs everywhere", manifest.Description);
        Assert.Equal(ModPackageLayout.PreviewEntry, manifest.Preview);
        Assert.Equal(ModManifest.CurrentTtLab.ToString(), manifest.TtLab);
        Assert.Equal(Project.BasePackage.ID.ToString(), manifest.NewAssetVariation);
        Assert.Equal([Id, $"{Id}.Objects"], manifest.Packages);
        Assert.True(Assert.Single(manifest.Releases).Matches(TestMod.Ps2Pal));
        Assert.Empty(manifest.Dependencies);
        Assert.Null(manifest.Engine);
        var (platform, contents) = Assert.Single(manifest.Contents);
        Assert.Equal(("PS2", 1), (platform, contents.Overrides));
        Assert.Equal(5, contents.NewAssets);
        Assert.Empty(manifest.Validate());
        _ = lobster;
    }

    // Packages, chunks and the game's files outside of chunks have IDs of their URIs, which the new URIs give them anew
    [Fact]
    public async Task IdsMadeOfUrisAreMadeOfTheNewOnes()
    {
        var objects = AddUsersPackage("Objects");
        var chunk = new LevelChunk(objects.URI, "crabland") { AdditionalPath = "levels/mods/crabland" };
        chunk.RegenerateUri();
        Project.AssetManager.AddAsset(chunk);
        var note = _project.Add(new TextFile { GlobalPath = "Notes" }, "Note", 0, objects);
        note.SetData(new TextFileData(note, "Hello"));
        WriteGame();
        var renamer = PackageRenamer.For(Id, "Test", ["Objects"]);

        using var package = ModPackage.Open(await ExportAsync());

        foreach (var asset in new IAsset[] { chunk, note })
        {
            var entry = package.Entries.Single(entry => entry.EndsWith($"/{asset.Name}.json", StringComparison.Ordinal) && entry.Contains(".Objects/"));
            var metadata = JObject.Parse(Text(package, entry));
            var uri = renamer.Rename(asset.URI.ToString())!;
            Assert.Equal(uri, (string)metadata["URI"]!["_uri"]!);
            Assert.Equal(SerializableAsset.HashOf(uri), (UInt32)metadata["ID"]!);
            Assert.NotEqual(asset.ID, (UInt32)metadata["ID"]!);
        }

        Assert.Equal("Hello", Text(package, package.Entries.Single(entry => entry.EndsWith("/Note.txt", StringComparison.Ordinal))));
        Assert.Equal(["levels\\mods\\crabland"], Assert.Single(package.Manifest.Contents).Contents.Chunks);
    }

    // A script taking the place of a game's graph names what isn't the game's by its new URI (decision 19), the game's graphs by name
    [Fact]
    public async Task NamesOfLayeredScriptsAreWrittenAsUris()
    {
        var objects = AddUsersPackage("Objects");
        AddGraph("COM_HELPER", 0x21, "behaviour COM_HELPER {}", objects);
        AddGraph("COM_GAME_HELPER", 0x25, "behaviour COM_GAME_HELPER {}");
        var crab = AddGraph("COM_CRAB", 0x11, "behaviour COM_CRAB {}");
        WriteGame();
        ((IAsset)crab).GetData<BehaviourGraphData>().Graph =
            "behaviour COM_CRAB\n{\n   state Start(COM_HELPER)\n   {\n   }\n\n   state Next(COM_GAME_HELPER)\n   {\n   }\n}\n";
        crab.Save();
        Assert.NotNull(Project.Overrides.ReplacementPath(crab));

        using var package = ModPackage.Open(await ExportAsync());

        var script = Text(package, $"assets/{Id}/Global PS2/BehaviourGraph/COM_CRAB.lab");
        Assert.Contains($"state Start(\"res://{Id}.Objects/BehaviourGraph/COM_HELPER\")", script);
        Assert.Contains("state Next(COM_GAME_HELPER)", script);
    }

    // Command packs are renamed like scripts: a user object's pack gets the new URIs and keeps its names, a game object's pack the project
    // overrides takes the place of the game's and names what isn't the game's by its renamed URI (decision 19), the game's by name
    [Fact]
    public async Task CommandPacksAreRenamedLikeScripts()
    {
        static string Message(string reference) => $"SendUserMessage({{}}, {{object = {reference}}}, 0, 0);\n";

        var objects = AddUsersPackage("Objects");
        var lobster = AddObject("Lobster", 0x22, objects);
        AddObject("Shell", 0x23, objects, data => data.BehaviourPack = Message($"\"{lobster.URI}\"") + Message("Lobster"));
        AddObject("Gull", 0x11);
        var crab = AddObject("Crab", 0x10);
        WriteGame();
        ((IAsset)crab).GetData<GameObjectData>().BehaviourPack = Message("Lobster") + Message("Gull");
        crab.Save();

        using var package = ModPackage.Open(await ExportAsync());

        var shell = JObject.Parse(Text(package, $"assets/{Id}.Objects/GameObject/Shell.data"));
        Assert.Equal(Message($"\"res://{Id}.Objects/GameObject/Lobster\"") + Message("Lobster"), (string?)shell[nameof(GameObjectData.BehaviourPack)]);
        var crabOverride = OverrideFile.Parse(Text(package, $"assets/{Id}/Global PS2/GameObject/Crab.override"));
        Assert.Equal(Message($"\"res://{Id}.Objects/GameObject/Lobster\"") + Message("Gull"),
            (string?)crabOverride.Delta.Set[$"{AssetOverrides.DataProperty}.{nameof(GameObjectData.BehaviourPack)}"]);
    }

    // A data file that's what it replaces goes without its override's data (and the override without anything else isn't written), and a
    // package's own override (whether it's enabled) is the author's setting
    [Fact]
    public async Task IdenticalDataFilesAndPackagesOwnOverridesAreLeftOut()
    {
        var text = _project.Add(new TextFile { GlobalPath = "Language/English" }, "Text", 0);
        text.SetData(new TextFileData(text, "The game's"));
        var other = _project.Add(new TextFile { GlobalPath = "Language/English" }, "Other", 0);
        other.SetData(new TextFileData(other, "The game's other"));
        WriteGame();
        var layer = Project.Overrides.Layers.Single(layer => layer.IsWritable);
        foreach (var (asset, delta) in new (IAsset, OverrideDelta)[] { (text, new OverrideDelta()), (other, Aliased("Renamed")) })
        {
            var path = OverrideStore.PathOf(layer, asset.URI);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(asset.FullDataPath, Path.Combine(Path.GetDirectoryName(path)!, $"{asset.Name}.txt"));
            new OverrideFile { Asset = asset.URI, Type = TypeKeys.KeyOf(asset.GetType()), Delta = delta, Data = new OverrideReplacement($"{asset.Name}.txt", new string('d', 64)) }
                .Write(path);
        }

        Project.Ps2Package.Enabled = !Project.Ps2Package.Enabled;
        Project.Ps2Package.Serialize();
        _project.Reopen();

        var plan = await PlanAsync();
        using var package = ModPackage.Open(await ExportAsync());

        Assert.Equal((2, 1), (plan.IdenticalReplacements, plan.PackageOverrides));
        Assert.Contains(plan.Warnings, warning => warning.Message.Contains("2 data files"));
        Assert.Contains(plan.Warnings, warning => warning.Message.Contains("whether they're enabled"));
        Assert.DoesNotContain(package.Entries, entry => entry.EndsWith(".txt", StringComparison.Ordinal) || entry.Contains("/Text.override") || entry.Contains($"/{RetailPackages.Ps2}.override"));
        var written = OverrideFile.Parse(Text(package, $"assets/{Id}/Global PS2/Language/English/Other.override"));
        Assert.Null(written.Data);
        Assert.Equal("Renamed", (string)written.Delta.Set["Alias"]!);

        static OverrideDelta Aliased(string alias)
        {
            var delta = new OverrideDelta();
            delta.Set["Alias"] = alias;
            return delta;
        }
    }

    // What the mod is: its ID, name, version and ranges checked, the ranges taking the versions the project has
    [Fact]
    public async Task AnIdNameVersionOrRangeThatIsntOneIsRefused()
    {
        var mod = new TestMod(_project, "m.base") { Version = "1.4.0" };
        mod.Install();
        RetailManifest.Write(Project, RetailPackages.Names);
        _project.Reopen();

        var bad = Info("Not An ID");
        bad.Name = " ";
        bad.Version = "1.x";
        var plan = await PlanAsync(bad);
        var wrongRange = Info();
        wrongRange.Dependencies["m.base"] = "^2.0.0";
        var outOfRange = await PlanAsync(wrongRange);
        var notARange = Info();
        notARange.Dependencies["m.base"] = "about two";
        var unparsed = await PlanAsync(notARange);

        Assert.False(plan.CanExport);
        Assert.Contains(plan.Errors, error => error.Message.Contains("Not An ID"));
        Assert.Contains(plan.Errors, error => error.Message.Contains("name"));
        Assert.Contains(plan.Errors, error => error.Message.Contains("version"));
        Assert.Contains(outOfRange.Errors, error => error.Message.Contains("^2.0.0") && error.Message.Contains("1.4.0"));
        Assert.Contains(unparsed.Errors, error => error.Message.Contains("The range of m.base"));
        var fine = await PlanAsync();
        Assert.True(fine.CanExport, string.Join("; ", fine.Errors));
        Assert.Equal([new ModDependency("m.base", "^1.4.0")], fine.Dependencies);
    }

    // Legacy mode writes the game's packages in place, a mod is made of the project's overrides of them
    [Fact]
    public async Task LegacyModeIsRefused()
    {
        WriteGame();
        Project.LegacyMode = true;

        var plan = await PlanAsync();

        Assert.Contains(plan.Errors, error => error.Message.Contains("legacy mode"));
    }

    // An override of what the project doesn't have, the game's asset or one a mod no longer has, is an orphan the export refuses
    [Fact]
    public async Task OverridesOfAssetsTheProjectDoesntHaveAreRefused()
    {
        var mod = new TestMod(_project, "m.base");
        AddObject("Crab", 0x10, mod.Package());
        mod.Install();
        var layer = new OverrideLayer("Test", Project.BasePackage.URI, ProjectLayer, true);
        foreach (var gone in new[] { new LabURI("res://m.base/GameObject/Gone"), new LabURI("res://Global PS2/GameObject/Ghost") })
        {
            var path = OverrideStore.PathOf(layer, gone);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var delta = new OverrideDelta();
            delta.Set["Alias"] = "Back";
            new OverrideFile { Asset = gone, Type = TypeKeys.KeyOf(typeof(GameObject)), Delta = delta }.Write(path);
        }

        RetailManifest.Write(Project, RetailPackages.Names);
        _project.Reopen();

        var plan = await PlanAsync();

        var orphans = Assert.Single(plan.Errors, error => error.Message.Contains("override"));
        Assert.Contains("2 overrides", orphans.Message);
    }

    // The export is made of what's saved: an editor with unsaved changes of the game's assets (which would be the project's overrides) or of
    // what's exported refuses it, one of a package left out doesn't
    [Fact]
    public async Task UnsavedEditorsAreRefused()
    {
        var helpers = AddUsersPackage("Helpers");
        var crab = AddObject("Crab", 0x10);
        var helper = AddObject("Helper", 0x23, helpers);
        WriteGame();
        EditorHost.Current = new UnsavedEditors(new Dictionary<string, LabURI> { ["Crab"] = crab.URI, ["Helper"] = helper.URI });
        var info = Info();
        info.ExcludedPackages = ["Helpers"];

        var plan = await PlanAsync(info);

        var unsaved = Assert.Single(plan.Errors, error => error.Message.Contains("unsaved changes"));
        Assert.Equal("Editors have unsaved changes (Crab): save them first, the mod is made of what's saved", unsaved.Message);
    }

    // A version the mod names needs the project's release of it, a mod the project depends on the project's releases
    [Fact]
    public async Task VersionsWithoutReleasesAndModsOfOtherReleasesAreRefused()
    {
        var mod = new TestMod(_project, "m.base") { Releases = [TestMod.Ps2Pal with { DiscSha256 = new string('e', 64) }] };
        mod.Install();
        RetailManifest.Write(Project, RetailPackages.Names);
        _project.Reopen();
        var info = Info();
        info.Platforms = [GamePlatform.PS2, GamePlatform.Xbox];

        var plan = await PlanAsync(info);

        Assert.Contains(plan.Errors, error => error.Message.Contains("no release recorded for its Xbox version"));
        Assert.Contains(plan.Errors, error => error.Message.Contains("Mod m.base") && error.Message.Contains("other game files"));
    }

    // What's exported links to an asset of a package left out
    [Fact]
    public async Task ALinkIntoAPackageLeftOutIsRefused()
    {
        var objects = AddUsersPackage("Objects");
        var helpers = AddUsersPackage("Helpers");
        var helper = AddGraph("COM_HELPER", 0x21, "behaviour COM_HELPER {}", helpers);
        AddObject("Lobster", 0x22, objects, data => data.BehaviourSlots.Add(helper.URI));
        WriteGame();
        var info = Info();
        info.ExcludedPackages = ["Helpers"];

        var plan = await PlanAsync(info);

        Assert.Contains(plan.Errors, error => error.Message.Contains(helper.URI.ToString()) && error.Message.Contains("Helpers, which the export leaves out"));
        Assert.Contains(plan.Warnings, warning => warning.Message.Contains("Helpers are left out"));
        Assert.DoesNotContain(plan.Files, file => file.Entry.Contains("Helpers"));
        // The project's link index once it's built, the files read without it
        var index = TT_Lab.Project.Links.LinkIndex.Start(_project.Manager, Project, new TT_Lab.Project.Links.LinkIndexOptions { Persist = false });
        try
        {
            await index.Ready;
            var indexed = await PlanAsync(info);
            Assert.Contains(indexed.Errors, error => error.Message.Contains(helper.URI.ToString()) && error.Message.Contains("Helpers, which the export leaves out"));
        }
        finally
        {
            index.Stop();
        }

        // Left out, the project's own package depends on it no more
        info.ExcludedPackages = ["Objects"];
        using var package = ModPackage.Open(await ExportAsync(info));
        Assert.Equal([Id, $"{Id}.Helpers"], package.Manifest.Packages);
        var dependencies = JObject.Parse(Text(package, $"assets/{Id}/{Id}.json"))["Dependencies"]!.Select(link => (string)link["_uri"]!).ToList();
        Assert.Contains($"res://{Id}.Helpers", dependencies);
        Assert.DoesNotContain(dependencies, dependency => dependency.EndsWith("Objects", StringComparison.Ordinal));
    }

    // A script's links are read the way the link index reads them (ScriptHolders.TargetsOf): a graph naming a graph of a package left out is
    // refused like any link to it, by the URI it writes and by the name it finds from its package
    [Fact]
    public async Task AScriptNamingAGraphOfAPackageLeftOutIsRefused()
    {
        var objects = AddUsersPackage("Objects");
        var helpers = AddUsersPackage("Helpers");
        objects.AddDependency(helpers.URI);
        var helper = AddGraph("COM_HELPER", 0x21, "behaviour COM_HELPER {}", helpers);
        AddGraph("COM_NAMED", 0x23, "behaviour COM_NAMED\n{\n   state Start(COM_HELPER)\n   {\n   }\n}\n", objects);
        AddGraph("COM_WRITTEN", 0x25, $"behaviour COM_WRITTEN\n{{\n   state Start(\"{helper.URI}\")\n   {{\n   }}\n}}\n", objects);
        WriteGame();
        var info = Info();
        info.ExcludedPackages = ["Helpers"];

        var plan = await PlanAsync(info);

        var links = Assert.Single(plan.Errors, error => error.Message.Contains("lead to what the mod won't have"));
        Assert.StartsWith("2 links of", links.Message);
        Assert.Contains($"COM_NAMED links to {helper.URI}", links.Message);
        Assert.Contains($"COM_WRITTEN links to {helper.URI}", links.Message);
    }

    // Which model Blender made a material for (its BlenderOwner parameter) isn't a link the material needs, the way moving and deleting see
    // it: the model deleted, in a package left out or named by the project's override of the game's material keeps nothing from being
    // exported, with the project's link index or without it. What an asset's data links to that its parameters name too still counts
    [Fact]
    public async Task WhichModelBlenderMadeAMaterialForIsntALinkItNeeds()
    {
        var objects = AddUsersPackage("Objects");
        var helpers = AddUsersPackage("Helpers");
        var helper = AddGraph("COM_HELPER", 0x21, "behaviour COM_HELPER {}", helpers);
        AddMaterial("Gone", 0x41, objects, $"{Project.BasePackage.URI}/OGI/Deleted");
        AddMaterial("Away", 0x42, objects, $"{helpers.URI}/OGI/Hat");
        var game = AddMaterial("GameMaterial", 0x43, null, null);
        var lobster = AddObject("Lobster", 0x22, objects, data => data.BehaviourSlots.Add(helper.URI));
        lobster.Parameters[BlenderAssets.OwnerParameter] = helper.URI.ToString();
        WriteGame();
        game.Parameters[BlenderAssets.OwnerParameter] = $"{Project.BasePackage.URI}/OGI/AlsoDeleted";
        game.Save();
        Assert.True(Project.Overrides.HasProjectOverride(game));
        var info = Info();
        info.ExcludedPackages = ["Helpers"];

        TheLobstersLinkAlone(await PlanAsync(info));
        var index = TT_Lab.Project.Links.LinkIndex.Start(_project.Manager, Project, new TT_Lab.Project.Links.LinkIndexOptions { Persist = false });
        try
        {
            await index.Ready;
            TheLobstersLinkAlone(await PlanAsync(info));
        }
        finally
        {
            index.Stop();
        }

        // Exported, the materials keep their models, named after the mod where the mod renames them
        info.ExcludedPackages = [];
        using var package = ModPackage.Open(await ExportAsync(info));
        Assert.Equal($"res://{Id}/OGI/Deleted", OwnerIn($"assets/{Id}.Objects/Material/Gone.json"));
        Assert.Equal($"res://{Id}.Helpers/OGI/Hat", OwnerIn($"assets/{Id}.Objects/Material/Away.json"));
        Assert.Contains($"res://{Id}/OGI/AlsoDeleted", Text(package, $"assets/{Id}/Global PS2/Material/GameMaterial.override"));

        void TheLobstersLinkAlone(ExportPlan plan)
        {
            var links = Assert.Single(plan.Errors, error => error.Message.Contains("lead to what the mod won't have"));
            Assert.StartsWith("1 link of", links.Message);
            Assert.Contains($"Lobster links to {helper.URI}", links.Message);
        }

        string OwnerIn(string entry) => (string)JObject.Parse(Text(package, entry))["Parameters"]![BlenderAssets.OwnerParameter]!;
    }

    private Material AddMaterial(string name, UInt32 id, Package? package, string? blenderOwner)
    {
        var material = _project.Add(new Material(), name, id, package);
        if (blenderOwner != null)
        {
            material.Parameters[BlenderAssets.OwnerParameter] = blenderOwner;
        }

        material.SetData(new MaterialData(material) { Name = name });
        return material;
    }

    // The game tells objects apart by their IDs alone: a new one of the project with a mod's object's ID is exported with it and told, builds
    // and installs give it another (M12)
    [Fact]
    public async Task IdsOfTheModsItDependsOnAreGivenOthersByBuilds()
    {
        var mod = new TestMod(_project, "m.base");
        AddObject("Crab", 0x40, mod.Package());
        var objects = AddUsersPackage("Objects");
        AddObject("Lobster", 0x40, objects);
        mod.Install();
        RetailManifest.Write(Project, RetailPackages.Names);
        _project.Reopen();

        var plan = await PlanAsync();

        Assert.True(plan.CanExport, string.Join("; ", plan.Errors));
        Assert.Contains(plan.Warnings, warning => warning.Message.StartsWith("Test's object Lobster is built with the ID 1: Mod m.base's Crab has its ID 40", StringComparison.Ordinal));
    }

    // A chunk of the project's at a path a mod it depends on has a chunk at: the game tells chunks apart by their paths alone (in any case and
    // with either separator), the build would write one of them
    [Fact]
    public async Task AChunkAtThePathOfAModsChunkIsRefused()
    {
        var mod = new TestMod(_project, "m.base");
        _project.Add(new LevelChunk { AdditionalPath = "levels/mods/crabland" }, "crabland", 0, mod.Package());
        var objects = AddUsersPackage("Objects");
        _project.Add(new LevelChunk { AdditionalPath = "levels\\MODS\\crabland" }, "crabland", 0, objects);
        _project.Add(new LevelChunk { AdditionalPath = "levels/mods/lobsterland" }, "lobsterland", 0, objects);
        mod.Install();
        RetailManifest.Write(Project, RetailPackages.Names);
        _project.Reopen();

        var plan = await PlanAsync();

        var refusal = Assert.Single(plan.Errors, error => error.Message.Contains("are chunks of"));
        Assert.EndsWith("are chunks of PS2 at levels/mods/crabland: the build writes one of them", refusal.Message);
    }

    // The references an asset's data names that the mod won't have are told; the parts a model file is made into (its rigid models, skin,
    // meshes) aren't: they're assets of the project only while its data is read, and the mod carries the file
    [Fact]
    public async Task ReferencesToWhatTheModWontHaveAreToldButNotAModelsParts()
    {
        var objects = AddUsersPackage("Objects");
        var lobster = AddObject("Lobster", 0x22, objects);
        WriteGame();
        var model = new OGI { Package = objects.URI, InvariantName = "Shell", Alias = "Shell", Variation = string.Empty, ID = 0x30 };
        model.RegenerateUri();
        model.References = [new LabURI($"{objects.URI}/RigidModel/Shell_Body_1A2B3C4D"), new LabURI($"{objects.URI}/Skin/Skin_Shell_5E6F7A8B")];
        Directory.CreateDirectory(model.FullPath);
        File.WriteAllText(Path.Combine(model.FullPath, "Shell.json"), Newtonsoft.Json.JsonConvert.SerializeObject(model, Newtonsoft.Json.Formatting.Indented));
        File.WriteAllBytes(model.FullDataPath, ModelFile("{}", Binary));
        Project.AssetManager.AddAsset(model);
        var gone = new LabURI($"{objects.URI}/GameObject/Gone");
        lobster.References.Add(gone);

        var plan = await PlanAsync();

        Assert.True(plan.CanExport, string.Join("; ", plan.Errors));
        var told = Assert.Single(plan.Warnings, warning => warning.Message.Contains("what the mod won't have"));
        Assert.Equal($"1 reference names what the mod won't have: Lobster's references name {gone}, which the project doesn't have", told.Message);
    }

    // An override's changes of a game's graph's layout (its Sidecars section) go into the mod as they are, a new graph's layout (.blab) with
    // its graph
    [Fact]
    public async Task LayoutsGoIntoTheModWithTheirGraphs()
    {
        var objects = AddUsersPackage("Objects");
        var lobster = AddGraph("COM_LOBSTER", 0x23, Walk.Replace("COM_WALK", "COM_LOBSTER"), objects);
        Graph(lobster).Blueprint = BehaviourGraphData.LayoutOf(Graph(lobster).Graph);
        var walk = AddGraph("COM_WALK", 0x11, Walk);
        Graph(walk).Blueprint = BehaviourGraphData.LayoutOf(Walk);
        WriteGame();
        Graph(walk).Blueprint = Graph(walk).Blueprint!.WithState("Fall", new BlueprintPoint(1200, 600));
        walk.Save();
        var own = Project.Overrides.ProjectOverrideOf(walk)!.Override;
        Assert.True(own.Delta.IsEmpty);

        using var package = ModPackage.Open(await ExportAsync());

        var exported = OverrideFile.Parse(Text(package, $"assets/{Id}/Global PS2/BehaviourGraph/COM_WALK.override"));
        Assert.True(exported.Delta.IsEmpty);
        Assert.Null(exported.Data);
        Assert.Equal([BlueprintLayoutFile.Extension], exported.Sidecars.Keys);
        Assert.Equal(own.Sidecars[BlueprintLayoutFile.Extension].ToJson().ToString(), exported.Sidecars[BlueprintLayoutFile.Extension].ToJson().ToString());
        Assert.Equal(File.ReadAllText(Path.ChangeExtension(lobster.FullDataPath, BlueprintLayoutFile.Extension)),
            Text(package, $"assets/{Id}.Objects/BehaviourGraph/COM_LOBSTER{BlueprintLayoutFile.Extension}"));
    }

    // What the export doesn't rename (an override's changes of a layout, kept as they are) refuses writing a mod naming the project's
    // packages: nothing is written
    [Fact]
    public async Task ANameOfTheProjectsPackagesLeftInWhatsWrittenRefusesIt()
    {
        var objects = AddUsersPackage("Objects");
        var lobster = AddObject("Lobster", 0x22, objects);
        var walk = AddGraph("COM_WALK", 0x11, Walk);
        Graph(walk).Blueprint = BehaviourGraphData.LayoutOf(Walk);
        WriteGame();
        Graph(walk).Blueprint = Graph(walk).Blueprint! with { Comments = [new BlueprintComment("note", lobster.URI.ToString(), 0, 0, 200)] };
        walk.Save();
        var plan = await PlanAsync();
        Assert.True(plan.CanExport, string.Join("; ", plan.Errors));
        var output = Path.Combine(_out, "mod.ttmod");

        var refusal = await Assert.ThrowsAsync<ModExportException>(() => ModExporter.WriteAsync(plan, output));

        Assert.Equal($"Names of the project's packages are left in what the mod would have: assets/{Id}/Global PS2/BehaviourGraph/COM_WALK.override has {lobster.URI}",
            refusal.Message);
        Assert.False(File.Exists(output));
        Assert.False(File.Exists(output + ".part"));
    }

    // A project needing a plugin TT Lab hasn't loaded has no core part of it to carry: it can't be exported, which names the plugin
    [Fact]
    public async Task AProjectNeedingAPluginTtLabHasntLoadedIsToldWhy()
    {
        WriteGame();
        Project.Plugins = [new ProjectPlugin("someone.water", "Water", "1.1.0")];

        var plan = await PlanAsync();

        Assert.Contains(plan.Errors, error => error.Message == "The project needs the plugin someone.water 1.1.0, whose core part TT Lab doesn't have to put into the mod");
    }

    // An entry past 200 characters can't be extracted on Windows
    [Fact]
    public async Task EntriesPast200CharactersAreRefused()
    {
        var objects = AddUsersPackage("Objects");
        AddObject(new string('L', 180), 0x22, objects);
        WriteGame();

        var plan = await PlanAsync();

        Assert.Contains(plan.Errors, error => error.Message.Contains("longer than 200 characters"));
    }

    // A package of the project named what the export names another one would be two packages of one name in the mod
    [Fact]
    public async Task APackageNamedLikeTheModsIsRefused()
    {
        AddUsersPackage("Objects");
        AddUsersPackage($"{Id}.Objects");
        WriteGame();

        var plan = await PlanAsync();

        Assert.Contains(plan.Errors, error => error.Message.Contains($"named {Id}.Objects"));
    }

    // The last version exported isn't exported again without a warning, the next one is suggested
    [Fact]
    public async Task ModInfoKeepsWhatWasExportedAndSuggestsTheNextVersion()
    {
        WriteGame();
        var info = ModInfo.Suggest(Project, "Ünïcode Author!");
        Assert.Equal("unicode-author.test", info.Id);
        Assert.Equal(("Test", "1.0.0", null), (info.Name, info.Version, info.LastVersion));
        info.LastVersion = info.Version;
        info.Preview = ModInfo.PreviewOf(Png(2000, 1000));
        info.Write(Project.ProjectPath);

        var read = ModInfo.Read(Project.ProjectPath)!;

        Assert.Equal(("unicode-author.test", "1.0.0", "1.0.1"), (read.Id, read.LastVersion, read.Version));
        Assert.True(read.HasBeenExported);
        using (var preview = SKBitmap.Decode(read.Preview))
        {
            Assert.Equal((1280, 640), (preview.Width, preview.Height));
        }

        read.Version = "1.0.0";
        var plan = await PlanAsync(read);
        Assert.Contains(plan.Warnings, warning => warning.Message.Contains("isn't past 1.0.0"));
        Assert.Equal("2.0.0", ModInfo.NextVersion("2.0.0-beta.1"));
        Assert.Throws<InvalidDataException>(() => ModInfo.PreviewOf("not a picture"u8.ToArray()));
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Coral);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // Editors with unsaved changes by their names, and the asset each edits
    private sealed class UnsavedEditors(IReadOnlyDictionary<string, LabURI> editors) : IEditorHost
    {
        public Task<bool> CloseEditorsReferencing(IReadOnlySet<LabURI> assets) => Task.FromResult(true);

        public void ForgetDeletedAssets(IReadOnlySet<LabURI> assets)
        {
        }

        public void FollowMovedAssets(IReadOnlyDictionary<LabURI, LabURI> moved)
        {
        }

        public IReadOnlyList<string> UnsavedEditorsReferencing(IReadOnlySet<LabURI> assets) => editors.Where(editor => assets.Contains(editor.Value)).Select(editor => editor.Key).ToList();

        public bool? TryEdit(LabURI asset, string nodePath, Func<object?, object?> change) => null;

        public bool TryAddDependency(LabURI package, LabURI dependency) => false;

        public bool IsShown(LabURI asset) => false;

        public Task ShowChangedAssets(IReadOnlyCollection<IAsset> assets) => Task.CompletedTask;

        public IReadOnlySet<string> LinksKeptByHistory(IReadOnlySet<string> links) => new HashSet<string>();
    }
}
