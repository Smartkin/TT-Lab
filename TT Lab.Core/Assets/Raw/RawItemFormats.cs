using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets.Factory;
using TT_Lab.Plugins;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets.Raw;

// What a plugin makes of the bytes of a kind of raw item (an item TwinTech doesn't read, RawItem): a model the inspector shows and edits,
// encoded again into the bytes when the item is saved, which writes them back into the chunk's files. Its ID starts with its plugin's ID and a
// '/' (smartkin.notes/text)
public abstract class RawItemFormat
{
    public abstract string Id { get; }

    public abstract string Name { get; }

    // Whether it reads the items of the slot of the version's files
    public abstract bool Reads(ChunkSlot slot, GamePlatform platform);

    // The model of the bytes, an object whose [Editable] properties the inspector shows
    public abstract object Decode(ReadOnlySpan<Byte> bytes, GamePlatform platform);

    // The bytes of the model Decode gave, edited
    public abstract Byte[] Encode(object model, GamePlatform platform);
}

// The raw items' formats (RawItemFormat), a plugin's in the order they're registered: the first that reads a slot is its. Read while a
// plugin's core part registers, so the list is replaced whole. A plugin's format can't take another's ID; one registered again takes the first
// one's place. What a format's functions throw is logged once and the item is shown as its bytes; a format that can't encode an edited model
// fails the save naming it, the edit isn't dropped
public static class RawItemFormats
{
    private static readonly object Lock = new();
    private static volatile RawItemFormat[] _formats = [];

    static RawItemFormats()
    {
        ExtensionLedger.AddRegistry(nameof(RawItemFormats), id => Remove((string)id));
    }

    internal static IReadOnlyList<RawItemFormat> All => _formats;

    public static void Register(RawItemFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentException.ThrowIfNullOrWhiteSpace(format.Id, nameof(format));
        if (!ExtensionLedger.Claim(nameof(RawItemFormats), format.Id, ExtensionLedger.OwnerOf(format), format.Name, idKey: true))
        {
            return;
        }

        lock (Lock)
        {
            var formats = _formats.ToList();
            var index = formats.FindIndex(registered => registered.Id == format.Id);
            if (index >= 0)
            {
                formats[index] = format;
            }
            else
            {
                formats.Add(format);
            }

            _formats = formats.ToArray();
        }
    }

    internal static bool Remove(string id)
    {
        ExtensionLedger.Release(nameof(RawItemFormats), id);
        lock (Lock)
        {
            var formats = _formats.Where(format => format.Id != id).ToArray();
            var removed = formats.Length != _formats.Length;
            _formats = formats;
            return removed;
        }
    }

    internal static RawItemFormat? Find(string id) => _formats.FirstOrDefault(format => format.Id == id);

    // The format reading the items of the slot of the version's files, none when no format does
    internal static RawItemFormat? For(ChunkSlot slot, GamePlatform platform)
    {
        return _formats.FirstOrDefault(format => PluginCallbacks.Call(OwnerOf(format), $"{format.Name}'s Reads", () => format.Reads(slot, platform), () => false));
    }

    // The model of the bytes, none when the format throws
    internal static object? Decode(RawItemFormat format, ReadOnlySpan<Byte> bytes, GamePlatform platform)
    {
        var copy = bytes.ToArray();
        return PluginCallbacks.Call<object?>(OwnerOf(format), $"{format.Name}'s Decode", () => format.Decode(copy, platform), () => null);
    }

    // The bytes of the model, the format's failure an exception naming it and its plugin
    internal static Byte[] Encode(RawItemFormat format, object model, GamePlatform platform, string item)
    {
        try
        {
            return format.Encode(model, platform) ?? throw new InvalidOperationException("it gave no bytes");
        }
        catch (Exception exception)
        {
            var owner = OwnerOf(format);
            throw new InvalidOperationException($"{format.Name}{(owner == null ? string.Empty : $" of {owner}")} couldn't write {item}: {exception.Message}", exception);
        }
    }

    private static PluginInfo? OwnerOf(RawItemFormat format) => ExtensionLedger.OwnerOfKey(nameof(RawItemFormats), format.Id);
}
