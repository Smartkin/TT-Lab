using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using TT_Lab.Plugins;
using TT_Lab.ViewModels;

namespace TT_Lab.Commands;

/// <summary>
/// A command of an asset (<see cref="AssetCommands.Add"/>), in the project tree's rows' menus, the Chunk Resources panel's rows' and the More
/// menu of an asset's header (<see cref="Places"/>)
/// </summary>
/// <remarks>
/// Its functions get the asset and where it's shown (<see cref="AssetCommandContext"/>) and run on the UI thread: <see cref="AppliesTo"/>,
/// <see cref="HeaderOf"/>, <see cref="WhyDisabled"/> and <see cref="IsChecked"/> as the menu opens (keep them quick), <see cref="Run"/>
/// when it's picked, once <see cref="WhyDisabled"/> said it can run. What a plugin's function throws is logged once naming the plugin and
/// costs the command its entry, or its run.
/// </remarks>
/// <example>
/// The sample plugin's command copying a note's text:
/// <code>
/// AssetCommands.Add(new AssetCommand("smartkin.notes/copy-text", "Copy note text")
/// {
///     ToolTip = "The note's text on the clipboard",
///     AppliesTo = command => command.Asset is Note,
///     Run = async command =>
///     {
///         if (command.MainWindow?.Clipboard is { } clipboard)
///         {
///             await clipboard.SetTextAsync(command.Asset.GetData&lt;NoteData&gt;().Text);
///         }
///     },
/// });
/// </code>
/// </example>
/// <param name="Id">The command's ID, its plugin's ID and a '/' first (<c>smartkin.notes/copy-text</c>)</param>
/// <param name="Header">What its entry says</param>
public sealed record AssetCommand(string Id, string Header) : ICommandEntry<AssetCommandContext>
{
    string ICommandEntry.Registry => nameof(AssetCommands);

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
    /// The entry's tooltip
    /// </summary>
    public string? ToolTip { get; init; }

    /// <summary>
    /// Where it's shown, everywhere by default
    /// </summary>
    public AssetCommandPlaces Places { get; init; } = AssetCommandPlaces.All;

    /// <summary>
    /// The assets it's offered for, every asset when null
    /// </summary>
    public Func<AssetCommandContext, bool>? AppliesTo { get; init; }

    /// <summary>
    /// A header worked out as the menu opens in place of <see cref="Header"/>, none when null
    /// </summary>
    public Func<AssetCommandContext, string>? HeaderOf { get; init; }

    /// <summary>
    /// Why it can't run now, shown under its header grayed out (an empty reason when its header says why), null when it can; enabled when
    /// null
    /// </summary>
    public Func<AssetCommandContext, string?>? WhyDisabled { get; init; }

    /// <summary>
    /// Whether its entry has a check mark, none when null
    /// </summary>
    public Func<AssetCommandContext, bool>? IsChecked { get; init; }

    /// <summary>
    /// What it does when it's picked, on the UI thread: await what takes long
    /// </summary>
    public required Func<AssetCommandContext, Task> Run { get; init; }
}

/// <summary>
/// The asset commands (<see cref="AssetCommand"/>), in groups with separators between them like the shell's menus: the groups by the lowest
/// Order of their entries (entries without a group last), an entry by its Order, then by when it was registered. A tree row's own items, if
/// its kind adds any, come first
/// </summary>
public static class AssetCommands
{
    private static readonly CommandList<AssetCommand> Commands = new(nameof(AssetCommands), command => command.Id, command => command.Header);

    /// <summary>
    /// Adds a command, owned by the plugin whose functions it has (call it from the editor part's entry point, on the UI thread); an ID
    /// registered again is the last command's, in the first one's place. A plugin can't take TT Lab's IDs or another plugin's: that's
    /// refused with a warning naming both
    /// </summary>
    /// <exception cref="ArgumentException">The command has no ID, header or <see cref="AssetCommand.Run"/></exception>
    public static void Add(AssetCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Header, nameof(command));
        ArgumentNullException.ThrowIfNull(command.Run, nameof(command));
        CommandSets.Ensure();
        Commands.Add(command, ExtensionLedger.OwnerOf(command.Run, command.AppliesTo, command.WhyDisabled, command.HeaderOf, command.IsChecked));
    }

    internal static IReadOnlyList<AssetCommand> All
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

    internal static bool AnyFor(AssetCommandContext context) => Offered(context).Count > 0;

    // As menu items, a separator between groups: a tree row's menu takes menu items alone, which a "-" header makes a separator of
    internal static List<MenuItem> MenuItemsFor(AssetCommandContext context) =>
        CommandMenus.Grouped(Offered(context), command => CommandMenus.ItemOf(command, context), () => new MenuItem { Header = "-" });

    // As a flyout's items
    internal static List<Control> ControlsFor(AssetCommandContext context) =>
        CommandMenus.Grouped<AssetCommand, Control>(Offered(context), command => CommandMenus.ItemOf(command, context), () => new Separator());

    // As the scene's and Chunk Resources' entries
    internal static List<ViewportMenuEntry> EntriesFor(AssetCommandContext context) =>
        CommandMenus.Grouped(Offered(context), command => CommandMenus.EntryOf(command, context), () => ViewportMenuEntry.Separator);

    // The commands offered where the context is
    private static List<AssetCommand> Offered(AssetCommandContext context) =>
        All.Where(command => command.Places.HasFlag(context.Place) && CommandMenus.Applies(command, command.AppliesTo, context, context.Asset.Alias))
            .ToList();
}
