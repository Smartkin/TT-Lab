#pragma warning disable CS1591
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace Twinsanity.TwinsanityInterchange.Common.Cutscenes;

/// <summary>
/// A joint's settings in a cutscene's block of values (8 bytes): its flags (how many of its channels are static in the low nibble and
/// animated in the high one, the channel count in bits 8-11, which is what the game reads), a bit per static channel from bit 0, and
/// where its static values and its values in each frame start
/// </summary>
public class TwinCutsceneJoint : ITwinSerializable
{
    public UInt16 Flags { get; set; }
    public UInt16 StaticChannels { get; set; }
    public UInt16 StaticIndex { get; set; }
    public UInt16 FrameIndex { get; set; }

    /// <summary>
    /// The channels the game reads of the joint (bits 8-11 of its flags)
    /// </summary>
    public Int32 ChannelCount => Flags >> 0x8 & 0xF;

    public Boolean IsStatic(Int32 channel)
    {
        return (StaticChannels >> channel & 0x1) != 0;
    }

    public void Read(BinaryReader reader, Int32 length)
    {
        Flags = reader.ReadUInt16();
        StaticChannels = reader.ReadUInt16();
        StaticIndex = reader.ReadUInt16();
        FrameIndex = reader.ReadUInt16();
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(Flags);
        writer.Write(StaticChannels);
        writer.Write(StaticIndex);
        writer.Write(FrameIndex);
    }

    public void Compile()
    {
    }

    public Int32 GetLength()
    {
        return 8;
    }
}

/// <summary>
/// A block of a cutscene's values, read the way the game reads a dynamic scenery model's animation (4 byte floats) and an animation's
/// joints (16 bit values): a layout word (the joints in bits 0-6, the channels in bits 7-10, the static values in bits 11-21, the values a
/// frame in bits 22-31), the frames, then, only when there are frames, every joint's settings, the static values and each frame's values.
/// The game reads nothing more of a block without frames, which keeps its layout as it was (<see cref="EmptyLayout"/>)
/// </summary>
public abstract class TwinCutsceneBlock<T> : ITwinSerializable where T : struct
{
    public const Int32 MostJoints = 0x7F;
    public const Int32 MostChannels = 0xF;
    public const Int32 MostStaticValues = 0x7FF;
    public const Int32 MostValuesAFrame = 0x3FF;

    /// <summary>
    /// Bits 7-10 of the layout: the channels of a joint. The game copies an animation's joints working its values a frame out again as
    /// the joints times these less the static values, so an animation's block has to have them right (9, or a facial animation's shapes)
    /// </summary>
    public Int32 Channels { get; set; }

    /// <summary>
    /// The layout of a block without frames, whose data the game doesn't read
    /// </summary>
    public Int32 EmptyLayout { get; set; }

    public List<TwinCutsceneJoint> Joints { get; set; } = new();
    public List<T> StaticValues { get; set; } = new();
    public List<T[]> FrameValues { get; set; } = new();

    protected abstract Int32 ValueSize { get; }

    protected abstract T ReadValue(BinaryReader reader);

    protected abstract void WriteValue(BinaryWriter writer, T value);

    /// <summary>
    /// Whether two values have the same bits
    /// </summary>
    protected abstract Boolean IsSame(T first, T second);

    public Int32 Frames => FrameValues.Count;

    public Int32 ValuesAFrame => FrameValues.Count == 0 ? 0 : FrameValues[0].Length;

    public Int32 Layout => Frames == 0
        ? EmptyLayout
        : Joints.Count | Channels << 0x7 | StaticValues.Count << 0xB | ValuesAFrame << 0x16;

