using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets.Raw;

// An item of a chunk's files TwinTech doesn't read (a plain BaseTwinItem or BaseTwinSection: the scenery's unused items 1 to 3, the code's
// unused section, the default chunk's collision), kept as its bytes in a .bin data file, named after its slot and listed in its chunk's
// resources. The build leaves the factory's placeholder in its slot until the item is written back (its bytes replaced, or its decoded model
// edited, RawItemFormats), so a project unpacked from the game builds the files it built before raw items were kept
internal sealed class RawItem : SerializableInstance
{
    // No section of its own, its slot says where it goes: a number no item's section has, so what looks for a chunk's resource by its
    // section (the scenery's 0, the links' 5) never takes it
    public const UInt32 NoSection = UInt32.MaxValue;

    protected override String DataExt => ".bin";
    public override UInt32 Section => NoSection;
    public override String IconPath => "Common_Node.png";
    public override bool IsInScenery => Slot.File == ChunkFile.Scenery;

    [JsonProperty(Required = Required.Always)]
    [JsonConverter(typeof(ChunkSlotConverter))]
    public ChunkSlot Slot { get; set; } = new(ChunkFile.Resources, [], 0);

    // The version of the game whose files it was read from, the one its format reads it for
    [JsonProperty(Required = Required.Always)]
    [JsonConverter(typeof(StringEnumConverter))]
    public GamePlatform Platform { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Whether building puts its bytes into its chunk's files: set once they're replaced (Replace from file...) or what a plugin's format reads of them is edited. Unticked, the build writes what it wrote before TT Lab kept raw items: the empty item of the slots it has one of, nothing in the others")]
    public Boolean WrittenBack { get; set; }

    [Editable(Hint = "Where the item is in its chunk's files: the scenery's or the resources' file, the sections down to it and its ID")]
    [EditorReadOnly]
    public String Location => Slot.ToString();

    public RawItem()
    {
    }

    internal RawItem(LabURI package, String chunk, ChunkSlot slot, GamePlatform platform, Byte[] bytes) : base(package, slot.Item, RawItemNames.Of(slot), chunk, null)
    {
        Slot = slot;
        Platform = platform;
        AssetData = new RawItemData(this, bytes);
    }

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData!.Disposed)
        {
            AssetData = new RawItemData(this);
            AssetData.Load(DataLoadPath);
        }

        return AssetData;
    }

    // Bytes that aren't its file's any more (replaced, or its decoded model edited) go into its chunk's files from then on
    public override void Serialize(SerializationFlags serializationFlags = SerializationFlags.None)
    {
        var data = serializationFlags.HasFlag(SerializationFlags.SaveData) && IsLoaded ? AssetData as RawItemData : null;
        if (data?.HasChanged() == true)
        {
            WrittenBack = true;
        }

        base.Serialize(serializationFlags);
        data?.MarkSaved();
    }

    // Its bytes take the place of the factory's placeholder in its slot (ChunkSlots: one writer a slot, a plugin's asset of the same slot is
    // refused naming both); not written back, the placeholder stays
    public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
    {
        if (!WrittenBack || factory.Chunk is not { } chunk)
        {
            return;
        }

        var data = (RawItemData)GetData();
        ChunkSlots.Put(chunk, this, Slot, new BaseTwinItem(data.GetBytes()));
        DisposeData();
    }
}

// A slot as its file's name, the IDs of the sections down to it and its ID: {"File": "Scenery", "Sections": [], "Item": 3}
internal sealed class ChunkSlotConverter : JsonConverter<ChunkSlot>
{
    public override void WriteJson(JsonWriter writer, ChunkSlot value, JsonSerializer serializer)
    {
        writer.WriteStartObject();
        writer.WritePropertyName(nameof(ChunkSlot.File));
        writer.WriteValue(value.File.ToString());
        writer.WritePropertyName(nameof(ChunkSlot.Sections));
        writer.WriteStartArray();
        foreach (var section in value.Sections)
        {
            writer.WriteValue(section);
        }

        writer.WriteEndArray();
        writer.WritePropertyName(nameof(ChunkSlot.Item));
        writer.WriteValue(value.Item);
        writer.WriteEndObject();
    }

