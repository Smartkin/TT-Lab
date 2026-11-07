using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Newtonsoft.Json;
using Splat;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Overrides;
using TT_Lab.Assets.Replace;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Blender;
using TT_Lab.Util;
using TT_Lab.ViewModels.Composite;
using TT_Lab.ViewModels.ResourceTree;

namespace TT_Lab.Tests.Tools;

// The game's models while their packages are read-only: Blender edits a copy of a model's file in the project's override of it, which the
// linked Blenders are told of as a move (a blend file saved before names the game's file), and what Blender makes for it goes into the
// project's package under the game's package's name
[Collection(ProjectCollection.Name)]
public sealed class BlenderOverrideTests : IDisposable
{
    // Made in legacy mode, the game's model is the game's once the project isn't
    private readonly TestProject _project = new();
    private readonly string _state = Path.Combine(Path.GetTempPath(), "TT Lab Tests", "Blender overrides " + Guid.NewGuid().ToString("N"));
    private readonly string _blenderPreference = Preferences.GetPreference<string>(UiPreferences.BlenderPath);
    private readonly string _blendFiles = BlendFiles.Folder;
    private readonly string _installed = BlenderAddonInstaller.Folder;
    private readonly Func<IEnumerable<TabbedEditorViewModel>> _tabs = LinkedDocuments.Tabs;
    private readonly Func<ProcessStartInfo, bool> _start = BlenderEditing.Start;
    private readonly Func<string, Task<bool>> _askToInstall = BlenderEditing.AskToInstall;
    private readonly Func<string, Task<string?>> _askWhereToSave = BlenderEditing.AskWhereToSave;
    private readonly Func<IAsset, Task<BlenderEditing.BlendChoice>> _askNewOrExisting = BlenderEditing.AskNewOrExisting;
    private readonly List<ProcessStartInfo> _started = [];
    private readonly List<TestBlender> _blenders = [];
    private BlenderLinkServer? _server;

    public BlenderOverrideTests()
    {
        var package = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(package.Name, "Graphics"));
        Locator.Current.GetService<ProjectManager>()!.WorkableProject = true;
        LinkedDocuments.Tabs = () => [];
        Directory.CreateDirectory(_state);
        BlendFiles.Folder = _state;
        BlenderAddonInstaller.Folder = _state;
        var blender = Path.Combine(_state, "blender");
        File.WriteAllText(blender, string.Empty);
        Preferences.SetPreference(UiPreferences.BlenderPath, blender);
        if (BlenderAddonInstaller.BundledZip() is { } zip)
        {
            File.WriteAllText(Path.Combine(_state, "installed-addons.json"), $$"""{ {{System.Text.Json.JsonSerializer.Serialize(blender)}}: "{{BlenderAddonInstaller.VersionOf(zip)}}" }""");
        }

