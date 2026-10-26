using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class CanvasNoteView : UserControl
{
    private CanvasNoteViewModel? _note;

    public CanvasNoteView()
    {
        InitializeComponent();
        Text.DoubleTapped += (_, _) => _note?.StartEditing();
        EditBox.AddHandler(KeyDownEvent, OnEditKeyDown, RoutingStrategies.Tunnel);
        EditBox.LostFocus += (_, _) => _note?.CommitEditing();
    }

    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_note != null)
        {
            _note.PropertyChanged -= OnNoteChanged;
        }

        _note = DataContext as CanvasNoteViewModel;
        if (_note != null)
        {
            _note.PropertyChanged += OnNoteChanged;
        }
    }

    // A note the edit making it starts editing is laid out once it's editing already
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_note is { IsEditing: true })
        {
            FocusEditBox();
        }
    }

    private void FocusEditBox()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            EditBox.Focus();
            EditBox.SelectAll();
        });
    }

    private void OnNoteChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CanvasNoteViewModel.IsEditing) && _note is { IsEditing: true })
        {
            FocusEditBox();
        }
    }

    private void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _note?.CancelEditing();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _note?.CommitEditing();
            e.Handled = true;
        }
    }
}
