using GlmSharp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Extensions;

namespace TT_Lab.Tests.Assets;

// The package overrides' engine: what a layer changes in an asset's document, putting layers together, what a layer has of its own and
// the override file. All of it JSON, no project
public sealed class OverrideEngineTests
{
    private const string Beach = "res://PS2/levels/earth/hub/beach";

    private static readonly ListRules ChunkRules = ListRules.For(typeof(LevelChunk));
    private static readonly ListRules LinkRules = ListRules.For(typeof(ChunkLinks), typeof(ChunkLinksData));

    private static string Resource(string name) => $"{Beach}/ObjectInstance/Layout_0/{name}";

    private static LevelChunk Chunk(params string[] resources)
    {
        var chunk = new LevelChunk(new LabURI("res://PS2"), "beach") { AdditionalPath = "levels/earth/hub/beach" };
        chunk.RegenerateUri();
        chunk.ChunkResources = resources.Select(name => new LabURI(Resource(name))).ToList();
        return chunk;
    }

    private static JObject ChunkDocument(params string[] resources) => OverrideDocuments.Package(Chunk(resources), null);

    private static List<string> ResourcesOf(JObject document) => document["ChunkResources"]!.Select(link => ((string)link["_uri"]!).Split('/')[^1]).ToList();

    private static ChunkLink Link(string chunk, Byte keep = 2, bool wall = true)
    {
        return new ChunkLink { Path = new LabURI($"res://PS2/levels/earth/hub/{chunk}"), Keep = keep, LoadingWall = wall ? ChunkLink.WallAt(vec3.Zero) : mat4.Zero.ToTwin() };
    }

    private static JObject LinksDocument(params ChunkLink[] links)
    {
        return new JObject { [AssetOverrides.DataProperty] = JObject.FromObject(new ChunkLinksData(new ChunkLinks()) { Links = links.ToList() }) };
    }

    private static void AssertSame(JToken expected, JToken actual)
    {
        Assert.True(JsonValues.Same(expected, actual), $"Expected\n{expected}\nbut got\n{actual}");
    }

    // The delta puts the layer below's document back to the current one, and so does the delta read back from its override file
    private static OverrideDelta RoundTrip(JObject below, JObject current, ListRules rules)
    {
        var delta = LayerDiff.Of(below, current, rules);
        var applied = (JObject)below.DeepClone();
        LayerApply.Apply(applied, delta, rules);
        AssertSame(current, applied);

        var file = new OverrideFile { Asset = new LabURI($"{Beach}/beach"), Type = TypeKeys.KeyOf(typeof(LevelChunk)), Delta = delta };
        var reread = OverrideFile.Parse(file.ToText()).Delta;
        Assert.True(delta.IsSameAs(reread));
        var appliedAgain = (JObject)below.DeepClone();
        LayerApply.Apply(appliedAgain, reread, rules);
        AssertSame(current, appliedAgain);
        return delta;
    }

    [Fact]
    public void ValuesAreFoundByTheirPathsAndPutBack()
    {
        var below = JObject.Parse("""{ "Name": "Bird", "Pos": { "X": 1, "Y": 2 }, "Slot": { "_uri": "res://a" }, "Flags": [1, 2, 3], "Keys": [1, 2], "Kept": true }""");
        var current = JObject.Parse("""{ "Name": "Crow", "Pos": { "X": 1, "Y": 7 }, "Slot": { "_uri": "res://b" }, "Flags": [1, 5, 3], "Keys": [1, 2, 3], "Kept": true }""");

        var delta = RoundTrip(below, current, ListRules.None);

        // A link is one value, a list of another length too
        Assert.Equal(["Flags[1]", "Keys", "Name", "Pos.Y", "Slot"], delta.Set.Keys);
        Assert.Empty(delta.Unset);
        Assert.Empty(delta.Lists);
        Assert.True(LayerDiff.Of(below, (JObject)below.DeepClone(), ListRules.None).IsEmpty);
    }

    [Fact]
    public void WhatOnlyTheLayerBelowHasIsUnset()
    {
        var withWall = LinksDocument(Link("hub"));
        var withoutWall = LinksDocument(Link("hub", wall: false));

        // A link without a wall is written without one
        Assert.Null(withoutWall[AssetOverrides.DataProperty]!["Links"]![0]!["LoadingWall"]);
        var dropped = RoundTrip(withWall, withoutWall, LinkRules);
        var (key, change) = Assert.Single(Assert.Single(dropped.Lists).Value.Change);
        Assert.Equal("res://PS2/levels/earth/hub/hub", key);
        Assert.Equal(["LoadingWall"], change.Unset);
        Assert.Empty(change.Set);

        var added = RoundTrip(withoutWall, withWall, LinkRules);
        Assert.Equal(["LoadingWall"], Assert.Single(Assert.Single(added.Lists).Value.Change).Value.Set.Keys);
    }

