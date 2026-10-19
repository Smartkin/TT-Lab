using System;
using System.Threading.Tasks;
using Avalonia.Input;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Panels;
using TT_Lab.Views;

namespace TT_Lab.Commands;

// TT Lab's own items of the Project, Build, Tools and Window menus (the panels' are PanelCommands'), their bodies the shell's. The lists of
// recent projects and closed editors stay in the XAML, placed among them (ShellView.axaml)
internal sealed class ShellCommands : ICommandSet
{
    private const string ProjectGroup = "Project";
    private const string BuildProfileGroup = "Build profile";
    private const string BuildsGroup = "Builds";
    private const string TwinstudioGroup = "twinstudio";
    private const string ToolsFolderGroup = "Tools folder";
    private const string BlenderGroup = "Blender";
    private const string ClosedEditorsGroup = "Closed editors";
    private const string LayoutGroup = "Layout";

    public void Register()
    {
        Add(ShellMenus.Project, ProjectGroup, 100, "Create Project...", shell => (shell.GetView() as ShellView)?.ShowProjectCreation());
        Add(ShellMenus.Project, ProjectGroup, 110, "Open Project...", shell => shell.OpenProject(), name: "OpenProjectItem",
            gesture: new KeyGesture(Key.O, KeyModifiers.Control));
        // 120: Open Recent
        Add(ShellMenus.Project, ProjectGroup, 130, "Open Asset...", shell => shell.OpenAsset(), name: "OpenAssetItem",
            gesture: new KeyGesture(Key.O, KeyModifiers.Control | KeyModifiers.Shift), whyDisabled: NoProject,
            toolTip: "Finds any asset of the project by a fuzzy search of its name and opens it, the resources of level chunks are in their scenes");
        Add(ShellMenus.Project, ProjectGroup, 140, "Save all", shell => shell.SaveProject(), name: "SaveProjectItem",
            gesture: new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift), whyDisabled: NoProject);
        Add(ShellMenus.Project, ProjectGroup, 150, "Close Project", shell => shell.CloseProject(), whyDisabled: NoProject);

        // The Build menu is grayed out without a project (ShellView.axaml)
        Add(ShellMenus.Build, BuildProfileGroup, 100, "Build...", shell => shell.OpenBuildDialog(),
            toolTip: "Builds with a profile: the version of the game and the chunks to leave out");
        Add(ShellMenus.Build, BuildsGroup, 200, "Full Build PS2 ISO", shell => shell.BuildPs2(),
            toolTip: "Packs all assets and chunks then creates PS2 archives then creates the ISO");
        Add(ShellMenus.Build, BuildsGroup, 210, "Build Only PS2 ISO", shell => shell.BuildPs2Iso(),
            toolTip: "Creates PS2 archives then creates the ISO");
        Add(ShellMenus.Build, BuildsGroup, 220, "Full Build XBox ISO", shell => shell.BuildXbox(),
            toolTip: "Packs all assets and chunks of the XBox version, puts the game together in the project's build/xbox/game folder then creates the ISO");
        Add(ShellMenus.Build, BuildsGroup, 230, "Build Only XBox ISO", shell => shell.BuildXboxImage(),
            toolTip: "Puts the XBox game together from the disc's files and the ones the last build wrote then creates the ISO");

        Add(ShellMenus.Tools, TwinstudioGroup, 100, "twinmusic", shell => shell.LaunchTwinMusic(),
            toolTip: "Opens the MH/MB music archives, double click one under the disc folder to open it");
        Add(ShellMenus.Tools, TwinstudioGroup, 110, "twinpss", shell => shell.LaunchTwinPss(),
            toolTip: "Opens the PSS videos, double click one under the disc folder to open it");
        Add(ShellMenus.Tools, ToolsFolderGroup, 200, "Open tools folder", shell => shell.OpenToolsFolder());
        Add(ShellMenus.Tools, ToolsFolderGroup, 210, "Install the tools", shell => shell.InstallTools(),
            toolTip: "Downloads the latest twinstudio release of twinmusic and twinpss for this system into the tools folder, in place of what's there");
        Add(ShellMenus.Tools, BlenderGroup, 300, "Install the Blender add-on", shell => shell.InstallBlenderAddon(),
            toolTip: "Installs the add-on TT Lab comes with into Blender (4.5 or newer, the one picked in the Preferences or found) and turns TT Lab 1.0.0's add-on off");

        // 100 to 180: the panels
        Add(ShellMenus.Window, DockPanels.MenuGroup, 110, "Locate in Project Tree", shell => shell.LocateInProjectTree(), name: "LocateInProjectTreeItem",
            gesture: new KeyGesture(Key.L, KeyModifiers.Alt | KeyModifiers.Shift), whyDisabled: NoProject,
            toolTip: "Picks the row of the asset of the editor last worked in, in the Project Tree, or the row of what holds it when the tree doesn't list it");
        Add(ShellMenus.Window, ClosedEditorsGroup, 200, "Reopen Closed Editor", shell => shell.ReopenClosedEditor(), name: "ReopenClosedEditorItem",
            gesture: new KeyGesture(Key.T, KeyModifiers.Control | KeyModifiers.Shift),
            whyDisabled: context => context.Shell?.HasRecentlyClosedEditors == true ? null : string.Empty);
        // 210: Recently Closed Editors
        Add(ShellMenus.Window, LayoutGroup, 300, "Save Layout...", shell => shell.SaveLayoutAs());
        Add(ShellMenus.Window, LayoutGroup, 310, "Load Layout...", shell => shell.LoadLayoutFrom());
        Add(ShellMenus.Window, LayoutGroup, 320, "Reset Layout", shell => shell.ResetLayout());
    }

    // Grayed out without a project, which the menu shows by itself
    private static string? NoProject(CommandContext context) => context.Project == null ? string.Empty : null;

    private static void Add(string menu, string group, int order, string header, Action<ShellViewModel> run, string? name = null, KeyGesture? gesture = null,
        Func<CommandContext, string?>? whyDisabled = null, string? toolTip = null)
    {
        Add(menu, group, order, header, shell =>
        {
            run(shell);
            return Task.CompletedTask;
        }, name, gesture, whyDisabled, toolTip);
    }

    private static void Add(string menu, string group, int order, string header, Func<ShellViewModel, Task> run, string? name = null, KeyGesture? gesture = null,
        Func<CommandContext, string?>? whyDisabled = null, string? toolTip = null)
    {
        ShellMenus.Add(new MenuCommand(IdOf(menu, header), menu, header)
        {
            Group = group,
            Order = order,
            Name = name,
            Gesture = gesture,
            ToolTip = toolTip,
            WhyDisabled = whyDisabled,
            Run = context => context.Shell is { } shell ? run(shell) : Task.CompletedTask,
        });
    }

    // tt-lab.project.open-project...
    private static string IdOf(string menu, string header)
    {
        var words = header.TrimEnd('.').ToLowerInvariant().Replace(' ', '-');
        return $"tt-lab.{menu.Replace("SubMenu", string.Empty).ToLowerInvariant()}.{words}";
    }
}
