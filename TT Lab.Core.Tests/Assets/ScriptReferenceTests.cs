using System.Text;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Code.Resolvers;
using TT_Lab.Assets.Code.Resolvers.Compiler;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Tests.Assets;

// A script refers to behaviours, objects, collision surfaces and particle systems by name (Q35): what its package and the packages it depends
// on have of the name, of its version, its chunk's variants first, the default chunk's surfaces and particle systems; a URI names an asset of
// the kind and version whatever the scope (outside it a warning), several of a name want one's URI, and what nothing has is a number
[Collection(ProjectCollection.Name)]
public sealed class ScriptReferenceTests : IDisposable
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    private TestProject _project = new();
    private BehaviourGraph _global = null!;
    private BehaviourGraph _level = null!;
    private BehaviourGraph _xbox = null!;

    public ScriptReferenceTests()
    {
        AddGraphs();
    }

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private void AddGraphs()
    {
        _global = _project.Add(new BehaviourGraph(), "COM_GLOBAL", 0x10);
        _level = _project.Add(new BehaviourGraph(), "COM_LEVEL", 0x11, Project.Ps2Package);
        _xbox = _project.Add(new BehaviourGraph(), "COM_GLOBAL", 0x12, Project.GlobalPackageXbox);
    }

    private static AgentLabCompiler.CompilerResult Compile(IAsset requester, string script)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(0x20);
            writer.Write(Encoding.UTF8.GetBytes(script));
        }

        stream.Position = 0;
        return new PS2ItemFactory().GenerateBehaviourGraph(stream, requester);
    }

    private static AgentLabCompiler.CompilerResult CompilePack(IAsset requester, string pack)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(pack));
        return new PS2ItemFactory().GenerateBehaviourCommandPack(stream, requester);
    }

    private static string Script(string reference) => $"behaviour TEST {{\n   state S({reference}) {{\n   }}\n}}\n";

    private static string Message(string objectReference) => $"SendUserMessage({{}}, {{object = {objectReference}}}, 0, 0);";

    private GameObject AddObject(string name, UInt32 id, Package? package = null, string? variation = null)
    {
        return _project.Add(new GameObject { Variation = variation }, name, id, package ?? Project.Ps2Package);
    }

    private (LevelChunk Chunk, CollisionSurface Floor) AddDefaultChunk(Package global)
    {
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: global);
        var floor = _project.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_DEFAULT_0", 0, global);
        return (chunk, floor);
    }

    private DefaultParticles AddDefaultParticles(Package global, params string[] names)
    {
        var particles = _project.Add(new DefaultParticles(), "Default Particles", package: global);
        var data = new DefaultParticleData(particles);
        data.ParticleSystems.AddRange(names.Select(name => new ParticleSystem { Name = name }));
        particles.SetData(data);
        return particles;
    }

    // A script names the behaviours of its package and the packages it depends on. The global packages depend on nothing, so their
    // scripts only name their own, and the PS2 and Xbox versions never see each other's
    [Fact]
    public void BehavioursAreNamedWithinThePackageAndItsDependencies()
    {
        Assert.Same(_global, BehaviourReferences.Find(_level, "COM_GLOBAL"));
        Assert.Same(_level, BehaviourReferences.Find(_level, "COM_LEVEL"));
        Assert.Same(_global, BehaviourReferences.Find(_global, "COM_GLOBAL"));
        Assert.Null(BehaviourReferences.Find(_global, "COM_LEVEL"));
        Assert.Same(_xbox, BehaviourReferences.Find(_xbox, "COM_GLOBAL"));
        Assert.Same(_global, BehaviourReferences.Find(_level, _global.URI));
        Assert.Equal(["COM_GLOBAL", "COM_LEVEL"], BehaviourReferences.GetCompletionItems(_level).Select(item => item.Text));
        Assert.Equal(["COM_GLOBAL"], BehaviourReferences.GetCompletionItems(_global).Select(item => item.Text));
        Assert.Equal("COM_GLOBAL", BehaviourReferences.ReferenceTo(_level, _global));

        // A level's own behaviour of a global name wins, the global one is then referred to by its URI
        var own = _project.Add(new BehaviourGraph(), "COM_GLOBAL", 0x13, Project.Ps2Package);
        Assert.Same(own, BehaviourReferences.Find(_level, "COM_GLOBAL"));
        Assert.Equal(_global.URI, BehaviourReferences.ReferenceTo(_level, _global));
        Assert.Equal("COM_GLOBAL", BehaviourReferences.ReferenceTo(_global, _global));
        Assert.Equal($"\"{_global.URI}\"", BehaviourScriptLinks.Write(_level, _global, false));
    }

    [Fact]
    public void ScriptsCompileAndDecompileWithNames()
    {
        var result = Compile(_level, Script("COM_GLOBAL"));
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var graph = result.Get<ITwinBehaviourGraph>();
        Assert.Equal(0x10, graph.ScriptStates[0].BehaviourIndexOrSlot);
        Assert.Equal([_global.URI], ((LabCompilerResolver)result.CompilerOptions.Resolver).References.ReferenceSet.Graphs);

        var data = new BehaviourGraphData(_level, graph);
        data.Import(_level.Package, null, null);
        Assert.Contains("state State_0(COM_GLOBAL) {", data.Graph);

        var byUri = Compile(_level, Script($"\"{_global.URI}\""));
        Assert.False(byUri.CompilerStatus.IsError, byUri.CompilerStatus.Message);
        Assert.Equal(0x10, byUri.Get<ITwinBehaviourGraph>().ScriptStates[0].BehaviourIndexOrSlot);

        var outOfReach = Compile(_global, Script("COM_LEVEL"));
        Assert.True(outOfReach.CompilerStatus.IsError);
        Assert.Equal(2, outOfReach.CompilerStatus.Line);
        Assert.Contains("COM_LEVEL isn't a behaviour of Global PS2 or the packages it depends on", outOfReach.CompilerStatus.Message);

        // The editor's check tells as well
        Assert.True(AgentLabCompiler.Check(Script("COM_LEVEL"), Definitions, new LabReferenceResolver(_global)).IsError);
        Assert.False(AgentLabCompiler.Check(Script("COM_LEVEL"), Definitions, new LabReferenceResolver(_level)).IsError);
        // A child by its number takes it as it is, the build compiles it and records no graph
        var byNumber = Compile(_global, Script("17"));
        Assert.False(byNumber.CompilerStatus.IsError, byNumber.CompilerStatus.Message);
        Assert.Equal(17, byNumber.Get<ITwinBehaviourGraph>().ScriptStates[0].BehaviourIndexOrSlot);
        Assert.Empty(((LabCompilerResolver)byNumber.CompilerOptions.Resolver).References.Resolved);

        // Objects are looked up by name too, in object packs (checked like the build compiles them) as in graphs
        var crate = AddObject("CRATE", 0x12);
        var pack = CompilePack(crate, Message("CRATE"));
        Assert.False(pack.CompilerStatus.IsError, pack.CompilerStatus.Message);
        Assert.Equal([crate.URI], ScriptCompiles.ReferencesOf(pack).Objects);
        Assert.False(AgentLabCompiler.CheckCommands(Message("CRATE"), Definitions, new LabReferenceResolver(_level)).IsError);
        Assert.Contains("NOTHING isn't an object of PS2 or the packages it depends on",
            AgentLabCompiler.CheckCommands(Message("NOTHING"), Definitions, new LabReferenceResolver(_level)).Message);
        Assert.False(AgentLabCompiler.CheckCommands(Message("12"), Definitions, new LabReferenceResolver(_level)).IsError);
    }

    // Of what has a name in the scope the requester's own package's comes first; the other version's never, by name or by URI, and a URI
    // out of the scope is a warning
    [Fact]
    public void ObjectsAreFoundInTheScopeOfTheirVersion()
    {
        var globalCrate = AddObject("CRATE", 0x12, Project.GlobalPackagePS2);
        var levelCrate = AddObject("CRATE", 0x13);
        var xboxShell = AddObject("SHELL", 0x14, Project.XboxPackage);
        var levelOnly = AddObject("LEVEL_ONLY", 0x15);

        Assert.Same(levelCrate, ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "CRATE", true).Target!.Asset);
        Assert.Same(globalCrate, ScriptReferences.Lookup(_global, AgentLabReferenceKind.Object, "CRATE", true).Target!.Asset);
        Assert.Equal(0x13, ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "CRATE", true).Target!.Value);
        Assert.Contains("SHELL isn't an object of PS2", ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "SHELL", true).Error);
        Assert.Equal($"{xboxShell.URI} is an object of the Xbox version, this script is the PS2 version's",
            ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, xboxShell.URI, false).Error);
        Assert.Contains("isn't an object", ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, _global.URI, false).Error);

        var outOfScope = ScriptReferences.Lookup(_global, AgentLabReferenceKind.Object, levelOnly.URI, false);
        Assert.Same(levelOnly, outOfScope.Target!.Asset);
        Assert.Equal($"{levelOnly.URI} is an object of PS2, which Global PS2 doesn't depend on", outOfScope.Warning);
        var diagnostics = AgentLabCompiler.DiagnoseCommands(Message($"\"{levelOnly.URI}\""), Definitions, new LabReferenceResolver(_global));
        Assert.False(diagnostics.HasErrors);
        Assert.Equal(outOfScope.Warning, Assert.Single(diagnostics.Warnings).Message);

        // Decompiled, what the requester finds by its name is named, what it finds another of by the name its URI
        Assert.Equal("CRATE", ScriptReferences.NameOf(_level, AgentLabReferenceKind.Object, 0x13));
        Assert.Equal(globalCrate.URI.ToString(), ScriptReferences.NameOf(_level, AgentLabReferenceKind.Object, 0x12));
        Assert.Equal($"\"{globalCrate.URI}\"", ScriptReferences.Write(_level, ScriptReferences.TargetOf(_level, AgentLabReferenceKind.Object, 0x12)!));
        Assert.Equal("CRATE", ScriptReferences.Write(_level, ScriptReferences.TargetOf(_level, AgentLabReferenceKind.Object, 0x13)!));
        Assert.Equal($"\"{levelCrate.URI}\"", ScriptReferences.Write(_level, ScriptReferences.TargetOf(_level, AgentLabReferenceKind.Object, 0x13)!, true));
        Assert.Null(ScriptReferences.NameOf(_level, AgentLabReferenceKind.Object, 0x14));

        // Numbers nothing has are warnings
        Assert.Null(ScriptReferences.CheckNumber(_level, AgentLabReferenceKind.Object, 0x13));
        Assert.Equal("No object has the ID 999 in PS2 or the packages it depends on", ScriptReferences.CheckNumber(_level, AgentLabReferenceKind.Object, 999));
    }

    // Several of a name the requester's scope finds (none its own package's) want one's URI, and so does what a name finds another of
    [Fact]
    public void ANameOfSeveralIsWrittenAsAUri()
    {
        var mod = new Package("Mod");
        mod.AddDependency(Project.Ps2Package.URI);
        mod.RegenerateUri();
        _project.AssetManager.AddAsset(mod);
        var other = new Package("Other");
        other.AddDependency(Project.Ps2Package.URI);
        other.RegenerateUri();
        _project.AssetManager.AddAsset(other);
        var user = new Package("User");
        user.AddDependency(mod.URI);
        user.AddDependency(other.URI);
        user.RegenerateUri();
        _project.AssetManager.AddAsset(user);
        var modShell = AddObject("SHELL", 0x40, mod);
        var otherShell = AddObject("SHELL", 0x41, other);
        var script = _project.Add(new BehaviourGraph(), "COM_USER", 0x21, user);

        var lookup = ScriptReferences.Lookup(script, AgentLabReferenceKind.Object, "SHELL", true);
        Assert.Null(lookup.Target);
        Assert.Equal($"SHELL names 2 objects ({modShell.URI}, {otherShell.URI}): write one's URI", lookup.Error);
        Assert.Equal(modShell.URI.ToString(), ScriptReferences.NameOf(script, AgentLabReferenceKind.Object, 0x40));
        Assert.Same(otherShell, ScriptReferences.Lookup(script, AgentLabReferenceKind.Object, otherShell.URI, false).Target!.Asset);
        var items = ScriptReferences.GetCompletionItems(script, AgentLabReferenceKind.Object).Where(item => item.Text == "SHELL").ToList();
        Assert.Equal([$"\"{modShell.URI}\"", $"\"{otherShell.URI}\""], items.Select(item => item.InsertText));
        Assert.All(items, item => Assert.Equal(AgentLabCompletionKind.Object, item.Kind));
    }

    // A name that isn't an identifier, or is a word of the language, is written quoted and found by its string
    [Fact]
    public void NamesThatArentIdentifiersAreQuoted()
    {
        var spaced = AddObject("CRATE A", 0x22);
        var reserved = AddObject("none", 0x23);

        Assert.Equal("CRATE A", ScriptReferences.NameOf(_level, AgentLabReferenceKind.Object, 0x22));
        Assert.Equal("\"CRATE A\"", ScriptReferences.Write(_level, ScriptReferences.TargetOf(_level, AgentLabReferenceKind.Object, 0x22)!));
        Assert.Equal("\"none\"", ScriptReferences.Write(_level, ScriptReferences.TargetOf(_level, AgentLabReferenceKind.Object, 0x23)!));
        var pack = CompilePack(spaced, Message("'CRATE A'"));
        Assert.False(pack.CompilerStatus.IsError, pack.CompilerStatus.Message);
        Assert.Equal([spaced.URI], ScriptCompiles.ReferencesOf(pack).Objects);
        Assert.Contains(ScriptReferences.GetCompletionItems(_level, AgentLabReferenceKind.Object), item => item.Text == "none" && item.InsertText == "\"none\"");
        Assert.Same(reserved, ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "none", true).Target!.Asset);

        // A child behaviour of such a name is a quoted name now, not its URI
        var odd = _project.Add(new BehaviourGraph(), "COM ODD", 0x25, Project.Ps2Package);
        Assert.Equal("COM ODD", BehaviourReferences.ReferenceTo(_level, odd));
        Assert.Equal("\"COM ODD\"", BehaviourScriptLinks.Write(_level, odd, false));
    }

    // The default chunk's particle systems by their names, a name that repeats only by its index, an index past them a warning
    [Fact]
    public void ParticleSystemsAreTheDefaultChunksByNameOrIndex()
    {
        var particles = AddDefaultParticles(Project.GlobalPackagePS2, "CRATE_BREAK", "XXX", "WATER_SPLASH", "XXX");
        AddDefaultParticles(Project.GlobalPackageXbox, "XBOX_ONLY");

        var found = ScriptReferences.Lookup(_level, AgentLabReferenceKind.ParticleSystem, "WATER_SPLASH", true).Target!;
        Assert.Equal((particles.URI, 2, 2L, "WATER_SPLASH"), (found.Asset.URI, found.SystemIndex!.Value, found.Value, found.Name));
        Assert.Equal("XXX names 2 particle systems of the default chunk (indexes 1, 3): write one's index",
            ScriptReferences.Lookup(_level, AgentLabReferenceKind.ParticleSystem, "XXX", true).Error);
        Assert.Contains("XBOX_ONLY isn't a particle system of the PS2 version's default chunk",
            ScriptReferences.Lookup(_level, AgentLabReferenceKind.ParticleSystem, "XBOX_ONLY", true).Error);
        Assert.Equal(0, ScriptReferences.Lookup(_xbox, AgentLabReferenceKind.ParticleSystem, "XBOX_ONLY", true).Target!.Value);

        Assert.Equal("CRATE_BREAK", ScriptReferences.NameOf(_level, AgentLabReferenceKind.ParticleSystem, 0));
        Assert.Null(ScriptReferences.NameOf(_level, AgentLabReferenceKind.ParticleSystem, 3));
        Assert.Equal("3", ScriptReferences.Write(_level, ScriptReferences.TargetOf(_level, AgentLabReferenceKind.ParticleSystem, 3)!));
        Assert.Null(ScriptReferences.CheckNumber(_level, AgentLabReferenceKind.ParticleSystem, 3));
        Assert.Equal("The default chunk of the PS2 version has 4 particle systems, 4 is past them: the game plays whichever level's system loaded there",
            ScriptReferences.CheckNumber(_level, AgentLabReferenceKind.ParticleSystem, 4));

        // A repeated name is offered as its index
        var items = ScriptReferences.GetCompletionItems(_level, AgentLabReferenceKind.ParticleSystem);
        Assert.Equal(["CRATE_BREAK", "WATER_SPLASH", "XXX", "XXX"], items.Select(item => item.Text));
        Assert.Equal(["CRATE_BREAK", "WATER_SPLASH", "1", "3"], items.Select(item => item.InsertText));

        // Compiled and decompiled the same way, read from the file once nothing has the data loaded
        var resolver = new LabReferenceResolver(_level);
        Assert.False(AgentLabCompiler.CheckCommands("DoParticle({system = WATER_SPLASH}, {}, 0.0, 0.0, 0.0, 0.0);", Definitions, resolver).IsError);
        particles.Serialize(SerializationFlags.SaveData);
        Assert.False(particles.IsLoaded);
        Assert.Equal(["CRATE_BREAK", "XXX", "WATER_SPLASH", "XXX"], DefaultParticleSystems.Of(TT_Lab.Project.Project.GamePlatform.PS2)!.Names);
        Assert.Equal("WATER_SPLASH", ScriptReferences.NameOf(_level, AgentLabReferenceKind.ParticleSystem, 2));
    }

    // Collision surfaces are the default chunk's of the version, which the game finds by their IDs
    [Fact]
    public void SurfacesAreTheDefaultChunksOfTheVersion()
    {
        var (_, floor) = AddDefaultChunk(Project.GlobalPackagePS2);
        var (_, xboxFloor) = AddDefaultChunk(Project.GlobalPackageXbox);
        var levelSurface = _project.Add(new CollisionSurface { Chunk = "levels/earth/beach", LayoutID = 7 }, "SURF_BEACH", 1, Project.Ps2Package);

        Assert.Same(floor, ScriptReferences.Lookup(_level, AgentLabReferenceKind.CollisionSurface, "SURF_DEFAULT_0", true).Target!.Asset);
        Assert.Same(xboxFloor, ScriptReferences.Lookup(_xbox, AgentLabReferenceKind.CollisionSurface, "SURF_DEFAULT_0", true).Target!.Asset);
        Assert.Equal("SURF_BEACH isn't a collision surface of the PS2 version's default chunk",
            ScriptReferences.Lookup(_level, AgentLabReferenceKind.CollisionSurface, "SURF_BEACH", true).Error);
        Assert.Contains("isn't a collision surface of the default chunk", ScriptReferences.Lookup(_level, AgentLabReferenceKind.CollisionSurface, levelSurface.URI, false).Error);
        Assert.Equal("SURF_DEFAULT_0", ScriptReferences.NameOf(_level, AgentLabReferenceKind.CollisionSurface, 0));
        Assert.Null(ScriptReferences.NameOf(_level, AgentLabReferenceKind.CollisionSurface, 1));
        Assert.Equal("No collision surface has the ID 1 in the PS2 version's default chunk", ScriptReferences.CheckNumber(_level, AgentLabReferenceKind.CollisionSurface, 1));
        Assert.Equal(["SURF_DEFAULT_0"], ScriptReferences.GetCompletionItems(_level, AgentLabReferenceKind.CollisionSurface).Select(item => item.Text));
    }

    // A chunk's variant of an object takes the asset's place for the chunk's scripts, and is written by the asset's name: creation merges
    // it into the asset, whose name has its ID
    [Fact]
    public void AChunksVariantIsFoundForItsScriptsAndNamedByItsAsset()
    {
        const string beach = "levels_earth_beach";
        var crate = AddObject("CRATE_12", 0x12);
        var variant = AddObject("_L03_CRATE_12", 0x12, variation: beach);
        var sameName = AddObject("SHELL_13", 0x13);
        var sameNameVariant = AddObject("SHELL_13", 0x13, variation: beach);
        var chunksScript = _project.Add(new BehaviourGraph { Variation = beach }, "COM_BEACH", 0x31, Project.Ps2Package);

        Assert.Same(sameNameVariant, ScriptReferences.Lookup(chunksScript, AgentLabReferenceKind.Object, "SHELL_13", true).Target!.Asset);
        Assert.Same(sameName, ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "SHELL_13", true).Target!.Asset);
        Assert.Same(variant, ScriptReferences.TargetOf(chunksScript, AgentLabReferenceKind.Object, 0x12)!.Asset);
        Assert.Equal("CRATE_12", ScriptReferences.NameOf(chunksScript, AgentLabReferenceKind.Object, 0x12));
        Assert.Equal("SHELL_13", ScriptReferences.NameOf(chunksScript, AgentLabReferenceKind.Object, 0x13));
        Assert.Same(crate, ScriptReferences.Lookup(chunksScript, AgentLabReferenceKind.Object, "CRATE_12", true).Target!.Asset);
    }

    // A chunk's behaviour of other code under an ID another behaviour has stays the chunk's own (creation merges values, never code), so a
    // child running it is named by its own name, or by its URI where the name finds another: named by the other one, the chunk's build put
    // the other's code at the ID (retail has three such behaviours on PAL and on Xbox, no retail script runs one)
    [Fact]
    public void AChunksBehaviourOfOtherCodeIsNamedByItsOwnName()
    {
        const string beach = "levels_earth_beach";
        _project.Add(new BehaviourGraph(), "COM_PIRATE_MISSILE_INIT", 0x51, Project.Ps2Package);
        var variant = _project.Add(new BehaviourGraph { Variation = beach }, "COM_FURNITURE_WAKE", 0x51, Project.Ps2Package);
        var chunksScript = _project.Add(new BehaviourGraph { Variation = beach }, "COM_BEACH", 0x31, Project.Ps2Package);

        Assert.Same(variant, ScriptReferences.TargetOf(chunksScript, AgentLabReferenceKind.Behaviour, 0x51)!.Asset);
        Assert.Equal("COM_FURNITURE_WAKE", ScriptReferences.NameOf(chunksScript, AgentLabReferenceKind.Behaviour, 0x51));
        Assert.Equal("COM_PIRATE_MISSILE_INIT", ScriptReferences.NameOf(_level, AgentLabReferenceKind.Behaviour, 0x51));
        Assert.Same(variant, ScriptReferences.Lookup(chunksScript, AgentLabReferenceKind.Behaviour, "COM_FURNITURE_WAKE", true).Target!.Asset);
    }

    // What's kept in the project's package (what it added to the game's chunks, its overrides of the game's scripts) sees what the
    // project's package has: a game's script the project overrides names an object the project made
    [Fact]
    public void AGamesScriptTheProjectOverridesNamesWhatTheProjectMade()
    {
        _project.Dispose();
        _project = new TestProject(legacy: false);
        AddGraphs();
        var shell = AddObject("SHELL", 0x40, Project.BasePackage, Project.BasePackage.ID.ToString());

        Assert.Same(shell, ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "SHELL", true).Target!.Asset);
        Assert.Equal("SHELL", ScriptReferences.NameOf(_level, AgentLabReferenceKind.Object, 0x40));
        Assert.Null(ScriptReferences.CheckNumber(_level, AgentLabReferenceKind.Object, 0x40));

        // In legacy mode the game's script is written in place, where it names what its package depends on
        Project.LegacyMode = true;
        Assert.Null(ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "SHELL", true).Target);
    }

    // What a holder's scripts refer to, and what the editor's hover says of each reference: what it finds, who has a number, what none is
    [Fact]
    public void AScriptsTargetsAndWhatItsReferencesAre()
    {
        var crate = AddObject("CRATE", 0x12);
        var particles = AddDefaultParticles(Project.GlobalPackagePS2, "SPARKS");
        var (_, floor) = AddDefaultChunk(Project.GlobalPackagePS2);
        var shell = AddObject("SHELL", 0x40);
        const string pack = "SendUserMessage({}, {object = CRATE}, 0, 0);\nDoParticle({system = SPARKS}, {}, 0.0, 0.0, 0.0, 0.0);\n" +
                            "SetSurface({surface = SURF_DEFAULT_0});\nSendUserMessage({}, {object = 18}, 0, 0);\nSendUserMessage({}, {object = none}, 0, 0);\n" +
                            "SendUserMessage({}, {object = 99}, 0, 0);\n";
        shell.SetData(new AssetData.Code.GameObjectData(shell) { BehaviourPack = pack });

        Assert.Equal([crate.URI, particles.URI, floor.URI], ScriptReferences.TargetsIn(shell).Select(target => target.Asset.URI));

        AgentLabReference At(string text, int occurrence = 0)
        {
            var offset = -1;
            for (var i = 0; i <= occurrence; i++)
            {
                offset = pack.IndexOf(text, offset + 1, StringComparison.Ordinal);
            }

            return AgentLabCompletion.GetReference(pack, offset + 1, Definitions)!;
        }

        var named = ScriptReferences.Describe(shell, At("CRATE"));
        Assert.StartsWith("object CRATE of PS2, ID 0x12, the PS2 version's", named);
        Assert.Contains(crate.URI, named);
        Assert.EndsWith("Ctrl+click or F12 opens it", named);
        Assert.Same(crate, ScriptReferences.Find(shell, At("CRATE"))!.Asset);
        Assert.StartsWith("Particle system SPARKS of the default chunk, index 0", ScriptReferences.Describe(shell, At("SPARKS")));
        Assert.Equal(0, ScriptReferences.Find(shell, At("SPARKS"))!.SystemIndex);
        Assert.Same(floor, ScriptReferences.Find(shell, At("SURF_DEFAULT_0"))!.Asset);
        Assert.StartsWith("object CRATE of PS2", ScriptReferences.Describe(shell, At("18")));
        Assert.Same(crate, ScriptReferences.Find(shell, At("18"))!.Asset);
        Assert.Equal("none, the value 255: field object of flags of SendUserMessage reads it as nothing", ScriptReferences.Describe(shell, At("none")));
        Assert.Null(ScriptReferences.Find(shell, At("none")));
        Assert.Equal("No object has the ID 99 in PS2 or the packages it depends on", ScriptReferences.Describe(shell, At("99")));
        Assert.Null(ScriptReferences.Find(shell, At("99")));
    }

    // The names are found through an index per scope, made again when assets of the kind come or go and when a package's dependencies change
    [Fact]
    public void TheIndexFollowsTheProject()
    {
        var crate = AddObject("CRATE", 0x12);
        Assert.Same(crate, ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "CRATE", true).Target!.Asset);

        var another = AddObject("ANOTHER", 0x13);
        Assert.Same(another, ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "ANOTHER", true).Target!.Asset);
        _project.AssetManager.RemoveAsset(another);
        Assert.Null(ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "ANOTHER", true).Target);

        var mod = new Package("Mod");
        mod.RegenerateUri();
        _project.AssetManager.AddAsset(mod);
        var modShell = AddObject("SHELL", 0x40, mod);
        Assert.Null(ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "SHELL", true).Target);
        Project.Ps2Package.AddDependency(mod.URI);
        Assert.Same(modShell, ScriptReferences.Lookup(_level, AgentLabReferenceKind.Object, "SHELL", true).Target!.Asset);
    }
}
