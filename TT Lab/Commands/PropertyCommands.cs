using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using TT_Lab.Plugins;

namespace TT_Lab.Commands;

/// <summary>
/// A command of the menu right clicking a property's name opens in the inspector (rows, composites' headers, the side pane's titles, an
/// asset's header), registered with <see cref="PropertyCommands.Add"/>
/// </summary>
/// <remarks>
/// Its functions get the value's editor and node (<see cref="PropertyCommandContext"/>) and run on the UI thread: <see cref="AppliesTo"/>,
/// <see cref="HeaderOf"/>, <see cref="WhyDisabled"/> and <see cref="IsChecked"/> as the menu opens (keep them quick), <see cref="Run"/>
/// when it's picked. A value set through the context's <see cref="PropertyCommandContext.Property"/> is a step of the document's history.
/// What a plugin's function throws is logged once naming the plugin.
/// </remarks>
/// <example>
/// The test plugin's command, a text value in capitals:
/// <code>
/// PropertyCommands.Add(new PropertyCommand("tests.core/shout", "Shout")
/// {
///     AppliesTo = command => command.Property.GetValue() is string,
///     Run = command =>
///     {
///         command.Property.SetValue(((string)command.Property.GetValue()!).ToUpperInvariant());
///         return Task.CompletedTask;
///     },
/// });
/// </code>
/// </example>
/// <param name="Id">The command's ID, its plugin's ID and a '/' first</param>
/// <param name="Header">What its entry says</param>
public sealed record PropertyCommand(string Id, string Header) : ICommandEntry<PropertyCommandContext>
{
    string ICommandEntry.Registry => nameof(PropertyCommands);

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
    /// The values it's offered for, every value when null
    /// </summary>
    public Func<PropertyCommandContext, bool>? AppliesTo { get; init; }

    /// <summary>
    /// A header worked out as the menu opens in place of <see cref="Header"/>, none when null
    /// </summary>
    public Func<PropertyCommandContext, string>? HeaderOf { get; init; }

    /// <summary>
    /// Why it can't run now, shown under its header grayed out (an empty reason when its header says why), null when it can; enabled when
    /// null
    /// </summary>
    public Func<PropertyCommandContext, string?>? WhyDisabled { get; init; }

    /// <summary>
    /// Whether its entry has a check mark, none when null
    /// </summary>
    public Func<PropertyCommandContext, bool>? IsChecked { get; init; }

    /// <summary>
    /// What it does when it's picked, on the UI thread: await what takes long
    /// </summary>
    public required Func<PropertyCommandContext, Task> Run { get; init; }
}

/// <summary>
/// The property menu's commands (<see cref="PropertyCommand"/>), in groups with separators between them like the shell's menus: TT Lab's
/// copy and paste, then a chunk's own values', then what's added after them
/// </summary>
public static class PropertyCommands
{
    private static readonly CommandList<PropertyCommand> Commands = new(nameof(PropertyCommands), command => command.Id, command => command.Header);

    /// <summary>
    /// Adds a command, owned by the plugin whose functions it has (call it from the editor part's entry point, on the UI thread); an ID
    /// registered again is the last command's, in the first one's place. A plugin can't take TT Lab's IDs or another plugin's: that's
    /// refused with a warning naming both
    /// </summary>
    /// <exception cref="ArgumentException">The command has no ID, header or <see cref="PropertyCommand.Run"/></exception>
    public static void Add(PropertyCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Id, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Header, nameof(command));
        ArgumentNullException.ThrowIfNull(command.Run, nameof(command));
        CommandSets.Ensure();
        Commands.Add(command, ExtensionLedger.OwnerOf(command.Run, command.AppliesTo, command.WhyDisabled, command.HeaderOf, command.IsChecked));
    }

    internal static IReadOnlyList<PropertyCommand> All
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
        var offered = All.Where(command => CommandMenus.Applies(command, command.AppliesTo, context, context.Node.Caption)).ToList();
        return CommandMenus.Grouped<PropertyCommand, object>(offered, command => CommandMenus.ItemOf(command, context), () => new Separator());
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
