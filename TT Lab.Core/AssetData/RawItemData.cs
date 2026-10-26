using System;
using System.IO;
using Newtonsoft.Json;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Raw;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.AssetData;

// A raw item's bytes, its .bin data file as they are. A plugin's format of its slot (RawItemFormats) shows them as its model in the
// inspector, encoded into the bytes again when they're saved or built: only a model that encodes to something else than it did when it was
// read changes them, so a format that doesn't give the same bytes back changes nothing until its model is edited
internal sealed class RawItemData : AbstractAssetData
{
    private readonly object _lock = new();
    private Byte[] _bytes = [];
    // The bytes as its file has them, what tells an edit
    private Byte[] _saved = [];
    private bool _isDecoded;
    private object? _decoded;
    // What the format encoded the model to when it was read, what tells an edit of the model
    private Byte[]? _encodedAsRead;

    [JsonConstructor]
    internal RawItemData() : base(null!)
    {
    }

    public RawItemData(IAsset owner) : base(owner)
    {
    }

    internal RawItemData(IAsset owner, Byte[] bytes) : base(owner)
    {
        _bytes = bytes;
        _saved = bytes;
    }

    [Editable(Hint = "How many bytes the item has, as it was read or last saved")]
    [EditorReadOnly]
    public Int32 Size => _bytes.Length;

    [Editable(Hint = "The item as the plugin's format of its slot reads it, written into its bytes when it's saved (which writes them back into the chunk's files). None without a plugin reading the slot: Replace from file... and Export as... take the bytes as they are")]
    public object? Decoded
    {
        get
        {
            lock (_lock)
            {
                Decode();
                return _decoded;
            }
        }
    }

    // The bytes as they are now, what the decoded model was edited to included
    public Byte[] GetBytes()
    {
        lock (_lock)
        {
            Encode();
            return _bytes;
        }
    }

    // Takes the place of the bytes (a .bin file imported), the decoded model read again of them
    public void Replace(Byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        lock (_lock)
        {
            _bytes = bytes;
            _isDecoded = false;
            _decoded = null;
            _encodedAsRead = null;
        }
    }

    // Whether the bytes aren't the ones its file has: replaced, or the decoded model edited
    internal bool HasChanged()
    {
        lock (_lock)
        {
            return !GetBytes().AsSpan().SequenceEqual(_saved);
        }
    }

    // Its file has them now (RawItem.Serialize): the copies written elsewhere (a history step's bytes) aren't its file
    internal void MarkSaved()
    {
        lock (_lock)
        {
            _saved = _bytes;
        }
    }

    private void Decode()
    {
        if (_isDecoded)
        {
            return;
        }

        _isDecoded = true;
        if (Owner is not RawItem item || RawItemFormats.For(item.Slot, item.Platform) is not { } format)
        {
            return;
        }

        _decoded = RawItemFormats.Decode(format, _bytes, item.Platform);
        if (_decoded == null)
        {
            return;
        }

        try
        {
            _encodedAsRead = RawItemFormats.Encode(format, _decoded, item.Platform, item.Alias);
        }
        catch (InvalidOperationException exception)
        {
            // A model it can't write back isn't shown, the bytes stay as they are
            Log.WriteLine(exception.Message, Log.LogType.Warning);
            _decoded = null;
        }
    }

    private void Encode()
    {
        if (_decoded == null || _encodedAsRead == null || Owner is not RawItem item || RawItemFormats.For(item.Slot, item.Platform) is not { } format)
        {
            return;
        }

        var encoded = RawItemFormats.Encode(format, _decoded, item.Platform, item.Alias);
        if (encoded.AsSpan().SequenceEqual(_encodedAsRead))
        {
            return;
        }

        _bytes = encoded;
        _encodedAsRead = encoded;
    }

    protected override void LoadInternal(String dataPath, JsonSerializerSettings? settings = null)
    {
        var bytes = File.ReadAllBytes(dataPath);
        lock (_lock)
        {
            _bytes = bytes;
            _saved = bytes;
            _isDecoded = false;
            _decoded = null;
            _encodedAsRead = null;
        }

        DisposedValue = false;
    }

    protected override void SaveInternal(String dataPath, JsonSerializerSettings? settings = null)
    {
        File.WriteAllBytes(dataPath, GetBytes());
    }

    internal override string GetStringified() => Convert.ToBase64String(GetBytes());

    internal override byte[] GetFingerprint() => GetBytes();

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
    }

    public override ITwinItem Export(ITwinItemFactory factory) => new BaseTwinItem(GetBytes());

    protected override void Dispose(Boolean disposing)
    {
        lock (_lock)
        {
            _bytes = [];
            _saved = [];
            _decoded = null;
            _encodedAsRead = null;
        }
    }
}
