using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace TT_Lab.Commands;

// Puts the registered shell commands into the shell's menu: every submenu its XAML keys (ShellMenuPlacement.Menu) gets its commands and keeps
// the items the XAML placed among them, commands of another key get a menu of their own before the first item that isn't such a submenu
// (Preferences). Gestures go through the HotKeyManager, enabled states and check marks are worked out as a submenu opens and put back once
// it closes, so a hot key asks the command itself
internal sealed class ShellMenuRenderer : IDisposable
{
    private readonly Menu _menu;
    private readonly MenuNames? _names;
    private readonly Func<CommandContext> _context;
    private readonly Dictionary<string, MenuItem> _submenus = new(StringComparer.Ordinal);
    private readonly Dictionary<MenuItem, List<Control>> _placed = [];
    private readonly Dictionary<string, MenuItem> _made = new(StringComparer.Ordinal);
    private readonly Dictionary<MenuItem, MenuCommand> _commandOf = [];
    private bool _following;

    public ShellMenuRenderer(Menu menu, MenuNames? names, Func<CommandContext> context)
    {
        _menu = menu;
        _names = names;
        _context = context;
        foreach (var submenu in menu.Items.OfType<MenuItem>())
        {
            if (ShellMenuPlacement.GetMenu(submenu) is not { } key)
            {
                continue;
            }

            _submenus[key] = submenu;
            _placed[submenu] = submenu.Items.OfType<Control>().ToList();
            Watch(submenu);
        }

        Render();
    }

    // Follows what's registered and taken out while the shell shows. Only then: the registries are static, and a shell they kept would live as
    // long as the process
    public void Follow()
    {
        if (_following)
        {
            return;
        }

        _following = true;
        ShellMenus.Changed += CommandsChanged;
        Render();
    }

    public void Dispose()
    {
        if (!_following)
        {
            return;
        }

        _following = false;
        ShellMenus.Changed -= CommandsChanged;
    }