        BlenderEditing.Start = info =>
        {
            _started.Add(info);
            return true;
        };
        BlenderEditing.AskToInstall = _ => Task.FromResult(false);
    }

    public void Dispose()
    {
        foreach (var blender in _blenders)
        {
            blender.Dispose();
        }

        _server?.Dispose();
        Locator.CurrentMutable.UnregisterAll<BlenderLinkServer>();
        LinkedDocuments.CloseAll();
        LinkedDocuments.Tabs = _tabs;
        BlenderEditing.Start = _start;
        BlenderEditing.AskToInstall = _askToInstall;
        BlenderEditing.AskWhereToSave = _askWhereToSave;
        BlenderEditing.AskNewOrExisting = _askNewOrExisting;
        Preferences.SetPreference(UiPreferences.BlenderPath, _blenderPreference);
        BlendFiles.Folder = _blendFiles;
        BlenderAddonInstaller.Folder = _installed;
        _project.Dispose();
        Directory.Delete(_state, true);
    }

    private OGI CreateGamesModel(string name)
    {
        var model = (OGI)AssetFactory.CreateAsset(typeof(OGI), _project.GetFolder(_project.Project.GlobalPackagePS2, "Graphics"), name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<OGI>(), AssetDataFactory.CreateOgiData)!;
        model.UnloadData();
        _project.Project.LegacyMode = false;
        return model;
    }

    private async Task<TestBlender> Link()
    {
        if (_server == null)
        {
            _server = new BlenderLinkServer(Locator.Current.GetService<ProjectManager>()!) { StateFolder = _state };
            _server.Start();
            Locator.CurrentMutable.RegisterConstant(_server);
        }

        var blender = await TestBlender.Connect(_server.Port);
        _blenders.Add(blender);
        Assert.Equal("welcome", (await blender.Ask(TestBlender.Hello(_server.Token))).Type);
        return blender;
    }

    private static (string Uri, string NewUri, string Path) Of(LinkProtocol.Frame moved)
    {
        return (moved.Header["uri"]!.GetValue<string>(), moved.Header["new_uri"]!.GetValue<string>(), moved.Header["path"]!.GetValue<string>());
    }

    private static bool IsSameFile(string first, string second) => AssetFileStamps.PathComparer.Equals(AssetFileStamps.Normalize(first), AssetFileStamps.Normalize(second));

    [AvaloniaFact]
    public async Task EditingTheGamesModelInBlenderEditsACopyInTheProjectsOverride()
    {
        var model = CreateGamesModel("Crash");
        var retail = model.FullDataPath;
        var bytes = await File.ReadAllBytesAsync(retail);
        var blender = await Link();
        Assert.Equal("model", (await blender.Ask(new JsonObject { ["type"] = "link_model", ["path"] = retail })).Type);

        await BlenderEditing.EditAsync(model);

        var copy = model.FullDataPath;
        Assert.False(IsSameFile(retail, copy));
        Assert.StartsWith(Path.Combine(_project.AssetsPath, "Test", "Global PS2"), Path.GetFullPath(copy));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(copy));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(retail));
        Assert.Equal(OverrideKinds.None, OverrideMarks.Of(model));
        // The Blender editing it is told where its file is now, and to show it
        var moved = Of(await blender.WaitFor("moved"));
        Assert.Equal((model.URI.ToString(), model.URI.ToString()), (moved.Uri, moved.NewUri));
        Assert.True(IsSameFile(copy, moved.Path));
        Assert.NotNull(await blender.WaitFor("edit_in_blender"));
        Assert.Empty(_started);

        // A blend file saved before names the game's file: linked, it's told its model's file once it has it
        var older = await Link();
        var linked = await older.Ask(new JsonObject { ["type"] = "link_model", ["path"] = retail });
        Assert.Equal(("model", model.URI.ToString()), (linked.Type, linked.Header["uri"]!.GetValue<string>()));
        Assert.True(IsSameFile(copy, Of(await older.WaitFor("moved")).Path));

        // Reverted, the game's file is the model's again
        Assert.True(await _project.Project.Overrides.RevertAsync(model));
        Assert.True(IsSameFile(retail, model.FullDataPath));
        Assert.True(IsSameFile(retail, Of(await blender.WaitFor("moved")).Path));
        Assert.True(IsSameFile(retail, Of(await older.WaitFor("moved")).Path));
    }

    // Not linked, Blender starts on the copy
    [AvaloniaFact]
    public async Task BlenderStartsOnTheCopy()
    {
        var model = CreateGamesModel("Crash");
        var blend = Path.Combine(_state, "Crash.blend");
        BlenderEditing.AskNewOrExisting = _ => Task.FromResult(BlenderEditing.BlendChoice.New);
        BlenderEditing.AskWhereToSave = _ => Task.FromResult<string?>(blend);

        await BlenderEditing.EditAsync(model);

        var started = Assert.Single(_started);
        Assert.Equal(model.FullDataPath, started.ArgumentList[3]);
        Assert.StartsWith(Path.Combine(_project.AssetsPath, "Test", "Global PS2"), Path.GetFullPath(model.FullDataPath));
    }

    // What Blender makes for the game's model goes into the project's package, under the game's package's name: the game's package keeps
    // nothing new, and the name isn't one the game's assets have there
    [AvaloniaFact]
    public void WhatBlenderMakesForTheGamesModelIsTheProjects()
    {
        var model = CreateGamesModel("Crash");
        var taken = _project.AssetManager.GetAllAssetsOf<Material>().First(material => material.Package == _project.Project.GlobalPackagePS2.URI);

        var material = BlenderAssets.CreateMaterial(model, taken.InvariantName, asset => new TT_Lab.AssetData.Graphics.MaterialData(asset), "material-1",
            TT_Lab.AssetData.Graphics.TlModel.TlmMaterialUse.Rigid, unsaved: true);
        var texture = BlenderAssets.CreateTexture(model, "Wood.png", TT_Lab.AssetData.Graphics.TextureData.EncodePng(Enumerable.Repeat(0xFF808080u, 16 * 16).ToArray(), 16, 16),
            "image-1", unsaved: true);

        foreach (var made in new IAsset[] { material, texture })
        {
            Assert.Equal(_project.Project.BasePackage.URI, made.Package);
            Assert.Equal(_project.Project.GlobalPackagePS2.URI, made.Extends);
            Assert.True(BlenderAssets.IsOwnedBy(made, model));
        }

        Assert.NotEqual(taken.InvariantName, material.InvariantName);
        Assert.StartsWith($"res://Test/Global PS2/Material/{taken.InvariantName}", material.URI.ToString());
        Assert.Equal("res://Test/Global PS2/Texture/Wood", texture.URI.ToString());
        Assert.Same(material, BlenderAssets.FindMaterial(model, "material-1", TT_Lab.AssetData.Graphics.TlModel.TlmMaterialUse.Rigid));
        // Saved, they're the project's own files
        material.Serialize(SerializationFlags.SaveData);
        Assert.True(File.Exists(Path.Combine(((SerializableAsset)material).FullPath, $"{material.Name}.json")));
        Assert.StartsWith(Path.Combine(_project.AssetsPath, "Test", "Global PS2"), Path.GetFullPath(((SerializableAsset)material).FullPath));
        // Models made in Blender go into folders of the user's packages only
        Assert.DoesNotContain(BlenderLinkAssets.NewModelFolders(), target => PackageAccess.IsRetail(target.Folder.Package));
    }

    // It takes its name for its file and shows once it's synced like what Blender makes for any model, in its place of the project's package:
    // the names the game's assets have there aren't free, its file would be the project's override of one
    [AvaloniaFact]
    public async Task WhatBlenderMakesForTheGamesModelTakesItsNameAndShowsOnceItsSynced()
    {
        var model = CreateGamesModel("Crash");
        var taken = _project.AssetManager.GetAllAssetsOf<Material>().First(material => material.Package == _project.Project.GlobalPackagePS2.URI);
        var blender = await Link();
        Assert.Equal("model", (await blender.Ask(new JsonObject { ["type"] = "link_model", ["path"] = model.FullDataPath })).Type);

        async Task<LabURI> Named(LabURI uri, string name)
        {
            var answer = await blender.Ask(new JsonObject { ["type"] = "rename", ["uri"] = uri.ToString(), ["name"] = name });
            Assert.Equal("ok", answer.Type);
            return new LabURI(answer.Header["uri"]!.GetValue<string>());
        }

        var created = await blender.Ask(new JsonObject
        {
            ["type"] = "create_material", ["owner"] = model.URI.ToString(), ["blender_id"] = "material-1", ["name"] = "Material",
            ["data"] = JsonNode.Parse(JsonConvert.SerializeObject(((IAsset)taken).GetData<MaterialData>())), ["images"] = new JsonArray()
        });
        var made = new LabURI(created.Header["uri"]!.GetValue<string>());
        var material = _project.AssetManager.GetAsset<Material>(made);
        Assert.Equal("res://Test/Global PS2/Material/Material", made.ToString());
        var folder = AssetRelocation.FolderListing(material)!;
        bool Shown() => folder.GetResourceTreeElement().GetInternalChildren()!.Any(row => row.Asset == material)
                        || LinkRules.ModelMaterial.Candidates(HolderContext.None).Contains(material.URI) || ReplacePlan.Candidates(taken.URI).Contains(material.URI);

        var numbered = await Named(made, taken.InvariantName);
        Assert.Equal($"res://Test/Global PS2/Material/{taken.InvariantName} 2", numbered.ToString());
        var uri = await Named(numbered, "wood");
        Assert.Equal("res://Test/Global PS2/Material/wood", uri.ToString());
        Assert.Same(material, _project.AssetManager.GetAsset(uri));
        Assert.False(_project.AssetManager.DoesAssetExist(made) || _project.AssetManager.DoesAssetExist(numbered));
        Assert.Equal([uri], folder.Children);
        Assert.Equal(_project.Project.GlobalPackagePS2.URI, material.Extends);
        Assert.False(Shown());

        Assert.Equal("ok", (await blender.Ask(new JsonObject { ["type"] = "save", ["uris"] = new JsonArray(uri.ToString()), ["sync"] = false })).Type);
        Assert.True(material.IsUnsaved);
        Assert.False(Shown());
        Assert.Equal("ok", (await blender.Ask(new JsonObject { ["type"] = "save", ["uris"] = new JsonArray(uri.ToString()), ["sync"] = true })).Type);

        Assert.False(material.IsUnsaved || material.IsHiddenUntilSaved);
        Assert.True(File.Exists(Path.Combine(_project.AssetsPath, "Test", "Global PS2", "Material", "wood.json")));
        Assert.Single(folder.GetResourceTreeElement().GetInternalChildren()!, row => row.Asset == material);
        Assert.Contains(uri, LinkRules.ModelMaterial.Candidates(HolderContext.None));
        Assert.Contains(uri, ReplacePlan.Candidates(taken.URI));
    }
}
