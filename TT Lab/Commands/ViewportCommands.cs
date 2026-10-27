using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.Plugins;
using TT_Lab.ViewModels;

namespace TT_Lab.Commands;

/// <summary>
/// A command of the menu a right click on a chunk's scene opens, in the menus of its <see cref="Modes"/>, registered with
/// <see cref="ViewportCommands.Add"/>
/// </summary>
/// <remarks>
/// Its functions get the scene's chunk, cursor and selection (<see cref="ViewportMenuContext"/>) and run on the UI thread:
/// <see cref="AppliesTo"/>, <see cref="HeaderOf"/>, <see cref="WhyDisabled"/> and <see cref="IsChecked"/> as the menu opens (keep them
/// quick), <see cref="Run"/> when it's picked. Make what a command changes one step of the chunk's history (the context's
/// <see cref="ViewportMenuContext.Place"/>, <see cref="ViewportMenuContext.AddElement"/>, <see cref="ViewportMenuContext.BeginStep"/>). What
/// a scene makes of a kind of asset at the cursor is a creation entry (<c>AssetCreationEntries</c>), not a command.
/// </remarks>
/// <example>
/// The test plugin's command, which notes where the cursor is:
/// <code>
/// ViewportCommands.Add(new ViewportCommand("tests.core/mark", "Mark the cursor (test plugin)")
/// {
///     Run = command =>
///     {
///         Marked.Add(command.Cursor);
///         return Task.CompletedTask;
///     },
/// });
/// </code>
/// </example>
/// <param name="Id">The command's ID, its plugin's ID and a '/' first</param>
/// <param name="Header">What its entry says</param>
public sealed record ViewportCommand(string Id, string Header) : ICommandEntry<ViewportMenuContext>
{
    string ICommandEntry.Registry => nameof(ViewportCommands);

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
    /// The menus it's in, the instances mode's by default
    /// </summary>
    public ViewportMenuModes Modes { get; init; } = ViewportMenuModes.Instances;

    /// <summary>
    /// The scenes it's offered in, every one when null
    /// </summary>
    public Func<ViewportMenuContext, bool>? AppliesTo { get; init; }

    /// <summary>
    /// A header worked out as the menu opens in place of <see cref="Header"/>, none when null
    /// </summary>
    public Func<ViewportMenuContext, string>? HeaderOf { get; init; }

    /// <summary>
    /// Why it can't run now, shown under its header grayed out (an empty reason when its header or the menu's first line says why: "Click
    /// the collision to place the cursor first"), null when it can; enabled when null
    /// </summary>
    public Func<ViewportMenuContext, string?>? WhyDisabled { get; init; }

    /// <summary>
    /// Whether its entry has a check mark, none when null
    /// </summary>
    public Func<ViewportMenuContext, bool>? IsChecked { get; init; }

    /// <summary>
    /// What it does when it's picked, on the UI thread: await what takes long
    /// </summary>
    public required Func<ViewportMenuContext, Task> Run { get; init; }
}

/// <summary>
/// The scene's menu commands (<see cref="ViewportCommand"/>), after what the scene makes of the creation entries, in groups with separators
/// between them like the shell's menus
/// </summary>
public static class ViewportCommands
{
    private static readonly CommandList<ViewportCommand> Commands = new(nameof(ViewportCommands), command => command.Id, command => command.Header);

    /// <summary>
    /// Adds a command, owned by the plugin whose functions it has (call it from the editor part's entry point, on the UI thread); an ID
    /// registered again is the last command's, in the first one's place. A plugin can't take TT Lab's IDs or another plugin's: that's
    /// refused with a warning naming both
    /// </summary>
    /// <exception cref="ArgumentException">The command has no ID, header or <see cref="ViewportCommand.Run"/></exception>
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
