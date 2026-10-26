using System;
using System.Threading.Tasks;
using Splat;
using TT_Lab.Controls;
using TT_Lab.Project;
using TT_Lab.ViewModels.Mods;

namespace TT_Lab.Commands;

// Build > Export Mod...: the project as a mod package (.ttmod) in its dialogue (ExportModDialogue), written as a busy operation of the project
// once it's closed. Off in legacy mode, the game's packages being the project's then
internal sealed class ExportModCommands : ICommandSet
{
    private const string ModsGroup = "Mods";

    // The dialogue, shown until it's closed: tests stand in for it
    internal static Func<ExportModViewModel, Task> ShowDialogue { get; set; } = ExportModDialogue.Show;

    public void Register()
    {
        ShellMenus.Add(new MenuCommand("tt-lab.build.export-mod", ShellMenus.Build, "Export Mod...")
        {
            Group = ModsGroup,
            Order = 250,
            Name = "ExportModItem",
            ToolTip = "Exports the project as a mod package (.ttmod) for the ModManager and other projects: its overrides of the game's and its mods' assets, what it " +
                      "added, its packages, its engine changes and the plugins it needs, named after the mod",
            WhyDisabled = WhyDisabled,
            Run = RunAsync
        });
    }

    internal static string? WhyDisabled(CommandContext context)
    {
        if (context.Project is not { } project)
        {
            return string.Empty;
        }

        if (project.LegacyMode)
        {
            return "The project is in legacy mode, which writes the game's packages in place: switch it off (Project > Legacy mode), what it wrote becomes the " +
                   "project's overrides, which a mod is made of";
        }

        return ManagerOf(context)?.WorkableProject == false ? "The project is busy" : null;
    }

    private static ProjectManager? ManagerOf(CommandContext context) => context.Shell?.Manager ?? Locator.Current.GetService<ProjectManager>();

    private static async Task RunAsync(CommandContext context)
    {
        if (ManagerOf(context) is not { OpenedProject: not null } manager)
        {
            return;
        }

        var dialogue = new ExportModViewModel(manager);
        await ShowDialogue(dialogue);
        if (dialogue.Choice is { } choice)
        {
            await ExportModViewModel.RunAsync(manager, choice.Plan, choice.Output);
        }
    }
}