    [Fact]
    public void DictionariesLoseAndGainKeys()
    {
        var below = JObject.Parse("""{ "Parameters": { "Kept": 1, "Gone": 2, "a.b": 3 } }""");
        var current = JObject.Parse("""{ "Parameters": { "Kept": 1, "a.b": 4, "New key": "x" } }""");

        var delta = RoundTrip(below, current, ListRules.None);

        Assert.Equal(["Parameters.Gone"], delta.Unset);
        Assert.Equal(["Parameters['New key']", "Parameters['a.b']"], delta.Set.Keys);
    }

    [Fact]
    public void AnObjectOfAnotherTypeIsOneValue()
    {
        var below = JObject.Parse("""{ "Camera": { "$type": "Point, TwinTech", "Distance": 1, "Mode": 0 } }""");
        var otherType = JObject.Parse("""{ "Camera": { "$type": "Line, TwinTech", "Distance": 1, "Mode": 0 } }""");
        var sameType = JObject.Parse("""{ "Camera": { "$type": "Point, TwinTech", "Distance": 2, "Mode": 0 } }""");

        Assert.Equal("Camera", Assert.Single(RoundTrip(below, otherType, ListRules.None).Set).Key);
        Assert.Equal(["Camera.Distance"], RoundTrip(below, sameType, ListRules.None).Set.Keys);
    }

    [Fact]
    public void ListsOfLinksKeepWhatWasTakenOutAndAppended()
    {
        var delta = RoundTrip(ChunkDocument("A", "B", "C"), ChunkDocument("A", "C", "D", "E"), ChunkRules);

        Assert.Empty(delta.Set);
        var list = delta.Lists["ChunkResources"];
        Assert.Equal([Resource("B")], list.Remove);
        Assert.Equal([Resource("D"), Resource("E")], list.Add.Select(link => (string)link["_uri"]!));
        Assert.Empty(list.Change);
    }

    [Fact]
    public void ListsOfLinksInAnotherOrderAreTheLayers()
    {
        // Kept in another order, or put in before what's kept: the list as a whole, element by element while it's as long
        var reordered = RoundTrip(ChunkDocument("A", "B", "C"), ChunkDocument("C", "A"), ChunkRules);
        Assert.Equal(["ChunkResources"], reordered.Set.Keys);
        Assert.Empty(reordered.Lists);
        var putBefore = RoundTrip(ChunkDocument("A", "B"), ChunkDocument("A", "D", "B"), ChunkRules);
        Assert.Equal(["ChunkResources"], putBefore.Set.Keys);
        var swapped = RoundTrip(ChunkDocument("A", "B"), ChunkDocument("B", "A"), ChunkRules);
        Assert.Equal(["ChunkResources[0]", "ChunkResources[1]"], swapped.Set.Keys);

        // An element twice has no key of its own
        var twice = RoundTrip(ChunkDocument("A", "B"), ChunkDocument("A", "B", "B"), ChunkRules);
        Assert.Equal(["ChunkResources"], twice.Set.Keys);
        Assert.Empty(twice.Lists);
    }

    [Fact]
    public void KeyedListsChangeTheirElementsByKey()
    {
        var below = LinksDocument(Link("hub", 1), Link("beach", 2));
        var current = LinksDocument(Link("hub", 1), Link("beach", 3), Link("cave", 1));

        var delta = RoundTrip(below, current, LinkRules);

        var list = Assert.Single(delta.Lists);
        Assert.Equal("AssetData.Links", list.Key);
        Assert.Empty(list.Value.Remove);
        Assert.Equal("res://PS2/levels/earth/hub/cave", (string)Assert.Single(list.Value.Add)["Path"]!["_uri"]!);
        var (key, change) = Assert.Single(list.Value.Change);
        Assert.Equal("res://PS2/levels/earth/hub/beach", key);
        Assert.Equal("Keep", Assert.Single(change.Set).Key);
        Assert.Equal(3, (int)change.Set["Keep"]);
    }

    private static AssetOverride Entry(string asset, params (string Path, JToken Value)[] values)
    {
        var entry = new AssetOverride { Asset = new LabURI($"res://Global PS2/startup/GameObject/{asset}") };
        foreach (var (path, value) in values)
        {
            entry.Values[path] = value;
        }

        return entry;
    }

    private static JObject OverridesDocument(params AssetOverride[] entries)
    {
        var chunk = Chunk();
        chunk.Overrides = entries.ToList();
        return OverrideDocuments.Package(chunk, null);
    }

