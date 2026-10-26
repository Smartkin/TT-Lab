using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets.Code;
using TT_Lab.Project;
using TT_Lab.Project.Links;

namespace TT_Lab.Assets;

/// <summary>
/// What links to assets, by where the holders keep the links, from the open project's link index: what moving, deleting and taking instances
/// out of their chunks go by
/// </summary>
internal static class ProjectLinks
{
    // A project opened without TT Lab's opening (the tests) gets an index started for it, which keeps no file of its own in the project
    private static readonly LinkIndexOptions Unkept = LinkIndexOptions.Default with { Persist = false };

    /// <summary>
    /// The open project's link index: the one TT Lab started once the project was ready, else one started now, its first build waited for
    /// </summary>
    public static async Task<LinkIndex> IndexAsync(CancellationToken cancel = default)
    {
        var project = ProjectContext.Current ?? throw new InvalidOperationException("No project is open");
        var index = LinkIndex.Current;
        if (index == null || index.Project != project)
        {
            index = LinkIndex.Start(ProjectContext.Manager, project, Unkept);
        }

        await index.Ready.WaitAsync(cancel);
        return index;
    }

    /// <summary>
    /// What links to the targets (a command sequence through its pack aliases, a graph by a name finding it too), the targets themselves and
    /// what <paramref name="isLeftOut"/> says left out
    /// </summary>
    public static async Task<Linking> HoldersAsync(IEnumerable<LabURI> targets, Func<IAsset, bool> isLeftOut, CancellationToken cancel = default)
    {
        var index = await IndexAsync(cancel);
        return Linking.Of(await index.HoldersOf(targets, cancel), isLeftOut);
    }
}

/// <summary>
/// Who links to what, by where they keep the links
/// </summary>
internal sealed class Linking
{
    /// <summary>
    /// In themselves (a chunk's lists and own values) or their JSON data, which their references are made of: what
    /// <see cref="DeletedReferenceFixer"/> fixes
    /// </summary>
    public HashSet<IAsset> Metadata { get; } = [];

    public HashSet<IAsset> ModelFiles { get; } = [];

    /// <summary>
    /// In their scripts: a behaviour graph's or command sequence's, a game object's command pack, a chunk's own values of objects' packs
    /// (<see cref="ScriptHolders"/>)
    /// </summary>
    public HashSet<IAsset> Scripts { get; } = [];

    /// <summary>
    /// Only in their parameters (a Blender material's model, <see cref="AssetLinks.RemapMetadata"/>): their packages needn't depend on what
    /// they link to, and deleting it leaves them as they are
    /// </summary>
    public HashSet<IAsset> Parameters { get; } = [];

    /// <summary>
    /// The links of the project's files that aren't assets: prefabs and build profiles
    /// </summary>
    public List<IndexedLink> Files { get; } = [];

    /// <summary>
    /// Every link of the holders: their models' and scripts' links included
    /// </summary>
    public List<IndexedLink> Links { get; } = [];

    public List<IAsset> All => Metadata.Concat(ModelFiles).Concat(Scripts).Distinct().ToList();

    public List<IAsset> Everything => All.Concat(Parameters).Distinct().ToList();

    /// <summary>
    /// The full paths of the files linking: a prefab's file with the model file of its placed meshes next to it, a build profile's
    /// </summary>
    public List<string> FilePaths(string projectPath)
    {
        var paths = new List<string>();
        foreach (var key in Files.Select(link => link.Holder).Distinct())
        {
            var file = LinkHolder.OfFile(key[LinkHolder.FilePrefix.Length..], projectPath).PrimaryFile;
            paths.Add(file);
            var model = Path.ChangeExtension(file, ".tlm");
            if (Files.Any(link => link.Holder == key && link.Kind == LinkExtractors.Prefab) && File.Exists(model))
            {
                paths.Add(model);
            }
        }

        return paths;
    }

    public static Linking Of(IEnumerable<IndexedLink> links, Func<IAsset, bool> isLeftOut)
    {
        var linking = new Linking();
        foreach (var holder in links.GroupBy(link => link.Holder))
        {
            if (LinkHolder.IsFileKey(holder.Key))
            {
                linking.Files.AddRange(holder);
                continue;
            }

            if (LinkHolder.AssetOf(holder.Key) is not { IsInternal: false } asset || asset is Folder or DiscFile or Package || isLeftOut(asset))
            {
                continue;
            }

            linking.Links.AddRange(holder);
            // A chunk's metadata links are its lists and own values, else they're the asset's parameters
            var chunkLinks = asset is LevelChunk chunk ? AssetLinks.ChunkLinks(chunk).Select(link => link.Uri).ToHashSet(StringComparer.Ordinal) : null;
            foreach (var link in holder)
            {
                switch (link.Kind)
                {
                    case var kind when LinkExtractors.IsScriptKind(kind) && ScriptHolders.HoldsScripts(asset):
                        linking.Scripts.Add(asset);
                        break;
                    case LinkExtractors.Model:
                        linking.ModelFiles.Add(asset);
                        break;
                    case LinkExtractors.Metadata when chunkLinks == null || !chunkLinks.Contains(link.Via ?? link.Target?.ToString() ?? string.Empty):
                        linking.Parameters.Add(asset);
                        break;
                    default:
                        linking.Metadata.Add(asset);
                        break;
                }
            }
        }

        return linking;
    }
}
