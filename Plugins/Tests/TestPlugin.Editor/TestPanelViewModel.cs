using Dock.Model.ReactiveUI.Controls;

namespace TestPlugin.Editor;

// A plugin's panel: a singleton of TT Lab's container, shown by its own view
public sealed class TestPanelViewModel : Document
{
    public TestPanelViewModel()
    {
        Id = TestEditor.Panel;
        Title = "Test Panel";
    }

    public string Greeting => "Hello from the test plugin's panel";
}
