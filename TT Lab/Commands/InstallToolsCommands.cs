using System.Threading.Tasks;

namespace TT_Lab.Commands;

// Tools > Install the tools..., Tools.Install's components (twinstudio's and the engine's) in a dialogue of their own
internal sealed class InstallToolsCommands : ICommandSet
{
    public void Register()
    {
        ShellMenus.Add(new MenuCommand("tt-lab.tools.install-the-tools", ShellMenus.Tools, "Install the tools...")
        {
            Group = "Tools folder",
            Order = 210,
            ToolTip = "Downloads the tools TT Lab uses, each checked by its size and SHA-256: the latest twinstudio release of twinmusic and twinpss for this "
                      + "system into the tools folder, in place of what's there, and what building a project's engine sources takes (the decomp's sources, "
                      + "ps2dev's toolchain, uv, Python and the decomp's packages) into your tools folder",
            Run = context => context.Shell?.InstallTools() ?? Task.CompletedTask
        });
    }
}
