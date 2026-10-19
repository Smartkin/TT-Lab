using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using TT_Lab.ViewModels;

namespace TT_Lab.Commands;

// A command of an asset, in the project tree's rows' menus, the Chunk Resources panel's rows' and the More menu of an asset's header (Places).
// AppliesTo picks the assets it's offered for (every one without it), HeaderOf a header worked out as the menu opens, WhyDisabled grays it out
// with the reason under its header (an empty reason when its header says why), IsChecked gives it a check mark
public sealed record AssetCommand(string Id, string Header)
{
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
    private static readonly CommandList<AssetCommand> Commands = new(command => command.Id);

    // Registered again, the last one is kept in the first one's place
    public static void Add(AssetCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Header, nameof(command));
        ArgumentNullException.ThrowIfNull(command.Run, nameof(command));
        CommandSets.Ensure();
        Commands.Add(command);
    }

    public static IReadOnlyList<AssetCommand> All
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

    // The commands offered where the context is, in their menu's groups
    internal static List<List<AssetCommand>> For(AssetCommandContext context)
    {
        var offered = All.Where(command => command.Places.HasFlag(context.Place)
                                           && (command.AppliesTo == null || CommandMenus.Evaluate(() => command.AppliesTo(context), false, $"Asking whether {command.Header} applies to {context.Asset.Alias}")))
            .ToList();
        return CommandMenus.Arrange(offered, command => command.Group, command => command.Order);
    }

    internal static bool AnyFor(AssetCommandContext context) => For(context).Count > 0;

    // As menu items, a separator between groups: a tree row's menu takes menu items alone, which a "-" header makes a separator of
    internal static List<MenuItem> MenuItemsFor(AssetCommandContext context) => ItemsFor(context, () => new MenuItem { Header = "-" });

    // As a flyout's items
    internal static List<Control> ControlsFor(AssetCommandContext context) => ItemsFor<Control>(context, () => new Separator());

    private static List<T> ItemsFor<T>(AssetCommandContext context, Func<T> separator) where T : Control
    {
        var items = new List<T>();
        foreach (var group in For(context))
        {
            if (items.Count > 0)
            {
                items.Add(separator());
            }

            items.AddRange(group.Select(command => (T)(Control)ItemOf(command, context)));
        }

        return items;
    }

    // As the scene's and Chunk Resources' entries
    internal static List<ViewportMenuEntry> EntriesFor(AssetCommandContext context)
    {
        var entries = new List<ViewportMenuEntry>();
        foreach (var group in For(context))
        {
            if (entries.Count > 0)
            {
                entries.Add(ViewportMenuEntry.Separator);
            }

            foreach (var command in group)
            {
                var whyNot = WhyDisabled(command, context);
                entries.Add(new ViewportMenuEntry(HeaderOf(command, context), () => CommandMenus.Start(() => command.Run(context), command.Header), whyNot == null)
                {
                    Reason = string.IsNullOrEmpty(whyNot) ? null : whyNot,
                    ToolTip = command.ToolTip,
                    IsChecked = IsChecked(command, context),
                });
            }
        }

        return entries;
    }

    private static MenuItem ItemOf(AssetCommand command, AssetCommandContext context)
    {
        return CommandMenus.Item(HeaderOf(command, context), WhyDisabled(command, context), command.ToolTip, IsChecked(command, context),
            () => command.Run(context), command.WhyDisabled == null ? null : () => command.WhyDisabled(context));
    }

    private static string HeaderOf(AssetCommand command, AssetCommandContext context) =>
        command.HeaderOf == null ? command.Header : CommandMenus.Evaluate(() => command.HeaderOf(context), command.Header, $"Naming {command.Header}");

    private static string? WhyDisabled(AssetCommand command, AssetCommandContext context) =>
        command.WhyDisabled == null ? null : CommandMenus.Evaluate(() => command.WhyDisabled(context), string.Empty, $"Asking whether {command.Header} can run");

    private static bool? IsChecked(AssetCommand command, AssetCommandContext context) =>
        command.IsChecked == null ? null : CommandMenus.Evaluate(() => command.IsChecked(context), false, $"Asking whether {command.Header} is checked");
}
