using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using TT_Lab.Plugins;

namespace TT_Lab.Commands;

// A command of the shell's menus. Menu is the submenu's key (ShellMenus' constants; another key makes a menu of its own before Preferences),
// Group and Order its place there (see ShellMenus), Name the menu item's name, which code finds it by. HeaderOf, WhyDisabled and IsChecked
// are worked out as its submenu opens: a header, none when it can run, a reason shown as its tooltip (an empty reason when the menu says why
// already), a check mark
public sealed record MenuCommand(string Id, string Menu, string Header) : ICommandEntry<CommandContext>
{
    string ICommandEntry.Registry => nameof(ShellMenus);

    public string? Group { get; init; }

    public int Order { get; init; }

    public KeyGesture? Gesture { get; init; }

    public string? ToolTip { get; init; }

    public string? Name { get; init; }

    public Func<CommandContext, string>? HeaderOf { get; init; }

    public Func<CommandContext, string?>? WhyDisabled { get; init; }

    public Func<CommandContext, bool>? IsChecked { get; init; }

    public required Func<CommandContext, Task> Run { get; init; }
}

// The shell's menu commands. A submenu has its commands and the items its XAML places among them (ShellMenuPlacement) in groups with
// separators between them: the groups by the lowest Order of their entries (entries without a group last), an entry by its Order, then by
// when it was registered. A submenu without any is hidden (Edit until something goes there)
public static class ShellMenus
{
    public const string Project = "ProjectSubMenu";
    public const string Edit = "EditSubMenu";
    public const string Build = "BuildSubMenu";
    public const string Tools = "ToolsSubMenu";
    public const string Window = "WindowSubMenu";

    private static readonly CommandList<MenuCommand> Commands = new(nameof(ShellMenus), command => command.Id,
        command => $"{command.Menu.Replace("SubMenu", string.Empty)} > {command.Header}");

    // Shown shells follow what's added and taken out
    internal static event Action? Changed
    {
        add => Commands.Changed += value;
        remove => Commands.Changed -= value;
    }

    // Registered again, the last one is kept in the first one's place. A plugin's command is its own (its functions' plugin, else the one
    // whose entry point runs), it can't take an ID TT Lab or another plugin has
    public static void Add(MenuCommand command) => Add(command, ExtensionLedger.OwnerOf(command?.Run, command?.WhyDisabled, command?.HeaderOf, command?.IsChecked));

    internal static void Add(MenuCommand command, PluginInfo? owner, bool idKey = true)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Menu, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Header, nameof(command));
        ArgumentNullException.ThrowIfNull(command.Run, nameof(command));
        CommandSets.Ensure();
        Commands.Add(command, owner, idKey);
    }

    public static IReadOnlyList<MenuCommand> All
    {
        get
        {
            CommandSets.Ensure();
            return Commands.Entries;
        }
    }

    // Tests take what they registered out again
    internal static bool Remove(string id)
    {
        CommandSets.Ensure();
        return Commands.Remove(id);
    }
}

// Where an item of the shell's XAML goes: Menu on a submenu is the key its commands name, Group and Order on an item of one place it among
// them (the lists of recent projects and closed editors)
public sealed class ShellMenuPlacement
{
    public static readonly AttachedProperty<string?> MenuProperty = AvaloniaProperty.RegisterAttached<ShellMenuPlacement, MenuItem, string?>("Menu");
    public static readonly AttachedProperty<string?> GroupProperty = AvaloniaProperty.RegisterAttached<ShellMenuPlacement, Control, string?>("Group");
    public static readonly AttachedProperty<int> OrderProperty = AvaloniaProperty.RegisterAttached<ShellMenuPlacement, Control, int>("Order");

    private ShellMenuPlacement()
    {
    }

    public static string? GetMenu(MenuItem item) => item.GetValue(MenuProperty);

    public static void SetMenu(MenuItem item, string? value) => item.SetValue(MenuProperty, value);

    public static string? GetGroup(Control item) => item.GetValue(GroupProperty);

    public static void SetGroup(Control item, string? value) => item.SetValue(GroupProperty, value);

    public static int GetOrder(Control item) => item.GetValue(OrderProperty);

    public static void SetOrder(Control item, int value) => item.SetValue(OrderProperty, value);
}
