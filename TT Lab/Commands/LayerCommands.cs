using System.Threading.Tasks;

namespace TT_Lab.Commands;

// Putting back the game's values the project's overrides of its assets have instead, through the document so that undo takes it back: a
// value (and what's in it) of a game's asset or of a chunk's view of a shared one, and every value of a game's asset from its header. Where a
// mod's layer has the value below the project's (a mod's asset, or a game's asset a mod overrides) it's "Revert to <mod>"
internal sealed class LayerCommands : ICommandSet
{
    private const string LayersGroup = "Layers";

    public void Register()
    {
        PropertyCommands.Add(new PropertyCommand("tt-lab.layers.revert-value", "Revert to retail")
        {
            Group = LayersGroup,
            Order = 300,
            ToolTip = "Puts the game's value back, or the mod's whose layer has it, one step of the history",
            AppliesTo = context => context.Node.CanRevertToRetail,
            HeaderOf = context => context.Node.RevertHeader,
            WhyDisabled = context => context.Node.WhyNotRevertToRetail(),
            Run = context =>
            {
                context.Node.RevertToRetail();
                return Task.CompletedTask;
            },
        });
        PropertyCommands.Add(new PropertyCommand("tt-lab.layers.revert-asset", "Revert every value to retail")
        {
            Group = LayersGroup,
            Order = 310,
            ToolTip = "Puts back the values the game and its mods have of everything the asset's editors show, one step of the history",
            AppliesTo = context => context.Node.CanRevertAssetToRetail,
            HeaderOf = context => context.Node.RevertAssetHeader,
            WhyDisabled = context => context.Node.WhyNotRevertAssetToRetail(),
            Run = context =>
            {
                context.Node.RevertAssetToRetail();
                return Task.CompletedTask;
            },
        });
    }
}
