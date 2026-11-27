using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;

namespace TT_Lab.AssetData.Cutscenes;

/// <summary>
/// What an actor is to the game where the cutscene plays (the decomp's <c>SetVideoModelInstance</c>): a character's constructor registers its
/// object's first model with the video controller, so an actor of that OGI takes the character over (frozen, moved, given back where its track
/// ended), any other OGI is a copy, a bare instance made for the cutscene with the level's own instances of it left where they are. Which it
/// is goes by the chunk it plays in, and the chunks it links: whether one of them has an instance of a character whose first model is the
/// actor's OGI
/// </summary>
internal static class CutsceneActors
{
    /// <summary>
    /// The character instances an actor of each OGI takes over in the chunk and the chunks it links (the last one made wins in the game, the
    /// chunk's own first here), by their OGIs
    /// </summary>
    public static IReadOnlyDictionary<LabURI, LabURI> TakenOverIn(LevelChunk? chunk)
    {
        var result = new Dictionary<LabURI, LabURI>();
        if (chunk == null)
        {
            return result;
        }

        var assets = AssetManager.Get();
        foreach (var each in ChunksOf(chunk, assets))
        {
            foreach (var uri in each.ChunkResources)
            {
                if (!assets.DoesAssetExist(uri) || assets.GetAsset(uri) is not ObjectInstance instance)
                {
                    continue;
                }

                if (CharacterOgiOf(((IAsset)instance).GetData<ObjectInstanceData>(), assets) is { } ogi)
                {
                    result.TryAdd(ogi, instance.URI);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Whether the actor of the OGI takes a character of the chunk over, else it's a copy
    /// </summary>
    public static bool TakesOver(LabURI ogi, LevelChunk? chunk) => ogi != LabURI.Empty && TakenOverIn(chunk).ContainsKey(ogi);

    // The first model of a character's object, none for the rest
    private static LabURI? CharacterOgiOf(ObjectInstanceData instance, AssetManager assets)
    {
        if (instance.ObjectId == LabURI.Empty || !assets.DoesAssetExist(instance.ObjectId))
        {
            return null;
        }

        var gameObject = assets.GetAssetData<GameObjectData>(instance.ObjectId);
        if (gameObject.Type != ITwinObject.ObjectType.Character || gameObject.ModelSlots.Count == 0 || gameObject.ModelSlots[0].Ogi == LabURI.Empty)
        {
            return null;
        }

        return gameObject.ModelSlots[0].Ogi;
    }

    // The chunk, then the chunks its links load
    private static IEnumerable<LevelChunk> ChunksOf(LevelChunk chunk, AssetManager assets)
    {
        yield return chunk;
        var linked = new HashSet<LabURI> { chunk.URI };
        foreach (var uri in chunk.ChunkResources)
        {
            if (!assets.DoesAssetExist(uri) || assets.GetAsset(uri) is not ChunkLinks links)
            {
                continue;
            }

            foreach (var link in ((IAsset)links).GetData<ChunkLinksData>().Links)
            {
                if (link.Path != LabURI.Empty && linked.Add(link.Path) && assets.DoesAssetExist(link.Path) && assets.GetAsset(link.Path) is LevelChunk other)
                {
                    yield return other;
                }
            }
        }
    }
}