    public void Read(BinaryReader reader, Int32 length)
    {
        var layout = reader.ReadInt32();
        var frames = reader.ReadUInt16();
        Joints.Clear();
        StaticValues.Clear();
        FrameValues.Clear();
        Channels = 0;
        EmptyLayout = 0;
        if (frames == 0)
        {
            EmptyLayout = layout;
            return;
        }

        var joints = layout & MostJoints;
        Channels = layout >> 0x7 & MostChannels;
        var statics = layout >> 0xB & MostStaticValues;
        var valuesAFrame = (Int32)((UInt32)layout >> 0x16);
        for (var i = 0; i < joints; i++)
        {
            var joint = new TwinCutsceneJoint();
            joint.Read(reader, length);
            Joints.Add(joint);
        }

        for (var i = 0; i < statics; i++)
        {
            StaticValues.Add(ReadValue(reader));
        }

        for (var frame = 0; frame < frames; frame++)
        {
            var values = new T[valuesAFrame];
            for (var i = 0; i < valuesAFrame; i++)
            {
                values[i] = ReadValue(reader);
            }

            FrameValues.Add(values);
        }
    }

    public void Write(BinaryWriter writer)
    {
        Check();
        writer.Write(Layout);
        writer.Write((UInt16)Frames);
        if (Frames == 0)
        {
            return;
        }

        foreach (var joint in Joints)
        {
            joint.Write(writer);
        }

        foreach (var value in StaticValues)
        {
            WriteValue(writer, value);
        }

        foreach (var values in FrameValues)
        {
            foreach (var value in values)
            {
                WriteValue(writer, value);
            }
        }
    }

    public void Compile()
    {
    }

    public Int32 GetLength()
    {
        return Frames == 0 ? 6 : 6 + Joints.Count * 8 + (StaticValues.Count + Frames * ValuesAFrame) * ValueSize;
    }

    /// <summary>
    /// The first joint's channels at a frame, the way the game finds them (FindFrameValues): the static ones from the joint's static
    /// index on, the animated ones from its index in the frame's values on, as many as its flags say
    /// </summary>
    public T[] ChannelsAt(Int32 frame)
    {
        var joint = FirstJoint();
        var channels = new T[joint.ChannelCount];
        var staticAt = joint.StaticIndex;
        var animatedAt = joint.FrameIndex;
        for (var channel = 0; channel < channels.Length; channel++)
        {
            channels[channel] = joint.IsStatic(channel) ? StaticValues[staticAt++] : FrameValues[frame][animatedAt++];
        }

        return channels;
    }

    /// <summary>
    /// Makes the block one joint of the rows' channels (a row a frame): the channels whose bits never change are static values, and a
    /// block of nothing but static ones has a frame of no values, the way the game's own blocks are
    /// </summary>
    public void SetFrames(IReadOnlyList<T[]> rows)
    {
        if (rows.Count == 0)
        {
            throw new ArgumentException("A block of values needs a frame at least", nameof(rows));
        }

        var channels = rows[0].Length;
        if (channels > MostChannels || rows.Any(row => row.Length != channels))
        {
            throw new ArgumentException($"A block's rows have to have the same channels, {MostChannels} at most", nameof(rows));
        }

        var isStatic = Enumerable.Range(0, channels).Select(channel => rows.All(row => IsSame(row[channel], rows[0][channel]))).ToArray();
        var animated = Enumerable.Range(0, channels).Where(channel => !isStatic[channel]).ToArray();
        var statics = channels - animated.Length;
        Channels = channels;
        EmptyLayout = 0;
        Joints = new List<TwinCutsceneJoint>
        {
            new()
            {
                Flags = (UInt16)(statics | animated.Length << 0x4 | channels << 0x8),
                StaticChannels = (UInt16)Enumerable.Range(0, channels).Where(channel => isStatic[channel]).Sum(channel => 1 << channel),
            },
        };
        StaticValues = Enumerable.Range(0, channels).Where(channel => isStatic[channel]).Select(channel => rows[0][channel]).ToList();
        FrameValues = animated.Length == 0
            ? new List<T[]> { Array.Empty<T>() }
            : rows.Select(row => animated.Select(channel => row[channel]).ToArray()).ToList();
    }

    protected TwinCutsceneJoint FirstJoint()
    {
        if (Frames == 0 || Joints.Count == 0)
        {
            throw new InvalidOperationException("A block without frames has no values: the game reads whatever is where its data would be");
        }

        return Joints[0];
    }

