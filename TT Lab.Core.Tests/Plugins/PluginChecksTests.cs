using Newtonsoft.Json.Linq;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Plugins;

// What refuses a plugin is read from its manifest and its assemblies' metadata before any of its code runs: these never load anything
public sealed class PluginChecksTests : IDisposable
{
    private static readonly Version Eight = new(8, 0, 0, 0);
    private readonly TestPlugins.Root _root = new();

    public void Dispose() => _root.Dispose();

    private PluginEntry Discover(string id, PluginApiRange? api = null)
    {
        var catalog = TestPlugins.Catalog(_root.Path, api);
        catalog.Discover();
        return catalog.Plugins.Single(entry => entry.Id == id);
    }

    private PluginEntry MadeUp(string id, IEnumerable<(string Name, Version Version)>? references = null, string? targetFramework = ".NETCoreApp,Version=v8.0",
        int pluginApi = PluginApi.Version, params string[] types)
    {
        TestPlugins.StageMadeUp(_root.Path, id, "MadeUp", references, targetFramework, pluginApi, types);
        return Discover(id);
    }

    [Fact]
    public void APluginOfTheApiAndAssembliesTtLabHasIsReady()
    {
        var entry = MadeUp("tests.fine", [("TT Lab.Core", new Version(2, 0, 0, 0)), ("Newtonsoft.Json", new Version(13, 0, 0, 0))], types: "MadeUp.Notes");

        Assert.Equal(PluginState.Ready, entry.State);
        Assert.Null(entry.Reason);
        Assert.Equal(new PluginInfo("tests.fine", "MadeUp", "1.0.0", 1, entry.Folder, PluginSource.Installed), entry.Info);
    }

    [Fact]
    public void APluginOfANewerApiIsSkipped()
    {
        var entry = MadeUp("tests.newer", pluginApi: PluginApi.Version + 1);

        Assert.Equal(PluginState.Skipped, entry.State);
        Assert.Contains($"built for plugin API {PluginApi.Version + 1}", entry.Reason);
        Assert.Contains("update TT Lab", entry.Reason);
    }

    [Fact]
    public void ACorePartOlderThanTtLabLoadsIsSkipped()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.old", "MadeUp", pluginApi: 1);

        var entry = Discover("tests.old", new PluginApiRange(3, 2, 2));

