using System.Collections.Generic;
using TT_Lab.AssetData.Code.Behaviour;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// The graphs a holder starts by naming their starters (an instance's spawn script, a template's starters), brought into the chunk being
/// built the way an object's behaviours come in: each graph with its starter, then the graphs they run and the objects their scripts make
/// (<see cref="ScriptChunkResources"/>, the holder's object their owner). A graph of the version's global package is the default chunk's,
/// which the game always has loaded: in a level it stays there and brings in only what it makes, like a startup object's copy does (no level
/// of the game has the crates' outline its crates spawn with, starter 0x28, which docamok1's and docamok2's crates of layout 0 brought in)
/// </summary>
internal static class StartedGraphs
{
    /// <param name="factory">The chunk's factory</param>
    /// <param name="codeSection">The chunk's code section</param>
    /// <param name="holderObject">The object of the instance or template</param>
    /// <param name="graphs">The graphs in the holder's order (an empty link is none)</param>
    public static void Resolve(ITwinItemFactory factory, ITwinSection codeSection, LabURI holderObject, IEnumerable<LabURI> graphs)
    {
        var assets = AssetManager.Get();
        var behavioursSection = codeSection.GetItem<ITwinSection>(Constants.CODE_BEHAVIOURS_SECTION);
        var inChunk = new List<LabURI>();
        var inDefaultChunk = new List<LabURI>();
        foreach (var uri in graphs)
        {
            if (uri == LabURI.Empty)
            {
                continue;
            }

            var graph = assets.GetAsset(uri);
            if (!factory.IsDefaultResolution && graph.Package == factory.GlobalPackage?.URI)
            {
                inDefaultChunk.Add(uri);
                continue;
            }

            graph.ResolveChunkResources(factory, behavioursSection);
            assets.GetAssetData<BehaviourGraphData>(uri).AddStarter(factory, behavioursSection);
            inChunk.Add(uri);
        }

        Bring(factory, codeSection, holderObject, inChunk, resolvesBehaviours: true);
        Bring(factory, codeSection, holderObject, inDefaultChunk, resolvesBehaviours: false);
    }

    // The graphs they run, into the chunk with them or left where they are, and the objects their scripts make instances of
    private static void Bring(ITwinItemFactory factory, ITwinSection codeSection, LabURI holderObject, List<LabURI> graphs, bool resolvesBehaviours)
    {
        if (graphs.Count == 0)
        {
            return;
        }

        var scripts = new ScriptChunkResources(factory, codeSection, holderObject, resolvesBehaviours, mergesReferences: false);
        scripts.AddBehaviours(graphs);
        scripts.Run();
    }
}