    private void CommandsChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_following)
            {
                Render();
            }
        });
    }

    public void Render()
    {
        var commands = ShellMenus.All;
        foreach (var (key, submenu) in _submenus)
        {
            Fill(submenu, commands.Where(command => command.Menu == key).ToList(), _placed[submenu]);
        }

        var otherKeys = commands.Select(command => command.Menu).Where(key => !_submenus.ContainsKey(key)).Distinct().ToList();
        foreach (var gone in _made.Keys.Except(otherKeys).ToList())
        {
            Fill(_made[gone], [], []);
            _menu.Items.Remove(_made[gone]);
            _made.Remove(gone);
        }

        foreach (var key in otherKeys)
        {
            if (!_made.TryGetValue(key, out var submenu))
            {
                submenu = new MenuItem { Header = key };
                Watch(submenu);
                _menu.Items.Insert(PlaceOfOtherMenus(), submenu);
                _made[key] = submenu;
            }

            Fill(submenu, commands.Where(command => command.Menu == key).ToList(), []);
        }

        _names?.Name(_commandOf.Keys.Where(item => item.Name != null).Select(item => (item.Name!, (object)item)));
    }

    // After the submenus of commands, before Preferences
    private int PlaceOfOtherMenus()
    {
        var items = _menu.Items.ToList();
        var last = items.FindLastIndex(item => item is MenuItem submenu && (_placed.ContainsKey(submenu) || _made.ContainsValue(submenu)));
        return last + 1;
    }

    private void Fill(MenuItem submenu, IReadOnlyList<MenuCommand> commands, IReadOnlyList<Control> placed)
    {
        foreach (var old in submenu.Items.OfType<MenuItem>().Where(_commandOf.ContainsKey).ToList())
        {
            _commandOf.Remove(old);
        }

        // The XAML's items before the commands of the same place
        var entries = placed.Select(item => (Item: item, Group: ShellMenuPlacement.GetGroup(item), Order: ShellMenuPlacement.GetOrder(item)))
            .Concat(commands.Select(command => (Item: (Control)Make(command), command.Group, command.Order)))
            .ToList();
        submenu.Items.Clear();
        foreach (var group in CommandMenus.Arrange(entries, entry => entry.Group, entry => entry.Order))
        {
            if (submenu.Items.Count > 0)
            {
                submenu.Items.Add(new Separator());
            }

            foreach (var entry in group)
            {
                submenu.Items.Add(entry.Item);
            }
        }

        submenu.IsVisible = submenu.Items.Count > 0;
    }

    private MenuItem Make(MenuCommand command)
    {
        var item = new MenuItem
        {
            Header = command.Header,
            Command = new RunCommand(() => command.Run(_context()), command.WhyDisabled == null ? null : () => command.WhyDisabled(_context()), command.Header),
        };
        if (command.Name is { } name)
        {
            item.Name = name;
        }

        if (command.Gesture is { } gesture)
        {
            item.InputGesture = gesture;
            HotKeyManager.SetHotKey(item, gesture);
        }

        if (command.ToolTip != null)
        {
            ToolTip.SetTip(item, command.ToolTip);
        }

        if (command.IsChecked != null)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
        }

        _commandOf[item] = command;
        return item;
    }

    private void Watch(MenuItem submenu)
    {
        submenu.SubmenuOpened += SubmenuOpened;
        submenu.PropertyChanged += SubmenuPropertyChanged;
    }

    private void SubmenuOpened(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem submenu || !ReferenceEquals(e.Source, submenu))
        {
            return;
        }

        var context = _context();
        foreach (var item in submenu.Items.OfType<MenuItem>())
        {
            if (!_commandOf.TryGetValue(item, out var command))
            {
                continue;
            }

            var whyNot = command.WhyDisabled == null ? null : CommandMenus.Evaluate(() => command.WhyDisabled(context), string.Empty, $"Asking whether {command.Header} can run");
            item.IsEnabled = whyNot == null;
            ToolTip.SetTip(item, string.IsNullOrEmpty(whyNot) ? command.ToolTip : whyNot);
            ToolTip.SetShowOnDisabled(item, !string.IsNullOrEmpty(whyNot));
            if (command.IsChecked != null)
            {
                item.IsChecked = CommandMenus.Evaluate(() => command.IsChecked(context), false, $"Asking whether {command.Header} is checked");
            }
        }
    }

    // Closed, the entries are enabled again: a hot key asks the command whether it can run when it's pressed
    private void SubmenuPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != MenuItem.IsSubMenuOpenProperty || e.NewValue is not false || sender is not MenuItem submenu)
        {
            return;
        }

        foreach (var item in submenu.Items.OfType<MenuItem>())
        {
            if (!_commandOf.TryGetValue(item, out var command))
            {
                continue;
            }

            item.IsEnabled = true;
            ToolTip.SetTip(item, command.ToolTip);
            ToolTip.SetShowOnDisabled(item, false);
        }
    }
}

// The names of the shell's commands' menu items, which code and tests find them by (Locate in Project Tree's). XAML completes a window's
// name scope once it's loaded, so its names (the logical tree's elements the scope finds) are kept and the window gets a scope of them and
// the items' names whenever the items change. INameScope can't be implemented outside Avalonia
internal sealed class MenuNames
{
    private readonly StyledElement _window;
    private readonly Dictionary<string, object> _loaded = new(StringComparer.Ordinal);

    public MenuNames(StyledElement window)
    {
        _window = window;
        if (NameScope.GetNameScope(window) is not { } loaded)
        {
            return;
        }

        foreach (var element in window.GetSelfAndLogicalDescendants().OfType<StyledElement>())
        {
            if (element.Name is { } name && !_loaded.ContainsKey(name) && ReferenceEquals(loaded.Find(name), element))
            {
                _loaded[name] = element;
            }
        }
    }

    // A name the XAML has stays its element's
    public void Name(IEnumerable<(string Name, object Element)> items)
    {
        var scope = new NameScope();
        foreach (var (name, element) in _loaded)
        {
            scope.Register(name, element);
        }

        foreach (var (name, element) in items)
        {
            if (scope.Find(name) == null)
            {
                scope.Register(name, element);
            }
        }

        scope.Complete();
        NameScope.SetNameScope(_window, scope);
    }
}
