using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ReactiveUI.Validation.Extensions;
using Splat;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Project.Links;
using TT_Lab.ServiceProviders;
using TT_Lab.Controls;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.Instance;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// Emitters play the system they name, their chunk's own or the default chunk's, so a system's name is its own in its chunk and a level's
// system of a default system's name is played there in its place: renaming a system renames its emitters, in the same particles with the
// rename and in the other chunks once a default chunk's system is saved
[Collection(ProjectCollection.Name)]
public sealed class ParticleSystemNameTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private DefaultParticles AddDefaults(params string[] systems)
    {
        var defaults = _project.Add(new DefaultParticles { Chunk = "startup/default" }, "Global Particles", package: _project.Project.GlobalPackagePS2);
        var data = new DefaultParticleData(defaults);
        data.ParticleSystems.AddRange(systems.Select(name => new ParticleSystem { Name = name }));
        defaults.SetData(data);
        return defaults;
    }

    private Particles AddChunkParticles(string name, string[] systems, string[] emitters, TT_Lab.Assets.Package? package = null)
    {
        var chunk = name.Split(' ')[0].ToLowerInvariant();
        var chunkAsset = _project.Add(new LevelChunk { AdditionalPath = $"levels/{chunk}" }, chunk, package: package ?? _project.Project.Ps2Package);
        var particles = _project.Add(new Particles { Chunk = $"levels/{chunk}" }, name, package: package ?? _project.Project.Ps2Package);
        var data = new ParticleData(particles);
        data.ParticleSystems.AddRange(systems.Select(system => new ParticleSystem { Name = system }));
        data.ParticleInstances.AddRange(emitters.Select(emitter => new ParticleSystemInstance { Name = emitter }));
        particles.SetData(data);
        chunkAsset.ChunkResources.Add(particles.URI);
        return particles;
    }

    // Written to its file and let go of, like a chunk nobody has open
    private static void Unload(SerializableAsset asset)
    {
        asset.Serialize(SerializationFlags.SaveData);
        Assert.False(asset.IsLoaded);
    }

    // Shown, its rules and the text it takes are set up when it activates
    private static ParticleSystemNameFieldViewModel NameEditor(DocumentViewModel document, string path)
    {
        var editor = Assert.IsType<ParticleSystemNameFieldViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find(path)!).Construct());
        new Window { Content = new ContentControl { Content = editor }, Width = 600, Height = 200 }.Show();
        Pump();
        return editor;
    }

    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    // A default system's name makes the level's system its own version of that one, another level's is that level's own business
    [AvaloniaFact]
    public void ANameAnotherSystemOfTheChunkHasIsntTaken()
    {
        AddDefaults("FIRE", "SPARK");
        Unload(AddChunkParticles("Cave Particles", ["BUBBLES"], []));
        var particles = AddChunkParticles("Beach Particles", ["SMOKE", "DUST"], []);
        var document = new DocumentViewModel(particles);
        document.Initialize();
        var editor = NameEditor(document, "Root.AssetData.ParticleSystems[0].Name");
        var data = ((IAsset)particles).GetData<ParticleData>();

        editor.Text = "DUST";
        Pump();
        Assert.Equal("SMOKE", data.ParticleSystems[0].Name);
        Assert.False(editor.ValidationContext.IsValid);
        Assert.Contains("Beach Particles has another particle system named DUST", editor.ValidationContext.Text.ToSingleLine());

        foreach (var free in new[] { "FIRE", "BUBBLES" })
        {
            editor.Text = free;
            Pump();
            Assert.Equal(free, data.ParticleSystems[0].Name);
            Assert.True(editor.ValidationContext.IsValid);
        }

        Assert.Equal((data.ParticleSystems[0], false), data.FindSystem("BUBBLES"));
    }

    [AvaloniaFact]
    public void TheDefaultChunksSystemsOnlyKeepTheirNamesApartFromEachOther()
    {
        var defaults = AddDefaults("FIRE", "SPARK");
        AddChunkParticles("Beach Particles", ["SMOKE"], []);
        var document = new DocumentViewModel(defaults);
        document.Initialize();
        var editor = NameEditor(document, "Root.AssetData.ParticleSystems[0].Name");
        var data = ((IAsset)defaults).GetData<DefaultParticleData>();

        editor.Text = "SPARK";
        Pump();
        Assert.Equal("FIRE", data.ParticleSystems[0].Name);
        Assert.False(editor.ValidationContext.IsValid);

        editor.Text = "SMOKE";
        Pump();
        Assert.Equal("SMOKE", data.ParticleSystems[0].Name);
        Assert.True(editor.ValidationContext.IsValid);
    }

    // The chunk's emitters can't pick a default system the chunk has its own version of, which they'd play instead
    [AvaloniaFact]
    public void TheChunksOwnVersionOfADefaultSystemIsWhatItsEmittersPick()
    {
        AddDefaults("FIRE", "SPARK");
        var particles = AddChunkParticles("Beach Particles", ["FIRE"], ["FIRE"]);
        var document = new DocumentViewModel(particles);
        document.Initialize();
        var editor = Assert.IsType<ParticleSystemFieldViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.AssetData.ParticleInstances[0].Name")!).Construct());
        new Window { Content = new ContentControl { Content = editor }, Width = 600, Height = 200 }.Show();
        Pump();

        editor.LoadChoices();

        Assert.Equal([new ParticleSystemChoice("FIRE", false, true), new ParticleSystemChoice("SPARK", true)], editor.ShownChoices);
        Assert.Equal("The chunk's, played in place of the default chunk's", editor.LinkState);
    }

    [AvaloniaFact]
    public void EmittersOfTheSameParticlesFollowTheRenameInItsStep()
    {
        AddDefaults("SMOKE");
        var particles = AddChunkParticles("Beach Particles", ["SMOKE", "FIRE"], ["SMOKE", "FIRE", "SMOKE"]);
        var document = new DocumentViewModel(particles);
        document.Initialize();
        var data = ((IAsset)particles).GetData<ParticleData>();
        var name = document.PropertyGraph.Find("Root.AssetData.ParticleSystems[0].Name")!;

        name.SetValue("SMO");
        name.SetValue("SMOG");

        Assert.Equal(["SMOG", "FIRE", "SMOG"], data.ParticleInstances.Select(emitter => emitter.Name));
        document.Undo();
        Assert.Equal("SMOKE", data.ParticleSystems[0].Name);
        Assert.Equal(["SMOKE", "FIRE", "SMOKE"], data.ParticleInstances.Select(emitter => emitter.Name));
        document.Redo();
        Assert.Equal(["SMOG", "FIRE", "SMOG"], data.ParticleInstances.Select(emitter => emitter.Name));
    }

    [AvaloniaFact]
    public void AddedSystemsGetANameOfTheirOwn()
    {
        AddDefaults("NEW_SYSTEM");
        var particles = AddChunkParticles("Beach Particles", ["FIRE"], []);
        var document = new DocumentViewModel(particles);
        document.Initialize();
        var data = ((IAsset)particles).GetData<ParticleData>();
        var systems = document.PropertyGraph.Find("Root.AssetData.ParticleSystems")!;

        systems.InsertElement(1, new ParticleSystem());
        systems.InsertElement(2, new ParticleSystem { Name = "FIRE" });

        Assert.Equal(["FIRE", "NEW_SYSTEM_2", "FIRE_2"], data.ParticleSystems.Select(system => system.Name));
        // Taking one out and putting it back is the one it was
        document.Undo();
        document.Redo();
        Assert.Equal(["FIRE", "NEW_SYSTEM_2", "FIRE_2"], data.ParticleSystems.Select(system => system.Name));
        // Names fill the game's 16 characters at most
        systems.InsertElement(3, new ParticleSystem { Name = "ABCDEFGHIJKLMNOP" });
        systems.InsertElement(4, new ParticleSystem { Name = "ABCDEFGHIJKLMNOP" });
        Assert.Equal("ABCDEFGHIJKLMN_2", data.ParticleSystems[4].Name);
    }

    [AvaloniaFact]
    public async Task SavingARenamedDefaultSystemRenamesTheOtherChunksEmitters()
    {
        var defaults = AddDefaults("FIRE", "SPARK");
        var cave = AddChunkParticles("Cave Particles", [], ["FIRE", "SPARK"]);
        // Its own FIRE is what its emitter plays
        var lab = AddChunkParticles("Lab Particles", ["FIRE"], ["FIRE"]);
        Unload(cave);
        Unload(lab);
        var opened = AddChunkParticles("Beach Particles", [], ["FIRE"]);

        var renamed = await ParticleSystemLinks.RenameInOtherChunksAsync(defaults, new Dictionary<string, string> { ["FIRE"] = "BLAZE" });

        Assert.Equal(2, renamed);
        Assert.Equal(["BLAZE", "SPARK"], ((IAsset)cave).GetData<ParticleData>().ParticleInstances.Select(emitter => emitter.Name));
        Assert.Equal(["FIRE"], ((IAsset)lab).GetData<ParticleData>().ParticleInstances.Select(emitter => emitter.Name));
        Assert.Equal(["BLAZE"], ((IAsset)opened).GetData<ParticleData>().ParticleInstances.Select(emitter => emitter.Name));
        Assert.Contains("\"BLAZE\"", File.ReadAllText(opened.FullDataPath));
    }

    // A chunk with its own system of the new name plays that one with the emitters renamed to it, which the log warns about
    [AvaloniaFact]
    public async Task ALevelsOwnSystemOfTheNewNameIsPlayedByItsRenamedEmitters()
    {
        var panel = new TT_Lab.ViewModels.LogViewModel(new TestProject.NullEventAggregator(), new TT_Lab.Project.ProjectManager());
        TT_Lab.ViewModels.LogPanel.Attach(panel);
        try
        {
            var defaults = AddDefaults("FIRE");
            var cave = AddChunkParticles("Cave Particles", ["BLAZE"], ["FIRE", "BLAZE"]);
            Unload(cave);

            Assert.Equal(1, await ParticleSystemLinks.RenameInOtherChunksAsync(defaults, new Dictionary<string, string> { ["FIRE"] = "BLAZE" }));

            var data = ((IAsset)cave).GetData<ParticleData>();
            Assert.Equal(["BLAZE", "BLAZE"], data.ParticleInstances.Select(emitter => emitter.Name));
            Assert.False(data.FindSystem("BLAZE")!.Value.IsDefault);
            for (var wait = 0; wait < 100 && !panel.Text.Text.Contains("Cave Particles has particle systems of its own named BLAZE"); wait++)
            {
                await Task.Delay(20);
            }

            Assert.Contains("Cave Particles has particle systems of its own named BLAZE", panel.Text.Text);
        }
        finally
        {
            TT_Lab.ViewModels.LogPanel.Attach(null);
        }
    }

    private const string Splashes = "behaviour COM_SPLASH {\n   state S() {\n      else {\n         DoParticle({system = FIRE}, {}, 0.0, 0.0, 0.0, 0.0);\n" +
                                    "         DoParticle({system = 2}, {}, 0.0, 0.0, 0.0, 0.0);\n      }\n   }\n}\n";

    private const string Pack = "DoParticle({system = FIRE}, {}, 0.0, 0.0, 0.0, 0.0);\n";

    // Scripts and command packs naming a default system (Q35) name it by its new name once its rename is saved, found through the link
    // index's names, the files of what nobody has open written as their assets keep them; the ones writing the index of a system past one
    // taken out are told
    [AvaloniaFact]
    public async Task ScriptsAndPacksNamingARenamedDefaultSystemFollowIt()
    {
        var defaults = AddDefaults("FIRE", "SPARK", "SMOKE");
        defaults.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var script = _project.Add(new BehaviourGraph(), "COM_SPLASH", 0x101, _project.Project.Ps2Package);
        script.SetData(new BehaviourGraphData(script) { Graph = Splashes });
        Unload(script);
        var shell = _project.Add(new GameObject(), "SHELL", 0x102, _project.Project.Ps2Package);
        shell.SetData(new GameObjectData(shell) { Name = "SHELL", BehaviourPack = Pack });
        Unload(shell);
        var index = await StartIndex();
        try
        {
            var document = new DocumentViewModel(defaults);
            document.Initialize();
            document.PropertyGraph.Find("Root.AssetData.ParticleSystems[0].Name")!.SetValue("BLAZE");

            document.Save();

            for (var wait = 0; wait < 200 && !(TestFiles.ReadShared(shell.FullDataPath).Contains("system = BLAZE") && TestFiles.ReadShared(script.FullDataPath).Contains("system = BLAZE")); wait++)
            {
                await Task.Delay(50);
            }

            Assert.Equal(Splashes.Replace("system = FIRE", "system = BLAZE"), File.ReadAllText(script.FullDataPath));
            Assert.Equal(Pack.Replace("system = FIRE", "system = BLAZE"), ((IAsset)shell).GetData<GameObjectData>().BehaviourPack);

            // SPARK taken out, the script writing SMOKE's index refers to what comes after it
            ((IAsset)defaults).GetData<DefaultParticleData>().ParticleSystems.RemoveAt(1);
            Assert.Equal(1, await ParticleSystemLinks.TellScriptsOfRemovedAsync(defaults, [("SPARK", 1)]));
        }
        finally
        {
            index.Stop();
        }
    }

    private const string Spark = "DoParticle({system = SPARK}, {}, 0.0, 0.0, 0.0, 0.0);\n";

    private static readonly Dictionary<string, string> FireToBlaze = new() { ["FIRE"] = "BLAZE" };

    private async Task<LinkIndex> StartIndex()
    {
        var index = LinkIndex.Start(_project.Manager, _project.Project, new LinkIndexOptions { Debounce = TimeSpan.FromMilliseconds(20), MostDelay = TimeSpan.FromMilliseconds(200), Persist = false });
        await index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        return index;
    }

    // An open editor's script is renamed in the text its document has, its unsaved edits kept: a step of its own the document saves and
    // undoes, the files left as they are until it's saved (the saved text set over the document's took the edits away)
    [AvaloniaFact]
    public async Task AnOpenEditorsScriptIsRenamedWithItsUnsavedEdits()
    {
        var defaults = AddDefaults("FIRE", "SPARK");
        defaults.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var script = _project.Add(new BehaviourGraph(), "COM_SPLASH", 0x101, _project.Project.Ps2Package);
        script.SetData(new BehaviourGraphData(script) { Graph = Splashes });
        Unload(script);
        var shell = _project.Add(new GameObject(), "SHELL", 0x102, _project.Project.Ps2Package);
        shell.SetData(new GameObjectData(shell) { Name = "SHELL", BehaviourPack = Pack });
        Unload(shell);
        var index = await StartIndex();
        try
        {
            using var editors = new TestEditors(showsPanel: false);
            var scriptTab = await editors.Open(script);
            var shellTab = await editors.Open(shell);
            var graph = scriptTab.Document!.PropertyGraph.Find("Root.AssetData.Graph")!;
            var pack = shellTab.Document!.PropertyGraph.Find("Root.AssetData.BehaviourPack")!;
            var typed = Splashes.Replace("   state S() {\n", "   // Typed in the editor\n   state S() {\n");
            graph.SetValue(typed);
            pack.SetValue(Pack + Spark);
            ((IAsset)defaults).GetData<DefaultParticleData>().ParticleSystems[0].Name = "BLAZE";

            Assert.Equal(2, await ParticleSystemLinks.RenameInScriptsAsync(defaults, FireToBlaze));

            Assert.Equal(typed.Replace("system = FIRE", "system = BLAZE"), graph.GetValue());
            Assert.Equal((Pack + Spark).Replace("system = FIRE", "system = BLAZE"), pack.GetValue());
            Assert.Equal(Splashes, File.ReadAllText(script.FullDataPath));
            Assert.DoesNotContain("system = BLAZE", File.ReadAllText(shell.FullDataPath));
            shellTab.Document.Undo();
            Assert.Equal(Pack + Spark, pack.GetValue());
            shellTab.Document.Redo();
            shellTab.Document.Save();
            Assert.Equal((Pack + Spark).Replace("system = FIRE", "system = BLAZE"), ((IAsset)shell).GetData<GameObjectData>().BehaviourPack);
            Assert.Contains("system = BLAZE", File.ReadAllText(shell.FullDataPath));
        }
        finally
        {
            index.Stop();
        }
    }

    // A holder loaded without an editor showing it is written once: names swapped stay swapped (its file written first let go of its data,
    // and the files of what wasn't loaded renamed it back)
    [AvaloniaFact]
    public async Task SwappedNamesAreWrittenOnce()
    {
        var defaults = AddDefaults("FIRE", "SPARK");
        defaults.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var shell = _project.Add(new GameObject(), "SHELL", 0x102, _project.Project.Ps2Package);
        shell.SetData(new GameObjectData(shell) { Name = "SHELL", BehaviourPack = Pack });
        shell.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var index = await StartIndex();
        try
        {
            var systems = ((IAsset)defaults).GetData<DefaultParticleData>().ParticleSystems;
            (systems[0].Name, systems[1].Name) = ("SPARK", "FIRE");

            Assert.Equal(1, await ParticleSystemLinks.RenameInScriptsAsync(defaults, new Dictionary<string, string> { ["FIRE"] = "SPARK", ["SPARK"] = "FIRE" }));

            Assert.Equal(Pack.Replace("system = FIRE", "system = SPARK"), ((IAsset)shell).GetData<GameObjectData>().BehaviourPack);
        }
        finally
        {
            index.Stop();
        }
    }

    private const string CrashPack = "Root.ChunkResources[3][data].AssetData.ObjectId[data].AssetData.BehaviourPack";

    private LevelChunk CreateChunk(string name)
    {
        var folder = _project.GetFolder(_project.Project.GlobalPackagePS2, "levels");
        return (LevelChunk)AssetFactory.CreateAsset(typeof(LevelChunk), folder, name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<LevelChunk>(), asset => AssetDataFactory.CreateChunkData(folder, asset))!;
    }

    private static string FileOf(LevelChunk chunk) => Path.Combine(chunk.FullPath, $"{chunk.Name}.json");

    // A chunk's own packs are kept with its metadata, in memory: a chunk nobody has open is written with them renamed. An open chunk's are
    // its document's views of the objects until it's saved, which wrote them over a rename written behind it: they're renamed there with the
    // edits they have, and the chunk isn't written with what its document has unsaved. A chunk without a value of its own follows the
    // object's pack written
    [AvaloniaFact]
    public async Task AChunksOwnPacksAreRenamedWhereItKeepsThem()
    {
        var package = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(package.Name, "levels"), Path.Combine(package.Name, "Graphics"));
        var defaults = AddDefaults("FIRE", "SPARK");
        defaults.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var surface = new CollisionSurface { Chunk = "default" };
        surface.Parameters.Add(CollisionSurface.EditorColorParameter, CollisionSurface.DefaultColors[0]);
        _project.Add(surface, "Surface", 0x0);
        var crash = _project.Add(new GameObject(), "Crash", 0x0);
        var crashPack = "DoParticle({system = FIRE}, {}, 1.0, 0.0, 0.0, 0.0);\n";
        crash.SetData(new GameObjectData(crash) { Name = "Crash", BehaviourPack = crashPack });
        crash.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var hub = CreateChunk("hub");
        var beach = CreateChunk("beach");
        var cave = CreateChunk("cave");
        foreach (var chunk in new[] { hub, beach })
        {
            chunk.Overrides.Add(new AssetOverride { Asset = crash.URI, Values = { [ScriptHolders.ChunkPackKey] = Pack } });
            chunk.Serialize();
        }

        var index = await StartIndex();
        try
        {
            var beachDocument = new DocumentViewModel(beach);
            beachDocument.Initialize();
            var beachPack = beachDocument.PropertyGraph.Find(CrashPack)!;
            beachPack.SetValue(Pack + Spark);
            var caveDocument = new DocumentViewModel(cave);
            caveDocument.Initialize();
            var cavePack = caveDocument.PropertyGraph.Find(CrashPack)!;
            Assert.Equal(crashPack, cavePack.GetValue());
            ((IAsset)defaults).GetData<DefaultParticleData>().ParticleSystems[0].Name = "BLAZE";

            Assert.Equal(3, await ParticleSystemLinks.RenameInScriptsAsync(defaults, FireToBlaze));

            var blaze = Pack.Replace("system = FIRE", "system = BLAZE");
            Assert.Equal(blaze, (string?)Assert.Single(hub.Overrides).Values[ScriptHolders.ChunkPackKey]);
            Assert.Contains("system = BLAZE", File.ReadAllText(FileOf(hub)));
            Assert.Equal(blaze + Spark, beachPack.GetValue());
            Assert.True(beachDocument.IsDirty);
            Assert.Equal(Pack, (string?)Assert.Single(beach.Overrides).Values[ScriptHolders.ChunkPackKey]);
            Assert.DoesNotContain("system = BLAZE", File.ReadAllText(FileOf(beach)));
            var crashBlaze = crashPack.Replace("system = FIRE", "system = BLAZE");
            await TestEditors.WaitUntil(() => cavePack.GetValue() as string == crashBlaze);
            Assert.Equal(crashBlaze, cavePack.GetValue());
            Assert.Equal(blaze + Spark, beachPack.GetValue());

            beachDocument.Save();

            Assert.Equal(blaze + Spark, (string?)Assert.Single(beach.Overrides).Values[ScriptHolders.ChunkPackKey]);
            Assert.Contains("system = BLAZE", File.ReadAllText(FileOf(beach)));
        }
        finally
        {
            index.Stop();
        }
    }

    [AvaloniaFact]
    public async Task TheDefaultChunksDocumentRenamesTheOtherChunksEmittersWhenSaved()
    {
        var defaults = AddDefaults("FIRE", "SPARK");
        var cave = AddChunkParticles("Cave Particles", [], ["FIRE"]);
        Unload(cave);
        var document = new DocumentViewModel(defaults);
        document.Initialize();
        document.PropertyGraph.Find("Root.AssetData.ParticleSystems[0].Name")!.SetValue("BLAZE");
        // Nothing happens to the other chunks before the rename is saved
        Assert.DoesNotContain("\"BLAZE\"", File.ReadAllText(cave.FullDataPath));

        document.Save();

        for (var wait = 0; wait < 100 && !TestFiles.ReadShared(cave.FullDataPath).Contains("\"BLAZE\""); wait++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(["BLAZE"], ((IAsset)cave).GetData<ParticleData>().ParticleInstances.Select(emitter => emitter.Name));
    }

    // The particles' editor and the default chunk's scene share the data: a rename made in one and saved by the other is followed, the one that
    // made it closed without saving. Only the renaming document's save followed it, and the scripts and the other chunks' emitters kept a name
    // nothing had
    [AvaloniaFact]
    public async Task ARenameSavedByTheOtherEditorIsFollowed()
    {
        var defaults = AddDefaults("FIRE", "SPARK");
        defaults.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var cave = AddChunkParticles("Cave Particles", [], ["FIRE"]);
        Unload(cave);
        var shell = _project.Add(new GameObject(), "SHELL", 0x102, _project.Project.Ps2Package);
        shell.SetData(new GameObjectData(shell) { Name = "SHELL", BehaviourPack = Pack });
        Unload(shell);
        var index = await StartIndex();
        try
        {
            var renaming = new DocumentViewModel(defaults);
            renaming.Initialize();
            var saving = new DocumentViewModel(defaults);
            saving.Initialize();
            renaming.PropertyGraph.Find("Root.AssetData.ParticleSystems[0].Name")!.SetValue("BLAZE");

            saving.Save();
            renaming.Close();
            saving.Close();

            for (var wait = 0; wait < 200 && !(TestFiles.ReadShared(shell.FullDataPath).Contains("system = BLAZE") && TestFiles.ReadShared(cave.FullDataPath).Contains("\"BLAZE\"")); wait++)
            {
                await Task.Delay(50);
            }

            Assert.Equal(Pack.Replace("system = FIRE", "system = BLAZE"), ((IAsset)shell).GetData<GameObjectData>().BehaviourPack);
            Assert.Equal(["BLAZE"], ((IAsset)cave).GetData<ParticleData>().ParticleInstances.Select(emitter => emitter.Name));
        }
        finally
        {
            index.Stop();
        }
    }

    // Saved from the question closing the project asks (opening another project and closing TT Lab ask it too), a default system's rename is
    // followed in the other chunks and the scripts before the project closes, an open editor it renamed in saved too: the follow was posted
    // to the UI thread, the project closed in the same dispatcher job, and the follow found no project and left them naming a system nothing
    // had
    [AvaloniaFact]
    public async Task ARenameSavedAsTheProjectClosesIsFollowedBeforeItCloses()
    {
        var defaults = AddDefaults("FIRE", "SPARK");
        defaults.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var cave = AddChunkParticles("Cave Particles", [], ["FIRE"]);
        Unload(cave);
        var beach = AddChunkParticles("Beach Particles", [], ["FIRE"]);
        Unload(beach);
        var shell = _project.Add(new GameObject(), "SHELL", 0x102, _project.Project.Ps2Package);
        shell.SetData(new GameObjectData(shell) { Name = "SHELL", BehaviourPack = Pack });
        Unload(shell);
        var (cavePath, beachPath, shellPath) = (cave.FullDataPath, beach.FullDataPath, shell.FullDataPath);
        var index = await StartIndex();
        using var app = new TestShell(_project.Manager, _project.Tree);
        var editors = app.Shell.EditorsViewModel;
        Locator.CurrentMutable.RegisterConstant(editors);
        try
        {
            var asked = 0;
            editors.AskAboutUnsavedChanges = _ =>
            {
                asked++;
                return Task.FromResult(UnsavedChangesDialogue.AnswerResult.YES);
            };
            // The beach's particles shown and nothing unsaved in them
            editors.OpenEditor(beach);
            editors.OpenEditor(defaults);
            var tabs = app.Resources.Tabs.ToList();
            await TestEditors.WaitUntil(() => tabs.All(tab => tab.IsLoaded));
            var renaming = tabs.Single(tab => tab.EditableResource == defaults.URI);
            renaming.Document!.PropertyGraph.Find("Root.AssetData.ParticleSystems[0].Name")!.SetValue("BLAZE");

            await app.Shell.CloseProject();

            Assert.Equal(1, asked);
            Assert.False(_project.Manager.ProjectOpened);
            foreach (var particles in new[] { cavePath, beachPath })
            {
                Assert.Contains("\"BLAZE\"", File.ReadAllText(particles));
                Assert.DoesNotContain("\"FIRE\"", File.ReadAllText(particles));
            }

            Assert.Contains("system = BLAZE", File.ReadAllText(shellPath));
        }
        finally
        {
            index.Stop();
            Locator.CurrentMutable.UnregisterAll<EditorsViewModel>();
        }
    }
}
