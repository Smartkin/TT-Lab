using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Projects;

// What another program writes of the project's assets' files, which the project's watcher hands the manager: the project's override files
// are read again (their assets' metadata in place), the game's files written while they're read-only are told, in legacy mode recorded
[Collection(ProjectCollection.Name)]
public sealed class ExternalWritesTests : IDisposable
{
    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    private OverrideStore Store => _project.Project.Overrides;

    private GameObject AddCrab()
    {
        var crab = _project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2 });
        return crab;
    }

    [Fact]
    public void AnOverrideAnotherProgramWroteIsReadAgain()
    {
        var crab = AddCrab();
        _project.WriteRetail();
        crab.Alias = "Crab A";
        crab.Save();
        var path = OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), crab.URI);
        var changed = new List<IAsset>();
        Store.LayerChanged += changed.AddRange;

        // What TT Lab wrote itself is nobody else's change
        _project.Manager.OnAssetFilesWritten([path]);
        Assert.Empty(changed);

        File.WriteAllText(path, File.ReadAllText(path).Replace("Crab A", "Crab B"));
        _project.Manager.OnAssetFilesWritten([path]);

        Assert.Equal("Crab B", crab.Alias);
        Assert.Equal([crab], changed);
        Assert.False(crab.IsLoaded);

        // Deleted, the game's asset is back
        File.Delete(path);
        _project.Manager.OnAssetFilesWritten([path]);

        Assert.Equal("Crab", crab.Alias);
        Assert.False(Store.HasProjectOverride(crab));
        Assert.Equal((byte)2, ((IAsset)crab).GetData<GameObjectData>().ExitPointCount);
    }

    // An override TT Lab deleted itself (one that changes nothing any more, or reverted) is no other program's change: the watcher hands its
    // deletion back, which made the editors showing its asset again. Made again by another program, it is
    [Fact]
    public async Task AnOverrideTTLabDeletedIsNoOtherProgramsChange()
    {
        var crab = AddCrab();
        _project.WriteRetail();
        crab.Alias = "Crab A";
        crab.Save();
        var path = OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), crab.URI);
        var text = File.ReadAllText(path);

        crab.Alias = "Crab";
        crab.Save();

        Assert.False(File.Exists(path));
        Assert.True(AssetFileStamps.IsAsRecorded(path));

        crab.Alias = "Crab B";
        crab.Save();
        Assert.True(await Store.RevertAsync(crab));

        Assert.False(File.Exists(path));
        Assert.True(AssetFileStamps.IsAsRecorded(path));

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        Assert.False(AssetFileStamps.IsAsRecorded(path));
        _project.Manager.OnAssetFilesWritten([path]);
        Assert.Equal("Crab A", crab.Alias);

        // Deleted by the other program too, it's gone again
        File.Delete(path);
        _project.Manager.OnAssetFilesWritten([path]);
        Assert.Equal("Crab", crab.Alias);
    }

    // TT Lab's own file put back (a backup, with its time) after another program's was read is a change like any other
    [Fact]
    public void AnOverridePutBackAsTTLabWroteItIsReadAgain()
    {
        var crab = AddCrab();
        _project.WriteRetail();
        crab.Alias = "Crab A";
        crab.Save();
        var path = OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), crab.URI);
        var backup = path + ".bak";
        File.Copy(path, backup);
        File.SetLastWriteTimeUtc(backup, File.GetLastWriteTimeUtc(path));

        File.WriteAllText(path, File.ReadAllText(path).Replace("Crab A", "Crab of another program"));
        _project.Manager.OnAssetFilesWritten([path]);
        Assert.Equal("Crab of another program", crab.Alias);

        File.Move(backup, path, true);
        _project.Manager.OnAssetFilesWritten([path]);

        Assert.Equal("Crab A", crab.Alias);
    }

    // Outside legacy mode the game's files are TT Lab's to keep as the game has them, a change of another program's is told; in legacy mode
    // it's what the project changed in place
    [Fact]
    public void TheGamesFilesAnotherProgramWroteAreToldOrRecorded()
    {
        var crab = AddCrab();
        _project.WriteRetail();
        var told = new List<string>();
        _project.Manager.TellRetailFilesChanged = told.AddRange;
        var data = crab.FullDataPath;

        File.WriteAllText(data, File.ReadAllText(data).Replace("\"CRAB\"", "\"HERMIT\""));
        _project.Manager.OnAssetFilesWritten([data]);

        Assert.Equal([data], told);
        Assert.Empty(LegacyWrites.Of(_project.Project));
        Assert.Contains(Path.GetFileName(data), ProjectManager.RetailFilesChangedNotice(told));

        told.Clear();
        _project.Project.LegacyMode = true;
        // Another text than TT Lab wrote itself: that one again in the same tick of the clock is the file as TT Lab left it
        File.WriteAllText(data, File.ReadAllText(data).Replace("\"HERMIT\"", "\"LOBSTER\""));
        _project.Manager.OnAssetFilesWritten([data]);

        Assert.Empty(told);
        Assert.Equal([crab.URI], LegacyWrites.Of(_project.Project));
    }
}
