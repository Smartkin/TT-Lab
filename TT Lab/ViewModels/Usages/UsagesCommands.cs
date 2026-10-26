using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Commands;
using TT_Lab.Project.Links;
using TT_Lab.ViewModels.Editors.Instance;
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
                var (system, data) = DefaultSystemOf(context.Property)!.Value;
                context.ShowPanel(UsagesViewModel.PanelId);
                return context.Services.GetService(typeof(UsagesViewModel)) is UsagesViewModel panel
                    ? panel.FindParticleSystemAsync(data.GetOwner().URI, () => system.Name, () => KeysOf(data, system))
                    : Task.CompletedTask;
            },
        });
    }

    // The keys of the default chunk's system, which the link index keeps the scripts' references by (LinkLocation.SubKey): its name now while
    // no other system has it, its name in its particles' saved file while no other system there has it, and '#' and its place in the saved
    // file (ParticleSystemLinks.SavedPlaceOf: the systems kept as they were saved, the default chunk's four XXX told apart by where they were,
    // not by where they are). A system put in since has no saved name or place, one taken out since no name now
    internal static IReadOnlySet<string> KeysOf(DefaultParticleData data, ParticleSystem system)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (data.ParticleSystems.Any(other => ReferenceEquals(other, system)) && data.ParticleSystems.Count(other => other.Name == system.Name) == 1)
        {
            keys.Add(system.Name);
        }

        if (ParticleSystemLinks.SavedPlaceOf(data, system) is not var (name, index) || data.GetOwner() is not DefaultParticles particles)
        {
            return keys;
        }

        var saved = DefaultParticleSystems.Saved(particles);
        var places = saved.IndexesOf(name);
        if (places.Count == 1)
        {
            keys.Add(name);
        }

        // Where the saved file has it, or its name's only place there when the file changed past what was kept of it
        var place = index < saved.Count && saved.Names[index] == name ? index : places.Count == 1 ? places[0] : -1;
        if (place >= 0)
        {
            keys.Add(FormattableString.Invariant($"{ScriptLinks.IndexPrefix}{place}"));
        }

        return keys;
    }

    // The default chunk's particle system an element of its particles' list of systems is, with the particles' data
    internal static (ParticleSystem System, DefaultParticleData Data)? DefaultSystemOf(PropertyNode node)
    {
        if (node.GetValue() is not ParticleSystem system || node.Parent?.Parent?.GetValue() is not DefaultParticleData data)
        {
            return null;
        }

        return data.ParticleSystems.Any(other => ReferenceEquals(other, system)) ? (system, data) : null;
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
