using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace TT_Lab.Commands;

// A command of the menu right clicking a property's name opens (rows, composites' headers, the side pane's titles, an asset's header).
// AppliesTo picks the values it's offered for (every one without it), HeaderOf a header worked out as the menu opens, WhyDisabled grays it
// out with the reason under its header (an empty reason when its header says why), IsChecked gives it a check mark
public sealed record PropertyCommand(string Id, string Header)
{
    public string? Group { get; init; }

    public int Order { get; init; }

    public string? ToolTip { get; init; }

    public Func<PropertyCommandContext, bool>? AppliesTo { get; init; }

    public Func<PropertyCommandContext, string>? HeaderOf { get; init; }

    public Func<PropertyCommandContext, string?>? WhyDisabled { get; init; }

    public Func<PropertyCommandContext, bool>? IsChecked { get; init; }

    public required Func<PropertyCommandContext, Task> Run { get; init; }
}

// The property menu's commands, in groups with separators between them like the shell's menus (ShellMenus): TT Lab's copy and paste, then
// a chunk's own values' (PropertyMenuCommands), then what's added after them
public static class PropertyCommands
{
    private static readonly CommandList<PropertyCommand> Commands = new(command => command.Id);

    // Registered again, the last one is kept in the first one's place
    public static void Add(PropertyCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Header, nameof(command));
        ArgumentNullException.ThrowIfNull(command.Run, nameof(command));
        CommandSets.Ensure();
        Commands.Add(command);
    }

    public static IReadOnlyList<PropertyCommand> All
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

    // The menu's items for the value: a separator between groups
    internal static List<object> MenuItemsFor(PropertyCommandContext context)
    {
        var offered = All.Where(command => command.AppliesTo == null
                                           || CommandMenus.Evaluate(() => command.AppliesTo(context), false, $"Asking whether {command.Header} applies to {context.Node.Caption}"))
            .ToList();
        var items = new List<object>();
        foreach (var group in CommandMenus.Arrange(offered, command => command.Group, command => command.Order))
        {
            if (items.Count > 0)
            {
                items.Add(new Separator());
            }

            foreach (var command in group)
            {
                var header = command.HeaderOf == null ? command.Header : CommandMenus.Evaluate(() => command.HeaderOf(context), command.Header, $"Naming {command.Header}");
                var whyNot = command.WhyDisabled == null ? null : CommandMenus.Evaluate(() => command.WhyDisabled(context), string.Empty, $"Asking whether {command.Header} can run");
                bool? isChecked = command.IsChecked == null ? null : CommandMenus.Evaluate(() => command.IsChecked(context), false, $"Asking whether {command.Header} is checked");
                items.Add(CommandMenus.Item(header, whyNot, command.ToolTip, isChecked, () => command.Run(context),
                    command.WhyDisabled == null ? null : () => command.WhyDisabled(context)));
            }
        }

        return items;
    }
}

// TT Lab's own items of the property menu, their bodies the editor's: copying and pasting values, and in a chunk's view of a shared asset
// putting the shared value back or sharing the chunk's
internal sealed class PropertyMenuCommands : ICommandSet
{
    private const string ValuesGroup = "Values";
    private const string ChunkValuesGroup = "Chunk values";

    public void Register()
    {
        PropertyCommands.Add(new PropertyCommand("tt-lab.values.copy", "Copy values")
        {
            Group = ValuesGroup,
            Order = 100,
            Run = context => context.Node.CopyValuesAsync(),
        });
        PropertyCommands.Add(new PropertyCommand("tt-lab.values.paste", "Paste values")
        {
            Group = ValuesGroup,
            Order = 110,
            WhyDisabled = context => context.WhyValuesCantBePasted,
            Run = context => context.Node.PasteValuesAsync(),
        });
        PropertyCommands.Add(new PropertyCommand("tt-lab.chunk-values.put-back", "Put back the shared value")
        {
            Group = ChunkValuesGroup,
            Order = 200,
            AppliesTo = context => context.Node.CanOverride,
            WhyDisabled = context => context.Node.IsOverridden ? null : string.Empty,
            Run = context =>
            {
                context.Node.RevertOverride();
                return Task.CompletedTask;
            },
        });
        PropertyCommands.Add(new PropertyCommand("tt-lab.chunk-values.share", "Make this the shared value for every chunk")
        {
            Group = ChunkValuesGroup,
            Order = 210,
            AppliesTo = context => context.Node.CanOverride,
            WhyDisabled = context => context.Node.IsOverridden ? null : string.Empty,
            Run = context =>
            {
                context.Node.ApplyOverrideToAsset();
                return Task.CompletedTask;
            },
        });
    }
}
