using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TT_Lab.Plugins;
using TT_Lab.ViewModels;

namespace TT_Lab.Commands;

// A registry's entries by their IDs, in the order they were registered: the same ID again takes the first one's place. Read while others
// may be registering, so the list is replaced whole. Every entry is claimed in the extension ledger under the registry's name: a plugin can't
// take an ID TT Lab or another plugin has, and what a plugin registered is taken back with it (Revoke)
internal sealed class CommandList<T> where T : class
{
    private readonly object _lock = new();
    private readonly string _registry;
    private readonly Func<T, string> _idOf;
    private readonly Func<T, string> _displayOf;
    private volatile T[] _entries = [];

    public CommandList(string registry, Func<T, string> idOf, Func<T, string> displayOf)
    {
        _registry = registry;
        _idOf = idOf;
        _displayOf = displayOf;
        ExtensionLedger.AddRegistry(registry, id => Remove((string)id));
    }

    public event Action? Changed;

    public IReadOnlyList<T> Entries => _entries;

    // False when the ledger refused it to the owner. An ID made of another (a panel's Window menu entry) needn't start with the plugin's ID
    public bool Add(T entry, PluginInfo? owner, bool idKey = true)
    {
        if (!ExtensionLedger.Claim(_registry, _idOf(entry), owner, _displayOf(entry), idKey))
        {
            return false;
        }

        lock (_lock)
        {
            var entries = _entries.ToList();
            var index = entries.FindIndex(registered => _idOf(registered) == _idOf(entry));
            Debug.Assert(index < 0 || owner != null, $"{_idOf(entry)} is registered twice, the last one is kept");
            if (index >= 0)
            {
                entries[index] = entry;
            }
            else
            {
                entries.Add(entry);
            }

            _entries = entries.ToArray();
        }

        Changed?.Invoke();
        return true;
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            var entries = _entries.Where(entry => _idOf(entry) != id).ToArray();
            if (entries.Length == _entries.Length)
            {
                return false;
            }

            _entries = entries;
        }

        ExtensionLedger.Release(_registry, id);
        Changed?.Invoke();
        return true;
    }
}

// Where an entry of any registry goes in its menu (ShellMenus, AssetCommands, PropertyCommands, ViewportCommands), and its ID in that registry,
// which the extension ledger knows its plugin by
internal interface ICommandEntry
{
    string Id { get; }

    // The registry's name in the extension ledger
    string Registry { get; }

    string Header { get; }

    string? Group { get; }

    int Order { get; }

    string? ToolTip { get; }
}

// What every registry's entry has, worked out the same way wherever it shows (CommandMenus): its header, whether it can run and its check
// mark as its menu opens, and its work
internal interface ICommandEntry<TContext> : ICommandEntry
{
    Func<TContext, string>? HeaderOf { get; }

    Func<TContext, string?>? WhyDisabled { get; }

    Func<TContext, bool>? IsChecked { get; }

    Func<TContext, Task> Run { get; }
}

// What the registries' menus have in common: their order, their entries worked out as the menu opens and run when picked, their
// unavailable entries
internal static class CommandMenus
{
    // In their menu's order: grouped, the groups by the lowest Order of their entries (the one of entries without a group last), an entry by
    // its Order, then by where it is in the list (the order it was registered in)
    public static List<List<T>> Arrange<T>(IReadOnlyList<T> entries, Func<T, string?> groupOf, Func<T, int> orderOf)
    {
        return entries.Select((entry, index) => (Entry: entry, Group: groupOf(entry), Order: orderOf(entry), Index: index))
            .GroupBy(entry => entry.Group)
            .OrderBy(group => group.Key == null ? 1 : 0)
            .ThenBy(group => group.Min(entry => entry.Order))
            .ThenBy(group => group.Min(entry => entry.Index))
            .Select(group => group.OrderBy(entry => entry.Order).ThenBy(entry => entry.Index).Select(entry => entry.Entry).ToList())
            .ToList();
    }

    // The entries offered as a menu's items, a separator between their groups
    public static List<TItem> Grouped<TCommand, TItem>(IReadOnlyList<TCommand> offered, Func<TCommand, TItem> itemOf, Func<TItem> separator)
        where TCommand : ICommandEntry
    {
        var items = new List<TItem>();
        foreach (var group in Arrange(offered, command => command.Group, command => command.Order))
        {
            if (items.Count > 0)
            {
                items.Add(separator());
            }

            items.AddRange(group.Select(itemOf));
        }

        return items;
    }

    // Whether the command is offered where the context is: one whose AppliesTo throws isn't
    public static bool Applies<TContext>(ICommandEntry command, Func<TContext, bool>? appliesTo, TContext context, string? to = null) =>
        appliesTo == null || Evaluate(command, "AppliesTo", () => appliesTo(context), false,
            to == null ? $"Asking whether {command.Header} applies" : $"Asking whether {command.Header} applies to {to}");

    public static string HeaderOf<TContext>(ICommandEntry<TContext> command, TContext context) =>
        command.HeaderOf == null ? command.Header : Evaluate(command, nameof(command.HeaderOf), () => command.HeaderOf(context), command.Header, $"Naming {command.Header}");

    // None when it can run, a reason when it can't (empty when its header or its menu says why)
    public static string? WhyDisabled<TContext>(ICommandEntry<TContext> command, TContext context) =>
        command.WhyDisabled == null
            ? null
            : Evaluate(command, nameof(command.WhyDisabled), () => command.WhyDisabled(context), string.Empty, $"Asking whether {command.Header} can run");

