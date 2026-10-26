using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nodify;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// A behaviour graph's blueprint on Nodify's canvas: pan and zoom, pick and drag cards, frames and notes, wire a row's pin to a card
/// </summary>
public partial class BlueprintView : UserControl
{
    private BlueprintViewModel? _canvas;

    public BlueprintView()
    {
        InitializeComponent();
        Minimap.Zoom += OnMinimapZoom;
        // The canvas's keys (Fit, Home) reach it once a click anywhere in it gave it the focus
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, true);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_canvas != null)
        {
            _canvas.FitRequested -= OnFitRequested;
            _canvas.BringIntoViewRequested -= OnBringIntoViewRequested;
        }

        _canvas = DataContext as BlueprintViewModel;
        if (_canvas != null)
        {
            _canvas.FitRequested += OnFitRequested;
            _canvas.BringIntoViewRequested += OnBringIntoViewRequested;
        }
    }

    private void OnFitRequested() => Editor.FitToScreen();

    private void OnBringIntoViewRequested(Rect area) => Editor.BringIntoView(area);

    private void OnMinimapZoom(object sender, ZoomEventArgs e) => Editor.ZoomAtPosition(e.Zoom, e.Location);

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsKeyboardFocusWithin)
        {
            Focus();
        }
    }
}
