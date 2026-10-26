using System;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class CommandListView : UserControl
{
    private CommandListViewModel? _list;
    // The command line the focus was on last, whose view goes when its command is dragged or taken out
    private CommandEditorViewModel? _focused;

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
        // AvaloniaEdit's text area handles its GotFocus
        Commands.AddHandler(GotFocusEvent, (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<CommandEditorView>(true)?.DataContext is CommandEditorViewModel line)
            {
                _focused = line;
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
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
            var line = list.Focus is { } index ? LineOf(list.Commands.ElementAtOrDefault(index)) : null;
            (line ?? NewCommandLine).Field.FocusText();
        }, DispatcherPriority.Loaded);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_list != null)
        {
            _list.Commands.CollectionChanged -= OnCommandsChanged;
        }

        _list = List;
        _focused = null;
        if (_list != null)
        {
            _list.Commands.CollectionChanged += OnCommandsChanged;
        }
    }

    // A line's view goes with its command taken out or dragged, and the focus with it: it goes to the line of the command when it's still
    // there, else to the line now in its place, the new command's past the last
    private void OnCommandsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_focused is not { } focused || e.Action is not (NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Move))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (List is not { } list || TopLevel.GetTopLevel(this)?.FocusManager is not { } focus || focus.GetFocusedElement() != null)
            {
                return;
            }

            var line = list.Commands.Contains(focused) ? focused : list.Commands.ElementAtOrDefault(focused.Index);
            (LineOf(line) ?? NewCommandLine).Field.FocusText();
        }, DispatcherPriority.Background);
    }

    private CommandEditorView? LineOf(CommandEditorViewModel? command) =>
        command == null ? null : Commands.GetVisualDescendants().OfType<CommandEditorView>().FirstOrDefault(view => view.DataContext == command);
}
