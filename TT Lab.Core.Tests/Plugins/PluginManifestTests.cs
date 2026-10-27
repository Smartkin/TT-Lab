using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Plugins;

// plugin.json is read strictly and written the same bytes for the same manifest, and what's wrong with one is named by its field
public sealed class PluginManifestTests
{
    private static PluginManifest Sample => new()
    {
        Id = "smartkin.notes", Name = "Notes", Version = "1.2.3-beta.1", PluginApi = 1, Authors = ["Smartkin"], Description = "Notes placed in chunks",
        Core = new PluginPart("core/Notes.Core.dll", "Notes.NotesCore"), Editor = new PluginPart("editor/Notes.Editor.dll", "Notes.NotesEditor")
    };

    [Fact]
    public void AManifestReadAndWrittenAgainIsTheSameBytes()
    {
        var bytes = Sample.ToBytes();

        var read = PluginManifest.Parse(Encoding.UTF8.GetString(bytes));

        Assert.Equal(bytes, read.ToBytes());
        Assert.Null(read.WhyInvalid());
        Assert.Equal("Notes.NotesEditor", read.Editor!.Entry);
        // The test plugin's own, written by hand
        var staged = File.ReadAllText(Path.Combine(TestPlugins.Built(TestPlugins.CoreProject), PluginManifest.FileName));
        Assert.Equal(staged.Replace("\r\n", "\n"), Encoding.UTF8.GetString(PluginManifest.Parse(staged).ToBytes()));
    }

    [Fact]
    public void WhatTheTtLabDoesntKnowIsRefused()
    {
        var json = Sample.ToJson();
        json["Dependencies"] = new JArray();
        var unknown = Assert.Throws<InvalidDataException>(() => PluginManifest.Parse(json.ToString()));
        Assert.Contains("Dependencies", unknown.Message);
        Assert.Contains("newer", unknown.Message);

        json = Sample.ToJson();
        json["Format"] = 2;
        Assert.Contains("newer TT Lab", Assert.Throws<InvalidDataException>(() => PluginManifest.Parse(json.ToString())).Message);

        json = Sample.ToJson();
        json["Core"]!["Version"] = "1";
        Assert.Throws<InvalidDataException>(() => PluginManifest.Parse(json.ToString()));
    }

    // The manifest is the core's own, a theory's data and parameters are public: the change takes and gives it as an object
    public static TheoryData<Func<object, object>, string> Invalid => new()
    {
        { manifest => With((PluginManifest)manifest, id: "notes"), "Id notes isn't a plugin ID" },
        { manifest => With((PluginManifest)manifest, id: "Smartkin.Notes"), "isn't a plugin ID" },
        { manifest => With((PluginManifest)manifest, version: "1.0"), "its Version: 1.0 isn't a version" },
        { manifest => With((PluginManifest)manifest, name: " "), "its Name is empty" },
        { manifest => With((PluginManifest)manifest, core: new PluginPart("core/../escape.dll", "E")), "isn't a path in its folder" },
        { manifest => With((PluginManifest)manifest, core: new PluginPart("/core/Notes.dll", "E")), "isn't a path in its folder" },
        { manifest => With((PluginManifest)manifest, core: new PluginPart("core\\Notes.dll", "E")), "isn't a path in its folder" },
        { manifest => With((PluginManifest)manifest, core: new PluginPart("editor/Notes.dll", "E")), "isn't in its core/ folder" },
        { manifest => With((PluginManifest)manifest, editor: new PluginPart("core/Notes.Editor.dll", "E")), "isn't in its editor/ folder" },
        { manifest => With((PluginManifest)manifest, core: new PluginPart("core/Notes.txt", "E")), "isn't a .dll" },
        { manifest => With((PluginManifest)manifest, core: new PluginPart("core/Notes.dll", "")), "its Core's Entry is empty" },
        { manifest => With((PluginManifest)manifest, noParts: true), "it has no part" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void WhatsWrongIsNamed(Func<object, object> change, string why)
    {
        Assert.Contains(why, ((PluginManifest)change(Sample)).WhyInvalid());
    }

    // The core part's plugin.json, what a mod carries and what its hash covers: no editor part, every key in ordinal order
    [Fact]
    public void TheCorePartsManifestHasNoEditorPartAndItsKeysInOrder()
    {
        var core = JObject.Parse(Encoding.UTF8.GetString(Sample.CorePartBytes()));

        Assert.Null(core["Editor"]);
        Assert.Equal(core.Properties().Select(property => property.Name).Order(StringComparer.Ordinal), core.Properties().Select(property => property.Name));
        Assert.Equal(["Assembly", "Entry"], ((JObject)core["Core"]!).Properties().Select(property => property.Name));
    }

    private static PluginManifest With(PluginManifest manifest, string? id = null, string? name = null, string? version = null, PluginPart? core = null,
        PluginPart? editor = null, bool noParts = false) => new()
    {
        Id = id ?? manifest.Id, Name = name ?? manifest.Name, Version = version ?? manifest.Version, PluginApi = manifest.PluginApi,
        Core = noParts ? null : core ?? manifest.Core, Editor = noParts ? null : editor ?? manifest.Editor
    };
}
