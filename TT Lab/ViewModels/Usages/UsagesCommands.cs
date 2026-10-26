using System.Threading.Tasks;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Commands;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Panels;

namespace TT_Lab.ViewModels.Usages;

// Find usages: the Usages panel, and the entries looking for what links to an asset in the project tree's rows, the Chunk Resources rows, the
// asset header's More menu and the menu of a link to one, and for the scripts naming a default particle system in the menu of the system
internal sealed class UsagesCommands : ICommandSet
{
    public const string FindId = "tt-lab.usages.find";
    public const string FindLinkedId = "tt-lab.usages.find-linked";
    public const string FindParticleSystemId = "tt-lab.usages.find-particle-system";
    public const string LinksGroup = "Links";

    public void Register()
    {
        DockPanels.Register<UsagesViewModel>(new DockPanelInfo(UsagesViewModel.PanelId, "Usages", DockArea.Bottom) { Order = 190 });
        AssetCommands.Add(new AssetCommand(FindId, "Find usages")
        {
            Group = LinksGroup,
            Order = 700,
            ToolTip = "Lists what links to it in the Usages panel: assets, a chunk's own values, prefabs and build profiles",
            AppliesTo = context => TargetOf(context.Asset) != null,
            Run = context => FindAsync(context, TargetOf(context.Asset)!.URI),
        });
        PropertyCommands.Add(new PropertyCommand(FindLinkedId, "Find usages")
        {
            Group = LinksGroup,
            Order = 400,
            ToolTip = "Lists what links to the linked asset in the Usages panel",
            AppliesTo = context => LinkedBy(context.Property.GetValue()) != null,
            HeaderOf = context => $"Find usages of {LinkedBy(context.Property.GetValue())!.Alias}",
            Run = context => FindAsync(context, LinkedBy(context.Property.GetValue())!.URI),
        });
        // A system of the default chunk's particles list, which scripts name or write the index of (Q35)
        PropertyCommands.Add(new PropertyCommand(FindParticleSystemId, "Find usages")
        {
            Group = LinksGroup,
            Order = 410,
            ToolTip = "Lists the scripts and command packs naming the particle system or writing its index in the Usages panel",
            AppliesTo = context => DefaultSystemOf(context.Property) != null,
            HeaderOf = context => $"Find usages of {DefaultSystemOf(context.Property)!.Value.System.Name}",
            Run = context =>
            {
                var (system, index, particles) = DefaultSystemOf(context.Property)!.Value;
                context.ShowPanel(UsagesViewModel.PanelId);
                return context.Services.GetService(typeof(UsagesViewModel)) is UsagesViewModel panel ? panel.FindParticleSystemAsync(particles.URI, system.Name, index) : Task.CompletedTask;
            },
        });
    }

    // The default chunk's particle system an element of its particles' list of systems is, with its index there and the particles
    internal static (ParticleSystem System, int Index, IAsset Particles)? DefaultSystemOf(PropertyNode node)
    {
        if (node.GetValue() is not ParticleSystem system || node.Parent?.Parent?.GetValue() is not DefaultParticleData data)
        {
            return null;
        }

        var index = data.ParticleSystems.FindIndex(other => ReferenceEquals(other, system));
        return index < 0 ? null : (system, index, data.GetOwner());
    }

    // What a row or an editor stands for when usages of it are looked for: a chunk's folder its chunk. Folders, disc files, packages and
    // the parts of other assets are linked to by nothing of their own
    internal static IAsset? TargetOf(IAsset asset)
    {
        if (asset is Folder folder)
        {
            return AssetRelocation.ChunkOf(folder);
        }

        return asset.IsInternal || asset is DiscFile or Package ? null : asset;
    }

    // The asset a link value links to, none for an empty link or one to nothing
    internal static IAsset? LinkedBy(object? value)
    {
        if (value is not LabURI uri || uri == LabURI.Empty)
        {
            return null;
        }

        var assets = AssetManager.Get();
        return assets.DoesAssetExist(uri) && TargetOf(assets.GetAsset(uri)) is { } target ? target : null;
    }

    private static Task FindAsync(CommandContext context, LabURI target)
    {
        context.ShowPanel(UsagesViewModel.PanelId);
        return context.Services.GetService(typeof(UsagesViewModel)) is UsagesViewModel panel ? panel.FindAsync(target) : Task.CompletedTask;
    }
}
