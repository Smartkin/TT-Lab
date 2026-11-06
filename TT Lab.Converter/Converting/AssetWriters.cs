using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Global;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Raw;

namespace TT_Lab.Converter.Converting;

// Writes an asset under a path without its extension (the asset's URI, or a chunk's Own folder for a chunk's own version of it) and gives the
// file that stands for it
internal delegate string AssetWriter(ConversionContext context, IAsset asset, string stem);

// What's written for each asset type. A type TT Lab has without a writer here is a test's failure (TypeKeys.AssetTypes), a plugin's type a
// warning of the conversion's: the port can't read what only a plugin knows
internal static class AssetWriters
{
    private const string JsonExtension = ".json";
    private const string ModelExtension = ".tlm";
    private const string BinaryExtension = ".bin";
    private const string PackExtension = ".pack.bin";
    private const string StarterExtension = ".starter.bin";

    private static readonly Dictionary<Type, AssetWriter> Writers = new()
    {
        [typeof(Texture)] = DataFile(".png"),
        [typeof(TextFile)] = DataFile(".txt"),
        // Files of models, kept whole in what they're part of: the game's don't come here (internal), a plugin's or a project's own could
        [typeof(OGI)] = DataFile(ModelExtension),
        [typeof(Skydome)] = DataFile(ModelExtension),
        [typeof(Scenery)] = DataFile(ModelExtension),
        [typeof(SaveIcon)] = DataFile(ModelExtension),
        [typeof(Mesh)] = DataFile(ModelExtension),
        [typeof(Model)] = DataFile(ModelExtension),
        [typeof(RigidModel)] = DataFile(ModelExtension),
        [typeof(Skin)] = DataFile(ModelExtension),
        [typeof(BlendSkin)] = DataFile(ModelExtension),
        [typeof(LodModel)] = DataFile(ModelExtension),
        [typeof(Collision)] = DataFile(ModelExtension),
        [typeof(DynamicScenery)] = DataFile(ModelExtension),
        [typeof(SoundEffect)] = WriteSound,
        [typeof(SoundEffectEN)] = WriteSound,
        [typeof(SoundEffectFR)] = WriteSound,
        [typeof(SoundEffectGR)] = WriteSound,
        [typeof(SoundEffectIT)] = WriteSound,
        [typeof(SoundEffectSP)] = WriteSound,
        [typeof(SoundEffectJP)] = WriteSound,
        [typeof(GameObject)] = WriteObject,
        [typeof(BehaviourGraph)] = WriteGraph,
        [typeof(BehaviourCommandsSequence)] = WriteSequence,
        [typeof(LevelChunk)] = ChunkWriter.Write,
        [typeof(PSM)] = PictureWriters.WritePsm,
        [typeof(Font)] = PictureWriters.WriteFont,
        [typeof(RawItem)] = WriteRawItem,
        [typeof(Material)] = WriteJson,
        [typeof(PTC)] = WriteJson,
        [typeof(UiSoundLibrary)] = WriteJson,
        [typeof(InstanceTemplate)] = WriteJson,
        [typeof(CollisionSurface)] = WriteJson,
        [typeof(DefaultParticles)] = WriteJson,
        // A level chunk's are in its JSON (ChunkWriter), a default chunk's are files of their own
        [typeof(ObjectInstance)] = WriteJson,
        [typeof(Trigger)] = WriteJson,
        [typeof(Camera)] = WriteJson,
        [typeof(Position)] = WriteJson,
        [typeof(TT_Lab.Assets.Instance.Path)] = WriteJson,
        [typeof(AiPosition)] = WriteJson,
        [typeof(AiPath)] = WriteJson,
        [typeof(ChunkLinks)] = WriteJson,
        [typeof(Particles)] = WriteJson
    };

    // What the port has no file of: TT Lab's own bookkeeping
    private static readonly HashSet<Type> NeverWritten = [typeof(Folder), typeof(Package), typeof(DiscFile)];

    public static bool Knows(Type type) => Writers.ContainsKey(type) || NeverWritten.Contains(type);

    public static bool IsNeverWritten(Type type) => NeverWritten.Contains(type);

    public static AssetWriter? For(IAsset asset) => Writers.GetValueOrDefault(asset.GetType());

    // The asset's file of its URI, the file standing for it
    public static string Write(ConversionContext context, IAsset asset, string stem)
    {
        return (For(asset) ?? throw new InvalidOperationException($"Nothing writes {asset.GetType().Name} assets"))(context, asset, stem);
    }

