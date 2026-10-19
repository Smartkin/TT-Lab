using System.Threading.Tasks;

namespace TT_Lab.Commands;

// Putting back the game's values the project's overrides of its assets have instead, through the document so that undo takes it back: a
// value (and what's in it) of a game's asset or of a chunk's view of a shared one, and every value of a game's asset from its header
internal sealed class LayerCommands : ICommandSet
{
    private const string LayersGroup = "Layers";

    public void Register()
    {
        PropertyCommands.Add(new PropertyCommand("tt-lab.layers.revert-value", "Revert to retail")
        {
            Group = LayersGroup,
            Order = 300,
            ToolTip = "Puts the game's value back, one step of the history",
            AppliesTo = context => context.Node.CanRevertToRetail,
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
            ToolTip = "Puts the game's values of everything the asset's editors show back, one step of the history",
            AppliesTo = context => context.Node.CanRevertAssetToRetail,
            HeaderOf = context => $"Revert {context.Node.LayeredAsset!.Alias} to retail",
            WhyDisabled = context => context.Node.WhyNotRevertAssetToRetail(),
            Run = context =>
            {
                context.Node.RevertAssetToRetail();
                return Task.CompletedTask;
            },
        });
    }
}
