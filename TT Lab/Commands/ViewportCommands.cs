using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.Plugins;
using TT_Lab.ViewModels;

namespace TT_Lab.Commands;

// A command of the menu a right click on a chunk's scene opens, in the menus of its Modes. AppliesTo picks the scenes it's offered in (every
// one without it), HeaderOf a header worked out as the menu opens, WhyDisabled grays it out with the reason under its header (an empty reason
// when its header or the menu's first line says why: "Click the collision to place the cursor first"), IsChecked gives it a check mark
public sealed record ViewportCommand(string Id, string Header) : ICommandEntry<ViewportMenuContext>
{
    string ICommandEntry.Registry => nameof(ViewportCommands);

    public string? Group { get; init; }

    public int Order { get; init; }

    public string? ToolTip { get; init; }

    public ViewportMenuModes Modes { get; init; } = ViewportMenuModes.Instances;

    public Func<ViewportMenuContext, bool>? AppliesTo { get; init; }

    public Func<ViewportMenuContext, string>? HeaderOf { get; init; }

    public Func<ViewportMenuContext, string?>? WhyDisabled { get; init; }

    public Func<ViewportMenuContext, bool>? IsChecked { get; init; }

    public required Func<ViewportMenuContext, Task> Run { get; init; }
}

// The scene's menu commands, after what the scene makes of the creation entries (AssetCreationEntries), in groups with separators between
// them like the shell's menus (ShellMenus)
public static class ViewportCommands
{
    private static readonly CommandList<ViewportCommand> Commands = new(nameof(ViewportCommands), command => command.Id, command => command.Header);

    // Registered again, the last one is kept in the first one's place. A plugin's command is its own (ShellMenus.Add)
    public static void Add(ViewportCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Header, nameof(command));
        ArgumentNullException.ThrowIfNull(command.Run, nameof(command));
        CommandSets.Ensure();
        Commands.Add(command, ExtensionLedger.OwnerOf(command.Run, command.AppliesTo, command.WhyDisabled, command.HeaderOf, command.IsChecked));
    }

    internal static IReadOnlyList<ViewportCommand> All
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

    // The menu's entries of the context's mode, a separator between groups
    internal static List<ViewportMenuEntry> EntriesFor(ViewportMenuContext context)
    {
        var offered = All.Where(command => command.Modes.HasFlag(context.Mode) && CommandMenus.Applies(command, command.AppliesTo, context)).ToList();
        return CommandMenus.Grouped(offered, command => CommandMenus.EntryOf(command, context), () => ViewportMenuEntry.Separator);
    }
}
