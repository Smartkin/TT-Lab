using System.Threading.Tasks;
using TT_Lab.Commands;

namespace TT_Lab.Plugins;

// Tools > Plugins..., the Plugins window
internal sealed class PluginCommands : ICommandSet
{
    public void Register()
    {
        ShellMenus.Add(new MenuCommand("tt-lab.tools.plugins", ShellMenus.Tools, "Plugins...")
        {
            Group = "Plugins",
            Order = 400,
            ToolTip = "The plugins TT Lab loads from your plugins folder and development folders: what each adds, why one isn't loaded, installing, " +
                      "enabling, disabling and uninstalling them for the next start",
            Run = _ => Controls.PluginsDialogue.Show(new ViewModels.Plugins.PluginsViewModel()),
        });
    }
}
