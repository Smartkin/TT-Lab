using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets.Code;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// What the chunk being built has resolved so far
/// </summary>
/// <remarks>
/// Every instance resolves its object, so an asset only goes into the chunk the first time. Assets being resolved are skipped when
/// something they refer to refers back to them
/// </remarks>
internal sealed class ChunkResolution
{
    private readonly HashSet<IAsset> _inProgress = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(IAsset Asset, ITwinSection Section)> _resolved = new(new ResolvedComparer());
    private readonly HashSet<LabURI> _resolvedUris = [];

    /// <summary>
    /// What records the chunk's resources in a listing of the chunk (<see cref="Project.Project.ListChunk"/>), none in a build
    /// </summary>
    public ChunkLister? Lister { get; set; }

    /// <summary>
    /// What the objects resolved into the chunk refer to, by the URI they were resolved with
    /// </summary>
    public Dictionary<LabURI, GameObject.ReferencedResourceUris> ObjectReferences { get; } = new();

    /// <summary>
    /// What the scripts the chunk compiled refer to (graphs', command sequences', objects' command packs'), by the asset whose script it is
    /// </summary>
    public Dictionary<LabURI, ScriptReferenceSet> ScriptReferences { get; } = new();

    /// <summary>
    /// The IDs the animations put into the chunk got, by their keys and the IDs their OGIs have them by (<see cref="AnimationIds.DependencyOf"/>),
    /// for the build cache
    /// </summary>
    public Dictionary<string, UInt32> Animations { get; } = new();

    /// <summary>
    /// Whether the chunk being built and everything in it are the game's as the disc had them (<see cref="ScriptChunkResources"/>), worked out
    /// the first time an object the disc had in the chunk is resolved
    /// </summary>
    internal bool? IsTheDiscsChunk { get; set; }

    /// <summary>
    /// The project's legacy mode, once it decided whether what the chunk's objects make comes in where the game arranged it otherwise: the
    /// chunk's file depends on it (<see cref="ReferenceValues"/>)
    /// </summary>
    internal bool? LegacyMode { get; set; }

    /// <summary>
    /// What a script's compile found, the chunk's from then on: the graphs it runs are read again for the chunk (a compile the build shared
    /// with another chunk looked them up for that one), so the chunk's file depends on them; the objects it makes instances of when they come
    /// into the chunk (their resolution reads them), else like the other objects, collision surfaces and default particle systems it names by
    /// their values (<see cref="ReferenceValues"/>)
    /// </summary>
    public ScriptReferenceSet Take(LabURI holder, AgentLabCompiler.CompilerResult compile)
    {
        var references = ScriptCompiles.ReferencesOf(compile);
        ScriptReferences[holder] = references;
        var assets = AssetManager.Get();
        foreach (var uri in references.Graphs)
        {
            if (assets.DoesAssetExist(uri))
            {
                assets.GetAsset(uri);
            }
        }

        return references;
    }

    /// <summary>
    /// The build cache's values of what the chunk's scripts named that its file depends on by a value (<see cref="Code.ScriptReferences.CacheValueOf"/>):
    /// collision surfaces' IDs, default particle systems' indexes and the IDs of the objects that aren't in the chunk (an object in it is read
    /// as an asset), and the legacy mode that decided what the chunk's objects make (<see cref="LegacyMode"/>)
    /// </summary>
    public IReadOnlyDictionary<string, string> ReferenceValues()
    {
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (LegacyMode is { } legacy)
        {
            values[ScriptChunkResources.LegacyModeKey] = ScriptChunkResources.LegacyModeValue(legacy);
        }

        foreach (var target in ScriptReferences.Values.SelectMany(references => references.Targets))
        {
            if (target.Kind == AgentLabReferenceKind.Object && _resolvedUris.Contains(target.Asset.URI))
            {
                continue;
            }

            if (Code.ScriptReferences.CacheValueOf(target) is { } value)
            {
                values[value.Key] = value.Value;
            }
        }

        return values;
    }

    /// <summary>
    /// Starts resolving the asset into the section
    /// </summary>
    /// <returns>Whether the asset has to be resolved, it doesn't when it already is or it's being resolved</returns>
    public bool Begin(IAsset asset, ITwinSection section)
    {
        if (_inProgress.Contains(asset) || _resolved.Contains((asset, section)))
        {
            return false;
        }

        if (Lister?.Begin(asset, section) == true)
        {
            End(asset, section);
            return false;
        }

        _inProgress.Add(asset);
        return true;
    }

    public void End(IAsset asset, ITwinSection section)
    {
        _inProgress.Remove(asset);
        _resolved.Add((asset, section));
        _resolvedUris.Add(asset.URI);
    }

    private sealed class ResolvedComparer : IEqualityComparer<(IAsset Asset, ITwinSection Section)>
    {
        public bool Equals((IAsset Asset, ITwinSection Section) x, (IAsset Asset, ITwinSection Section) y)
        {
            return ReferenceEquals(x.Asset, y.Asset) && ReferenceEquals(x.Section, y.Section);
        }

        public int GetHashCode((IAsset Asset, ITwinSection Section) obj)
        {
            return HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Asset), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Section));
        }
    }
}
