using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

public partial class CommandListView : UserControl
{
    public CommandListView()
    {
        InitializeComponent();
        AsTextButton.Click += (_, _) =>
        {
            List?.EditAsText();
            Dispatcher.UIThread.Post(TextField.FocusText);
        };
        CommitTextButton.Click += (_, _) => List?.CommitText();
        BackButton.Click += (_, _) => List?.StopEditingAsText();
    }

    private CommandListViewModel? List => DataContext as CommandListViewModel;

    // The command opened on has the focus once the flyout's laid out, the new command's line for none
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (List is not { } list)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            var line = list.Focus is { } index
                ? Commands.GetVisualDescendants().OfType<CommandEditorView>().FirstOrDefault(view => view.DataContext is CommandEditorViewModel { Index: var at } && at == index)
                : null;
            (line ?? NewCommandLine).Field.FocusText();
        }, DispatcherPriority.Loaded);
    }
}
