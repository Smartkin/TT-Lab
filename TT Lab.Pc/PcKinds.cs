using System;
using System.Collections.Generic;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Raw;

namespace TT_Lab.Pc;

// What's made of each asset type: the package's entries by kind, the levels' own files, or nothing. A type TT Lab has that isn't here is a test's
// failure (TypeKeys.AssetTypes), a plugin's type a warning of the conversion's: the port can't read what only a plugin knows
internal static class PcKinds
{
    public const string Texture = "Texture";
    public const string SoundEffect = "SoundEffect";
    public const string Material = "Material";
    public const string Mesh = "Mesh";
    public const string Collision = "Collision";
    public const string DynamicScenery = "DynamicScenery";
    public const string CommandPack = "CommandPack";
    public const string Starter = "Starter";
    public const string GameObject = "GameObject";
    public const string Model = "OGI";
    public const string Behaviour = "BehaviourGraph";
    public const string CommandSequence = "BehaviourCommandsSequence";
    public const string Surface = "CollisionSurface";
    public const string Template = "InstanceTemplate";
    public const string DefaultParticles = "DefaultParticles";
    public const string Skydome = "Skydome";
    public const string RawItem = "RawItem";
    // A cutscene's parts, at the game's paths of their number (CutScene/_nnn_ppp.cts)
    public const string Cutscene = "Cutscene";
    // The disc's own files and what's told of the package itself
    public const string DiscFile = "DiscFile";
    public const string Package = "Package";

    public const string ModelExtension = ".tlm";
    public const string JsonExtension = ".json";
    public const string BinaryExtension = ".bin";
    public const string StarterExtension = ".starter.bin";

    // Spoken sound effects are in their languages' folders, which links leave out
    public const string LanguageInPath = "{language}";
    public const string English = "English";

    private static readonly Dictionary<Type, string> Languages = new()
    {
        [typeof(SoundEffectEN)] = English,
        [typeof(SoundEffectFR)] = "French",
        [typeof(SoundEffectGR)] = "German",
        [typeof(SoundEffectIT)] = "Italian",
        [typeof(SoundEffectSP)] = "Spanish",
        [typeof(SoundEffectJP)] = "Japanese"
    };

    // Entries of the package made of the asset's model file, its links rewritten
    private static readonly Dictionary<Type, string> Models = new()
    {
        [typeof(OGI)] = Model,
        [typeof(Skydome)] = Skydome,
        [typeof(Mesh)] = Mesh
    };

    // Entries made of the data's JSON
    private static readonly Dictionary<Type, string> Documents = new()
    {
        [typeof(Material)] = Material,
        [typeof(GameObject)] = GameObject,
        [typeof(CollisionSurface)] = Surface,
        [typeof(InstanceTemplate)] = Template,
        [typeof(DefaultParticles)] = DefaultParticles
    };

    // Entries of other contents
    private static readonly Dictionary<Type, string> Others = new()
    {
        [typeof(Texture)] = Texture,
        [typeof(SoundEffect)] = SoundEffect,
        [typeof(SoundEffectEN)] = SoundEffect,
        [typeof(SoundEffectFR)] = SoundEffect,
        [typeof(SoundEffectGR)] = SoundEffect,
        [typeof(SoundEffectIT)] = SoundEffect,
        [typeof(SoundEffectSP)] = SoundEffect,
        [typeof(SoundEffectJP)] = SoundEffect,
        [typeof(BehaviourGraph)] = Behaviour,
        [typeof(BehaviourCommandsSequence)] = CommandSequence,
        [typeof(RawItem)] = RawItem,
        [typeof(PSM)] = DiscFile,
        [typeof(Font)] = DiscFile,
        [typeof(PTC)] = DiscFile,
        [typeof(UiSoundLibrary)] = DiscFile,
        [typeof(TextFile)] = DiscFile,
        [typeof(SaveIcon)] = DiscFile,
        [typeof(TT_Lab.Assets.Cutscenes.Cutscene)] = Cutscene
    };

    // Files of the levels' own and what's in them
    private static readonly HashSet<Type> LevelTypes =
    [
        typeof(LevelChunk), typeof(Scenery), typeof(ObjectInstance), typeof(Trigger), typeof(Camera), typeof(Position), typeof(TT_Lab.Assets.Instance.Path), typeof(AiPosition), typeof(AiPath),
        typeof(ChunkLinks), typeof(Particles)
    ];

    // What has nothing of its own: TT Lab's bookkeeping, and what a model or a scenery is made of, which is in the file of what it's part of
    private static readonly HashSet<Type> NeverMade =
    [
        typeof(Folder), typeof(Package), typeof(TT_Lab.Assets.DiscFile),
        typeof(TT_Lab.Assets.Graphics.Model), typeof(RigidModel), typeof(Skin), typeof(BlendSkin), typeof(LodModel), typeof(Collision), typeof(DynamicScenery)
    ];

    public static bool Knows(Type type) => KindOf(type) != null || IsLevels(type) || IsNeverMade(type);

    public static bool IsNeverMade(Type type) => NeverMade.Contains(type);

    public static bool IsLevels(Type type) => LevelTypes.Contains(type);

    public static bool IsModel(Type type) => Models.ContainsKey(type);

    // The kind of the entry made of an asset type, none for what has none
    public static string? KindOf(Type type)
    {
        return Models.GetValueOrDefault(type) ?? Documents.GetValueOrDefault(type) ?? Others.GetValueOrDefault(type);
    }

    // The language of a spoken sound effect, none for the ones every language shares. English is what the release calls its own (the NTSC ones American)
    public static string? LanguageOf(Type type) => Languages.GetValueOrDefault(type);

    // A starter's entry is next to its graph's
    public static string StarterPathOf(string graph) => graph[..^BinaryExtension.Length] + StarterExtension;

    // Kinds whose entries stand for every asset of the same content, whichever level or name it has
    public static bool IsShared(string kind) => kind is Texture or SoundEffect or Material;
}