    public static bool? IsChecked<TContext>(ICommandEntry<TContext> command, TContext context) =>
        command.IsChecked == null
            ? null
            : Evaluate(command, nameof(command.IsChecked), () => command.IsChecked(context), false, $"Asking whether {command.Header} is checked");

    // Picked, or its hot key pressed, an entry asks again whether it can run: what it goes by may have changed since its menu opened, and a
    // hot key goes by no menu. A plugin's work failing is logged naming the plugin, every time it does
    public static void RunIfAble<TContext>(ICommandEntry<TContext> command, TContext context)
    {
        if (WhyDisabled(command, context) != null)
        {
            return;
        }

        Start(() => command.Run(context), OwnerOf(command) is { } owner ? $"{owner}: {command.Header}" : command.Header);
    }

    // The plugin that registered the entry, none for TT Lab's
    private static PluginInfo? OwnerOf(ICommandEntry command) => ExtensionLedger.OwnerOfKey(command.Registry, command.Id);

    // A plugin's function failing is logged once naming the plugin and its entry (PluginCallbacks), TT Lab's every time it does
    private static TResult Evaluate<TResult>(ICommandEntry command, string function, Func<TResult> call, TResult whenItFails, string what) =>
        OwnerOf(command) is { } owner
            ? PluginCallbacks.Call(owner, $"{command.Header}'s {function}", call, () => whenItFails)
            : Evaluate(call, whenItFails, what);

    // A menu entry running the command, grayed out with the reason under its header while it can't run (an empty reason grays it out with
    // nothing more to say: its header or its menu says why)
    public static MenuItem ItemOf<TContext>(ICommandEntry<TContext> command, TContext context)
    {
        var header = HeaderOf(command, context);
        var whyDisabled = WhyDisabled(command, context);
        var item = new MenuItem
        {
            Header = string.IsNullOrEmpty(whyDisabled) ? header : Unavailable(header, whyDisabled),
            IsEnabled = whyDisabled == null,
            Command = new RunCommand(() => RunIfAble(command, context)),
        };
        if (command.ToolTip != null)
        {
            ToolTip.SetTip(item, command.ToolTip);
        }

        if (IsChecked(command, context) is { } check)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = check;
        }

        return item;
    }

    // The command as an entry of the scene's or Chunk Resources' menu
    public static ViewportMenuEntry EntryOf<TContext>(ICommandEntry<TContext> command, TContext context)
    {
        var whyDisabled = WhyDisabled(command, context);
        return new ViewportMenuEntry(HeaderOf(command, context), () => RunIfAble(command, context), whyDisabled == null)
        {
            Reason = string.IsNullOrEmpty(whyDisabled) ? null : whyDisabled,
            ToolTip = command.ToolTip,
            IsChecked = IsChecked(command, context),
        };
    }

    // The scene's and Chunk Resources' entries as menu items
    public static List<Control> ItemsOf(IEnumerable<ViewportMenuEntry> entries)
    {
        var items = new List<Control>();
        foreach (var entry in entries)
        {
            if (entry.IsSeparator)
            {
                items.Add(new Separator());
                continue;
            }

            var action = entry.Action;
            var item = new MenuItem
            {
                Header = string.IsNullOrEmpty(entry.Reason) ? entry.Header : Unavailable(entry.Header, entry.Reason),
                IsEnabled = entry.IsEnabled && action != null,
                Command = action == null ? null : new RunCommand(() => Start(() =>
                {
                    action();
                    return Task.CompletedTask;
                }, entry.Header)),
            };
            if (entry.ToolTip != null)
            {
                ToolTip.SetTip(item, entry.ToolTip);
            }

            if (entry.IsChecked is { } check)
            {
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = check;
            }

            items.Add(item);
        }

        return items;
    }

    // The header of an entry that can't be used now, with the reason in small italics under it
    public static StackPanel Unavailable(string header, string reason)
    {
        return new StackPanel
        {
            Orientation = Orientation.Vertical,
            Children =
            {
                new TextBlock { Text = header },
                new TextBlock { Text = reason, FontStyle = FontStyle.Italic, FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 },
            },
        };
    }

    // Runs a command's work from a menu, what it throws logged with what failed: a menu has no one to hand it to
    public static async void Start(Func<Task> run, string what)
    {
        try
        {
            await run();
        }
        catch (Exception exception)
        {
            Log.WriteLine($"{what} failed: {exception.Message}", Log.LogType.Error);
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
        }
    }

    // What a registry's function gives, or what it gives when it throws: a bug costs its own entry, not the menu (TT Lab's, a plugin's go
    // through PluginCallbacks)
    public static TResult Evaluate<TResult>(Func<TResult> function, TResult whenItFails, string what)
    {
        try
        {
            return function();
        }
        catch (Exception exception)
        {
            Log.WriteLine($"{what} failed: {exception.Message}", Log.LogType.Warning);
            return whenItFails;
        }
    }
}

// A menu entry's command. It can always execute: an entry's enabled state is worked out as its menu opens, and what it runs asks whether it
// can run now (CommandMenus.RunIfAble). A command that could not execute while a menu was closed would keep its hot key off until the menu
// was opened again (Avalonia asks only while it's open)
internal sealed class RunCommand(Action execute) : System.Windows.Input.ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => execute();
}
