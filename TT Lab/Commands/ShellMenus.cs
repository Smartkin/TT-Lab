using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using TT_Lab.Plugins;

namespace TT_Lab.Commands;

/// <summary>
/// A command of the shell's menus (<see cref="ShellMenus.Add(MenuCommand)"/>): its submenu (<see cref="Menu"/>), its place there, its hot key
/// </summary>
/// <remarks>
/// Its functions run on the UI thread with a <see cref="CommandContext"/>: <see cref="HeaderOf"/>, <see cref="WhyDisabled"/> and
/// <see cref="IsChecked"/> as its submenu opens (keep them quick), <see cref="Run"/> when it's picked or its hot key is pressed, once
/// <see cref="WhyDisabled"/> said it can run. What a plugin's function throws is logged once naming the plugin.
/// </remarks>
/// <example>
/// The sample plugin's Tools > Notes:
/// <code>
/// ShellMenus.Add(new MenuCommand("smartkin.notes/show", ShellMenus.Tools, "Notes")
/// {
///     Gesture = new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Alt),
///     ToolTip = "The open project's notes, in the Notes panel",
///     Run = command =>
///     {
///         command.ShowPanel("smartkin.notes/panel");
///         return Task.CompletedTask;
///     },
/// });
/// </code>
/// </example>
/// <param name="Id">The command's ID, its plugin's ID and a '/' first (<c>smartkin.notes/show</c>)</param>
/// <param name="Menu">The submenu's key, one of <see cref="ShellMenus"/>' constants; another key makes a menu of its own before
/// Preferences</param>
/// <param name="Header">What its item says</param>
public sealed record MenuCommand(string Id, string Menu, string Header) : ICommandEntry<CommandContext>
{
    string ICommandEntry.Registry => nameof(ShellMenus);

    /// <summary>
    /// The group it's shown in, separators between groups: the groups go by the lowest <see cref="Order"/> of their entries, the entries
    /// without a group last
    /// </summary>
    public string? Group { get; init; }

    /// <summary>
    /// Where it goes in its group, lower first, then by when it was registered
    /// </summary>
    public int Order { get; init; }

    /// <summary>
    /// Its hot key, through TT Lab's window, none when null
    /// </summary>
    public KeyGesture? Gesture { get; init; }

    /// <summary>
    /// The item's tooltip
    /// </summary>
    public string? ToolTip { get; init; }

    /// <summary>
    /// The menu item's name, which code finds it by, none when null
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// A header worked out as the submenu opens in place of <see cref="Header"/>, none when null
    /// </summary>
    public Func<CommandContext, string>? HeaderOf { get; init; }

    /// <summary>
    /// Why it can't run now, shown as its tooltip grayed out (an empty reason when the menu says why already), null when it can; enabled when
    /// null
    /// </summary>
    public Func<CommandContext, string?>? WhyDisabled { get; init; }

    /// <summary>
    /// Whether its item has a check mark, none when null
    /// </summary>
    public Func<CommandContext, bool>? IsChecked { get; init; }

    /// <summary>
    /// What it does when it's picked, on the UI thread: await what takes long
    /// </summary>
    public required Func<CommandContext, Task> Run { get; init; }
}

/// <summary>
/// The shell's menu commands (<see cref="MenuCommand"/>). A submenu has its commands and the items TT Lab places among them in groups with
/// separators between them: the groups by the lowest Order of their entries (entries without a group last), an entry by its Order, then by
/// when it was registered. A submenu without any is hidden
/// </summary>
public static class ShellMenus
{
    /// <summary>
    /// The Project menu
    /// </summary>
    public const string Project = "ProjectSubMenu";

    /// <summary>
    /// The Edit menu, after Project (hidden while it's empty)
    /// </summary>
    public const string Edit = "EditSubMenu";

    /// <summary>
    /// The Build menu
    /// </summary>
    public const string Build = "BuildSubMenu";

    /// <summary>
    /// The Tools menu
    /// </summary>
    public const string Tools = "ToolsSubMenu";

    /// <summary>
    /// The Window menu, where every registered panel has its entry too
    /// </summary>
    public const string Window = "WindowSubMenu";

    private static readonly CommandList<MenuCommand> Commands = new(nameof(ShellMenus), command => command.Id,
        command => $"{command.Menu.Replace("SubMenu", string.Empty)} > {command.Header}");

    // Shown shells follow what's added and taken out
    internal static event Action? Changed
    {
        add => Commands.Changed += value;
        remove => Commands.Changed -= value;
    }

    /// <summary>
    /// Adds a command, owned by the plugin whose functions it has, else the one whose entry point runs (call it from the editor part's entry
    /// point, on the UI thread); an ID registered again is the last command's, in the first one's place. A plugin can't take an ID TT Lab or
    /// another plugin has: that's refused with a warning naming both. Shown shells follow what's added
    /// </summary>
    /// <exception cref="ArgumentException">The command has no ID, menu, header or <see cref="MenuCommand.Run"/></exception>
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

    internal static IReadOnlyList<MenuCommand> All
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
internal sealed class ShellMenuPlacement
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
