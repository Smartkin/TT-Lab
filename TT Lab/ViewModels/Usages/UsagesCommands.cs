using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Commands;
using TT_Lab.Project.Links;
using TT_Lab.ViewModels.Editors;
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
                var (system, _, particles) = DefaultSystemOf(context.Property)!.Value;
                context.ShowPanel(UsagesViewModel.PanelId);
                return context.Services.GetService(typeof(UsagesViewModel)) is UsagesViewModel panel
                    ? panel.FindParticleSystemAsync(particles.URI, system.Name, SavedKeysOf(context.Document, context.Property))
                    : Task.CompletedTask;
            },
        });
    }

    // What the scripts naming the default chunk's system write, which the link index keeps their references by: its name and its index as the
    // particles' saved file has them. What the document changed and didn't save (a rename, systems put in or taken out before it) no script was
    // written against, the index keeps the saved file's; a system put in since has no saved place, scripts name it by what it's called now
    internal static IReadOnlySet<string> SavedKeysOf(DocumentViewModel document, PropertyNode node)
    {
        var (system, _, particles) = DefaultSystemOf(node)!.Value;
        if (document.SavedNameOf(system) is not { } saved || particles is not SerializableAsset file)
        {
            return new HashSet<string>(StringComparer.Ordinal) { system.Name };
        }

        // Among the systems of its saved name (the default chunk's four XXX) it's at the place it had among the saved file's of that name
        var data = (DefaultParticleData)node.Parent!.Parent!.GetValue()!;
        var rank = data.ParticleSystems.Where(other => document.SavedNameOf(other) == saved).ToList().FindIndex(other => ReferenceEquals(other, system));
        var names = ParticleSystemNames.SavedSystemNamesOf(file);
        var places = Enumerable.Range(0, names.Count).Where(index => names[index] == saved).ToList();
        var keys = new HashSet<string>(StringComparer.Ordinal) { saved };
        if (rank >= 0 && rank < places.Count)
        {
            keys.Add(FormattableString.Invariant($"{ScriptLinks.IndexPrefix}{places[rank]}"));
        }

        return keys;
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
