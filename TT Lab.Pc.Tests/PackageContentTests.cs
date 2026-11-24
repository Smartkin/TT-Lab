using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Pc.Tests;

// What the package's entries are of each kind of asset: their paths, what they hold and what they link
[Collection(ProjectCollection.Name)]
public sealed class PackageContentTests : IDisposable
{
    private readonly PackagedProject _project = new("beach");

    public void Dispose() => _project.Dispose();

    private LevelChunk Beach => _project.Levels["beach"];

    [Fact]
    public void EveryKindOfAssetHasItsEntry()
    {
        var texture = _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        var material = _project.AddMaterial("CrateFace", 0x4321, texture.URI);
        var ogi = _project.AddOgi("Crate Model", 0x5, material.URI);
        var graph = _project.AddGraph("COM_CRAB", 0x11);
        var sound = _project.AddSound<SoundEffect>("Splash", 0x30);
        var sequence = _project.Test.Add(new BehaviourCommandsSequence(), "Library", 0x20, _project.Ps2);
        sequence.SetData(new BehaviourCommandsSequenceData(sequence));
        var gameObject = _project.AddObject("CRAB", 0x10, crab =>
        {
            crab.BehaviourPack = "ClearTrail();";
            crab.BehaviourSlots.Add(graph.URI);
            crab.SoundSlots.Add(sound.URI);
            crab.ModelSlots.Add(new ModelSlot { Ogi = ogi.URI });
        });
        var text = _project.Test.Add(new TextFile { GlobalPath = "Language/Code" }, "English", 0, _project.Global);
        text.SetData(new TextFileData(text, "Hello~World"));
        var template = _project.Test.Add(new InstanceTemplate { Chunk = "startup/default", LayoutID = 0 }, "Crate_Check", 1, _project.Global);
        template.SetData(new InstanceTemplateData(template) { ObjectId = gameObject.URI });
        _project.Default.ChunkResources.Add(template.URI);

        var package = _project.Saved();
        string[] expected =
        [
            "Texture/Crate.png", "Material/CrateFace.json", "OGI/Crate Model.tlm", "BehaviourGraph/COM_CRAB.bin", "BehaviourGraph/COM_CRAB.starter.bin",
            "SoundEffect/Splash.wav", "BehaviourCommandsSequence/Library.bin", "GameObject/CRAB.json", "Language/Code/English.txt", "InstanceTemplate/Crate_Check.json",
            "CollisionSurface/Floor.json", "Collision/earth/beach.tlm", "Index.json"
        ];
        Assert.Empty(expected.Except(package.Entries.Keys));
        Assert.Single(package.Paths(PcKinds.CommandPack));
        Assert.Equal(["default", "earth/beach"], package.Levels.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(1, package.Counts[PcKinds.GameObject]);
        Assert.Equal(2, package.Counts["Level"]);
    }

    [Fact]
    public void DataFilesAreTheProjectsAsTheyAre()
    {
        var texture = _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        var text = _project.Test.Add(new TextFile { GlobalPath = "Language/Code" }, "English", 0, _project.Global);
        text.SetData(new TextFileData(text, "Hello~World"));

        var package = _project.Saved();
        Assert.Equal(File.ReadAllBytes(texture.FullDataPath), package.Bytes("Texture/Crate.png"));
        Assert.Equal("Hello~World", Encoding.Latin1.GetString(package.Bytes("Language/Code/English.txt")));
    }

    // The root is the data itself, what it links are entries
    [Fact]
    public void AJsonEntryIsItsDataWithItsLinksInPaths()
    {
        var texture = _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        var material = _project.AddMaterial("CrateFace", 0x4321, texture.URI);
        var ogi = _project.AddOgi("Crab Model", 0x5, material.URI);
        var graph = _project.AddGraph("COM_CRAB", 0x11);
        var sound = _project.AddSound<SoundEffect>("Splash", 0x30);
        var wumpa = _project.AddObject("WUMPA", 0x1);
        _project.AddObject("CRAB", 0x10, crab =>
        {
            crab.BehaviourSlots.AddRange([graph.URI, LabURI.Empty]);
            crab.ObjectSlots.Add(wumpa.URI);
            crab.SoundSlots.Add(sound.URI);
            crab.ModelSlots.Add(new ModelSlot { Ogi = ogi.URI, Animation = 7 });
        });

        var package = _project.Saved();
        var json = package.Json("GameObject/CRAB.json");
        Assert.Equal("CRAB", (string?)json["Name"]);
        Assert.Equal(["BehaviourGraph/COM_CRAB.bin", null], json["BehaviourSlots"]!.Texts());
        Assert.Equal(["GameObject/WUMPA.json"], json["ObjectSlots"]!.Texts());
        Assert.Equal(["SoundEffect/Splash.wav"], json["SoundSlots"]!.Texts());
        Assert.Equal("OGI/Crab Model.tlm", (string?)json["ModelSlots"]![0]!["Ogi"]);
        Assert.Equal(7, (int?)json["ModelSlots"]![0]!["Animation"]);
        Assert.Equal("Texture/Crate.png", (string?)package.Json("Material/CrateFace.json")["Shaders"]![0]!["TextureId"]);
        Assert.DoesNotContain("_uri", Encoding.UTF8.GetString(package.Bytes("GameObject/CRAB.json")));
    }

    [Fact]
    public void WhatTheEditorsHaveOfAValueIsLeftOut()
    {
        _project.AddMaterial("CrateFace", 0x4321, _project.AddTexture("Crate", 0x1234, 0xFFFF0000).URI);
        _project.AddInstance<Trigger>(Beach, "Trigger 0", 0, asset => new TriggerData(asset));

        var package = _project.Saved();
        var level = package.Level("earth/beach").ToString();
        Assert.DoesNotContain("DocumentName", level);
        Assert.DoesNotContain("StoresColorWithAlphaBlend", level);
        Assert.DoesNotContain("DocumentName", package.Json("Material/CrateFace.json").ToString());
    }

    [Fact]
    public void AnObjectsCommandsAreAnEntryThatObjectsShareAndNoCommandsAreNone()
    {
        _project.AddObject("CRAB", 0x10, crab => crab.BehaviourPack = "ClearTrail();");
        _project.AddObject("RAT", 0x12, rat => rat.BehaviourPack = "ClearTrail();");
        _project.AddObject("BAT", 0x13, bat => bat.BehaviourPack = "ClearTrail();\nClearTrail();");
        _project.AddObject("WUMPA", 0x14);

        var package = _project.Saved();
        var crab = package.Json("GameObject/CRAB.json");
        var pack = (string)crab["CommandPack"]!;
        Assert.Equal(pack, (string?)package.Json("GameObject/RAT.json")["CommandPack"]);
        Assert.NotEqual(pack, (string?)package.Json("GameObject/BAT.json")["CommandPack"]);
        Assert.Equal(JTokenType.Null, package.Json("GameObject/WUMPA.json")["CommandPack"]!.Type);
        Assert.Equal(2, package.Paths(PcKinds.CommandPack).Count());
        Assert.NotEmpty(package.Bytes(pack));
        // What the PS2's files are packed with isn't the object's
        Assert.Empty(new[] { "BehaviourPack", "ReferencesResources", "GraphsWithoutStarter" }.Where(name => crab[name] != null));
    }

    [Fact]
    public void AGraphsBytecodeIsWhatTheBuildCompiles()
    {
        var graph = _project.AddGraph("COM_CRAB", 0x11);
        var package = _project.Saved();
        Assert.NotEmpty(package.Bytes("BehaviourGraph/COM_CRAB.starter.bin"));

        // Compiled the way a build does it: the same bytes
        using var scope = new AssetDataScope { IsDryRead = true };
        var compiled = ((IAsset)graph).GetData<BehaviourGraphData>().GetCompiledBehaviour(_project.Project.CreateFactory(GamePlatform.PS2)).Get<ITwinBehaviourGraph>();
        compiled.SetID(0x11);
        compiled.Compile();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        compiled.Write(writer);
        writer.Flush();
        Assert.Equal(stream.ToArray(), package.Bytes("BehaviourGraph/COM_CRAB.bin"));
    }

    private static (uint Rate, int LoopStart, int LoopEnd, int Length) WaveOf(byte[] wave)
    {
        using var reader = new BinaryReader(new MemoryStream(wave));
        byte[] pcm = [];
        short channels = 0;
        uint rate = 0;
        Riff.LoadRiff(reader, ref pcm, ref channels, ref rate, out var loopStart, out var loopEnd);
        Assert.Equal((short)1, channels);
        return (rate, loopStart, loopEnd, pcm.Length);
    }

    // The inspector's sample rate is the asset's pitch, which a build plays it at
    // A graph's name can be what another's starter would be called
    [Theory]
    [InlineData("COM_CRAB.starter", "COM_CRAB")]
    [InlineData("COM_CRAB", "COM_CRAB.starter")]
    public void AStartersEntryIsNoGraphs(string first, string second)
    {
        var graphs = new[] { _project.AddGraph(first, 0x11), _project.AddGraph(second, 0x13) };
        foreach (var graph in graphs)
        {
            ((IAsset)graph).GetData<BehaviourGraphData>().Graph = PackagedProject.Script;
        }

        var package = _project.Saved();
        var entries = package.Json(PcFormat.IndexEntry)["Entries"]!;
        Assert.Equal(2, package.Paths(PcKinds.Behaviour).Count(path => (string?)entries[path]!["Kind"] == PcKinds.Behaviour));
        Assert.Equal(2, package.Paths(PcKinds.Behaviour).Count(path => (string?)entries[path]!["Kind"] == PcKinds.Starter));
        Assert.Equal(4, package.Paths(PcKinds.Behaviour).Select(path => path.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public void ASoundIsAtTheRateItsPitchPlaysItAtWithItsLoop()
    {
        _project.AddSound<SoundEffect>("Splash", 0x30);
        var slow = _project.AddSound<SoundEffect>("Slow", 0x31);
        slow.Pitch = ITwinSound.PitchOf(16000);

        var package = _project.Saved();
        Assert.Equal((22050u, 28, 196, 280 * 2), WaveOf(package.Bytes("SoundEffect/Splash.wav")));
        Assert.Equal(15996u, WaveOf(package.Bytes("SoundEffect/Slow.wav")).Rate);
    }

    [Fact]
    public void AModelsMaterialsAreEntriesAndItsMeshesTtLabs()
    {
        var texture = _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        var material = _project.AddMaterial("CrateFace", 0x4321, texture.URI);
        var ogi = _project.AddOgi("Crab Model", 0x5, material.URI);
        var package = _project.Saved();

        var model = package.Model("OGI/Crab Model.tlm");
        Assert.Equal(["Material/CrateFace.json"], model.Materials.Select(entry => entry!["uri"]!.GetValue<string>()));
        Assert.Equal(["CrateFace"], model.Materials.Select(entry => entry!["name"]!.GetValue<string>()));
        Assert.Equal(TT_Lab.AssetData.Graphics.TlModel.TlmFile.Load(ogi.FullDataPath).Root!.ToJsonString(), model.Root!.ToJsonString());
    }

    [Fact]
    public void ACamerasSubtypeIsNamedByItsType()
    {
        _project.AddInstance<Camera>(Beach, "Camera 0", 0, asset => new CameraData(asset) { CameraPositioning = new CameraPoint() });
        var package = _project.Saved();
        var camera = package.Level("earth/beach")["Layouts"]![0]!["Camera"]![0]!["Data"]!;
        Assert.Equal("CameraPoint", (string?)camera["CameraPositioning"]!["Type"]);
        Assert.DoesNotContain("$type", camera.ToString());
    }

    [Fact]
    public void ThePictureOfSeveralAssetsIsOneEntry()
    {
        _project.AddTexture("Sand", 0x1, 0xFFFFFF00);
        _project.AddTexture("Sand", 0x2, 0xFFFFFF00, _project.Ps2, "levels/earth/beach");
        _project.AddTexture("Snow", 0x3, 0xFFFFFFFF, _project.Ps2, "levels/ice/beach");
        Assert.Equal(["Texture/Sand.png", "Texture/Snow.png"], _project.Saved().Paths(PcKinds.Texture));
    }

    [Fact]
    public void OtherVersionsAndDisabledPackagesAreLeftOut()
    {
        _project.Project.GlobalPackageXbox.Enabled = true;
        _project.AddTexture("Xbox picture", 0x1, 0xFFFFFF00, _project.Project.GlobalPackageXbox);
        var off = new Package("Off") { Enabled = false };
        off.RegenerateLinks();
        off.AddDependency(_project.Global.URI);
        _project.Test.AssetManager.AddAsset(off);
        _project.AddTexture("Off picture", 0x2, 0xFF00FFFF, off);
        _project.AddTexture("Picture", 0x3, 0xFF0000FF);
        Assert.Equal(["Texture/Picture.png"], _project.Saved().Paths(PcKinds.Texture));
        Assert.DoesNotContain(_project.Make().Entries.Keys, path => path.StartsWith("Off/", StringComparison.Ordinal));
    }

    [Fact]
    public void ABrokenAssetIsAProblemAndTheOthersAreMade()
    {
        var graph = _project.AddGraph("COM_CRAB", 0x11);
        _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        _project.Save();
        using (RetailWrites.AllowAll())
        {
            File.WriteAllText(graph.FullDataPath, "this is no script");
        }

        var package = _project.Make();
        Assert.Contains(package.Problems, problem => problem.Contains(graph.URI));
        Assert.Contains("Texture/Crate.png", package.Entries.Keys);
        Assert.DoesNotContain("BehaviourGraph/COM_CRAB.bin", package.Entries.Keys);
        Assert.Contains("earth/beach", package.Levels.Keys);
    }

    [Fact]
    public void NothingOfTheProjectIsWritten()
    {
        _project.AddObject("CRAB", 0x10, crab => crab.ModelSlots.Add(new ModelSlot { Ogi = _project.AddOgi("Crab", 5, _project.AddMaterial("M", 1, _project.AddTexture("T", 2, 0xFF00FF00).URI).URI).URI }));
        _project.Save();
        var before = TestFolders.Files(_project.Project.ProjectPath);
        _project.Make();
        Assert.Equal(before, TestFolders.Files(_project.Project.ProjectPath));
    }

    [Fact]
    public void AModelTheAddOnWroteThatTtLabHasntReadIsToldAbout()
    {
        var ogi = _project.AddOgi("Crab", 5, _project.AddMaterial("M", 1, _project.AddTexture("T", 2, 0xFF00FF00).URI).URI);
        _project.Save();
        var file = TT_Lab.AssetData.Graphics.TlModel.TlmFile.Load(ogi.FullDataPath);
        file.Json["exported_by"] = "twin_tech_tools 2.0.0";
        using (RetailWrites.AllowAll())
        {
            file.Save(ogi.FullDataPath);
        }

        var package = _project.Make();
        Assert.Contains(package.Warnings, warning => warning.Contains(ogi.URI));
        Assert.Equal(ogi, Assert.Single(package.Untaken));
        // What's Blender's isn't the port's
        Assert.False(package.Model("OGI/Crab.tlm").Json.ContainsKey("exported_by"));
    }

    [Fact]
    public void ALinkToWhatIsntThereIsNullAndToldAbout()
    {
        var material = _project.AddMaterial("CrateFace", 0x4321, new LabURI("res://Global PS2/Texture/Gone"));
        var package = _project.Saved();
        Assert.Equal(JTokenType.Null, package.Json("Material/CrateFace.json")["Shaders"]![0]!["TextureId"]!.Type);
        Assert.Contains(package.Warnings, warning => warning.Contains("res://Global PS2/Texture/Gone") && warning.Contains(material.URI));
    }
}
