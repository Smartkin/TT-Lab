using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Converting;

// Every asset of the PS2 version the project has, written next to its URI's path with the layers' values in it. Assets are written in parallel,
// each in a data scope of its own that only reads: nothing a conversion does writes the project. What goes wrong with an asset is told and the
// others go on, the step fails once they're done
internal static class AssetStep
{
    public const string StepName = "Assets";

    private const int ProblemsKept = 50;

    public sealed record Result(StepResult Step, IReadOnlyDictionary<string, int> Counts);

    public static Result Run(TT_Lab.Project.Project project, ConversionContext context, MemoryGate gate, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        var assets = AssetsOf(project, context);
        var manager = project.AssetManager;
        // A default chunk's resources are files of their own, their IDs are their places like a level chunk's elements
        var defaults = assets.OfType<LevelChunk>().Where(chunk => chunk.IsGlobalDefaultChunk)
            .Select(chunk => (Chunk: chunk, Indexes: new LayoutIndexes(chunk.Alias, chunk.ChunkResources.Where(manager.DoesAssetExist).Select(manager.GetAsset)))).ToList();
        var parts = PictureParts(assets, cancel);
        var work = assets.Where(asset => !parts.Contains(asset.URI) && !(ChunkWriter.IsElement(asset) && !defaults.Any(owner => owner.Chunk.Owns(asset)))).ToList();
        var counts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var problems = new ConcurrentQueue<string>();
        var done = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = cancel };
        Parallel.ForEach(Partitioner.Create(work, EnumerablePartitionerOptions.NoBuffering), options, asset =>
        {
            gate.Enter();
            try
            {
                cancel.ThrowIfCancellationRequested();
                using var indexes = defaults.FirstOrDefault(owner => owner.Chunk.Owns(asset)).Indexes?.Use();
                Write(context, asset);
                counts.AddOrUpdate(asset.GetType().Name, 1, (_, count) => count + 1);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                var problem = $"{asset.URI}: {exception.Message}";
                problems.Enqueue(problem);
                Log.WriteLine($"{problem}\n{exception}", Log.LogType.Debug);
            }
            finally
            {
                gate.Exit();
            }

            var finished = Interlocked.Increment(ref done);
            if (finished % 64 == 0 || finished == work.Count)
            {
                progress?.Report(new ConvertProgress(ConvertStep.Assets, $"{finished} of {work.Count} assets", (double)finished / work.Count));
            }
        });

        var written = counts.Values.Sum();
        var step = problems.IsEmpty
            ? new StepResult(StepName, StepState.Done, $"{written} assets", written)
            : new StepResult(StepName, StepState.Failed, $"{problems.Count} of {work.Count} assets didn't convert", written, problems.Take(ProblemsKept).ToList());
        return new Result(step, counts);
    }

    // What's the port's of the project: no bookkeeping or what lives in other assets' files, the enabled packages like a build, the PS2 version alone
    private static List<IAsset> AssetsOf(TT_Lab.Project.Project project, ConversionContext context)
    {
        var manager = project.AssetManager;
        var enabled = manager.GetAllAssetsOf<Package>().ToDictionary(package => package.URI, package => package.Enabled);
        var assets = manager.GetAssets().Where(asset => !asset.IsInternal && !AssetWriters.IsNeverWritten(asset.GetType()) && enabled.GetValueOrDefault(asset.Package)).ToList();
        var kept = assets.Where(asset => project.VersionOf(asset) == GamePlatform.PS2).ToList();
        if (kept.Count < assets.Count)
        {
            Log.WriteLine($"{assets.Count - kept.Count} assets of the Xbox version are left out, only the PS2 version is converted");
        }

        foreach (var type in kept.Where(asset => AssetWriters.For(asset) == null).Select(asset => asset.GetType()).Distinct())
        {
            context.Warn($"{TypeKeys.KeyOf(type)} assets aren't converted, the port has no format for what only a plugin knows");
        }

        return kept.Where(asset => AssetWriters.For(asset) != null).ToList();
    }

    // What PSMs and fonts are made of, which their own files have
    private static HashSet<LabURI> PictureParts(IReadOnlyList<IAsset> assets, CancellationToken cancel)
    {
        var parts = new ConcurrentBag<HashSet<LabURI>>();
        var pictures = assets.Where(asset => asset is PSM or Font).ToList();
        Parallel.ForEach(pictures, new ParallelOptions { CancellationToken = cancel }, picture =>
        {
            using var scope = new AssetDataScope { IsDryRead = true };
            try
            {
                parts.Add(PictureWriters.PartsOf(picture));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Told as the picture's own failure once it's written
                Log.WriteLine($"{picture.URI}'s parts can't be read: {exception.Message}", Log.LogType.Warning);
            }
        });

        return parts.SelectMany(set => set).ToHashSet();
    }

    private static void Write(ConversionContext context, IAsset asset)
    {
        using var scope = new AssetDataScope { IsDryRead = true };
        AssetWriters.Write(context, asset, OutputFolder.PathOf(asset.URI, string.Empty));
        AddToIndex(context, asset);
    }

    private static void AddToIndex(ConversionContext context, IAsset asset)
    {
        var index = context.Index;
        switch (asset)
        {
            case GameObject:
                index.Add(ConvertIndex.Objects, asset.ExportTwinID, asset.URI);
                break;
            case BehaviourGraph:
                index.Add(ConvertIndex.Behaviours, asset.ExportTwinID, asset.URI);
                var compile = asset.GetData<BehaviourGraphData>().GetCompiledBehaviour(context.Factory);
                if (compile.Contains<TwinBehaviourStarter>())
                {
                    index.Add(ConvertIndex.Starters, compile.Get<TwinBehaviourStarter>().GetID(), asset.URI);
                }

                break;
            case BehaviourCommandsSequence sequence:
                index.Add(ConvertIndex.CommandSequences, asset.ExportTwinID, asset.URI);
                foreach (var (pack, link) in sequence.BehaviourGraphLinks)
                {
                    index.AddCommandPack(link, asset.URI, pack);
                }

                break;
            case SoundEffect:
                index.Add(ConvertIndex.Sounds, asset.ExportTwinID, asset.URI);
                break;
            case OGI:
                index.Add(ConvertIndex.Models, asset.ExportTwinID, asset.URI);
                break;
            case CollisionSurface:
                index.Add(ConvertIndex.CollisionSurfaces, asset.ExportTwinID, asset.URI);
                break;
            case Texture:
                index.AddInFolder(ConvertIndex.Textures, asset.ExportTwinID, asset.URI);
                break;
            case Material:
                index.AddInFolder(ConvertIndex.Materials, asset.ExportTwinID, asset.URI);
                break;
        }
    }
}
