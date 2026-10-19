using System.Text;
using Avalonia;
using Avalonia.Controls;
using TT_Lab.ViewModels;

namespace TT_Lab.Tests.Commands;

// A menu's entries as lines: their headers (an unavailable entry's header and reason joined), names, gestures, tooltips, check marks and
// whether they're enabled
internal static class MenuLines
{
    // The menu's items shown, every one with the items of its submenu opened as the user opens it
    public static List<string> OfMenu(Menu menu)
    {
        var lines = new List<string>();
        foreach (var top in menu.Items.OfType<MenuItem>().Where(item => item.IsVisible))
        {
            lines.Add(Of(top));
            if (top.ItemsSource != null || top.Items.Count == 0)
            {
                continue;
            }

            top.IsSubMenuOpen = true;
            lines.AddRange(top.Items.Where(child => child is not Visual { IsVisible: false }).Select(child => "  " + Of(child!)));
            top.IsSubMenuOpen = false;
        }

        return lines;
    }

    public static string Of(object item) => item switch
    {
        Separator => "---",
        MenuItem menuItem => Of(menuItem),
        _ => $"? {item.GetType().Name}",
    };

    private static string Of(MenuItem item)
    {
        var text = new StringBuilder(TextOf(item.Header));
        if (!string.IsNullOrEmpty(item.Name))
        {
            text.Append(" name=").Append(item.Name);
        }

        if (item.InputGesture is { } gesture)
        {
            text.Append(" gesture=").Append(gesture);
        }

        if (HotKeyManager.GetHotKey(item) is { } hotKey)
        {
            text.Append(" hotkey=").Append(hotKey);
        }

        if (ToolTip.GetTip(item) is { } tip)
        {
            text.Append(" tip=\"").Append(TextOf(tip)).Append('"');
        }

        if (item.ToggleType != MenuItemToggleType.None)
        {
            text.Append(" toggle=").Append(item.ToggleType).Append(item.IsChecked ? " checked" : " unchecked");
        }

        // Lists of what was opened before (recent projects, closed editors) have their items and their enabled state of the preferences
        if (item.ItemsSource != null)
        {
            text.Append(" list");
        }
        else if (!item.IsEnabled || item.Command?.CanExecute(item.CommandParameter) == false)
        {
            text.Append(" disabled");
        }

        return text.ToString();
    }

    public static string Of(ViewportMenuEntry entry)
    {
        if (entry.IsSeparator)
        {
            return "---";
        }

        var text = new StringBuilder(entry.Header);
        if (entry.Reason != null)
        {
            text.Append(" | ").Append(entry.Reason);
        }

        if (entry.ToolTip != null)
        {
            text.Append(" tip=\"").Append(entry.ToolTip).Append('"');
        }

        if (entry.IsChecked is { } isChecked)
        {
            text.Append(isChecked ? " checked" : " unchecked");
        }

        if (!entry.IsEnabled || entry.Action == null)
        {
            text.Append(" disabled");
        }

        return text.ToString();
    }

    private static string TextOf(object? content) => content switch
    {
        null => string.Empty,
        string text => text,
        TextBlock block => block.Text ?? string.Empty,
        Panel panel => string.Join(" | ", panel.Children.Select(TextOf)),
        _ => content.ToString() ?? string.Empty,
    };
}

// A snapshot file of TT Lab.Tests/Commands/Snapshots, written again with UPDATE_SNAPSHOTS=1
internal static class Snapshot
{
    public static void Check(string name, IReadOnlyList<string> lines)
    {
        var path = PathOf(name);
        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }

        Assert.True(File.Exists(path), $"{name} has no snapshot yet, UPDATE_SNAPSHOTS=1 writes it");
        var expected = File.ReadAllText(path).ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        if (expected.SequenceEqual(lines))
        {
            return;
        }

        var first = expected.Zip(lines).TakeWhile(pair => pair.First == pair.Second).Count();
        Assert.Fail($"The menus aren't {name}'s (UPDATE_SNAPSHOTS=1 writes it again), from line {first + 1} on:\n" +
                    $"snapshot: {string.Join("\n          ", expected.Skip(first).Take(8))}\n" +
                    $"now:      {string.Join("\n          ", lines.Skip(first).Take(8))}");
    }

    private static string PathOf(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "TT Lab.sln")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, "TT Lab.Tests", "Commands", "Snapshots", name);
    }
}
