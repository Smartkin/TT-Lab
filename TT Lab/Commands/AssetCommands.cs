using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using TT_Lab.Plugins;
using TT_Lab.ViewModels;

namespace TT_Lab.Commands;

// A command of an asset, in the project tree's rows' menus, the Chunk Resources panel's rows' and the More menu of an asset's header (Places).
// AppliesTo picks the assets it's offered for (every one without it), HeaderOf a header worked out as the menu opens, WhyDisabled grays it out
// with the reason under its header (an empty reason when its header says why), IsChecked gives it a check mark
public sealed record AssetCommand(string Id, string Header) : ICommandEntry<AssetCommandContext>
{
    string ICommandEntry.Registry => nameof(AssetCommands);

    public string? Group { get; init; }

    public int Order { get; init; }

    public string? ToolTip { get; init; }

    public AssetCommandPlaces Places { get; init; } = AssetCommandPlaces.All;

    public Func<AssetCommandContext, bool>? AppliesTo { get; init; }

    public Func<AssetCommandContext, string>? HeaderOf { get; init; }

    public Func<AssetCommandContext, string?>? WhyDisabled { get; init; }

    public Func<AssetCommandContext, bool>? IsChecked { get; init; }

    public required Func<AssetCommandContext, Task> Run { get; init; }
}

// The asset commands, in groups with separators between them like the shell's menus (ShellMenus): the groups by the lowest Order of their
// entries (entries without a group last), an entry by its Order, then by when it was registered. A tree row's own items, if its kind adds
// any, come first
public static class AssetCommands
{
    private static readonly CommandList<AssetCommand> Commands = new(nameof(AssetCommands), command => command.Id, command => command.Header);

    // Registered again, the last one is kept in the first one's place. A plugin's command is its own (ShellMenus.Add)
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