    // The asset as a chunk's element and a JSON asset's file are: the build's ID, its name and its data the way it's kept, links as {"_uri": ...}.
    // Data has what the layers put in, it's read through the asset
    public static JObject Document(IAsset asset) => Document(asset, DataOf(asset));

    public static JObject Document(IAsset asset, JObject data)
    {
        return new JObject { ["ID"] = asset.ExportTwinID, ["Name"] = asset.Name, ["Data"] = data };
    }

    public static JObject DataOf(IAsset asset)
    {
        var data = JObject.FromObject(asset.GetData<AbstractAssetData>());
        LeaveOutEditorValues(data);
        return data;
    }

    // What TT Lab's editors have of a value, in every element and vector of the data: the name a document shows, and a vector's flag only vertex colors set
    private static void LeaveOutEditorValues(JToken token)
    {
        if (token is JObject json)
        {
            json.Remove("DocumentName");
            if (json["StoresColorWithAlphaBlend"] is JValue { Value: false })
            {
                json.Remove("StoresColorWithAlphaBlend");
            }
        }

        foreach (var child in token.Children())
        {
            LeaveOutEditorValues(child);
        }
    }

    public static JToken Link(LabURI uri) => JToken.FromObject(uri);

    // The data file as it is: FullDataPath is the replacement a layer gives
    private static AssetWriter DataFile(string extension)
    {
        return (context, asset, stem) =>
        {
            var file = stem + extension;
            context.CheckTaken(asset);
            context.Output.CopyFile(asset.FullDataPath, file);
            return file;
        };
    }

    private static string WriteJson(ConversionContext context, IAsset asset, string stem)
    {
        var file = stem + JsonExtension;
        context.Output.WriteJson(file, Document(asset));
        return file;
    }

    // Its loop in a sampler chunk. The rate is what it plays at: the asset's pitch, which the WAV has unless it's been changed in the inspector. The pitch of
    // a rate is truncated, so the rate of a pitch is only worked out when they differ
    private static string WriteSound(ConversionContext context, IAsset asset, string stem)
    {
        var sound = (SoundEffect)asset;
        var wave = File.ReadAllBytes(asset.FullDataPath);
        if (ITwinSound.PitchOf(WaveFiles.RateOf(wave)) != sound.Pitch)
        {
            wave = WaveFiles.WithRate(wave, (uint)Math.Round(sound.Pitch * 48000.0 / 4096.0));
        }

        var file = stem + ".wav";
        context.Output.WriteBytes(file, WaveFiles.WithLoop(wave, sound.LoopStart, sound.LoopEnd));
        return file;
    }

    private static string WriteRawItem(ConversionContext context, IAsset asset, string stem)
    {
        var file = stem + BinaryExtension;
        context.Output.WriteBytes(file, asset.GetData<RawItemData>().GetBytes());
        return file;
    }

    // Its command pack compiled like a build compiles it, into a file of its own: the port runs the game's bytecode
    private static string WriteObject(ConversionContext context, IAsset asset, string stem)
    {
        var data = asset.GetData<GameObjectData>();
        var json = DataOf(asset);
        json.Remove(nameof(GameObjectData.BehaviourPack));
        var pack = data.GetCompiledPack(context.Factory).ItemOf<ITwinBehaviourCommandPack>(asset);
        context.Output.WriteBytes(stem + PackExtension, Bytes(pack));
        var file = stem + JsonExtension;
        context.Output.WriteJson(file, Document(asset, json));
        return file;
    }

    private static string WriteGraph(ConversionContext context, IAsset asset, string stem)
    {
        var data = asset.GetData<BehaviourGraphData>();
        var compile = data.GetCompiledBehaviour(context.Factory);
        var item = compile.ItemOf<ITwinBehaviourGraph>(asset);
        item.SetID(asset.ExportTwinID);
        item.Compile();
        var file = stem + BinaryExtension;
        context.Output.WriteBytes(file, Bytes(item));
        if (compile.Contains<TwinBehaviourStarter>())
        {
            context.Output.WriteBytes(stem + StarterExtension, Bytes(compile.Get<TwinBehaviourStarter>()));
        }

        return file;
    }

    private static string WriteSequence(ConversionContext context, IAsset asset, string stem)
    {
        var item = asset.GetData<BehaviourCommandsSequenceData>().Export(context.Factory);
        item.SetID(asset.ExportTwinID);
        item.Compile();
        var file = stem + BinaryExtension;
        context.Output.WriteBytes(file, Bytes(item));
        return file;
    }

    // Read the way the build writes them
    private static byte[] Bytes(ITwinSerializable item)
    {
        using var stream = new MemoryStream(item.GetLength());
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        writer.Flush();
        return stream.ToArray();
    }
}
