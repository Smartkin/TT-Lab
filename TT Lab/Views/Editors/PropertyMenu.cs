using System.Collections.Generic;
using Avalonia.Controls;
using TT_Lab.Commands;
using TT_Lab.ViewModels.Editors;

namespace TT_Lab.Views.Editors;

/// <summary>
/// Right clicking a property's name opens the property commands (PropertyCommands): copying its values and everything under them or pasting
/// copied ones (grayed out with the reason when they can't go there), in a chunk's view of a shared asset what can be done with the chunk's
/// own value (PropertyMenuCommands), then what's added after them
/// </summary>
/// <remarks>
/// Made when asked for, documents have thousands of editors
/// </remarks>
internal static class PropertyMenu
{
    public static void Show(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: DocumentNodeViewModel node } caption)
        {
            return;
        }

        e.Handled = true;
        Open(caption, node);
    }

    // The clipboard is read first, whether the values can be pasted shows when the menu opens
    private static async void Open(Control caption, DocumentNodeViewModel node)
    {
        var whyNot = await node.WhyValuesCantBePastedAsync();
        new ContextMenu { ItemsSource = Items(node, whyNot) }.Open(caption);
    }

    /// <param name="whyNot">Why the clipboard's values can't be pasted into the node, none when they can</param>
    internal static List<object> Items(DocumentNodeViewModel node, string? whyNot)
    {
        return PropertyCommands.MenuItemsFor(new PropertyCommandContext(node, whyNot));
    }
}
