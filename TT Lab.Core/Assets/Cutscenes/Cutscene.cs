using System;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Attributes;

namespace TT_Lab.Assets.Cutscenes;

/// <summary>
/// A recorded cutscene the video controller plays (<c>CutScene\_nnn_ppp.cts</c>): actors playing their OGIs' animations where their keys
/// put them, a camera of shots and the music, queued by a game object's script (<c>QueueObjectVideo(NAME)</c>). Kept as JSON
/// (<see cref="CutsceneData"/>), baked into the game's parts by the build (<see cref="CutsceneBaker"/>), which numbers the cutscenes of a
/// version (<see cref="CutsceneNumbers"/>)
/// </summary>
[SupportsViewport]
internal sealed class Cutscene : SerializableAsset
{
    // A cutscene is no item of a chunk's
    public override UInt32 Section => 0;
    public override String IconPath => "Animation.png";

    /// <summary>
    /// The number the cutscene keeps while no other cutscene of its version kept it first (an unpacked one's, the disc's), none to be
    /// given the lowest free one
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public Int32? KeptNumber { get; set; }

    /// <summary>
    /// What the disc has of a cutscene being unpacked, until it's written: it's made of the OGIs and objects its version's other assets became
    /// once they're written and merged (<see cref="AssetData.Cutscenes.CutsceneUnpacking"/>)
    /// </summary>
    internal AssetResolvers.UnpackedCutscene? Unpacked { get; set; }

    public Cutscene()
    {
        Raw = false;
    }

    public Cutscene(LabURI package, String name) : base(0, name, package, false, string.Empty)
    {
        Raw = false;
    }

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData!.Disposed)
        {
            AssetData = new CutsceneData(this);
            AssetData.Load(DataLoadPath);
        }

        return AssetData;
    }

    // No ID of the game's, the URI's hash like the game's files outside of chunks
    internal override void RegenerateUri()
    {
        base.RegenerateUri();
        ID = HashOf(URI);
    }
}