    [Fact]
    public void ListsWhoseOrderDoesntMatterTakeElementsPutInAnywhere()
    {
        var below = OverridesDocument(Entry("Bird", ("AssetData.TaggedProperties[1]", 2), ("TextureFunction", 1)), Entry("Crate", ("Alias", "Box")));
        var current = OverridesDocument(Entry("Bird", ("AssetData.TaggedProperties[1]", 9)), Entry("Butterfly", ("Alias", "Fly")), Entry("Crate", ("Alias", "Box")));

        var delta = RoundTrip(below, current, ChunkRules);

        var list = delta.Lists["Overrides"];
        Assert.Equal("res://Global PS2/startup/GameObject/Butterfly", (string)Assert.Single(list.Add)["Asset"]!["_uri"]!);
        var (key, change) = Assert.Single(list.Change);
        Assert.Equal("res://Global PS2/startup/GameObject/Bird", key);
        Assert.Equal(["Values['AssetData.TaggedProperties[1]']"], change.Set.Keys);
        Assert.Equal(["Values.TextureFunction"], change.Unset);

        // Applied to a list in another order, it's in the order of its keys
        var shuffled = OverridesDocument(Entry("Crate", ("Alias", "Box")), Entry("Bird", ("AssetData.TaggedProperties[1]", 2), ("TextureFunction", 1)));
        LayerApply.Apply(shuffled, delta, ChunkRules);
        AssertSame(current, shuffled);
    }

    [Fact]
    public void LayersPutTogetherWhatTheyAdd()
    {
        var retail = ChunkDocument("A", "B");
        var mod = LayerDiff.Of(retail, ChunkDocument("A", "B", "M"), ChunkRules);
        // The project's changes, made against the retail chunk alone
        var project = LayerDiff.Of(retail, ChunkDocument("B", "P"), ChunkRules);

        var document = (JObject)retail.DeepClone();
        var conflicts = new OverrideConflicts();
        LayerApply.Apply(document, mod, ChunkRules, conflicts, "Mod");
        LayerApply.Apply(document, project, ChunkRules, conflicts, "Project");

        Assert.Equal(["B", "M", "P"], ResourcesOf(document));
        Assert.Empty(conflicts.Found);

        // Both adding the same element is no conflict, the list has it once
        LayerApply.Apply(document, mod, ChunkRules, conflicts, "Another mod");
        Assert.Equal(["B", "M", "P"], ResourcesOf(document));
        Assert.Empty(conflicts.Found);
    }

    [Fact]
    public void ConflictsNameTheLayersAndWhatTheyCouldntDo()
    {
        var document = JObject.Parse("""{ "Name": "Bird", "Pos": { "X": 1, "Y": 2 }, "Count": 1 }""");
        var mod = new OverrideDelta();
        mod.Set["Name"] = "Crow";
        mod.Set["Pos"] = JObject.Parse("""{ "X": 1, "Y": 5 }""");
        mod.Set["Count"] = 2;
        var project = new OverrideDelta();
        project.Set["Name"] = "Raven";
        // What the mod set already, as part of a value or as a whole
        project.Set["Pos.Y"] = 5;
        project.Set["Count"] = 2;
        project.Set["Missing.Value"] = 1;
        project.Unset.Add("Gone");

        var conflicts = new OverrideConflicts();
        LayerApply.Apply(document, mod, ListRules.None, conflicts, "Mod");
        LayerApply.Apply(document, project, ListRules.None, conflicts, "Project");

        Assert.Equal("Raven", (string)document["Name"]!);
        Assert.Null(document["Missing"]);
        Assert.Equal(
        [
            new OverrideConflict(OverrideConflictKind.MissingPath, "Project", "Gone"),
            new OverrideConflict(OverrideConflictKind.MissingPath, "Project", "Missing.Value"),
            new OverrideConflict(OverrideConflictKind.Overwritten, "Project", "Name", "Mod")
        ], conflicts.Found);
        Assert.Equal("Project sets Name, which Mod set to another value", conflicts.Found[2].ToString());

        // An element the layer takes out or changes that isn't there any more
        var takenOut = LayerDiff.Of(ChunkDocument("A", "B"), ChunkDocument("A"), ChunkRules);
        var withoutB = ChunkDocument("A");
        var listConflicts = new OverrideConflicts();
        LayerApply.Apply(withoutB, takenOut, ChunkRules, listConflicts, "Project");
        var missing = Assert.Single(listConflicts.Found);
        Assert.Equal(OverrideConflictKind.MissingKey, missing.Kind);
        Assert.Equal($"ChunkResources[_uri='{Resource("B")}']", missing.Path);

        var changed = LayerDiff.Of(LinksDocument(Link("hub", 1)), LinksDocument(Link("hub", 2)), LinkRules);
        var linkConflicts = new OverrideConflicts();
        var noLinks = LinksDocument();
        LayerApply.Apply(noLinks, changed, LinkRules, linkConflicts, "Project");
        Assert.Equal("AssetData.Links[Path='res://PS2/levels/earth/hub/hub']", Assert.Single(linkConflicts.Found).Path);

        // Changes of the same element by key, from two layers
        var first = LayerDiff.Of(LinksDocument(Link("hub", 1)), LinksDocument(Link("hub", 2)), LinkRules);
        var second = LayerDiff.Of(LinksDocument(Link("hub", 1)), LinksDocument(Link("hub", 3)), LinkRules);
        var links = LinksDocument(Link("hub", 1));
        var keyConflicts = new OverrideConflicts();
        LayerApply.Apply(links, first, LinkRules, keyConflicts, "Mod");
        LayerApply.Apply(links, second, LinkRules, keyConflicts, "Project");
        Assert.Equal(3, (int)links[AssetOverrides.DataProperty]!["Links"]![0]!["Keep"]!);
        var overwritten = Assert.Single(keyConflicts.Found);
        Assert.Equal(OverrideConflictKind.Overwritten, overwritten.Kind);
        Assert.Equal("AssetData.Links[Path='res://PS2/levels/earth/hub/hub'].Keep", overwritten.Path);
    }

