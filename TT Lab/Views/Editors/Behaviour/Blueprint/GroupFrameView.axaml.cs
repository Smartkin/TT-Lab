using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class GroupFrameView : UserControl
{
    private GroupFrameViewModel? _frame;

    public GroupFrameView()
    {
        InitializeComponent();
        // Nodify's template sets its thumb's template as the part's own value, which no style of ours takes the place of
        Frame.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<Thumb>("PART_ResizeThumb") is { } thumb)
            {
                thumb.Template = (IControlTemplate)Resources["ResizeGrip"]!;
            }
        };
        Title.DoubleTapped += (_, _) => _frame?.StartRenaming();
        RenameBox.AddHandler(KeyDownEvent, OnRenameKeyDown, RoutingStrategies.Tunnel);
        RenameBox.LostFocus += (_, _) =>
        {
            if (_frame is { IsRenaming: true } frame)
            {
                frame.CommitRenaming();
            }
        };
    }

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_frame != null)
        {
            _frame.PropertyChanged -= OnFrameChanged;
        }

        _frame = DataContext as GroupFrameViewModel;
        if (_frame != null)
        {
            _frame.PropertyChanged += OnFrameChanged;
        }
    }

    // A frame the edit making it starts renaming is laid out once it's renaming already
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_frame is { IsRenaming: true })
        {
            FocusRenameBox();
        }
    }

    private void FocusRenameBox()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            RenameBox.Focus();
            RenameBox.SelectAll();
        });
    }

    private void OnFrameChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GroupFrameViewModel.IsRenaming) && _frame is { IsRenaming: true })
        {
            FocusRenameBox();
        }
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                _frame?.CommitRenaming();
                e.Handled = true;
                break;
            case Key.Escape:
                _frame?.CancelRenaming();
                e.Handled = true;
                break;
        }
    }
}
