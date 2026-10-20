using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Splat;
using TT_Lab.Controls;
using TT_Lab.Project;

namespace TT_Lab.Commands;

// Project > Legacy mode: the game's packages written in place, or read-only with the project's changes in its overrides. Turning it on asks
// once, turning it off asks what becomes of what was written in place (the project's host), the project closed and opened again either way
internal sealed class LegacyCommands : ICommandSet
{
    private const string LegacyGroup = "Legacy";

    // What's asked before legacy mode is turned on, tests answer it themselves
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> Ask { get; set; } = ChoiceDialogue.Ask;

    public void Register()
    {
        ShellMenus.Add(new MenuCommand("tt-lab.project.legacy-mode", ShellMenus.Project, "Legacy mode")
        {
            Group = LegacyGroup,
            Order = 170,
            Name = "LegacyModeItem",
            ToolTip = "Legacy mode writes the game's packages in place, Export Mod is off meanwhile. Out of it they're read-only and what the project changes of the " +
                      "game's assets is kept in its overrides of them; switching it off makes what was written in place overrides, or discards it",
            IsChecked = context => context.Project?.LegacyMode == true,
            WhyDisabled = context => context.Project == null ? string.Empty : ManagerOf(context)?.WorkableProject == false ? "The project is busy" : null,
            Run = ToggleAsync,
        });
    }

    private static ProjectManager? ManagerOf(CommandContext context) => context.Shell?.Manager ?? Locator.Current.GetService<ProjectManager>();

    private static async Task ToggleAsync(CommandContext context)
    {
        if (ManagerOf(context) is not { OpenedProject: { } project } manager)
        {
            return;
        }

        try
        {
            if (project.LegacyMode)
            {
                await LegacyConversion.TurnOffAsync(manager);
                return;
            }

            if (await Ask("Legacy mode", "Legacy mode writes the game's packages in place, the game's files of the project are no longer the game's, and Export Mod " +
                                         "is off while it's on. Switching it off later makes what was written the project's overrides, or discards it, " +
                                         "unpacking the game's packages again.\n\nThe project closes and opens again in legacy mode.", ["Turn Legacy Mode On"]) == 0)
            {
                await LegacyConversion.TurnOnAsync(manager);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.WriteLine($"Legacy mode couldn't be switched: {exception.Message}", Log.LogType.Error);
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
        }
    }
}
