using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets.Factory;
using TT_Lab.Plugins;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets.Raw;

/// <summary>
/// What a plugin makes of the bytes of a kind of raw item: unpacking the game's files keeps every item TwinTech doesn't read as a raw item
/// asset of its chunk and slot, and a format that reads the slot gives the inspector a model of its bytes to show and edit, encoded into the
/// bytes again when the item is saved, which writes them back into the chunk's files from then on. Registered in
/// <see cref="RawItemFormats"/>
/// </summary>
/// <remarks>
/// Its functions run wherever the item's data is loaded and saved, any thread, and get no project state: they're pure conversions of bytes.
/// TT Lab encodes the model once as it's read and writes the bytes back only once an edit makes it encode otherwise, so an item nobody edits
/// keeps its bytes even when <see cref="Encode"/> doesn't give back exactly what <see cref="Decode"/> read; a model that can't be encoded as
/// it's read isn't shown.
/// </remarks>
/// <example>
/// The sample plugin's notes in the scenery's unused item 3, read back as text:
/// <code>
/// public sealed class NotesTextFormat : RawItemFormat
/// {
///     public override string Id => "smartkin.notes/notes-text";
///     public override string Name => "Notes";
///
///     public override bool Reads(ChunkSlot slot, GamePlatform platform) => slot == ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM);
///
///     public override object Decode(ReadOnlySpan&lt;byte&gt; bytes, GamePlatform platform) => new SlotNotes { Text = Encoding.UTF8.GetString(bytes) };
///
///     public override byte[] Encode(object model, GamePlatform platform) => Encoding.UTF8.GetBytes(((SlotNotes)model).Text);
/// }
///
/// public sealed class SlotNotes
/// {
///     [Editable(Caption = "Notes")]
///     public string Text { get; set; } = string.Empty;
/// }
/// </code>
/// </example>
public abstract class RawItemFormat
{
    /// <summary>
    /// A format, which the plugin registers with <see cref="RawItemFormats.Register"/>
    /// </summary>
    protected RawItemFormat()
    {
    }

    /// <summary>
    /// The format's ID, its plugin's ID and a '/' first (<c>smartkin.notes/notes-text</c>)
    /// </summary>
    public abstract string Id { get; }

    /// <summary>
    /// What it reads, for messages and the Plugins window
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// Whether it reads the items of the slot of the version's files. The first registered format that does is the slot's. What it throws
    /// is logged once and taken for no
    /// </summary>
    public abstract bool Reads(ChunkSlot slot, GamePlatform platform);

    /// <summary>
    /// The model of the bytes: an object whose properties marked <see cref="Attributes.EditableAttribute"/> the inspector shows. What it
    /// throws is logged once and the item is shown as its size alone
    /// </summary>
    /// <param name="bytes">The item's bytes, a copy</param>
    /// <param name="platform">The version of the game the item is of</param>
    public abstract object Decode(ReadOnlySpan<Byte> bytes, GamePlatform platform);

    /// <summary>
    /// The bytes of a model <see cref="Decode"/> gave, edited or not. What it throws fails the save naming the format and its plugin, the
    /// edit isn't dropped
    /// </summary>
    /// <param name="model">The model</param>
    /// <param name="platform">The version of the game the item is of</param>
    public abstract Byte[] Encode(object model, GamePlatform platform);
}

/// <summary>
/// The raw items' formats (<see cref="RawItemFormat"/>), the plugins' in the order they're registered: the first that reads a slot is its
/// </summary>
public static class RawItemFormats
{
    private static readonly object Lock = new();
    private static volatile RawItemFormat[] _formats = [];

    static RawItemFormats()
    {
        ExtensionLedger.AddRegistry(nameof(RawItemFormats), id => Remove((string)id));
    }

    internal static IReadOnlyList<RawItemFormat> All => _formats;

    /// <summary>
    /// Adds a format, owned by the plugin registering it (call it from its core part's entry point); an ID registered again is the last
    /// format's, in the first one's place. A plugin can't take another plugin's ID: that's refused with a warning naming both. Safe from any
    /// thread
    /// </summary>
    /// <exception cref="ArgumentException">The format has no ID</exception>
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
