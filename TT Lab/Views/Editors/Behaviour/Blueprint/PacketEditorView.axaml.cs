using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class PacketEditorView : UserControl
{
    public PacketEditorView()
    {
        InitializeComponent();
        CopyForThisState.Click += (_, _) => Editor?.CopyForThisState();
        AddData.Click += (_, _) =>
        {
            if (NewData.SelectedItem is string name)
            {
                Editor?.AddData(name);
            }
        };
        // A data value is committed with Enter or once it's left, its X takes it out
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(LostFocusEvent, OnLostFocus, RoutingStrategies.Bubble);
        AddHandler(Button.ClickEvent, OnClick, RoutingStrategies.Bubble);
    }

    private PacketEditorViewModel? Editor => DataContext as PacketEditorViewModel;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.Source is TextBox { DataContext: PacketDataViewModel data } box && box.Classes.Contains("packetData"))
        {
            Commit(box, data);
            e.Handled = true;
        }
    }

    private void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox { DataContext: PacketDataViewModel data } box && box.Classes.Contains("packetData"))
        {
            Commit(box, data);
        }
    }

    // The box shows the packet's value after it: a value refused leaves the one the binding last gave, which it doesn't give again
    private static void Commit(TextBox box, PacketDataViewModel data)
    {
        data.Commit(box.Text);
        box.SetCurrentValue(TextBox.TextProperty, data.Value);
    }

    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button { DataContext: PacketDataViewModel data } button && button.Classes.Contains("removeData"))
        {
            data.Remove();
            e.Handled = true;
        }
    }
}
