using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using GlmSharp;
using TT_Lab.Assets;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Extensions;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.AssetData.Instance;

[JsonObject]
[ReferencesAssets]
public class ChunkLink : IDocumentModel
{
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "A link with loading hulls only loads its chunk while the player is inside one of them, this loads it while there's no player yet as well")]
    [ReadWhen(typeof(LoadsWithoutPlayerRead), nameof(Hulls))]
    public Boolean LoadsWithoutPlayer { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable(MaxLinkGraphDepth = 4)]
    [EditorParam(EditorParams.ExplicitOrder, -1)]
    [EditorParam(EditorParams.BrowseType, typeof(LevelChunk))]
    [EditorParam(EditorParams.BrowseExcludeWhen, nameof(LevelChunk.IsGlobalDefaultChunk))]
    [EditorParam(EditorParams.BrowseExcludeOwnerChunk, true)]
    public LabURI Path { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Whether the linked chunk's scenery is drawn from this one: always, or culled by the load wall like a portal")]
    public ChunkLinkVisibility Visibility { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Nonzero makes a keep link: the linked chunk's objects load with this chunk's, a plain link's linked chunk only shows its scenery. " +
                     "An instance moving between chunks goes into the chunk of the link of the highest keep above 1 that takes it; with none it stays while this chunk's " +
                     "scenery has room for it, else it goes through the first link that takes it, whatever its keep. A link takes an instance through its load " +
                     "wall, a keep link without a wall where the linked chunk's scenery has room for it once its objects are loaded. The game's tools wrote 1, 2 or 3")]
    [EditorParam(EditorParams.TextFieldNumberRange, new[] { 0, 127 })]
    public Byte Keep { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorReadOnly]
    public Matrix4 ObjectMatrix { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    public Matrix4 ChunkMatrix { get; set; }
    
    // A zero matrix is no wall, the way the build writes it
    [JsonProperty(Required = Required.Default, NullValueHandling = NullValueHandling.Ignore)]
    [Editable]
    public Matrix4 LoadingWall { get; set; }

    // Links without a wall are stored without one, a link read back got a zero wall that every save then wrote into the file
    public bool ShouldSerializeLoadingWall() => LoadingWall != null && LoadingWall.ToGlm() != mat4.Zero;

    [JsonProperty(Required = Required.AllowNull)]
    [Editable(Caption = "Loading hulls", Hint = "The linked chunk only loads while the player is inside one of them, a link without any always loads it")]
    [EditorCollectionItemPrefix("Hull")]
    public List<ChunkLinkHull> Hulls { get; set; }

    public ChunkLink()
    {
        Path = LabURI.Empty;
        Visibility = ChunkLinkVisibility.ThroughLoadWall;
        Keep = 2;
        LoadingWall = WallAt(vec3.Zero);
        ObjectMatrix = mat4.Identity.ToTwin();
        ChunkMatrix = mat4.Identity.ToTwin();
        Hulls = [];
    }

    // New links get a wall to see and drag, links read back without one have none (retail links without a wall, copies, prefabs)
    [OnDeserializing]
    private void OnDeserializing(StreamingContext context)
    {
        LoadingWall = mat4.Zero.ToTwin();
    }

    /// <summary>
    /// A new link's load wall: 10 units square standing on the position and facing +Z, its corners going around from the bottom left
    /// </summary>
    public static Matrix4 WallAt(vec3 position)
    {
        const float halfWidth = 5.0f;
        const float height = 10.0f;
        return new mat4(Corner(-halfWidth, 0.0f), Corner(halfWidth, 0.0f), Corner(halfWidth, height), Corner(-halfWidth, height)).ToTwin();

        vec4 Corner(float x, float y) => new(position.x + x, position.y + y, position.z, 1.0f);
    }

    /// <summary>
    /// The object matrix the game gets: the link's own while it's its chunk matrix's inverse (the game's are, but for rounding), else the
    /// chunk matrix's inverse. The inspector keeps the two so, values put together of layers (mods' overrides of a link, one of them changing
    /// only the chunk matrix) needn't
    /// </summary>
    public Matrix4 WrittenObjectMatrix(out bool isOwn)
    {
        isOwn = true;
        var chunk = ChunkMatrix.ToGlm();
        if (MathF.Abs(chunk.Determinant) < 1e-12f)
        {
            return ObjectMatrix;
        }

        var inverse = chunk.Inverse;
        var own = ObjectMatrix.ToGlm();
        for (var column = 0; column < 4; column++)
        {
            for (var row = 0; row < 4; row++)
            {
                if (MathF.Abs(own[column, row] - inverse[column, row]) > 1e-3f * (1 + MathF.Abs(inverse[column, row])))
                {
                    isOwn = false;
                    return inverse.ToTwin();
                }
            }
        }

        return ObjectMatrix;
    }

    // The linked chunk is the one of the same version of the game, both have chunks at the same paths
    public ChunkLink(TwinChunkLink link, LabURI package)
    {
        var assetManager = AssetManager.Get();
        LoadsWithoutPlayer = link.LoadsWithoutPlayer;
        Path = assetManager.GetRelatedAssetsOf<LevelChunk>(package).First(c => c.GetChunkPath().Equals(link.Path.Replace('\\', System.IO.Path.DirectorySeparatorChar), StringComparison.InvariantCultureIgnoreCase)).URI;
        Visibility = link.Visibility;
        Keep = link.Keep;
        ObjectMatrix = CloneUtils.DeepClone(link.ObjectMatrix);
        ChunkMatrix = CloneUtils.DeepClone(link.ChunkMatrix);
        LoadingWall = CloneUtils.DeepClone(link.LoadingWall);
        Hulls = link.Hulls.Select(hull => new ChunkLinkHull(hull.Hull)).ToList();
    }

    public string DocumentName => "Chunk Link";


    // Only a link with loading hulls reads it (LoadLinkedChunks)
    private sealed class LoadsWithoutPlayerRead : ReadRule<ChunkLink>
    {
        protected override Boolean IsRead(ChunkLink owner) => owner.Hulls is { Count: > 0 };
    }
}