    public override ChunkSlot ReadJson(JsonReader reader, Type objectType, ChunkSlot existingValue, bool hasExistingValue, JsonSerializer serializer)
    {
        var json = JObject.Load(reader);
        var file = json[nameof(ChunkSlot.File)]?.Value<string>();
        if (file == null || !Enum.TryParse<ChunkFile>(file, out var chunkFile) || json[nameof(ChunkSlot.Item)] is not { Type: JTokenType.Integer } item)
        {
            throw new JsonSerializationException($"A raw item's slot needs its file ({string.Join(" or ", Enum.GetNames<ChunkFile>())}) and its item's ID");
        }

        var sections = json[nameof(ChunkSlot.Sections)] is JArray array ? array.Select(section => section.Value<UInt32>()).ToArray() : [];
        return new ChunkSlot(chunkFile, sections, item.Value<UInt32>());
    }
}

// What a raw item is named after: its slot's file (the scenery's, the resources' has no name), the sections down to it and its ID, by what
// TwinTech's constants call them where they have a name: "Code_Unused", "Scenery_Unused_1", the default chunk's "Collision"
internal static class RawItemNames
{
    private static readonly Dictionary<UInt32, string> ResourcesRoot = new()
    {
        [0] = "Layout_1", [1] = "Layout_2", [2] = "Layout_3", [3] = "Layout_4", [4] = "Layout_5", [5] = "Layout_6", [6] = "Layout_7", [7] = "Layout_8",
        [8] = "Particles", [9] = "Collision", [10] = "Code", [11] = "Graphics",
    };

    private static readonly Dictionary<UInt32, string> SceneryRoot = new()
    {
        [0] = "Scenery", [1] = "Unused_1", [2] = "Unused_2", [3] = "Unused_3", [4] = "DynamicScenery", [5] = "Links", [6] = "Graphics",
    };

    private static readonly Dictionary<UInt32, string> Code = new()
    {
        [0] = "GameObjects", [1] = "Behaviours", [2] = "Animations", [3] = "OGIs", [4] = "CommandSequences", [5] = "Unused", [6] = "Sounds",
        [7] = "English", [8] = "French", [9] = "German", [10] = "Spanish", [11] = "Italian", [12] = "Japanese",
    };

    private static readonly Dictionary<UInt32, string> Graphics = new()
    {
        [0] = "Textures", [1] = "Materials", [2] = "Models", [3] = "RigidModels", [4] = "Skins", [5] = "BlendSkins", [6] = "Meshes", [7] = "LODs",
        [8] = "Skydomes",
    };

    private static readonly Dictionary<UInt32, string> Layout = new()
    {
        [0] = "Templates", [1] = "AiPositions", [2] = "AiPaths", [3] = "Positions", [4] = "Paths", [5] = "Surfaces", [6] = "Instances",
        [7] = "Triggers", [8] = "Cameras",
    };

    public static string Of(ChunkSlot slot)
    {
        var parts = new List<string>();
        if (slot.File == ChunkFile.Scenery)
        {
            parts.Add("Scenery");
        }

        var names = slot.File == ChunkFile.Scenery ? SceneryRoot : ResourcesRoot;
        foreach (var section in slot.Sections)
        {
            parts.Add(names?.GetValueOrDefault(section) ?? $"Section_{section:X}");
            names = names?.GetValueOrDefault(section) switch
            {
                "Code" => Code,
                "Graphics" => Graphics,
                { } name when name.StartsWith("Layout_", StringComparison.Ordinal) => Layout,
                _ => null,
            };
        }

        parts.Add(names?.GetValueOrDefault(slot.Item) ?? $"Item_{slot.Item:X}");
        return string.Join('_', parts);
    }
}
