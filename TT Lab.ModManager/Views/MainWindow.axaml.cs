using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TT_Lab.ModManager.ViewModels;

namespace TT_Lab.ModManager.Views;

internal partial class MainWindow : Window
{
    private static readonly DataFormat<string> DraggedMod = DataFormat.CreateStringApplicationFormat("TTLabModId");

    private Point? _pressed;

    public MainWindow()
    {
        InitializeComponent();
        // Back from converting the game into the PC port's folder
        Activated += (_, _) => ViewModel?.Install.LookAtOutput();
        LoadOrderList.AddHandler(PointerPressedEvent, OnLoadOrderPressed, RoutingStrategies.Tunnel);
        LoadOrderList.AddHandler(PointerMovedEvent, OnLoadOrderMoved, RoutingStrategies.Tunnel);
        LoadOrderList.AddHandler(PointerReleasedEvent, (_, _) => _pressed = null, RoutingStrategies.Tunnel);
        LoadOrderList.AddHandler(DragDrop.DragOverEvent, OnLoadOrderDragOver);
        LoadOrderList.AddHandler(DragDrop.DropEvent, OnLoadOrderDrop);
    }

    // Closed while an install runs it stays until that stopped: gone, the program would end with the install's files half made
    public void Attach(MainViewModel main)
    {
        DataContext = main;
        Closing += (_, closing) => closing.Cancel = main.Install.StopToClose();
        main.Install.Stopped += Close;
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void OnLoadOrderPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressed = e.GetCurrentPoint(LoadOrderList).Properties.IsLeftButtonPressed ? e.GetPosition(LoadOrderList) : null;
    }

    // A mod of the load order dragged once the pointer went a few pixels from where it was pressed
    private async void OnLoadOrderMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } pressed || ItemAt(e.GetPosition(LoadOrderList)) is not { } item)
        {
            return;
        }

        var moved = e.GetPosition(LoadOrderList) - pressed;
        if (System.Math.Abs(moved.X) + System.Math.Abs(moved.Y) < 6)
        {
            return;
        }

        _pressed = null;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(DraggedMod, item.Id));
        await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
    }

    private void OnLoadOrderDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DraggedMod) ? DragDropEffects.Move : DragDropEffects.None;
    }

    // Dropped above the middle of a row it goes before the row, else after it; LoadOrder.Move snaps it below what it depends on
    private void OnLoadOrderDrop(object? sender, DragEventArgs e)
    {
        if (ViewModel is not { } main || e.DataTransfer.TryGetValue(DraggedMod) is not { } id)
        {
            return;
        }

        var items = main.LoadOrder.Items;
        var from = items.Select(item => item.Id).ToList().IndexOf(id);
        var target = items.Count;
        var position = e.GetPosition(LoadOrderList);
        for (var index = 0; index < items.Count; index++)
        {
            if (LoadOrderList.ContainerFromIndex(index) is not Control container || container.TranslatePoint(new Point(0, 0), LoadOrderList) is not { } top)
            {
                continue;
            }

            if (position.Y < top.Y + container.Bounds.Height / 2)
            {
                target = index;
                break;
            }
        }

        // The places counted without the mod moved
        if (from >= 0 && from < target)
        {
            target--;
        }

        main.LoadOrder.Move(id, target);
    }

    private LoadOrderItem? ItemAt(Point position)
    {
        return (LoadOrderList.InputHitTest(position) as Visual)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault()?.DataContext as LoadOrderItem;
    }
}
