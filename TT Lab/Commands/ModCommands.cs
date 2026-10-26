using Splat;
using TT_Lab.Controls;
using TT_Lab.Project;
using TT_Lab.ViewModels.Mods;

namespace TT_Lab.Commands;

// Project > Mods...: the mods the project depends on, added, updated, removed and ordered in their window (ProjectModsDialogue)
internal sealed class ModCommands : ICommandSet
{
    private const string ModsGroup = "Mods";

    public void Register()
    {
        ShellMenus.Add(new MenuCommand("tt-lab.project.mods", ShellMenus.Project, "Mods...")
        {
            Group = ModsGroup,
            Order = 160,
            Name = "ModsItem",
            ToolTip = "The mods the project depends on: adding mod packages (.ttmod) of the project's release, updating, removing and ordering them, and what they do to " +
                      "each other's values. Every change closes the project and opens it again",
            WhyDisabled = context => context.Project == null ? string.Empty : ManagerOf(context)?.WorkableProject == false ? "The project is busy" : null,
            Run = context => ManagerOf(context) is { } manager ? ProjectModsDialogue.Show(new ProjectModsViewModel(manager)) : System.Threading.Tasks.Task.CompletedTask,
        });
    }

    private static ProjectManager? ManagerOf(CommandContext context) => context.Shell?.Manager ?? Locator.Current.GetService<ProjectManager>();
}
