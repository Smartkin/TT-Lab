using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.AssetData.Instance.Particle;

/// <summary>
/// The default chunk's particle systems of a version by their indexes, what scripts name particle systems by: the game plays entry index + 1
/// of its table of systems, which the default chunk's fill first. Their names are the loaded data's, else its file's with the project's
/// overrides (<see cref="ParticleSystemNames"/>' reading, kept by the files' stamps)
/// </summary>
internal sealed class DefaultParticleSystems
{
    private readonly Dictionary<string, List<int>> _indexes = new(StringComparer.Ordinal);

    private DefaultParticleSystems(DefaultParticles asset, IReadOnlyList<string> names)
    {
        Asset = asset;
        Names = names;
        for (var i = 0; i < names.Count; i++)
        {
            if (!_indexes.TryGetValue(names[i], out var indexes))
            {
                _indexes[names[i]] = indexes = [];
            }

            indexes.Add(i);
        }
    }

    public DefaultParticles Asset { get; }

    public IReadOnlyList<string> Names { get; }

    public int Count => Names.Count;

    /// <summary>
    /// The indexes of the systems of the name, none for a name no system has: more than one when it repeats (retail's four XXX), which a
    /// script then has to write as an index
    /// </summary>
    public IReadOnlyList<int> IndexesOf(string name) => _indexes.TryGetValue(name, out var indexes) ? indexes : [];

    /// <summary>
    /// The name a script can give the system of the index: its own when no other system has it, none past the systems or for a name that
    /// repeats
    /// </summary>
    public string? UniqueNameOf(long index)
    {
        if (index < 0 || index >= Names.Count)
        {
            return null;
        }

        var name = Names[(int)index];
        return IndexesOf(name).Count == 1 ? name : null;
    }

    /// <summary>
    /// The version's default chunk's systems, none without a project or one of its default particles. Looked up without the build
    /// recording the particles as what it read: a build keeps the index a name had instead (<see cref="Assets.Code.ScriptReferences"/>)
    /// </summary>
    public static DefaultParticleSystems? Of(GamePlatform version) => AssetOf(version) is { } asset ? Of(asset) : null;

    /// <summary>
    /// The version's default chunk's particles, which its scripts' particle systems are of, without reading their systems: none without a
    /// project or one of them
    /// </summary>
    public static DefaultParticles? AssetOf(GamePlatform version)
    {
        if (ProjectContext.Current is not TT_Lab.Project.Project project)
        {
            return null;
        }

        using (project.AssetManager.Unrecorded())
        {
            return ParticleSystemNames.ParticleAssets(project, version).OfType<DefaultParticles>()
                .OrderBy(particles => particles.URI.ToString(), StringComparer.Ordinal).FirstOrDefault();
        }
    }

    /// <summary>
    /// The systems of the default chunk's particles
    /// </summary>
    public static DefaultParticleSystems Of(DefaultParticles asset) => new(asset, ParticleSystemNames.SystemNamesOf(asset));

    /// <summary>
    /// The systems of the default chunk's particles as their saved file has them, whatever the loaded data has that isn't saved: what the
    /// scripts naming them or writing their indexes were written against (the link index takes the indexes within them)
    /// </summary>
    public static DefaultParticleSystems Saved(DefaultParticles asset) => new(asset, ParticleSystemNames.SavedSystemNamesOf(asset));
}