    [Fact]
    public void OwnValuesLineKeyedListsUpByKey()
    {
        var own = OwnValues.Of(ChunkDocument("A", "B", "C"), ChunkDocument("A", "C", "D"), ChunkRules);

        // What was appended at its place, the list for what was taken out
        Assert.Equal(["ChunkResources[2]"], own.Values);
        Assert.Equal(["ChunkResources"], own.Exact);
        Assert.True(own.Marks("ChunkResources"));
        Assert.True(own.Marks("ChunkResources[2]"));
        Assert.False(own.Marks("ChunkResources[0]"));
        Assert.False(own.Marks("ChunkResources[1]"));
        Assert.False(own.Marks("Skydome"));

        // An element of a key changed, at its place in the current list
        var links = OwnValues.Of(LinksDocument(Link("hub", 1), Link("beach", 2)), LinksDocument(Link("beach", 5)), LinkRules);
        Assert.Equal(["AssetData.Links[0].Keep"], links.Values);
        Assert.Equal(["AssetData.Links"], links.Exact);
        Assert.False(links.Marks("AssetData.Links[0].Visibility"));

        // A value only the layer below has, as the property that shows it
        Assert.Equal(["AssetData.Links[0].LoadingWall"], OwnValues.Of(LinksDocument(Link("hub")), LinksDocument(Link("hub", wall: false)), LinkRules).Values);

        // A list of another length is the layer's as a whole
        var positional = OwnValues.Of(JObject.Parse("""{ "Flags": [1, 2] }"""), JObject.Parse("""{ "Flags": [1, 2, 3] }"""), ListRules.None);
        Assert.Equal(["Flags"], positional.Values);
        Assert.True(positional.Marks("Flags[0]"));

        var document = ChunkDocument("A");
        Assert.True(OwnValues.Of(document, (JObject)document.DeepClone(), ChunkRules).IsEmpty);
        Assert.Equal([AssetOverrides.DataProperty], OwnValues.Of(document, document, ChunkRules, dataReplaced: true).Exact);
    }

    [Fact]
    public void BaselineValuesFollowKeyedListsByKey()
    {
        var below = LinksDocument(Link("hub", 1), Link("beach", 2));
        var current = LinksDocument(Link("beach", 5), Link("cave", 7));

        Assert.Equal(2, (int)OwnValues.BaselineValueAt(below, current, "AssetData.Links[0].Keep", LinkRules)!);
        Assert.Null(OwnValues.BaselineValueAt(below, current, "AssetData.Links[1].Keep", LinkRules));
        AssertSame(below[AssetOverrides.DataProperty]!["Links"]![1]!, OwnValues.BaselineValueAt(below, current, "AssetData.Links[0]", LinkRules)!);

        Assert.Equal(Resource("C"), (string)OwnValues.BaselineValueAt(ChunkDocument("A", "B", "C"), ChunkDocument("A", "C", "D"), "ChunkResources[1]", ChunkRules)!["_uri"]!);

        // Lists kept by position by their index, values only the layer below has are found too
        Assert.Equal(2, (int)OwnValues.BaselineValueAt(JObject.Parse("""{ "Flags": [1, 2, 3] }"""), JObject.Parse("""{ "Flags": [4, 5] }"""), "Flags[1]", ListRules.None)!);
        Assert.NotNull(OwnValues.BaselineValueAt(LinksDocument(Link("hub")), LinksDocument(Link("hub", wall: false)), "AssetData.Links[0].LoadingWall", LinkRules));
        Assert.Equal(JTokenType.Null, OwnValues.BaselineValueAt(JObject.Parse("""{ "Note": null }"""), JObject.Parse("""{ "Note": "x" }"""), "Note", ListRules.None)!.Type);
    }

