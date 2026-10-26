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
                var (system, data, particles) = DefaultSystemOf(context.Property)!.Value;
                context.ShowPanel(UsagesViewModel.PanelId);
                return context.Services.GetService(typeof(UsagesViewModel)) is UsagesViewModel panel
                    ? panel.FindParticleSystemAsync(particles.URI, new SystemSearch(particles, data, system).LookUp)
                    : Task.CompletedTask;
            },
        });
    }

    // The keys of the default chunk's system, which the link index keeps the scripts' references by (LinkLocation.SubKey): its name now while
    // no other system has it, now or in its particles' saved file, and what the saved file has at its saved place (SavedKeysOf;
    // ParticleSystemLinks.SavedPlaceOf: the systems kept as they were saved, the default chunk's four XXX told apart by where they were, not by
    // where they are). A system put in since has no saved name or place, one taken out since no name now. Renamed to another system's saved
    // name (a swap, a chain of renames), the scripts naming that name were written against the other one, which saving the renames names them
    // after: they were listed under both
    internal static IReadOnlySet<string> KeysOf(DefaultParticleData data, ParticleSystem system)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var particles = data.GetOwner() as DefaultParticles;
        var place = particles == null ? null : ParticleSystemLinks.SavedPlaceOf(data, system);
        if (data.ParticleSystems.Any(other => ReferenceEquals(other, system)) && data.ParticleSystems.Count(other => other.Name == system.Name) == 1
            && (particles == null || !IsAnothersSavedName(particles, place, system.Name)))
        {
            keys.Add(system.Name);
        }

        if (particles != null && place is { } saved)
        {
            keys.UnionWith(SavedKeysOf(particles, saved));
        }

        return keys;
    }

    // Whether the particles' saved file has the name at another place than the system's saved place (one put in since has none there)
    private static bool IsAnothersSavedName(DefaultParticles particles, (string Name, int Index)? place, string name)
    {
        var saved = DefaultParticleSystems.Saved(particles);
        var own = place is { } at ? ParticleSystemLinks.PlaceAmong(saved.Names, at.Name, at.Index) : -1;
        return saved.IndexesOf(name).Any(index => index != own);
    }

    // What the particles' saved file has at a system's saved place: its name while no other system there has it, and '#' and its place
    // (where the file has the name, else the name's only place there when the file changed past what was kept of it)
    private static IEnumerable<string> SavedKeysOf(DefaultParticles particles, (string Name, int Index) place)
    {
        var saved = DefaultParticleSystems.Saved(particles);
        if (saved.IndexesOf(place.Name).Count == 1)
        {
            yield return place.Name;
        }

        if (ParticleSystemLinks.PlaceAmong(saved.Names, place.Name, place.Index) is var found and >= 0)
        {
            yield return FormattableString.Invariant($"{ScriptLinks.IndexPrefix}{found}");
        }
    }

    // The default chunk's particle system an element of its particles' list of systems is, with the particles and their data
    internal static (ParticleSystem System, DefaultParticleData Data, DefaultParticles Particles)? DefaultSystemOf(PropertyNode node)
    {
        if (node.GetValue() is not ParticleSystem system || node.Parent?.Parent?.GetValue() is not DefaultParticleData data
            || data.GetOwner() is not DefaultParticles particles)
        {
            return null;
        }

        return data.ParticleSystems.Any(other => ReferenceEquals(other, system)) ? (system, data, particles) : null;
    }

    // What the Usages panel looks for of a default system, again at every Find again: the system by its keys while the particles' data it's
    // in is theirs. Once the data is let go of (its changes discarded, which empties its lists, or the editors closed and the data read again)
    // by its saved place as that data has it (ParticleSystemLinks.SavedPlaceOf, the place it was last looked for at for data whose systems
    // never changed): the system saved there in the particles' data read since, else what their saved file has there; a system put in since
    // and gone with its data by the keys it was last looked for by
    private sealed class SystemSearch(DefaultParticles particles, DefaultParticleData data, ParticleSystem system)
    {
        private DefaultParticleData _data = data;
        private ParticleSystem _system = system;
        private (string Name, int Index)? _saved;
        private IReadOnlySet<string> _keys = new HashSet<string>();

        public (string Name, IReadOnlySet<string> Keys) LookUp()
        {
            Follow();
            if (IsTheirs(_data))
            {
                _saved = ParticleSystemLinks.SavedPlaceOf(_data, _system);
                _keys = KeysOf(_data, _system);
                return (_system.Name, _keys);
            }

            _saved = ParticleSystemLinks.SavedPlaceOf(_data, _system) ?? _saved;
            if (_saved is { } saved)
            {
                _keys = SavedKeysOf(particles, saved).ToHashSet(StringComparer.Ordinal);
            }

            return (_saved?.Name ?? _system.Name, _keys);
        }

        // The data let go of, its system's saved place in the particles' data read since
        private void Follow()
        {
            if (IsTheirs(_data) || particles.LoadedData is not DefaultParticleData read || read.Disposed
                || (ParticleSystemLinks.SavedPlaceOf(_data, _system) ?? _saved) is not var (name, index)
                || ParticleSystemLinks.SystemSavedAt(read, name, index) is not { } found)
            {
                return;
            }

            _data = read;
            _system = found;
        }

        private bool IsTheirs(DefaultParticleData candidate) => ReferenceEquals(particles.LoadedData, candidate) && !candidate.Disposed;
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
