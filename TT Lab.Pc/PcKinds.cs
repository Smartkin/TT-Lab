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
    // The disc's own files and what's told of the package itself
    public const string DiscFile = "DiscFile";
    public const string Package = "Package";

    public const string ModelExtension = ".tlm";
    public const string JsonExtension = ".json";
    public const string BinaryExtension = ".bin";
    public const string StarterExtension = ".starter.bin";
    public const string PackExtension = ".pack.bin";

    // Spoken sound effects by the languages' folders, whose links leave the language out
    public const string LanguageInPath = "{language}";

    private static readonly Dictionary<Type, string> Languages = new()
    {
        [typeof(SoundEffectEN)] = "English",
        [typeof(SoundEffectFR)] = "French",
        [typeof(SoundEffectGR)] = "German",
        [typeof(SoundEffectIT)] = "Italian",
        [typeof(SoundEffectSP)] = "Spanish",
        [typeof(SoundEffectJP)] = "Japanese"
    };

    // Entries of the package made of the asset's data file as it is, models with their links rewritten
    private static readonly Dictionary<Type, string> Models = new()
    {
        [typeof(OGI)] = Model,
        [typeof(Skydome)] = Skydome,
        [typeof(Mesh)] = Mesh,
        // Parts of models, kept whole in what they're part of: the game's don't come here (internal), a plugin's or a project's own could
        [typeof(TT_Lab.Assets.Graphics.Model)] = "Model",
        [typeof(RigidModel)] = "RigidModel",
        [typeof(Skin)] = "Skin",
        [typeof(BlendSkin)] = "BlendSkin",
        [typeof(LodModel)] = "LodModel",
        [typeof(Collision)] = Collision,
        [typeof(DynamicScenery)] = DynamicScenery
    };

    // Entries made of the data's JSON
    private static readonly Dictionary<Type, string> Documents = new()
    {
        [typeof(Material)] = Material,
        [typeof(GameObject)] = GameObject,
        [typeof(CollisionSurface)] = Surface,
        [typeof(InstanceTemplate)] = Template,
        [typeof(DefaultParticles)] = DefaultParticles,
        [typeof(PTC)] = DiscFile,
        [typeof(UiSoundLibrary)] = DiscFile,
        // A default chunk's own, a level chunk's are in its file
        [typeof(ObjectInstance)] = nameof(ObjectInstance),
        [typeof(Trigger)] = nameof(Trigger),
        [typeof(Camera)] = nameof(Camera),
        [typeof(Position)] = nameof(Position),
        [typeof(TT_Lab.Assets.Instance.Path)] = nameof(TT_Lab.Assets.Instance.Path),
        [typeof(AiPosition)] = nameof(AiPosition),
        [typeof(AiPath)] = nameof(AiPath),
        [typeof(ChunkLinks)] = nameof(ChunkLinks),
        [typeof(Particles)] = nameof(Particles)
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
        [typeof(TextFile)] = DiscFile,
        [typeof(SaveIcon)] = DiscFile
    };

    // Files of the levels' own
    private static readonly HashSet<Type> LevelTypes = [typeof(LevelChunk), typeof(Scenery)];

    // What the port has no file of: TT Lab's own bookkeeping
    private static readonly HashSet<Type> NeverMade = [typeof(Folder), typeof(Package), typeof(TT_Lab.Assets.DiscFile)];

    public static bool Knows(Type type) => KindOf(type) != null || IsLevels(type) || IsNeverMade(type);

    public static bool IsNeverMade(Type type) => NeverMade.Contains(type);

    public static bool IsLevels(Type type) => LevelTypes.Contains(type);

    public static bool IsModel(Type type) => Models.ContainsKey(type);

    public static bool IsDocument(Type type) => Documents.ContainsKey(type);

    // The kind of the entry made of an asset type, none for what has none
    public static string? KindOf(Type type)
    {
        return Models.GetValueOrDefault(type) ?? Documents.GetValueOrDefault(type) ?? Others.GetValueOrDefault(type);
    }

    // The language of a spoken sound effect, none for the ones every language shares
    public static string? LanguageOf(Type type) => Languages.GetValueOrDefault(type);

    // Kinds whose entries stand for every asset of the same content, whichever level or name it has
    public static bool IsShared(string kind) => kind is Texture or SoundEffect or Material;
}