        Assert.Equal(PluginState.Skipped, entry.State);
        Assert.Contains("its core part was built for plugin API 1, older than this TT Lab loads (2 to 3): update the plugin", entry.Reason);
    }

    // An editor part out of range leaves the core part to load, saying why its editor part doesn't
    [Fact]
    public void AnOldEditorPartLeavesItsCorePartReady()
    {
        TestPlugins.Stage(_root.Path, "tests.oldeditor", manifest => manifest["Editor"] = new JObject
        {
            ["Assembly"] = "editor/MadeUp.Editor.dll", ["Entry"] = "MadeUp.Editor"
        });
        TestPlugins.WriteAssembly(Path.Combine(_root.Path, "tests.oldeditor", "editor", "MadeUp.Editor.dll"), "MadeUp.Editor", new Version(1, 0, 0, 0));

        var entry = Discover("tests.oldeditor", new PluginApiRange(2, 1, 2));

        Assert.Equal(PluginState.Ready, entry.State);
        Assert.False(entry.LoadsEditor);
        Assert.Contains("its editor part was built for plugin API 1, older than this TT Lab loads (2 to 2): update the plugin, its core part is loaded",
            entry.EditorReason);
    }

    public static TheoryData<string, (string Name, Version Version)[], string?, string[], string> Refused => new()
    {
        { "tests.ttlab", [("TT Lab", new Version(2, 0, 0, 0))], ".NETCoreApp,Version=v8.0", [], "its core part uses TT Lab, a UI or TT Lab assembly" },
        { "tests.avalonia", [("Avalonia.Base", new Version(11, 0, 0, 0))], ".NETCoreApp,Version=v8.0", [], "its core part uses Avalonia.Base" },
        { "tests.missing", [("Missing.Library", new Version(1, 2, 0, 0))], ".NETCoreApp,Version=v8.0", [], "it needs Missing.Library 1.2.0.0, which neither TT Lab nor the plugin has" },
        { "tests.newermajor", [("Newtonsoft.Json", new Version(14, 0, 0, 0))], ".NETCoreApp,Version=v8.0", [], "it needs a newer major of Newtonsoft.Json (14.0.0.0) than TT Lab has (13.0.0.0)" },
        { "tests.othermajor", [("TT Lab.Core", new Version(3, 0, 0, 0))], ".NETCoreApp,Version=v8.0", [], "it was built against TT Lab.Core 3.0.0.0, a plugin of TT Lab 3" },
        { "tests.net9", [("System.Runtime", new Version(9, 0, 0, 0))], ".NETCoreApp,Version=v9.0", [], "MadeUp is built for .NET 9, newer than this TT Lab's .NET 8" },
        { "tests.namespace", [], ".NETCoreApp,Version=v8.0", ["TT_Lab.Assets.Notes"], "MadeUp has types in TT Lab's namespaces (TT_Lab.Assets)" },
        { "tests.twinsanity", [], ".NETCoreApp,Version=v8.0", ["Twinsanity.Notes"], "MadeUp has types in TT Lab's namespaces (Twinsanity)" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void WhatTheChecksRefuseIsNamed(string id, (string Name, Version Version)[] references, string? targetFramework, string[] types, string why)
    {
        var entry = MadeUp(id, references, targetFramework, types: types);

        Assert.Equal(PluginState.Skipped, entry.State);
        Assert.Contains(why, entry.Reason);
    }

    // What TT Lab doesn't have comes from the part's own folder, at the version it was built against or newer
    [Fact]
    public void APrivateDependencyIsTheParts()
    {
        var folder = TestPlugins.StageMadeUp(_root.Path, "tests.private", "MadeUp", [("Private.Library", new Version(2, 0, 0, 0))]);
        TestPlugins.WriteAssembly(Path.Combine(folder, "core", "Private.Library.dll"), "Private.Library", new Version(2, 1, 0, 0), [("Newtonsoft.Json", Eight)]);

        Assert.Equal(PluginState.Ready, Discover("tests.private").State);

        TestPlugins.WriteAssembly(Path.Combine(folder, "core", "Private.Library.dll"), "Private.Library", new Version(1, 0, 0, 0));
        Assert.Contains("it needs Private.Library 2.0.0.0, its core/Private.Library.dll is 1.0.0.0", Discover("tests.private").Reason);

        // What the dependency uses is checked the same way
        TestPlugins.WriteAssembly(Path.Combine(folder, "core", "Private.Library.dll"), "Private.Library", new Version(2, 0, 0, 0), [("Avalonia", Eight)]);
        Assert.Contains("its core part uses Avalonia", Discover("tests.private").Reason);
    }

    // An editor part's private dependency is checked where the plugin's load context finds it, core/ before editor/
    // (PluginLoadContext.PartFolders): the checks looked in editor/ first and passed a part whose context would load core/'s older one
    [Fact]
    public void AnEditorPartsDependencyIsCheckedWhereItsContextFindsIt()
    {
        var folder = TestPlugins.StageMadeUp(_root.Path, "tests.privateeditor", "MadeUp");
        var manifest = new PluginManifest
        {
            Id = "tests.privateeditor", Name = "MadeUp", Version = "1.0.0", Core = new PluginPart("core/MadeUp.dll", "MadeUp.Entry"),
            Editor = new PluginPart("editor/MadeUp.Editor.dll", "MadeUp.Editor.Entry"),
        };
        File.WriteAllBytes(Path.Combine(folder, PluginManifest.FileName), manifest.ToBytes());
        TestPlugins.WriteAssembly(Path.Combine(folder, "editor", "MadeUp.Editor.dll"), "MadeUp.Editor", new Version(1, 0, 0, 0), [("Private.Library", new Version(2, 0, 0, 0))]);
        TestPlugins.WriteAssembly(Path.Combine(folder, "core", "Private.Library.dll"), "Private.Library", new Version(1, 0, 0, 0));
        TestPlugins.WriteAssembly(Path.Combine(folder, "editor", "Private.Library.dll"), "Private.Library", new Version(2, 0, 0, 0));

        var entry = Discover("tests.privateeditor");

        Assert.Equal(PluginState.Ready, entry.State);
        Assert.False(entry.LoadsEditor);
        Assert.Contains("it needs Private.Library 2.0.0.0, its core/Private.Library.dll is 1.0.0.0", entry.EditorReason);

        TestPlugins.WriteAssembly(Path.Combine(folder, "core", "Private.Library.dll"), "Private.Library", new Version(2, 0, 0, 0));
        TestPlugins.WriteAssembly(Path.Combine(folder, "editor", "Private.Library.dll"), "Private.Library", new Version(1, 0, 0, 0));
        Assert.True(Discover("tests.privateeditor").LoadsEditor);
    }

    [Fact]
    public void AMissingAssemblyIsNamed()
    {
        var folder = TestPlugins.StageMadeUp(_root.Path, "tests.noassembly", "MadeUp");
        File.Delete(Path.Combine(folder, "core", "MadeUp.dll"));

        Assert.Contains("its core part's assembly core/MadeUp.dll isn't there", Discover("tests.noassembly").Reason);
    }

    [Fact]
    public void AnInvalidManifestIsSkippedNamingItsField()
    {
        TestPlugins.Stage(_root.Path, "tests.badversion", manifest => manifest["Version"] = "one");

        var entry = Discover("tests.badversion");

        Assert.Equal(PluginState.Skipped, entry.State);
        Assert.StartsWith("its manifest is invalid: its Version:", entry.Reason);
    }
}
