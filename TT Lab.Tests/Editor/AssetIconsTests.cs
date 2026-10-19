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

    private sealed class Broken : GameObject
    {
    }

    // A plugin's icon that throws costs its own icon, not the rows showing it: logged once, its assets get their IconPath's
    [AvaloniaFact]
    public void APluginsIconThatThrowsGivesTheIconPathsIcon()
    {
        var plugin = new TT_Lab.Plugins.PluginInfo("tests.brokenicon", "Broken icon", "1.0.0", 1, string.Empty, TT_Lab.Plugins.PluginSource.Installed);
        using (TT_Lab.Plugins.ExtensionLedger.EnterScope(plugin))
        {
            AssetIcons.Register<Broken>(_ => throw new InvalidOperationException("No icon today"));
        }

        var errors = new List<string>();
        Action<string, Log.LogType> listener = (line, type) =>
        {
            if (type == Log.LogType.Error && line.Contains("tests.brokenicon"))
            {
                errors.Add(line);
            }
        };
        Log.LineWritten += listener;
        try
        {
            var gameObjectIcon = UiUtils.GetLabIcon(Path.GetFileNameWithoutExtension(new GameObject().IconPath));
            Assert.Same(gameObjectIcon, AssetIcons.Of(new Broken()));
            Assert.Same(gameObjectIcon, AssetIcons.Of(new Broken()));
        }
        finally
        {
            Log.LineWritten -= listener;
            TT_Lab.Plugins.ExtensionLedger.Revoke(plugin);
        }

        Assert.EndsWith("Broken icon (tests.brokenicon 1.0.0): the icon of Broken failed: No icon today", Assert.Single(errors));
    }
}
