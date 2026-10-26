using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Usages;

namespace TT_Lab.Tests.Plugins;

// Find usages lists the links of a plugin's format of its own (the test plugin's lists) like TT Lab's, each as it's written
[Collection(PluginCollection.Name)]
public sealed class PluginUsagesTests(LoadedEditorPlugin plugin) : IDisposable
{
    private readonly TestProject _project = new();
    private LinkIndex? _index;

    public void Dispose()
    {
        _index?.Stop();
        _project.Dispose();
    }

    [AvaloniaFact]
    public async Task FindUsagesListsAPluginsLinks()
    {
        var wumpa = _project.Add(new GameObject(), "WUMPA", 0x100, _project.Project.Ps2Package);
        wumpa.SetData(new GameObjectData(wumpa) { Name = "WUMPA" });
        wumpa.Serialize(SerializationFlags.SaveData);
        var basket = _project.Add((SerializableAsset)Activator.CreateInstance(plugin.CoreType("TestLinkList"))!, "Basket", 0x101, _project.Project.Ps2Package);
        basket.Serialize();
        File.WriteAllText(basket.FullDataPath, $"link {wumpa.URI}\nlink {wumpa.URI}\n");
        _index = LinkIndex.Start(_project.Manager, _project.Project, new LinkIndexOptions { Persist = false });
        await _index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        var panel = new UsagesViewModel();

        await panel.FindAsync(wumpa.URI);

        var holder = Assert.Single(panel.Holders);
        Assert.Equal(("Basket", basket.URI.ToString()), (holder.Caption, holder.Key));
        Assert.Equal([wumpa.URI.ToString(), wumpa.URI.ToString()], holder.Locations.Select(location => location.Caption));
        Assert.All(holder.Locations, location => Assert.Equal("tests.core/links", location.Usage.Location.Kind));
    }
}
