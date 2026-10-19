using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.ViewModels;

namespace TT_Lab.Commands;

// A command of the menu a right click on a chunk's scene opens, in the menus of its Modes. AppliesTo picks the scenes it's offered in (every
// one without it), HeaderOf a header worked out as the menu opens, WhyDisabled grays it out with the reason under its header (an empty reason
// when its header or the menu's first line says why: "Click the collision to place the cursor first")
public sealed record ViewportCommand(string Id, string Header)
{
    public string? Group { get; init; }

    public int Order { get; init; }

    public string? ToolTip { get; init; }

    public ViewportMenuModes Modes { get; init; } = ViewportMenuModes.Instances;

    public Func<ViewportMenuContext, bool>? AppliesTo { get; init; }

    public Func<ViewportMenuContext, string>? HeaderOf { get; init; }

    public Func<ViewportMenuContext, string?>? WhyDisabled { get; init; }

    public required Func<ViewportMenuContext, Task> Run { get; init; }
}

// The scene's menu commands, after what the scene makes of the creation entries (AssetCreationEntries), in groups with separators between
// them like the shell's menus (ShellMenus)
public static class ViewportCommands
{
    private static readonly CommandList<ViewportCommand> Commands = new(command => command.Id);

    // Registered again, the last one is kept in the first one's place
    public static void Add(ViewportCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Header, nameof(command));
        ArgumentNullException.ThrowIfNull(command.Run, nameof(command));
        CommandSets.Ensure();
        Commands.Add(command);
    }

    public static IReadOnlyList<ViewportCommand> All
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
        var offered = All.Where(command => command.Modes.HasFlag(context.Mode)
                                           && (command.AppliesTo == null || CommandMenus.Evaluate(() => command.AppliesTo(context), false, $"Asking whether {command.Header} applies")))
            .ToList();
        var entries = new List<ViewportMenuEntry>();
        foreach (var group in CommandMenus.Arrange(offered, command => command.Group, command => command.Order))
        {
            if (entries.Count > 0)
            {
                entries.Add(ViewportMenuEntry.Separator);
            }

            foreach (var command in group)
            {
                var header = command.HeaderOf == null ? command.Header : CommandMenus.Evaluate(() => command.HeaderOf(context), command.Header, $"Naming {command.Header}");
                var whyNot = command.WhyDisabled == null ? null : CommandMenus.Evaluate(() => command.WhyDisabled(context), string.Empty, $"Asking whether {command.Header} can run");
                entries.Add(new ViewportMenuEntry(header, () => CommandMenus.Start(() => command.Run(context), command.Header), whyNot == null)
                {
                    Reason = string.IsNullOrEmpty(whyNot) ? null : whyNot,
                    ToolTip = command.ToolTip,
                });
            }
        }

        return entries;
    }
}