    private void Check()
    {
        if (Frames > UInt16.MaxValue)
        {
            throw new InvalidOperationException($"A block of {Frames} frames: its count is 16 bits");
        }

        if (Frames == 0)
        {
            return;
        }

        if (Joints.Count > MostJoints || Channels > MostChannels || Channels < 0 || StaticValues.Count > MostStaticValues || ValuesAFrame > MostValuesAFrame)
        {
            throw new InvalidOperationException($"A block of {Joints.Count} joints of {Channels} channels, {StaticValues.Count} static values and {ValuesAFrame} values a frame doesn't fit its layout word ({MostJoints}, {MostChannels}, {MostStaticValues} and {MostValuesAFrame} at most)");
        }

        if (FrameValues.Any(values => values.Length != ValuesAFrame))
        {
            throw new InvalidOperationException("Every frame of a block has as many values: its layout counts them once");
        }
    }
}

/// <summary>
/// A cutscene's block of 4 byte floats: a track's values, its end values, a camera's shot (a dynamic scenery model's animation to the game)
/// </summary>
public class TwinCutsceneFloats : TwinCutsceneBlock<Single>
{
    protected override Int32 ValueSize => 4;

    protected override Single ReadValue(BinaryReader reader)
    {
        return reader.ReadSingle();
    }

    protected override void WriteValue(BinaryWriter writer, Single value)
    {
        writer.Write(value);
    }

    protected override Boolean IsSame(Single first, Single second)
    {
        return BitConverter.SingleToInt32Bits(first) == BitConverter.SingleToInt32Bits(second);
    }

    /// <summary>
    /// The first joint's channels a share of the way from a frame to the next, the way a track plays them: the game reads the next frame
    /// whatever the share, so a part's tracks have a frame more than it plays
    /// </summary>
    public Single[] Sample(Int32 frame, Single share)
    {
        var joint = FirstJoint();
        var channels = ChannelsAt(frame);
        var animated = Enumerable.Range(0, channels.Length).Any(channel => !joint.IsStatic(channel));
        if (!animated)
        {
            return channels;
        }

        if (frame + 1 >= Frames)
        {
            throw new ArgumentOutOfRangeException(nameof(frame), $"Frame {frame} of {Frames}: the game reads the frame after it too");
        }

        var next = ChannelsAt(frame + 1);
        for (var channel = 0; channel < channels.Length; channel++)
        {
            if (!joint.IsStatic(channel))
            {
                channels[channel] = next[channel] * share + channels[channel] * (1 - share);
            }
        }

        return channels;
    }

    public static TwinCutsceneFloats OfFrames(IReadOnlyList<Single[]> rows)
    {
        var block = new TwinCutsceneFloats();
        block.SetFrames(rows);
        return block;
    }
}

/// <summary>
/// A cutscene's block of 16 bit values: an animation's joints or blend shapes as a chunk's animation keeps them (without the animation's
/// first word), or the camera's cuts (4096ths)
/// </summary>
public class TwinCutsceneShorts : TwinCutsceneBlock<Int16>
{
    protected override Int32 ValueSize => 2;

    protected override Int16 ReadValue(BinaryReader reader)
    {
        return reader.ReadInt16();
    }

    protected override void WriteValue(BinaryWriter writer, Int16 value)
    {
        writer.Write(value);
    }

    protected override Boolean IsSame(Int16 first, Int16 second)
    {
        return first == second;
    }

    public static TwinCutsceneShorts OfFrames(IReadOnlyList<Int16[]> rows)
    {
        var block = new TwinCutsceneShorts();
        block.SetFrames(rows);
        return block;
    }

    /// <summary>
    /// The block of an animation's data (its main or facial data as <c>TwinAnimation</c>'s and <c>TwinMorphAnimation</c>'s Write write it)
    /// </summary>
    public static TwinCutsceneShorts OfAnimationData(Byte[] data)
    {
        var block = new TwinCutsceneShorts();
        using var reader = new BinaryReader(new MemoryStream(data));
        block.Read(reader, data.Length);
        if (reader.BaseStream.Position != data.Length)
        {
            throw new InvalidDataException($"An animation's data of {data.Length} bytes isn't one block of values ({reader.BaseStream.Position} read)");
        }

        return block;
    }
}
