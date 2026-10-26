using Avalonia.Controls;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Composite;
using TT_Lab.Views;

namespace TT_Lab.Tests.Support;

/// <summary>
/// TT Lab's editors as the app has them, where the core finds them: the core's editor host (CoreWiring's EditorsHost) asks the service locator
/// for the EditorsViewModel on every call and finds none in a test that doesn't register one. Disposing it takes them out again
/// </summary>
internal sealed class TestEditors : IDisposable
{
    private readonly Window? _window;

    // The resources' panel shown in a window unless what's opened draws in a viewport (a material's preview): the tests have no GL
    public TestEditors(bool showsPanel = true)
    {
        Editors = new EditorsViewModel(new ScenesEditorsViewModel(), new ResourcesEditorsViewModel(), Locator.Current.GetService<ProjectManager>()!);
        Locator.CurrentMutable.RegisterConstant(Editors);
        if (!showsPanel)
        {
            return;
        }

        _window = new Window { Content = new EditorsViewerView { DataContext = Editors.ResourcesEditorsViewModel }, Width = 1200, Height = 800 };
        _window.Show();
    }

    public EditorsViewModel Editors { get; }

    public IEnumerable<TabbedEditorViewModel> Tabs => Editors.ResourcesEditorsViewModel.Tabs;

    public async Task<TabbedEditorViewModel> Open(IAsset asset)
    {
        Editors.OpenEditor(asset);
        var tab = Tabs.Single(tab => tab.EditableResource == asset.URI);
        await WaitUntil(() => tab.IsLoaded);
        Assert.True(tab.IsLoaded);
        return tab;
    }

    public static async Task WaitUntil(Func<bool> condition, int milliseconds = 5000)
    {
        for (var waited = 0; waited < milliseconds && !condition(); waited += 20)
        {
            await Task.Delay(20);
        }
    }

    public void Dispose()
    {
        _window?.Close();
        Locator.CurrentMutable.UnregisterAll<EditorsViewModel>();
    }
}
