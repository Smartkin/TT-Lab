using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Tests.Support;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// Closing an editor without saving puts its asset back the way its files have it: a game's asset with the values of the project's override
// of it, like opening the project reads it, and every value of its file replaced, the keys an edit put into a dictionary taken out again
[Collection(ProjectCollection.Name)]
public sealed class RevertToSavedTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    [AvaloniaFact]
    public async Task ClosingWithoutSavingPutsBackTheOverridesValues()
    {
        var crab = _project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB" });
        crab.Parameters["Kept"] = "saved";
        _project.Project.Serialize();
        var layer = _project.Project.Overrides.Layers.Single(layer => layer.IsWritable);
        var path = OverrideStore.PathOf(layer, crab.URI);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var delta = new OverrideDelta();
        delta.Set["Alias"] = "The project's crab";
        new OverrideFile { Asset = crab.URI, Type = TypeKeys.KeyOf(typeof(GameObject)), Delta = delta }.Write(path);
        // Read in parallel on the pool's threads, which the UI thread would wait for
        await Task.Run(() => TT_Lab.Project.Project.Deserialize(Path.Combine(_project.Project.ProjectPath, "Test.tson"), _project.Manager));
        var opened = _project.Manager.OpenedProject!.AssetManager.GetAsset<GameObject>(crab.URI);
        Assert.Equal("The project's crab", opened.Alias);
        using var editors = new TestEditors();
        var tab = await editors.Open(opened);

        tab.Document!.PropertyGraph.Find("Root.Alias")!.SetValue("Edited");
        opened.Parameters["Added"] = 1;
        Assert.True(tab.Document.IsDirty);
        Assert.True(await tab.CloseTab(discardChanges: true));

        Assert.Equal("The project's crab", opened.Alias);
        Assert.Equal(["Kept"], opened.Parameters.Keys);
    }
}
