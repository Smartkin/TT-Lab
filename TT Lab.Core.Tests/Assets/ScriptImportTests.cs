using System.Text;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Common.Particles;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Tests.Assets;

// Unpacking writes the game's scripts with their references named (Q35): a graph's, a command sequence's and an object's command pack's
// children, objects, collision surfaces and particle systems by what their asset finds them by, a value nothing has as its number (once
// "res://EMPTY"), which creating a project tells, a warning per kind and a Debug line per reference
[Collection(ProjectCollection.Name)]
public sealed class ScriptImportTests : IDisposable
{
    private const string Child = "COM_LEVEL";

    private TestProject _project = new();
    private readonly BehaviourGraph _script;

    public ScriptImportTests()
    {
        _project.Add(new BehaviourGraph(), Child, 0x11, Project.Ps2Package);
        _script = _project.Add(new BehaviourGraph(), "COM_SCRIPT", 0x13, Project.Ps2Package);
        _project.Add(new GameObject(), "CRATE", 0x12, Project.Ps2Package);
        _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: Project.GlobalPackagePS2);
        _project.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_DEFAULT_0", 0, Project.GlobalPackagePS2);
        _project.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_WATER_1", 1, Project.GlobalPackagePS2);
        var particles = _project.Add(new DefaultParticles(), "Default Particles", package: Project.GlobalPackagePS2);
        var data = new DefaultParticleData(particles);
        data.ParticleSystems.AddRange(new[] { "CRATE_BREAK", "SMOKE", "WATER_SPLASH" }.Select(name => new ParticleSystem { Name = name }));
        particles.SetData(data);
    }

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    // Compiled with numbers, the way the game's files have them
    private static ITwinBehaviourGraph CompileGraph(string script)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(0x13);
            writer.Write(Encoding.UTF8.GetBytes(script));
        }

        stream.Position = 0;
        return Compiled<ITwinBehaviourGraph>(new PS2ItemFactory().GenerateBehaviourGraph(stream));
    }

    private static T Compiled<T>(Twinsanity.AgentLab.AgentLabCompiler.CompilerResult result) where T : ITwinAgentLab
    {
        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        return result.Get<T>();
    }

    private static string Graph(string child, string objectId) =>
        "behaviour TEST {\n" +
        $"   state S({child}) {{\n" +
        $"      if FocusActorEquals({objectId}) > 0.5 {{\n" +
        "         SetSurface({surface = 1});\n" +
        "         DoParticle({system = 2}, {}, 0.0, 0.0, 0.0, 0.0);\n" +
        "         execute S;\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    private const string Commands = "SendUserMessage({}, {object = 18}, 0, 0);\nDoParticle({system = 1}, {}, 0.0, 0.0, 0.0, 0.0);\n";

    [Fact]
    public void AGraphsImportNamesItsReferences()
    {
        var data = new BehaviourGraphData(_script, CompileGraph(Graph("17", "18")));
        data.Import(_script.Package, null, null);

        Assert.Contains($"state State_0({Child}) {{", data.Graph);
        Assert.Contains("if FocusActorEquals(CRATE) > 0.5 {", data.Graph);
        Assert.Contains("SetSurface({surface = SURF_WATER_1});", data.Graph);
        Assert.Contains("DoParticle({system = WATER_SPLASH}, {}, 0.0, 0.0, 0.0, 0.0);", data.Graph);
        Assert.DoesNotContain("res://", data.Graph);
    }

    [Fact]
    public void ACommandSequencesAndACommandPacksImportsNameTheirReferences()
    {
        var library = "[InstanceType(Pickup)]\n[GlobalIndex(5)]\nlibrary L {\n   " + Commands.Split('\n')[0] + "\n}\n";
        var sequenceItem = Compiled<ITwinBehaviourCommandsSequence>(new PS2ItemFactory().GenerateBehaviourCommandsSequence(new MemoryStream(Encoding.UTF8.GetBytes(library))));
        var sequence = _project.Add(new BehaviourCommandsSequence(), "Library", 0x20, Project.Ps2Package);
        var sequenceData = new BehaviourCommandsSequenceData(sequence, sequenceItem);
        sequenceData.Import(sequence.Package, null, null);
        Assert.Contains("SendUserMessage({}, {object = CRATE}, 0, 0);", sequenceData.Code);

        var pack = Compiled<ITwinBehaviourCommandPack>(new PS2ItemFactory().GenerateBehaviourCommandPack(new MemoryStream(Encoding.UTF8.GetBytes(Commands))));
        var shell = _project.Add(new GameObject(), "SHELL", 0x40, Project.Ps2Package);
        var objectData = new GameObjectData(shell, new PS2AnyObject { Name = "SHELL", BehaviourPack = pack }, new Dictionary<string, TwinBehaviourStarter>());
        objectData.Import(shell.Package, null, null);
        Assert.Contains("SendUserMessage({}, {object = CRATE}, 0, 0);", objectData.BehaviourPack);
        Assert.Contains("DoParticle({system = SMOKE}, {}, 0.0, 0.0, 0.0, 0.0);", objectData.BehaviourPack);
    }

    // A child or an object nothing has is its number, and creating a project tells: a warning per kind, a Debug line per reference
    [Fact]
    public void WhatNothingHasIsANumberThatCreatingAProjectTells()
    {
        var lines = new List<(string Line, Log.LogType Type)>();
        void Listen(string line, Log.LogType type) => lines.Add((line, type));
        var data = new BehaviourGraphData(_script, CompileGraph(Graph("153", "99")));
        Log.LineWritten += Listen;
        try
        {
            using (ScriptDecompiler.Collect())
            {
                data.Import(_script.Package, null, null);
            }
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        Assert.Contains("state State_0(153) {", data.Graph);
        Assert.Contains("if FocusActorEquals(99) > 0.5 {", data.Graph);
        Assert.DoesNotContain("res://EMPTY", data.Graph);
        Assert.Contains(lines, line => line.Type == Log.LogType.Warning && line.Line.Contains("The game's scripts refer to 1 object nothing has"));
        Assert.Contains(lines, line => line.Type == Log.LogType.Warning && line.Line.Contains("The game's scripts refer to 1 child behaviour nothing has"));
        int LineOf(string text) => data.Graph.ReplaceLineEndings("\n").Split('\n').ToList().FindIndex(line => line.Contains(text)) + 1;
        Assert.Contains(lines, line => line.Type == Log.LogType.Debug && line.Line.Contains($"COM_SCRIPT:{LineOf("FocusActorEquals(99)")}: FocusActorEquals refers to object 99, which nothing has"));
        Assert.Contains(lines, line => line.Type == Log.LogType.Debug && line.Line.Contains($"COM_SCRIPT:{LineOf("(153)")}: State_0 refers to behaviour 153, which nothing has"));

        // Without a report the numbers are written all the same, nothing is told
        lines.Clear();
        Log.LineWritten += Listen;
        try
        {
            data.Import(_script.Package, null, null);
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        Assert.DoesNotContain(lines, line => line.Line.Contains("nothing has"));
    }

    // A system of the name with its vectors made, which reading one makes
    private static TwinParticleSystem MakeSystem(string name)
    {
        var system = new TwinParticleSystem();
        name.CopyTo(0, system.Name, 0, name.Length);
        foreach (var field in typeof(TwinParticleSystem).GetFields().Where(field => field.FieldType != typeof(char[])))
        {
            if (field.GetValue(system) is Array array && field.FieldType.GetElementType() is { IsClass: true } element)
            {
                for (var i = 0; i < array.Length; i++)
                {
                    array.SetValue(array.GetValue(i) ?? Activator.CreateInstance(element), i);
                }
            }
            else if (field.FieldType.IsClass && !field.FieldType.IsArray && field.FieldType != typeof(string) && field.GetValue(system) == null)
            {
                field.SetValue(system, Activator.CreateInstance(field.FieldType));
            }
        }

        return system;
    }

    // Creating a project writes the default chunk's particles first: scripts name their systems by the names in its file
    [Fact]
    public void CreatingAProjectNamesParticleSystemsByTheWrittenDefaultParticles()
    {
        // Only what the game's files have: assets of their items
        _project.Dispose();
        _project = new TestProject();
        var item = new PS2DefaultParticleData();
        foreach (var name in new[] { "RING", "SPARKS", "FLASH" })
        {
            item.ParticleSystems.Add(MakeSystem(name));
        }

        var defaults = new DefaultParticles(Project.GlobalPackagePS2.URI, 0x7E, "Default Particles", "startup/default", item);
        _project.AssetManager.AddAsset(defaults);
        var script = "behaviour B {\n   state S() {\n      else {\n         DoParticle({system = 1}, {}, 0.0, 0.0, 0.0, 0.0);\n      }\n   }\n}\n";
        var graph = new BehaviourGraph(Project.Ps2Package.URI, false, string.Empty, 0x31, "COM_SPARKS", CompileGraph(script));
        _project.AssetManager.AddAsset(graph);
        using var gate = new MemoryGate(1);
        var writer = new CreationWriter(_project.AssetManager, gate);

        writer.ImportAndWrite();

        Assert.True(writer.IsWritten(defaults));
        Assert.Contains("DoParticle({system = SPARKS}", File.ReadAllText(((IAsset)graph).FullDataPath));
    }
}