    [Fact]
    public void PathsReadNewtonsoftsEscapes()
    {
        string[] names = ["it's", @"back\slash", "a]b", "a.b", "tab\there", "unit" + (char)0x1F + "separator", "next" + (char)0x85 + "line", "quote\"d", "", "plain"];
        var values = new JObject(names.Select(name => new JProperty(name, 1)));
        var document = new JObject { ["Values"] = values };

        foreach (var property in values.Properties())
        {
            var path = property.Value.Path;
            if (property.Name.Length > 0)
            {
                // The engine writes paths the way Newtonsoft does
                Assert.Equal(path, JsonPaths.Property("Values", property.Name));
                Assert.Equal([".Values", $".{property.Name}"], AssetOverrides.Segments(path));
            }

            Assert.Equal([".Values", $".{property.Name}"], AssetOverrides.Segments(JsonPaths.Property("Values", property.Name)));
            Assert.Same(property.Value, JsonPaths.Find(document, JsonPaths.Property("Values", property.Name)));
        }

        // A chunk's own value of a path, nested in a path
        var nested = JsonPaths.Property("Values", "Parameters['Blender Owner']");
        Assert.Equal(@"Values['Parameters[\'Blender Owner\']']", nested);
        Assert.Equal([".Values", ".Parameters['Blender Owner']"], AssetOverrides.Segments(nested));
        var entry = new JObject { ["Values"] = new JObject() };
        AssetOverrides.Put(entry, [new KeyValuePair<string, JToken>(nested, 3)]);
        Assert.Equal(3, (int)entry["Values"]!["Parameters['Blender Owner']"]!);

        // Names in double quotes, and escapes of characters by their code
        Assert.Equal([".Values", ".A b", "[2]", ".Keep"], AssetOverrides.Segments("Values[\"A b\"][2].Keep"));
        Assert.Equal([".Values", ".A"], AssetOverrides.Segments("Values['" + @"\" + "u0041']"));
        Assert.Throws<FormatException>(() => AssetOverrides.Segments("Values['open"));
        Assert.Throws<FormatException>(() => AssetOverrides.Segments(@"Values['bad\q']"));
    }

    [Fact]
    public void OverrideFilesComeBackByteForByte()
    {
        var below = OverridesDocument(Entry("Bird", ("AssetData.TaggedProperties[1]", 2)));
        var current = OverridesDocument(Entry("Bird", ("AssetData.TaggedProperties[1]", 9)), Entry("Crate", ("Alias", "Box")));
        current["Alias"] = "It's \"the\" \\ beach, 2026-10-19T00:00:00";
        current["Skydome"] = JObject.FromObject(new LabURI($"{Beach}/Skydome/Sky_2"));
        current["Parameters"] = JObject.FromObject(new Dictionary<string, object> { ["Scale"] = 0.1f, ["Tiny"] = 1e-7f, ["Whole"] = 2.0f });
        current["ChunkResources"] = JArray.FromObject(new[] { new LabURI(Resource("New")) });
        below["Variation2"] = 1;
        var delta = LayerDiff.Of(below, current, ChunkRules);
        Assert.NotEmpty(delta.Set);
        Assert.NotEmpty(delta.Unset);
        Assert.NotEmpty(delta.Lists);
        var file = new OverrideFile
        {
            Asset = new LabURI($"{Beach}/beach"),
            Type = TypeKeys.KeyOf(typeof(LevelChunk)),
            Delta = delta,
            Data = new OverrideReplacement("beach.tlm", new string('a', 64))
        };

        var text = file.ToText();

        Assert.DoesNotContain("\r", text);
        Assert.EndsWith("}\n", text);
        var reread = OverrideFile.Parse(text);
        Assert.Equal(text, reread.ToText());
        Assert.Equal(file.Asset, reread.Asset);
        Assert.Equal(file.Type, reread.Type);
        Assert.Equal(file.Data, reread.Data);
        Assert.Equal("It's \"the\" \\ beach, 2026-10-19T00:00:00", (string?)reread.Delta.Set["Alias"]);
        var json = JObject.Parse(text);
        Assert.Equal(["Format", "Asset", "Type", "Set", "Unset", "Lists", "Data"], json.Properties().Select(property => property.Name));
        var paths = ((JObject)json["Set"]!).Properties().Select(property => property.Name).ToList();
        Assert.Equal(paths.Order(StringComparer.Ordinal), paths);

        var folder = Directory.CreateTempSubdirectory("ttl-overrides");
        try
        {
            var path = System.IO.Path.Combine(folder.FullName, $"beach{OverrideFile.Extension}");
            file.Write(path);
            var bytes = File.ReadAllBytes(path);
            Assert.NotEqual(0xEF, bytes[0]);
            OverrideFile.Read(path).Write(path);
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal([path], Directory.GetFiles(folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }

        Assert.Throws<InvalidDataException>(() => OverrideFile.Parse(text.Replace("\"Format\": 2", "\"Format\": 3")));
        // What an earlier build wrote, a chunk's assets' overrides in files of their own
        Assert.Contains("Create the project again", Assert.Throws<InvalidDataException>(() => OverrideFile.Parse(text.Replace("\"Format\": 2", "\"Format\": 1"))).Message);
        Assert.Throws<InvalidDataException>(() => OverrideFile.Parse("""{ "Format": 2, "Type": "TT_Lab.Assets.LevelChunk" }"""));
        Assert.ThrowsAny<JsonException>(() => OverrideFile.Parse("""{ "Format": 2, "Format": 2 }"""));
    }

    private static JObject EmptyOverrideFile() => new OverrideFile { Asset = new LabURI($"{Beach}/beach"), Type = TypeKeys.KeyOf(typeof(LevelChunk)) }.ToJson();

    // An override file is anyone's text: what applying it couldn't take is refused as it's read, saying where it is. Paths and keys that
    // aren't text threw when they were applied (null), as they were read (a link) or were taken for a path (a number), sections of another
    // kind were passed over, a format past a long threw an OverflowException and an asset that isn't a link failed LabURI's assertion
    [Theory]
    [InlineData("Unset", "[null]")]
    [InlineData("Unset", """[{ "_uri": "res://PS2/x" }]""")]
    [InlineData("Unset", "[5]")]
    [InlineData("Lists", """{ "ChunkResources": { "Remove": [null] } }""")]
    [InlineData("Lists", """{ "ChunkResources": { "Remove": [{ "_uri": "res://PS2/x" }] } }""")]
    [InlineData("Lists", """{ "AssetData.Links": { "Change": { "res://PS2/x": { "Unset": [null] } } } }""")]
    [InlineData("Set", "[]")]
    [InlineData("Unset", "\"Name\"")]
    [InlineData("Lists", """{ "ChunkResources": [] }""")]
    [InlineData("Lists", """{ "ChunkResources": { "Add": {} } }""")]
    [InlineData("Lists", """{ "AssetData.Links": { "Change": { "res://PS2/x": 1 } } }""")]
    [InlineData("Data", "\"beach.tlm\"")]
    [InlineData("Format", "99999999999999999999")]
    [InlineData("Asset", "\"beach\"")]
    public void WhatAnOverrideFileCantHaveIsRefusedAsItsRead(string section, string value)
    {
        var json = EmptyOverrideFile();
        json[section] = JToken.Parse(value);

        var exception = Assert.Throws<InvalidDataException>(() => OverrideFile.Parse(json.ToString()));
        Assert.Contains(section, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WhatAnOverrideReadCantDoIsToldAsConflicts()
    {
        var json = EmptyOverrideFile();
        json["Set"] = JObject.Parse("""{ "['open": 1 }""");
        json["Unset"] = JArray.Parse("""["['open"]""");
        json["Lists"] = JObject.Parse("""{ "['open": { "Remove": ["x"] }, "ChunkResources": { "Remove": ["res://PS2/nothing"] } }""");
        var file = OverrideFile.Parse(json.ToString());
        var document = ChunkDocument("A");
        var before = document.DeepClone();

        var conflicts = new OverrideConflicts();
        LayerApply.Apply(document, file.Delta, ChunkRules, conflicts, "Mod");

        AssertSame(before, document);
        Assert.Equal(
            [OverrideConflictKind.BadPath, OverrideConflictKind.MissingKey, OverrideConflictKind.BadPath, OverrideConflictKind.BadPath],
            conflicts.Found.Select(conflict => conflict.Kind));
    }

    [Fact]
    public void PackageDocumentsLeaveOutWhatMakesTheAssetOne()
    {
        var chunk = Chunk("A");
        chunk.FolderInPackage = "Somewhere";
        chunk.Chunk = "levels/earth/hub/beach";
        chunk.LayoutID = 3;
        chunk.Parameters["BlenderOwner"] = $"{Beach}/beach";
        chunk.RetailFingerprints = [1];
        chunk.RetailPartIds = new Dictionary<string, List<UInt32>> { ["Mesh:1"] = [2] };

        var document = OverrideDocuments.Package(chunk, null);

        string[] identity = ["Type", "InvariantName", "Raw", "AdditionalPath", "FolderInPackage", "ID", "Chunk", "SkipExport", "URI", "Package", "References", "Variation", "RetailFingerprints", "RetailPartIds"];
        Assert.All(identity, property => Assert.Null(document[property]));
        Assert.Equal("beach", (string)document["Alias"]!);
        Assert.Equal(3, (int)document["LayoutID"]!);
        Assert.Equal($"{Beach}/beach", (string)document["Parameters"]!["BlenderOwner"]!);
        Assert.NotNull(document["ChunkResources"]);
        Assert.NotNull(document["Skydome"]);
        Assert.Null(document[AssetOverrides.DataProperty]);

        var package = new Package("Mine") { Enabled = false };
        package.RegenerateUri();
        Assert.Equal(["Enabled"], OverrideDocuments.Package(package, null).Properties().Select(property => property.Name));

        // Data kept as JSON goes under AssetData, with what chunks can't have values of their own of
        var bird = new GameObject { URI = new LabURI("res://PS2/GameObject/Bird"), Package = new LabURI("res://PS2"), InvariantName = "Bird" };
        var birdDocument = OverrideDocuments.Package(bird, new GameObjectData(bird) { Name = "|Hub|act_BIRD" });
        Assert.Equal("|Hub|act_BIRD", (string)birdDocument[AssetOverrides.DataProperty]!["Name"]!);
        Assert.Null(AssetOverrides.GetDocument(bird, new GameObjectData(bird))[AssetOverrides.DataProperty]!["Name"]);
    }

    [Fact]
    public void DeltasSplitIntoTheMetadataAndTheData()
    {
        var delta = new OverrideDelta();
        delta.Set["Alias"] = "Beach";
        delta.Set["AssetData.Name"] = "x";
        delta.Unset.Add("AssetData.Note");
        delta.Unset.Add("Parameters.BlenderOwner");
        delta.Lists["ChunkResources"] = new ListDelta { Remove = { Resource("A") } };
        delta.Lists["AssetData.Links"] = new ListDelta { Remove = { "res://PS2/levels/earth/hub/hub" } };

        var (metadata, data) = delta.SplitData();

        Assert.Equal(["Alias"], metadata.Set.Keys);
        Assert.Equal(["Parameters.BlenderOwner"], metadata.Unset);
        Assert.Equal(["ChunkResources"], metadata.Lists.Keys);
        Assert.Equal(["AssetData.Name"], data.Set.Keys);
        Assert.Equal(["AssetData.Note"], data.Unset);
        Assert.Equal(["AssetData.Links"], data.Lists.Keys);
    }

    [Fact]
    public void TheKeyedListsHaveTheirRules()
    {
        var empty = new JObject();
        Assert.Equal(ListOverride.ByUri, ChunkRules.RuleOf(empty, "ChunkResources")!.Kind);
        Assert.Equal(ListOverride.ByUri, ChunkRules.RuleOf(empty, "ItemVersions")!.Kind);
        var overrides = ChunkRules.RuleOf(empty, "Overrides")!;
        Assert.Equal((ListOverride.ByKey, "Asset", false), (overrides.Kind, overrides.KeyProperty, overrides.Ordered));
        var links = LinkRules.RuleOf(empty, "AssetData.Links")!;
        Assert.Equal((ListOverride.ByKey, "Path", true), (links.Kind, links.KeyProperty, links.Ordered));
        Assert.Equal(ListOverride.ByUri, ListRules.For(typeof(Trigger), typeof(TriggerData)).RuleOf(empty, "AssetData.Instances")!.Kind);
        Assert.Equal(ListOverride.ByUri, ListRules.For(typeof(Camera), typeof(CameraData)).RuleOf(empty, "AssetData.Trigger.Instances")!.Kind);
        var instanceRules = ListRules.For(typeof(ObjectInstance), typeof(ObjectInstanceData));
        Assert.Equal(ListOverride.ByUri, instanceRules.RuleOf(empty, "AssetData.Instances")!.Kind);
        Assert.Equal(ListOverride.ByUri, ListRules.For(typeof(GameObject), typeof(GameObjectData)).RuleOf(empty, "AssetData.GraphsWithoutStarter")!.Kind);

        // Waypoints and slots are kept by position, and nothing is known of data of a type the rules weren't given
        Assert.Null(instanceRules.RuleOf(empty, "AssetData.Positions"));
        Assert.Null(ListRules.For(typeof(GameObject), typeof(GameObjectData)).RuleOf(empty, "AssetData.BehaviourSlots"));
        Assert.Null(ListRules.For(typeof(Trigger)).RuleOf(empty, "AssetData.Instances"));
        Assert.Null(ListRules.None.RuleOf(empty, "ChunkResources"));

        // The key by its name in the JSON, and a "$type" picks the type of what it's in
        Assert.Equal("id", ListRules.For(typeof(Shelf)).RuleOf(empty, "Books")!.KeyProperty);
        var holder = JObject.FromObject(new Holder { Value = new ChunkLinksData(new ChunkLinks()) });
        Assert.Equal("Path", ListRules.For(typeof(Holder)).RuleOf(holder, "Value.Links")!.KeyProperty);
        Assert.Null(ListRules.For(typeof(Holder)).RuleOf(empty, "Value.Links"));
    }

    private sealed class Holder
    {
        [JsonProperty(TypeNameHandling = TypeNameHandling.Auto)]
        public object? Value { get; set; }
    }

    private sealed class Shelf
    {
        [JsonProperty]
        [OverrideList(ListOverride.ByUri)]
        public List<LabURI> Links { get; set; } = [];

        [JsonProperty("books")]
        [OverrideList(ListOverride.ByKey, Key = nameof(Book.Id))]
        public List<Book> Books { get; set; } = [];

        [JsonProperty]
        [OverrideList(ListOverride.ByKey, Key = nameof(Book.Id), Ordered = false)]
        public List<Book> Loose { get; set; } = [];

        [JsonProperty]
        public List<int> Numbers { get; set; } = [];

        [JsonProperty]
        public Dictionary<string, int> Tags { get; set; } = [];

        [JsonProperty]
        public string Name { get; set; } = "";
    }

    private sealed class Book
    {
        [JsonProperty("id")]
        public string Id { get; set; } = "";

        [JsonProperty]
        public int Pages { get; set; }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string? Note { get; set; }

        [JsonProperty]
        public List<int> Marks { get; set; } = [];
    }

    // Random edits of every kind of list come back through their delta, read back from its file or not, and applying it twice changes
    // nothing more. A layer has values of its own exactly when it has a delta
    [Fact]
    public void RandomEditsComeBackThroughTheirDelta()
    {
        var rules = ListRules.For(typeof(Shelf));
        var seen = new HashSet<string>();
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var next = 0;
            var below = RandomShelf(random, ref next);
            var current = Edit(JsonConvert.DeserializeObject<Shelf>(JsonConvert.SerializeObject(below))!, random, ref next);
            var belowDocument = JObject.FromObject(below);
            var currentDocument = JObject.FromObject(current);

            var delta = RoundTrip(belowDocument, currentDocument, rules);

            var twice = (JObject)belowDocument.DeepClone();
            LayerApply.Apply(twice, delta, rules);
            LayerApply.Apply(twice, delta, rules);
            AssertSame(currentDocument, twice);
            Assert.Equal(delta.IsEmpty, OwnValues.Of(belowDocument, currentDocument, rules).IsEmpty);
            Tally(delta, seen);
        }

        // Every way of keeping a list came up
        Assert.Equal(["Links kept by position", "Links taken out and appended", "Loose changed", "Loose kept by position", "Loose taken out and appended",
            "books changed", "books kept by position", "books taken out and appended", "unset"], seen.Order(StringComparer.Ordinal));
    }

    private static void Tally(OverrideDelta delta, HashSet<string> seen)
    {
        foreach (var list in new[] { "Links", "books", "Loose" })
        {
            if (delta.Lists.TryGetValue(list, out var changes))
            {
                if (changes.Remove.Count > 0 || changes.Add.Count > 0)
                {
                    seen.Add($"{list} taken out and appended");
                }

                if (changes.Change.Count > 0)
                {
                    seen.Add($"{list} changed");
                }
            }

            if (delta.Set.Keys.Any(path => path == list || path.StartsWith($"{list}[")))
            {
                seen.Add($"{list} kept by position");
            }
        }

        if (delta.Unset.Count > 0)
        {
            seen.Add("unset");
        }
    }

    private static Shelf RandomShelf(Random random, ref int next)
    {
        var shelf = new Shelf { Name = $"Shelf {random.Next(3)}" };
        for (var i = random.Next(5); i > 0; i--)
        {
            shelf.Links.Add(new LabURI($"res://PS2/Link_{next++}"));
            shelf.Books.Add(RandomBook(random, ref next));
            shelf.Loose.Add(RandomBook(random, ref next));
            shelf.Numbers.Add(random.Next(4));
            shelf.Tags[$"tag {random.Next(6)}"] = random.Next(3);
        }

        shelf.Loose.Sort((first, second) => string.CompareOrdinal(first.Id, second.Id));
        return shelf;
    }

    private static Book RandomBook(Random random, ref int next)
    {
        var book = new Book { Id = $"book {next++}", Pages = random.Next(3), Note = random.Next(2) == 0 ? null : "note" };
        for (var i = random.Next(3); i > 0; i--)
        {
            book.Marks.Add(random.Next(3));
        }

        return book;
    }

    private static Shelf Edit(Shelf shelf, Random random, ref int next)
    {
        EditList(shelf.Links, random, i => new LabURI($"res://PS2/Link_{i}"), null, ref next);
        EditList(shelf.Books, random, i => RandomBook(random, ref i), book => EditBook(book, random), ref next);
        EditList(shelf.Loose, random, i => RandomBook(random, ref i), book => EditBook(book, random), ref next);
        shelf.Loose.Sort((first, second) => string.CompareOrdinal(first.Id, second.Id));
        if (random.Next(3) == 0 && shelf.Numbers.Count > 0)
        {
            shelf.Numbers[random.Next(shelf.Numbers.Count)] = random.Next(4);
        }

        if (random.Next(4) == 0)
        {
            shelf.Numbers.Add(random.Next(4));
        }

        foreach (var key in shelf.Tags.Keys.Where(_ => random.Next(3) == 0).ToList())
        {
            shelf.Tags.Remove(key);
        }

        if (random.Next(2) == 0)
        {
            shelf.Tags[$"tag {random.Next(6)}"] = random.Next(3);
        }

        if (random.Next(4) == 0)
        {
            shelf.Name += "!";
        }

        return shelf;
    }

    // Takes some out, changes some, appends some, now and then reorders them or repeats one
    private static void EditList<T>(List<T> list, Random random, Func<int, T> make, Action<T>? change, ref int next)
    {
        list.RemoveAll(_ => random.Next(4) == 0);
        if (change != null)
        {
            foreach (var element in list.Where(_ => random.Next(3) == 0))
            {
                change(element);
            }
        }

        for (var i = random.Next(3); i > 0; i--)
        {
            list.Add(make(next++));
        }

        if (list.Count > 1 && random.Next(6) == 0)
        {
            (list[0], list[^1]) = (list[^1], list[0]);
        }

        if (list.Count > 0 && random.Next(10) == 0)
        {
            list.Add(list[random.Next(list.Count)]);
        }
    }

    private static void EditBook(Book book, Random random)
    {
        book.Pages += random.Next(1, 3);
        if (random.Next(2) == 0)
        {
            book.Note = book.Note == null ? "added" : null;
        }

        if (random.Next(2) == 0)
        {
            book.Marks.Add(random.Next(3));
        }
    }
}
