using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Project.Links;
using TT_Lab.Project.Prefabs;
using TT_Lab.Tests.Support;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// Which holders link to which assets, built in the background after the project is ready: the links of an asset's metadata, its JSON
// data, its model file's JSON, its script (names found in its scope), the prefabs and build profiles; kept in the build cache and read
// again only where files changed, kept up to date from saves, writes, what the project gets and loses and what other programs write
[Collection(ProjectCollection.Name)]
public sealed class LinkIndexTests : IDisposable
{
    private static readonly LinkIndexOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(20),
        MostDelay = TimeSpan.FromMilliseconds(200),
        PersistDelay = TimeSpan.FromMilliseconds(200),
    };

    private readonly TestProject _project = new();
    private LinkIndex? _index;
    private UInt32 _nextId = 0x100;

    public void Dispose()
    {
        _index?.Stop();
        _project.Manager.StopTreeWatcher();
        _project.Dispose();
    }

    private Package Ps2 => _project.Project.Ps2Package;

    private LinkIndex StartIndex(LinkIndexOptions? options = null)
    {
        _index?.Stop();
        _index = LinkIndex.Start(_project.Manager, _project.Project, options ?? Fast);
        return _index;
    }

    private async Task<LinkIndex> ReadyIndex(LinkIndexOptions? options = null)
    {
        var index = StartIndex(options);
        await index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        return index;
    }

    // Saved without data: the tests write the data files themselves
    private T Add<T>(T asset, string name, Package? package = null) where T : SerializableAsset
    {
        _project.Add(asset, name, _nextId++, package ?? Ps2);
        asset.Serialize();
        return asset;
    }

    private Package AddPackage(string name, params Package[] dependencies)
    {
        var package = new Package(name);
        foreach (var dependency in dependencies)
        {
            package.AddDependency(dependency.URI);
        }

        package.RegenerateUri();
        _project.AssetManager.AddAsset(package);
        package.Serialize();
        return package;
    }

    private static void WriteData(IAsset asset, string text) => File.WriteAllText(asset.FullDataPath, text);

    private static byte[] ModelFile(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write("TLM\0"u8.ToArray());
            writer.Write(2);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        return stream.ToArray();
    }

    private static string Script(string name, params string[] children)
    {
        var script = new StringBuilder($"behaviour {name}\n{{\n");
        for (var i = 0; i < children.Length; i++)
        {
            script.Append($"   state State{i}({children[i]})\n   {{\n   }}\n\n");
        }

        return script.Append("}\n").ToString();
    }

    private static string Quoted(IAsset asset) => $"\"{asset.URI}\"";

    // A link as assets' JSON keeps it
    private static string Link(LabURI uri) => $"{{\"_uri\":\"{uri}\"}}";

    private async Task<List<IndexedLink>> LinksTo(LabURI target) => (await _index!.HoldersOf([target]).WaitAsync(TimeSpan.FromSeconds(30))).ToList();

    private async Task<List<LinkUsage>> UsagesOf(LabURI target) => (await _index!.UsagesOf([target]).WaitAsync(TimeSpan.FromSeconds(30))).ToList();

    private static async Task<T> Eventually<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var value = await read();
        for (var waited = 0; waited < 15000 && !done(value); waited += 50)
        {
            await Task.Delay(50);
            value = await read();
        }

        Assert.True(done(value));
        return value;
    }

    // A chunk's resources, item versions, sky and own values (the asset they're of and the links in them, keys too) and the parameters
    // that are URIs, read from the asset in memory. Never its references, Empty or TT Lab's built-in meshes. Moving finds the same in a
    // chunk (and its references), but no parameters
    [Fact]
    public async Task AnAssetsMetadataLinksAreIndexed()
    {
        var instance = Add(new ObjectInstance { Chunk = "levels/test", AdditionalPath = "levels/test", LayoutID = 0 }, "Crate");
        var item = Add(new GameObject(), "Crate Object");
        var sky = Add(new Skydome(), "Sky");
        var material = Add(new Material(), "Hat");
        var texture = Add(new Texture(), "Hat Picture");
        var keyed = Add(new Texture(), "Keyed Picture");
        var referenced = Add(new GameObject(), "Referenced");
        var owner = Add(new OGI(), "Owner");
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "levels/test" }, "test", package: Ps2);
        chunk.ChunkResources.Add(instance.URI);
        chunk.ItemVersions.Add(item.URI);
        chunk.Skydome = sky.URI;
        chunk.Overrides.Add(new AssetOverride
        {
            Asset = material.URI,
            Values = { ["AssetData.Shaders[0].Texture"] = JToken.FromObject(texture.URI), ["AssetData.Pictures"] = new JObject { [keyed.URI.ToString()] = 1 } }
        });
        chunk.References.Add(referenced.URI);
        chunk.Serialize();
        material.Parameters["BlenderOwner"] = owner.URI.ToString();
        material.Parameters["BlenderMaterial"] = "uuid-of-blender";
        material.Serialize();
        var empty = Add(new LevelChunk { AdditionalPath = "levels/empty" }, "empty");
        await ReadyIndex();

        Assert.Equal([(chunk.URI.ToString(), LinkExtractors.Metadata, LinkFlags.None)], (await LinksTo(instance.URI)).Select(link => (link.Holder, link.Kind, link.Flags)));
        Assert.Equal([chunk.URI.ToString()], (await LinksTo(item.URI)).Select(link => link.Holder));
        Assert.Equal([chunk.URI.ToString()], (await LinksTo(sky.URI)).Select(link => link.Holder));
        Assert.Equal([chunk.URI.ToString()], (await LinksTo(material.URI)).Select(link => link.Holder));
        Assert.Equal([chunk.URI.ToString()], (await LinksTo(texture.URI)).Select(link => link.Holder));
        Assert.Equal([chunk.URI.ToString()], (await LinksTo(keyed.URI)).Select(link => link.Holder));
        Assert.Equal([material.URI.ToString()], (await LinksTo(owner.URI)).Select(link => link.Holder));
        Assert.Empty(await LinksTo(referenced.URI));
        Assert.Empty(await LinksTo(LabURI.Empty));
        Assert.DoesNotContain(empty.URI.ToString(), (await _index!.LinksInto(Ps2.URI)).Select(link => link.Holder));
        Assert.Equal(new IAsset[] { instance, item, sky, material, texture, keyed, referenced }.Select(asset => asset.URI).Order(), AssetLinks.MetadataLinks(chunk).Order());
        Assert.DoesNotContain(owner.URI, AssetLinks.MetadataLinks(material));

        var usages = await UsagesOf(texture.URI);
        var usage = Assert.Single(usages);
        Assert.Equal(chunk.URI.ToString(), usage.Holder);
        Assert.Equal("Overrides[0].Values['AssetData.Shaders[0].Texture']", usage.Location.Path);
        Assert.Null(usage.Location.Span);
        Assert.Equal(texture.URI.ToString(), usage.Location.Text);
        Assert.Equal(LinkHolder.NormalizePath(Path.GetRelativePath(_project.Project.ProjectPath, Path.Combine(chunk.FullPath, "test.json"))), usage.Location.File);
        Assert.Equal(["ChunkResources[0]"], (await UsagesOf(instance.URI)).Select(found => found.Location.Path));
        Assert.Equal(["Parameters.BlenderOwner"], (await UsagesOf(owner.URI)).Select(found => found.Location.Path));
    }

    // Every string of an asset's JSON data that's a URI, a link object's at the object's path with the span of its string. A link to an
    // asset the project hasn't got stays
    [Fact]
    public async Task AnAssetsJsonDataLinksAreIndexed()
    {
        var model = Add(new OGI(), "Crash");
        var picture = Add(new Texture(), "Key");
        var crate = Add(new GameObject(), "Crate");
        var json = $$"""
                     {
                       "ModelSlots": [ { "Model": { "_uri": {{Quoted(model)}} }, "Animation": 3 } ],
                       "BehaviourSlots": [ { "_uri": "res://EMPTY" } ],
                       "Sounds": [ "res://PS2/SoundEffect/Boom" ],
                       "Mesh": "res://__GLOBAL__/Box",
                       "Lookup": { {{Quoted(picture)}}: 1 }
                     }
                     """;
        WriteData(crate, json);
        await ReadyIndex();

        Assert.Equal([(crate.URI.ToString(), LinkExtractors.Data)], (await LinksTo(model.URI)).Select(link => (link.Holder, link.Kind)));
        Assert.Equal([crate.URI.ToString()], (await LinksTo(picture.URI)).Select(link => link.Holder));
        Assert.Equal([crate.URI.ToString()], (await LinksTo(new LabURI("res://PS2/SoundEffect/Boom"))).Select(link => link.Holder));
        Assert.Empty(await LinksTo(new LabURI("res://__GLOBAL__/Box")));

        var usage = Assert.Single(await UsagesOf(model.URI));
        Assert.Equal("ModelSlots[0].Model", usage.Location.Path);
        Assert.Equal(Quoted(model), json.Substring(usage.Location.Span!.Value.Start, usage.Location.Span.Value.Length));
        Assert.Equal(LinkHolder.NormalizePath(Path.GetRelativePath(_project.Project.ProjectPath, crate.FullDataPath)), usage.Location.File);
        Assert.Equal(["Lookup['res://PS2/Texture/Key']"], (await UsagesOf(picture.URI)).Select(found => found.Location.Path));
    }

    // A model file's materials, pictures and collision surfaces, read from its JSON alone
    [Fact]
    public async Task AModelFilesLinksAreIndexed()
    {
        var material = Add(new Material(), "Hat");
        var picture = Add(new Texture(), "Hat Picture", _project.Project.GlobalPackagePS2);
        var model = Add(new OGI(), "Crash");
        var json = $$"""{"materials":[{"uri":{{Quoted(material)}},"name":"Hat","images":[{"uri":{{Quoted(picture)}}}]}]}""";
        File.WriteAllBytes(model.FullDataPath, ModelFile(json));
        await ReadyIndex();

        Assert.Equal([(model.URI.ToString(), LinkExtractors.Model)], (await LinksTo(material.URI)).Select(link => (link.Holder, link.Kind)));
        Assert.Equal([model.URI.ToString()], (await LinksTo(picture.URI)).Select(link => link.Holder));
        var usage = Assert.Single(await UsagesOf(material.URI));
        Assert.Equal("materials[0].uri", usage.Location.Path);
        Assert.Equal(Quoted(material), json.Substring(usage.Location.Span!.Value.Start, usage.Location.Span.Value.Length));
    }

    // A state's child named by its name links what the name finds from the script's scope (its package and the ones it depends on, its
    // own version's), quoted when it isn't an identifier, a child or another string written as a URI links that. A name finding nothing
    // is kept unresolved
    [Fact]
    public async Task AScriptsNamesAndUrisAreIndexed()
    {
        var child = Add(new BehaviourGraph(), "COM_CHILD");
        var global = Add(new BehaviourGraph(), "COM_GLOBAL", _project.Project.GlobalPackagePS2);
        var byUri = Add(new BehaviourGraph(), "COM_BY_URI");
        var xbox = Add(new BehaviourGraph(), "COM_XBOX", _project.Project.XboxPackage);
        var keyword = Add(new BehaviourGraph(), "state");
        var script = Add(new BehaviourGraph(), "COM_SCRIPT");
        var text = Script("COM_SCRIPT", "COM_CHILD", "COM_GLOBAL", Quoted(byUri), "COM_XBOX", "COM_NOTHING", "COM_SCRIPT", "\"state\"");
        WriteData(script, text);
        await ReadyIndex();

        var named = Assert.Single(await LinksTo(child.URI));
        Assert.Equal((script.URI.ToString(), LinkExtractors.ScriptChild, LinkFlags.Name, "COM_CHILD"), (named.Holder, named.Kind, named.Flags, named.Via));
        Assert.Equal([script.URI.ToString()], (await LinksTo(global.URI)).Select(link => link.Holder));
        var linked = Assert.Single(await LinksTo(byUri.URI));
        Assert.Equal(LinkFlags.None, linked.Flags);
        Assert.Empty(await LinksTo(xbox.URI));
        // A script naming itself isn't a usage of itself
        Assert.Empty(await LinksTo(script.URI));
        var nothing = Assert.Single(await _index!.HoldersOfName("COM_NOTHING"));
        Assert.Equal((script.URI.ToString(), (LabURI?)null), (nothing.Holder, nothing.Target));
        Assert.Empty(await _index.HoldersOfName("COM_NOTHING", new HashSet<LabURI> { _project.Project.XboxPackage.URI }));

        var usage = Assert.Single(await UsagesOf(child.URI));
        Assert.True(usage.Location.IsName);
        Assert.Equal("COM_CHILD", text.Substring(usage.Location.Span!.Value.Start, usage.Location.Span.Value.Length));
        var uriUsage = Assert.Single(await UsagesOf(byUri.URI));
        Assert.Equal(Quoted(byUri), text.Substring(uriUsage.Location.Span!.Value.Start, uriUsage.Location.Span.Value.Length));
        var quoted = Assert.Single(await UsagesOf(keyword.URI));
        Assert.Equal((LinkFlags.Name, "state", "\"state\""), (quoted.Flags, quoted.Location.Text, text.Substring(quoted.Location.Span!.Value.Start, quoted.Location.Span.Value.Length)));
    }

    // Objects' behaviour slots link a command sequence through one of its pack aliases: the link is the sequence's
    [Fact]
    public async Task PackAliasesLinkTheirSequence()
    {
        var sequence = Add(new BehaviourCommandsSequence(), "Sequence");
        var alias = new LabURI($"{Ps2.URI}/{nameof(BehaviourGraph)}/5/{sequence.ID}");
        sequence.BehaviourGraphLinks[5] = alias;
        sequence.Serialize();
        _project.AssetManager.TryAddAsset(alias, sequence);
        var crate = Add(new GameObject(), "Crate");
        WriteData(crate, $$"""{"BehaviourSlots":[{{Link(alias)}}]}""");
        await ReadyIndex();

        var link = Assert.Single(await LinksTo(sequence.URI));
        Assert.Equal((crate.URI.ToString(), LinkFlags.PackAlias, alias.ToString()), (link.Holder, link.Flags, link.Via));
        Assert.Equal([crate.URI.ToString()], (await LinksTo(alias)).Select(found => found.Holder));
        var usage = Assert.Single(await UsagesOf(sequence.URI));
        Assert.Equal((LinkFlags.PackAlias, alias.ToString(), "BehaviourSlots[0]"), (usage.Flags, usage.Location.Text, usage.Location.Path));

        // An alias the project gets later is its sequence's from then on
        var later = new LabURI($"{Ps2.URI}/{nameof(BehaviourGraph)}/6/{sequence.ID}");
        var other = Add(new GameObject(), "Other");
        WriteData(other, $$"""{"BehaviourSlots":[{{Link(later)}}]}""");
        other.Serialize();
        Assert.Equal([crate.URI.ToString()], (await LinksTo(sequence.URI)).Select(found => found.Holder));
        sequence.BehaviourGraphLinks[6] = later;
        _project.AssetManager.TryAddAsset(later, sequence);
        Assert.Equal(new[] { crate.URI.ToString(), other.URI.ToString() }.Order(), (await LinksTo(sequence.URI)).Select(found => found.Holder).Order());
    }

    // The prefabs' package, data and model file next to them, and the chunks the build profiles leave out
    [Fact]
    public async Task PrefabsAndProfilesLinksAreIndexed()
    {
        var crate = Add(new GameObject(), "Wumpa");
        var material = Add(new Material(), "Hat");
        var chunk = Add(new LevelChunk { AdditionalPath = "levels/test" }, "test");
        var prefabs = new PrefabLibrary(_project.Project);
        var prefab = new Prefab
        {
            Name = "Wumpa",
            Kind = PrefabKind.Instance,
            Platform = "PS2",
            Package = Ps2.URI,
            MadeFrom = "res://PS2/Not/A/Link",
            AssetType = typeof(ObjectInstance).FullName!,
            Folder = "Things",
            Data = JObject.Parse($$"""{"ObjectId":{{Link(crate.URI)}}}"""),
            Model = ModelFile($$"""{"materials":[{"uri":{{Quoted(material)}}}]}"""),
        };
        prefabs.Save(prefab);
        new BuildProfileLibrary(_project.Project).Save(new BuildProfile { Name = "Small", ExcludedChunks = [chunk.URI.ToString()] });
        await ReadyIndex();

        const string prefabHolder = "file:prefabs/Things/Wumpa.json";
        Assert.Equal([(prefabHolder, LinkExtractors.Prefab)], (await LinksTo(crate.URI)).Select(link => (link.Holder, link.Kind)));
        Assert.Equal([prefabHolder], (await LinksTo(material.URI)).Select(link => link.Holder));
        Assert.Equal([prefabHolder], (await LinksTo(Ps2.URI)).Select(link => link.Holder));
        Assert.Empty(await LinksTo(new LabURI("res://PS2/Not/A/Link")));
        Assert.Equal([("file:profiles/Small.json", LinkExtractors.Profile)], (await LinksTo(chunk.URI)).Select(link => (link.Holder, link.Kind)));
        var usages = await UsagesOf(material.URI);
        Assert.Equal(["prefabs/Things/Wumpa.tlm"], usages.Select(usage => usage.Location.File));
        Assert.Equal(["ExcludedChunks[0]"], (await UsagesOf(chunk.URI)).Select(usage => usage.Location.Path));

        // Moved and deleted prefabs move and go with their links
        prefabs.Move(prefab, "Elsewhere");
        Assert.Equal(["file:prefabs/Elsewhere/Wumpa.json"], (await LinksTo(crate.URI)).Select(link => link.Holder));
        prefabs.Delete(prefab);
        Assert.Empty(await LinksTo(crate.URI));
    }

    // The libraries tell the index what they save, move, rename and delete, which it takes without a query: a query looks at the prefabs'
    // and profiles' folders anyway (another program may have changed them), the index keeps and writes into its file what it has between
    // queries
    [Fact]
    public async Task PrefabAndProfileChangesTellTheIndex()
    {
        var crate = Add(new GameObject(), "Wumpa");
        var box = Add(new GameObject(), "Box");
        var chunk = Add(new LevelChunk { AdditionalPath = "levels/test" }, "test");
        var prefabs = new PrefabLibrary(_project.Project);
        var profiles = new BuildProfileLibrary(_project.Project);
        var index = await ReadyIndex();
        async Task<IReadOnlyDictionary<string, string[]>> Known() => await index.KnownLinksAsync().WaitAsync(TimeSpan.FromSeconds(30));
        async Task<List<string>> KnownFiles() => (await Known()).Keys.Where(LinkHolder.IsFileKey).Order().ToList();
        Prefab PrefabOf(GameObject linked, string name, string folder) => new()
        {
            Name = name,
            Kind = PrefabKind.Instance,
            Platform = "PS2",
            AssetType = typeof(ObjectInstance).FullName!,
            Folder = folder,
            Data = JObject.Parse($$"""{"ObjectId":{{Link(linked.URI)}}}"""),
        };

        Assert.Empty(await KnownFiles());
        var prefab = PrefabOf(crate, "Wumpa", "Things");
        prefabs.Save(prefab);
        Assert.Equal([crate.URI.ToString()], (await Known())["file:prefabs/Things/Wumpa.json"]);

        prefab.Data = JObject.Parse($$"""{"ObjectId":{{Link(box.URI)}}}""");
        prefabs.Save(prefab);
        Assert.Equal([box.URI.ToString()], (await Known())["file:prefabs/Things/Wumpa.json"]);

        prefabs.Move(prefab, "Elsewhere");
        Assert.Equal(["file:prefabs/Elsewhere/Wumpa.json"], await KnownFiles());
        var folder = prefabs.RenameFolder("Elsewhere", "Stuff");
        Assert.Equal(["file:prefabs/Stuff/Wumpa.json"], await KnownFiles());
        prefabs.DeleteFolder(folder);
        Assert.Empty(await KnownFiles());

        var other = PrefabOf(crate, "Other", string.Empty);
        prefabs.Save(other);
        Assert.Equal(["file:prefabs/Other.json"], await KnownFiles());
        prefabs.Delete(other);
        Assert.Empty(await KnownFiles());

        var profile = new BuildProfile { Name = "Small", ExcludedChunks = [chunk.URI.ToString()] };
        profiles.Save(profile);
        Assert.Equal([chunk.URI.ToString()], (await Known())["file:profiles/Small.json"]);
        profiles.Delete(profile);
        Assert.Empty(await KnownFiles());
    }

    // The index reads files without keeping others from writing them meanwhile (on Windows a file open for reading alone can't be written
    // or replaced, and saves failed): what another program has open for writing is read too
    [Fact]
    public async Task FilesOthersHaveOpenForWritingAreRead()
    {
        var material = Add(new Material(), "Hat");
        var model = Add(new OGI(), "Crash");
        File.WriteAllBytes(model.FullDataPath, ModelFile($$"""{"materials":[{"uri":{{Quoted(material)}}}]}"""));
        var crate = Add(new GameObject(), "Crate");
        WriteData(crate, $$"""{"Model":{{Link(model.URI)}}}""");
        using var data = new FileStream(crate.FullDataPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        using var modelFile = new FileStream(model.FullDataPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        await ReadyIndex();

        Assert.Equal([crate.URI.ToString()], (await LinksTo(model.URI)).Select(link => link.Holder));
        Assert.Equal([model.URI.ToString()], (await LinksTo(material.URI)).Select(link => link.Holder));
        Assert.Single(await UsagesOf(model.URI));
        Assert.Single(await UsagesOf(material.URI));
    }

    // The index kept in the build cache is read again where its holders' files changed: the rest is taken as it was
    [Fact]
    public async Task AReopenedIndexReadsOnlyTheHoldersThatChanged()
    {
        var model = Add(new OGI(), "Crash");
        var picture = Add(new Texture(), "Picture");
        var crates = Enumerable.Range(0, 5).Select(i => Add(new GameObject(), $"Crate {i}")).ToList();
        foreach (var crate in crates)
        {
            WriteData(crate, $$"""{"ModelSlots":[{"Model":{{Link(model.URI)}}}]}""");
        }

        // What a TT Lab closing while it wrote the file left is written over
        var path = LinkIndexFile.PathOf(_project.Project.ProjectPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", "left over");
        var index = await ReadyIndex();
        var holders = index.Progress.Total;
        Assert.Equal(holders, index.Extracted);
        await index.SaveAsync();
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        index.Stop();

        WriteData(crates[2], $$"""{"ModelSlots":[{"Model":{{Link(model.URI)}}}],"Picture":{{Link(picture.URI)}}}""");
        index = await ReadyIndex();
        Assert.Equal(1, index.Extracted);
        Assert.Equal(holders, index.Progress.Total);
        Assert.Equal([crates[2].URI.ToString()], (await LinksTo(picture.URI)).Select(link => link.Holder));
        Assert.Equal(crates.Select(crate => crate.URI.ToString()).Order(), (await LinksTo(model.URI)).Select(link => link.Holder).Order());

        // A holder the project lost since isn't one any more, other code's index is made again
        await index.SaveAsync();
        index.Stop();
        _project.AssetManager.RemoveAsset(crates[0]);
        index = await ReadyIndex();
        Assert.Equal(0, index.Extracted);
        Assert.Equal(crates.Skip(1).Select(crate => crate.URI.ToString()).Order(), (await LinksTo(model.URI)).Select(link => link.Holder).Order());
        Assert.Null(LinkIndexFile.Read(path, "other code", LinkExtractors.Fingerprint()));

        // A file that doesn't read is made again, once the index isn't writing it any more
        await index.SaveAsync();
        index.Stop();
        File.WriteAllBytes(path, [0x1F, 0x8B, 0x08, 0x00, 0x42]);
        index = await ReadyIndex();
        Assert.Equal(index.Progress.Total, index.Extracted);
        Assert.Equal(crates.Count - 1, (await LinksTo(model.URI)).Count);
    }

    // A save, a data file TT Lab writes and what the project gets and loses are taken without reading the project again
    [Fact]
    public async Task SavesWritesAndAssetsTheProjectGetsAndLosesAreFollowed()
    {
        var first = Add(new ObjectInstance { Chunk = "levels/test", AdditionalPath = "levels/test", LayoutID = 0 }, "First");
        var second = Add(new ObjectInstance { Chunk = "levels/test", AdditionalPath = "levels/test", LayoutID = 0 }, "Second");
        var model = Add(new OGI(), "Crash");
        var crate = Add(new GameObject(), "Crate");
        WriteData(crate, "{}");
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "levels/test" }, "test", package: Ps2);
        chunk.ChunkResources.Add(first.URI);
        chunk.Serialize();
        var index = await ReadyIndex();
        var extracted = index.Extracted;

        chunk.ChunkResources.Add(second.URI);
        chunk.Serialize();
        Assert.Equal([chunk.URI.ToString()], (await LinksTo(second.URI)).Select(link => link.Holder));

        AssetLinks.WriteText(crate.FullDataPath, $$"""{"Model":{{Link(model.URI)}}}""", false);
        Assert.Equal([crate.URI.ToString()], (await LinksTo(model.URI)).Select(link => link.Holder));
        Assert.Equal(extracted + 2, index.Extracted);

        var added = new GameObject();
        _project.Add(added, "Added", _nextId++, Ps2);
        added.Serialize();
        WriteData(added, $$"""{"Model":{{Link(model.URI)}}}""");
        added.Serialize();
        Assert.Equal(new[] { crate.URI.ToString(), added.URI.ToString() }.Order(), (await LinksTo(model.URI)).Select(link => link.Holder).Order());

        _project.AssetManager.RemoveAsset(crate);
        Assert.Equal([added.URI.ToString()], (await LinksTo(model.URI)).Select(link => link.Holder));
    }

    // Another program writing a data file: the project's watcher tells the index, and a query reads the files of the holders it answers
    // with again where they changed
    [Fact]
    public async Task WritesOutsideTtLabAreFollowed()
    {
        var model = Add(new OGI(), "Crash");
        var picture = Add(new Texture(), "Picture");
        var crate = Add(new GameObject(), "Crate");
        WriteData(crate, $$"""{"Model":{{Link(model.URI)}}}""");
        _project.Manager.BuildProjectTree();
        await ReadyIndex();
        Assert.Equal([crate.URI.ToString()], (await LinksTo(model.URI)).Select(link => link.Holder));

        // The watcher's half a second
        WriteData(crate, $$"""{"Model":{{Link(model.URI)}},"Picture":{{Link(picture.URI)}}}""");
        await Eventually(() => LinksTo(picture.URI), links => links.Count == 1);

        // Without the watcher, the holders a query answers with are read again
        _project.Manager.StopTreeWatcher();
        WriteData(crate, $$"""{"Picture":{{Link(picture.URI)}}}""");
        Assert.Empty(await LinksTo(model.URI));
    }

    // What a name finds follows the graphs the project gets and loses and the packages' dependencies
    [Fact]
    public async Task NamesFollowTheGraphsAndTheDependencies()
    {
        var global = _project.Project.GlobalPackagePS2;
        var mine = AddPackage("Mine", global);
        var theirs = AddPackage("Theirs", global);
        var script = Add(new BehaviourGraph(), "COM_MINE", mine);
        WriteData(script, Script("COM_MINE", "COM_LATER", "COM_THEIRS"));
        var theirGraph = Add(new BehaviourGraph(), "COM_THEIRS", theirs);
        await ReadyIndex();
        Assert.Empty(await LinksTo(theirGraph.URI));
        Assert.Null(Assert.Single(await _index!.HoldersOfName("COM_LATER")).Target);

        var later = Add(new BehaviourGraph(), "COM_LATER", mine);
        Assert.Equal(later.URI, Assert.Single(await _index.HoldersOfName("COM_LATER")).Target);
        Assert.Equal([script.URI.ToString()], (await LinksTo(later.URI)).Select(link => link.Holder));

        mine.AddDependency(theirs.URI);
        mine.Serialize();
        Assert.Equal([(script.URI.ToString(), LinkFlags.Name)], (await LinksTo(theirGraph.URI)).Select(link => (link.Holder, link.Flags)));

        _project.AssetManager.RemoveAsset(later);
        Assert.Null(Assert.Single(await _index.HoldersOfName("COM_LATER")).Target);
    }

    // A game's script the project overrides sees the packages the project's package depends on (AssetManager.ExtendedScopeOf), in legacy
    // mode another script of its package doesn't: they were one scope of names, which the first of them decided for both
    [Fact]
    public async Task AGamesScriptTheProjectOverridesNamesWhatTheProjectsPackageReaches()
    {
        var mod = AddPackage("Mod", Ps2);
        _project.Project.BasePackage.AddDependency(mod.URI);
        var modGraph = Add(new BehaviourGraph(), "COM_MOD", mod);
        var overridden = Add(new BehaviourGraph(), "COM_OVERRIDDEN");
        var plain = Add(new BehaviourGraph(), "COM_PLAIN");
        WriteData(overridden, Script("COM_OVERRIDDEN", "COM_MOD"));
        WriteData(plain, Script("COM_PLAIN", "COM_MOD"));
        var store = _project.Project.Overrides;
        var path = TT_Lab.Assets.Overrides.OverrideStore.PathOf(store.Layers.Single(layer => layer.IsWritable), overridden.URI);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var delta = new TT_Lab.Assets.Overrides.OverrideDelta();
        delta.Set["Alias"] = "Overridden";
        new TT_Lab.Assets.Overrides.OverrideFile { Asset = overridden.URI, Type = TypeKeys.KeyOf(typeof(BehaviourGraph)), Delta = delta }.Write(path);
        store.Refresh([path]);
        Assert.True(store.HasProjectOverride(overridden));
        await ReadyIndex();

        Assert.Equal([overridden.URI.ToString()], (await LinksTo(modGraph.URI)).Select(link => link.Holder));
        Assert.Contains(await _index!.HoldersOfName("COM_MOD"), link => link.Holder == plain.URI.ToString() && link.Target == null);
    }

    // Links into a package from holders of every package, and the chunk a holder belongs to
    [Fact]
    public async Task LinksIntoAPackageAndOwnerChunks()
    {
        var picture = Add(new Texture(), "Picture", _project.Project.GlobalPackagePS2);
        var model = Add(new OGI(), "Crash");
        File.WriteAllBytes(model.FullDataPath, ModelFile($$"""{"images":[{"uri":{{Quoted(picture)}}}]}"""));
        var crate = Add(new GameObject(), "Crate");
        WriteData(crate, $$"""{"Model":{{Link(model.URI)}}}""");
        var instance = Add(new ObjectInstance { Chunk = "levels/test", AdditionalPath = "levels/test", LayoutID = 0 }, "First");
        var chunk = Add(new LevelChunk { AdditionalPath = "levels/test" }, "test");
        await ReadyIndex();

        var intoGlobal = await _index!.LinksInto(_project.Project.GlobalPackagePS2.URI);
        Assert.Equal([(model.URI.ToString(), picture.URI)], intoGlobal.Select(link => (link.Holder, link.Target!)));
        Assert.Equal([(crate.URI.ToString(), model.URI)], (await _index.LinksInto(Ps2.URI)).Select(link => (link.Holder, link.Target!)));
        Assert.Equal(chunk.URI, _index.OwnerChunkOf(instance.URI.ToString()));
        Assert.Equal(chunk.URI, _index.OwnerChunkOf(chunk.URI.ToString()));
        Assert.Equal(LabURI.Empty, _index.OwnerChunkOf(crate.URI.ToString()));
        Assert.Equal(LabURI.Empty, _index.OwnerChunkOf("file:prefabs/A.json"));
    }

    // Queries made before the index is built wait for it, which tells how far it is from its own thread, in order: the build's helper
    // threads told it too, at once and out of order
    [Fact]
    public async Task AQueryWaitsUntilTheIndexIsBuilt()
    {
        var model = Add(new OGI(), "Crash");
        var crates = Enumerable.Range(0, 40).Select(i => Add(new GameObject(), $"Crate {i}")).ToList();
        foreach (var crate in crates)
        {
            WriteData(crate, $$"""{"Model":{{Link(model.URI)}}}""");
        }

        using var gate = new ManualResetEventSlim();
        var progress = new List<(LinkIndexProgress Progress, int Thread)>();
        var index = StartIndex(Fast with { BeforeBuild = cancel => gate.Wait(cancel), ProgressStep = 1 });
        index.ProgressChanged += reported =>
        {
            lock (progress)
            {
                progress.Add((reported, Environment.CurrentManagedThreadId));
            }
        };

        var query = index.HoldersOf([model.URI]);
        await Task.Delay(200);
        Assert.False(query.IsCompleted);
        Assert.False(index.Progress.IsReady);
        gate.Set();

        Assert.Equal(crates.Select(crate => crate.URI.ToString()).Order(), (await query.WaitAsync(TimeSpan.FromSeconds(30))).Select(link => link.Holder).Order());
        Assert.True(index.Progress.IsReady);
        Assert.Equal(index.Progress.Total, index.Progress.Done);
        lock (progress)
        {
            Assert.True(progress.Last().Progress.IsReady);
            Assert.Single(progress.Select(reported => reported.Thread).Distinct());
            Assert.All(progress.Zip(progress.Skip(1)), pair => Assert.True(pair.First.Progress.Done <= pair.Second.Progress.Done));
        }
    }

    // The project's index is built once the project is ready and stops when it closes
    [Fact]
    public async Task TheOpenProjectsIndexIsBuiltOnceItsReady()
    {
        var model = Add(new OGI(), "Crash");
        var crate = Add(new GameObject(), "Crate");
        WriteData(crate, $$"""{"Model":{{Link(model.URI)}}}""");
        // Written without loading the assets' data, which these have none of
        _project.Project.WriteProjectFile();
        foreach (var package in _project.AssetManager.GetAllAssetsOf<Package>())
        {
            package.Serialize();
        }

        var manager = new ProjectManager();
        try
        {
            Assert.True(manager.OpenProject(_project.Project.ProjectPath));
            for (var waited = 0; waited < 20000 && LinkIndex.Current is not { Progress.IsReady: true }; waited += 20)
            {
                await Task.Delay(20);
            }

            var index = Assert.IsType<LinkIndex>(LinkIndex.Current);
            Assert.Same(manager.OpenedProject, index.Project);
            Assert.Equal([crate.URI.ToString()], (await index.HoldersOf([model.URI])).Select(link => link.Holder));

            manager.CloseProject();
            Assert.Null(LinkIndex.Current);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => index.HoldersOf([model.URI]));
        }
        finally
        {
            manager.StopTreeWatcher();
        }
    }
}
