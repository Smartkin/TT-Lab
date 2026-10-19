using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Mods;

namespace TT_Lab.Tests.Mods;

public sealed class ModManifestTests
{
    [Fact]
    public void AManifestIsWrittenAndReadBackTheSameBytes()
    {
        var text = TestMods.Manifest().ToText();
        var read = ModManifest.Parse(text);

        Assert.Equal(text, read.ToText());
        Assert.Equal(Encoding.UTF8.GetBytes(text), read.ToBytes());
        Assert.DoesNotContain('\r', text);
        Assert.EndsWith("}\n", text);
        Assert.Empty(read.Validate());
        Assert.Equal(new DateTimeOffset(2026, 10, 19, 12, 0, 0, TimeSpan.Zero), read.Exported);
        Assert.Equal("PS2", read.Contents.Single().Platform);
        Assert.Equal(["levels\\earth\\hub\\beach"], read.Contents.Single().Contents.Chunks);
        Assert.Equal("someone.crates", read.Engine!.BasedOn!.Id);
        // Read through a stream, a byte order mark in front of it too
        Assert.Equal(text, ModManifest.Read(new MemoryStream([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)])).ToText());
    }

    // The design's keys in its order, the time as UTC to the second, and what's left out written as null
    [Fact]
    public void ItsTextIsTheFormatsLayout()
    {
        var text = TestMods.Manifest(withEngine: false).ToText();
        var json = JObject.Parse(text);

        Assert.Equal(
            [
                "Format", "Id", "Name", "Version", "Authors", "Description", "Preview", "TtLab", "PluginApi", "Exported", "NewAssetVariation", "Packages",
                "Releases", "Dependencies", "Plugins", "Engine", "Contents"
            ],
            json.Properties().Select(property => property.Name));
        Assert.Contains("\n  \"Exported\": \"2026-10-19T12:00:00Z\",\n", text);
        Assert.Equal(JTokenType.Null, json["Engine"]!.Type);
        Assert.Equal(["Platform", "Id", "Name", "Executable", "ExecutableSha256", "DiscSha256"], ((JObject)json["Releases"]![0]!).Properties().Select(property => property.Name));
        var engine = JObject.Parse(TestMods.Manifest().ToText())["Engine"]!;
        Assert.Equal("TTLXPAT1", (string)engine["BinaryPatch"]!["Format"]!);
        Assert.Equal("engine/SLES_525.68.ttpatch", (string)engine["BinaryPatch"]!["File"]!);
        Assert.Equal(
            [
                "Format", "Repository", "BaseCommit", "BaseTreeSha256", "ContractVersion", "Release", "RetailExecutable", "Executable", "SourcePatch", "BinaryPatch",
                "AgentLab", "BasedOn"
            ],
            ((JObject)engine).Properties().Select(property => property.Name));
    }

    [Fact]
    public void LeftOutListsAndSectionsAreEmpty()
    {
        var read = TestMods.Changed(json =>
        {
            json.Remove("Authors");
            json.Remove("Description");
            json["Engine"] = null;
            json.Remove("Contents");
            json.Remove("Plugins");
        });

        Assert.Empty(read.Authors);
        Assert.Null(read.Description);
        Assert.Null(read.Engine);
        Assert.Empty(read.Contents);
        Assert.Empty(read.Plugins);
    }

    [Theory]
    [InlineData("top")]
    [InlineData("release")]
    [InlineData("engine")]
    [InlineData("engine part")]
    [InlineData("contents")]
    public void KeysThisTtLabDoesntKnowAreRefused(string where)
    {
        var json = TestMods.Manifest().ToJson();
        var target = where switch
        {
            "top" => json,
            "release" => (JObject)json["Releases"]![0]!,
            "engine" => (JObject)json["Engine"]!,
            "engine part" => (JObject)json["Engine"]!["BinaryPatch"]!,
            _ => (JObject)json["Contents"]!["PS2"]!
        };
        target["Shiny"] = 1;

        var exception = Assert.Throws<InvalidDataException>(() => ModManifest.Parse(json.ToString()));
        Assert.Contains("Shiny", exception.Message);
        Assert.Contains("newer", exception.Message);
    }

    [Fact]
    public void ANewerFormatIsRefusedBeforeAnythingElse()
    {
        var json = TestMods.Manifest().ToJson();
        json["Format"] = 2;
        json["SomethingNew"] = "x";
        json.Remove("Id");

        var exception = Assert.Throws<InvalidDataException>(() => ModManifest.Parse(json.ToString()));
        Assert.Contains("format 2, made by a newer TT Lab", exception.Message);
    }

    [Theory]
    [InlineData("{\"Format\": 1, \"Format\": 1}", "Format")]
    [InlineData("[1, 2]", "isn't a JSON object")]
    [InlineData("{\"Format\": 1} {}", "isn't a JSON object")]
    [InlineData("not json", "isn't a JSON object")]
    public void WhatIsntAManifestsJsonIsRefused(string text, string expected)
    {
        Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => ModManifest.Parse(text)).Message);
    }

    [Theory]
    [InlineData("Format", "\"1\"")]
    [InlineData("Id", "5")]
    [InlineData("Authors", "\"Smartkin\"")]
    [InlineData("Exported", "\"yesterday\"")]
    [InlineData("Exported", "\"2026-10-19T12:00:00+02:00\"")]
    [InlineData("PluginApi", "1.5")]
    [InlineData("Releases", "{}")]
    public void ValuesOfAnotherTypeAreRefused(string key, string value)
    {
        var json = TestMods.Manifest().ToJson();
        json[key] = JToken.Parse(value);

        Assert.Contains(key, Assert.Throws<InvalidDataException>(() => ModManifest.Parse(json.ToString())).Message);
    }

    [Fact]
    public void RequiredValuesAreRefusedWhenMissing()
    {
        foreach (var key in new[] { "Id", "Name", "Version", "TtLab", "PluginApi", "Exported" })
        {
            var json = TestMods.Manifest().ToJson();
            json.Remove(key);
            Assert.Contains($"has no {key}", Assert.Throws<InvalidDataException>(() => ModManifest.Parse(json.ToString())).Message);
        }
    }

    public static TheoryData<string, Action<JObject>, string> Problems => new()
    {
        { "format 0", json => json["Format"] = 0, "format 0" },
        { "id without a dot", json => json["Id"] = "smartkin", "isn't an ID" },
        { "id in capitals", json => json["Id"] = "Smartkin.Remix", "lowercase" },
        { "empty name", json => json["Name"] = " ", "name is empty" },
        { "long name", json => json["Name"] = new string('n', 101), "longer than 100" },
        { "version", json => json["Version"] = "1.2", "version" },
        { "empty author", json => json["Authors"] = new JArray(""), "Author 1's name is empty" },
        { "control characters", json => json["Description"] = "a\u0007b", "description has control characters" },
        { "preview", json => json["Preview"] = "../preview.png", "preview" },
        { "tt lab", json => json["TtLab"] = "two", "TT Lab it was exported with" },
        { "plugin api", json => json["PluginApi"] = 0, "plugin API 0" },
        { "variation", json => json["NewAssetVariation"] = "abc", "variation" },
        { "first package", json => json["Packages"]![0] = "someone.else", $"first package is {TestMods.Id}" },
        { "another mod's package", json => ((JArray)json["Packages"]!).Add("someone.else.Things"), "isn't the mod's" },
        { "package name", json => ((JArray)json["Packages"]!).Add(TestMods.Id + ".Bad/Name"), "plain ASCII" },
        { "package ending in a dot", json => ((JArray)json["Packages"]!).Add(TestMods.Id + ".Things."), "end with a space or a dot" },
        { "packages differing in case", json => ((JArray)json["Packages"]!).Add(TestMods.Id + ".objects"), "twice" },
        { "no release", json => json["Releases"] = new JArray(), "no release" },
        { "platform", json => json["Releases"]![0]!["Platform"] = "GameCube", "platform is GameCube" },
        { "release id", json => json["Releases"]![0]!["Id"] = "PS2 PAL", "isn't a release's" },
        { "release of another platform", json => json["Releases"]![0]!["Id"] = "xbox-pal", "isn't of a PS2 release" },
        { "executable", json => json["Releases"]![0]!["Executable"] = "../SLES", "executable isn't the name" },
        { "disc hash", json => json["Releases"]![0]!["DiscSha256"] = TestMods.Hash('A'), "disc SHA-256" },
        { "two releases of a platform", json => ((JArray)json["Releases"]!).Add(json["Releases"]![0]!.DeepClone()), "2 releases of the PS2" },
        { "dependency id", json => json["Dependencies"]![0]!["Id"] = "crates", "dependency's ID" },
        { "itself", json => json["Dependencies"]![0]!["Id"] = TestMods.Id, "depends on itself" },
        { "dependency twice", json => ((JArray)json["Dependencies"]!).Add(json["Dependencies"]![0]!.DeepClone()), "twice" },
        { "range", json => json["Dependencies"]![0]!["Range"] = "~>1.0", "range of someone.crates" },
        { "plugin id", json => json["Plugins"]![0]!["Id"] = "water", "plugin's ID" },
        { "plugin version", json => json["Plugins"]![0]!["Version"] = "1", "version of the plugin" },
        { "plugin folder", json => json["Plugins"]![0]!["Folder"] = "plugins/../x", "folder is plugins/someone.water" },
        { "plugin hash", json => json["Plugins"]![0]!["Sha256"] = "x", "someone.water's SHA-256" },
        { "base commit", json => json["Engine"]!["BaseCommit"] = "497a36c8", "base commit" },
        { "engine release", json => json["Engine"]!["Release"] = "ps2-ntsc-1.00", "isn't a PS2 release of the mod" },
        { "binary patch", json => json["Engine"]!["BinaryPatch"]!["File"] = "engine/SLES_525.68.ttbp", "binary patch is engine/SLES_525.68.ttpatch" },
        { "binary patch format", json => json["Engine"]!["BinaryPatch"]!["Format"] = "TTBP", "TTLXPAT1" },
        { "source patch", json => json["Engine"]!["SourcePatch"]!["File"] = "source.patch", "source patch is engine/source.patch" },
        { "retail executable", json => json["Engine"]!["RetailExecutable"]!["Size"] = 0, "retail executable" },
        { "based on a mod not depended on", json => json["Engine"]!["BasedOn"]!["Id"] = "someone.else", "doesn't depend on" },
        { "repository", json => json["Engine"]!["Repository"] = "twinsanity", "owner/name" },
        { "contents platform", json => json["Contents"] = new JObject { ["GameCube"] = json["Contents"]!["PS2"]!.DeepClone() }, "PS2 and Xbox" },
        { "contents count", json => json["Contents"]!["PS2"]!["Overrides"] = -1, "count overrides" }
    };

    [Theory]
    [MemberData(nameof(Problems))]
    public void EveryProblemOfAManifestIsFound(string name, Action<JObject> change, string expected)
    {
        var problems = TestMods.Changed(change).Validate();

        Assert.True(problems.Any(problem => problem.Contains(expected, StringComparison.Ordinal)), $"{name}: {string.Join(" | ", problems)}");
    }

    [Fact]
    public void ManifestsOfThisMajorVersionUpToThisTtLabAreCompatible()
    {
        var current = SemVer.Parse("2.1.0");
        ModManifest With(string ttLab, int pluginApi = 1) => TestMods.Changed(json =>
        {
            json["TtLab"] = ttLab;
            json["Plugins"]![0]!["PluginApi"] = pluginApi;
        });

        Assert.Null(With("2.0.0").WhyNotCompatible(current));
        Assert.Null(With("2.1.0").WhyNotCompatible(current));
        Assert.Null(With("2.1.0-beta").WhyNotCompatible(current));
        Assert.Contains("newer one", With("2.1.1").WhyNotCompatible(current));
        Assert.Contains("doesn't read mods of", With("1.9.0").WhyNotCompatible(current));
        Assert.Contains("doesn't read mods of", With("3.0.0").WhyNotCompatible(current));
        Assert.Contains("plugin API 2", With("2.0.0", 2).WhyNotCompatible(current));
        Assert.Null(TestMods.Manifest().WhyNotCompatible());
    }

    [Fact]
    public void TheCurrentTtLabIsTheCoresVersion()
    {
        var version = typeof(ModManifest).Assembly.GetName().Version!;

        Assert.Equal(new SemVer(version.Major, version.Minor, version.Build), ModManifest.CurrentTtLab);
        Assert.Equal(ModManifest.CurrentTtLab.ToString(), new ModManifest { Id = TestMods.Id, Name = "x", Version = "1.0.0" }.TtLab);
        Assert.Equal(2, ModManifest.CurrentTtLab.Major);
    }

    [Fact]
    public void ReadingIsBounded()
    {
        var text = TestMods.Manifest().ToBytes();

        Assert.Contains("longer than", Assert.Throws<InvalidDataException>(() => ModManifest.Read(new MemoryStream(text), text.Length - 1)).Message);
        Assert.Contains("UTF-8", Assert.Throws<InvalidDataException>(() => ModManifest.Read(new MemoryStream([0x7B, 0xFF, 0x7D]))).Message);
    }
}
