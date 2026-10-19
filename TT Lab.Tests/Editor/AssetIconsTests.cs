using Avalonia.Headless.XUnit;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Models;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using TT_Lab.ViewModels.ResourceTree;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// An asset is shown with the icon registered for its class or the nearest of its base classes with one, else TT Lab's its IconPath names
[Collection(ProjectCollection.Name)]
public sealed class AssetIconsTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    // A plugin's kinds of game objects
    private class Gadget : GameObject
    {
    }

    private sealed class Widget : Gadget
    {
    }

    private sealed class Plain : GameObject
    {
    }

    [AvaloniaFact]
    public void TheIconRegisteredForAClassIsItsAndItsSubclasses()
    {
        var gadgetIcon = UiUtils.GetLabIcon("Folder");
        var widgetIcon = UiUtils.GetLabIcon("Common_Node");
        var gameObjectIcon = UiUtils.GetLabIcon(Path.GetFileNameWithoutExtension(new GameObject().IconPath));
        Assert.NotSame(gadgetIcon, gameObjectIcon);

        AssetIcons.Register<Gadget>(_ => gadgetIcon);

        Assert.Same(gadgetIcon, AssetIcons.Of(new Gadget()));
        Assert.Same(gadgetIcon, AssetIcons.Of(new Widget()));
        Assert.Same(gameObjectIcon, AssetIcons.Of(new GameObject()));
        Assert.Same(gameObjectIcon, AssetIcons.Of(new Plain()));
        // A subclass's own goes first
        AssetIcons.Register<Widget>(_ => widgetIcon);
        Assert.Same(widgetIcon, AssetIcons.Of(new Widget()));
        Assert.Same(gadgetIcon, AssetIcons.Of(new Gadget()));

        // The project tree and the Create Asset dialogue show it
        var gadget = _project.Add(new Gadget(), "Gadget");
        Assert.Same(gadgetIcon, gadget.GetResourceTreeElement().IconPath);
        Assert.Same(widgetIcon, new AssetCreationPreviewModel(new Widget(), "Widget", (Func<IAsset, AssetCreationStatus>?)null).IconPath);

        // Icons go by classes, one for an interface would never be asked for
        Assert.Throws<ArgumentException>(() => AssetIcons.Register<IAsset>(_ => gadgetIcon));
    }
}
