#pragma warning disable CS1591
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace Twinsanity.TwinsanityInterchange.Common.Cutscenes;

/// <summary>
/// A cutscene's track of an instance: the model it plays (a model slot of the object whose instance queued the cutscene; the instance the
/// video controller was given for the model, a playable character's, else a bare instance made for it), its values (the position's x, y
/// and z, the turns about x, y and z in radians, shown above a half) a frame of the part at a time, its values at the end (what skipping
/// leaves), its animation's joints and blend shapes (150 frames at 25 a second whatever the part's length, restarted every part), and two
/// animations' data the game reads and never plays
/// </summary>
public class TwinCutsceneInstanceTrack : ITwinSerializable
{
    /// <summary>
    /// The word before the track, which the game skips
    /// </summary>
    public UInt32 Unused { get; set; }

    public UInt16 ModelSlot { get; set; }

    /// <summary>
    /// The byte saying the track has blend shapes, kept as read (the game reads any other than 0 as true)
    /// </summary>
    public Byte BlendShapesByte { get; set; }

    public TwinCutsceneFloats Values { get; set; } = new();
    public TwinCutsceneFloats EndValues { get; set; } = new();
    public TwinCutsceneShorts Joints { get; set; } = new();
    public TwinCutsceneShorts Unused34 { get; set; } = new();

    /// <summary>
    /// The blend shapes' weights (a facial animation's data), none without
    /// </summary>
    public TwinCutsceneShorts BlendShapes { get; set; }

    public TwinCutsceneShorts Unused40 { get; set; }

    public void Read(BinaryReader reader, Int32 length)
    {
        Unused = reader.ReadUInt32();
        ModelSlot = reader.ReadUInt16();
        BlendShapesByte = reader.ReadByte();
        Values = new TwinCutsceneFloats();
        Values.Read(reader, length);
        EndValues = new TwinCutsceneFloats();
        EndValues.Read(reader, length);
        Joints = new TwinCutsceneShorts();
        Joints.Read(reader, length);
        Unused34 = new TwinCutsceneShorts();
        Unused34.Read(reader, length);
        BlendShapes = null;
        Unused40 = null;
        if (BlendShapesByte == 0)
        {
            return;
        }

        BlendShapes = new TwinCutsceneShorts();
        BlendShapes.Read(reader, length);
        Unused40 = new TwinCutsceneShorts();
        Unused40.Read(reader, length);
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(Unused);
        writer.Write(ModelSlot);
        writer.Write(BlendShapesByteToWrite());
        Values.Write(writer);
        EndValues.Write(writer);
        Joints.Write(writer);
        Unused34.Write(writer);
        if (BlendShapes == null)
        {
            return;
        }

        BlendShapes.Write(writer);
        (Unused40 ?? new TwinCutsceneShorts()).Write(writer);
    }

    public void Compile()
    {
    }

    public Int32 GetLength()
    {
        var length = 7 + Values.GetLength() + EndValues.GetLength() + Joints.GetLength() + Unused34.GetLength();
        if (BlendShapes != null)
        {
            length += BlendShapes.GetLength() + (Unused40 ?? new TwinCutsceneShorts()).GetLength();
        }

        return length;
    }

    private Byte BlendShapesByteToWrite()
    {
        if (BlendShapes == null)
        {
            return 0;
        }

        return BlendShapesByte == 0 ? (Byte)1 : BlendShapesByte;
    }
}

/// <summary>
/// A cutscene's track of a sound: a sound slot of the queuing object, its values (the position's x, y and z, a channel nothing reads, the
/// volume) and its values at the end. The game only works the position and the volume out of them, it plays nothing
/// </summary>
public class TwinCutsceneSoundTrack : ITwinSerializable
{
    public UInt32 Unused { get; set; }
    public UInt16 SoundSlot { get; set; }
    public TwinCutsceneFloats Values { get; set; } = new();
    public TwinCutsceneFloats EndValues { get; set; } = new();

    public void Read(BinaryReader reader, Int32 length)
    {
        Unused = reader.ReadUInt32();
        SoundSlot = reader.ReadUInt16();
        Values = new TwinCutsceneFloats();
        Values.Read(reader, length);
        EndValues = new TwinCutsceneFloats();
        EndValues.Read(reader, length);
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(Unused);
        writer.Write(SoundSlot);
        Values.Write(writer);
        EndValues.Write(writer);
    }

    public void Compile()
    {
    }

    public Int32 GetLength()
    {
        return 6 + Values.GetLength() + EndValues.GetLength();
    }
}

/// <summary>
/// A cutscene's track of a particle emitter: a halfword and a byte the game reads and never uses, its values (the position's x, y and z,
/// the turns about x, y and z, on above a half) and its values at the end. Nothing in the game makes the emitter it would place
/// </summary>
public class TwinCutsceneEmitterTrack : ITwinSerializable
{
    public UInt32 Unused { get; set; }
    public UInt16 Unused00 { get; set; }
    public Byte Unused02 { get; set; }
    public TwinCutsceneFloats Values { get; set; } = new();
    public TwinCutsceneFloats EndValues { get; set; } = new();

    public void Read(BinaryReader reader, Int32 length)
    {
        Unused = reader.ReadUInt32();
        Unused00 = reader.ReadUInt16();
        Unused02 = reader.ReadByte();
        Values = new TwinCutsceneFloats();
        Values.Read(reader, length);
        EndValues = new TwinCutsceneFloats();
        EndValues.Read(reader, length);
    }

    public void Write(BinaryWriter writer)
    {
        writer.Write(Unused);
        writer.Write(Unused00);
        writer.Write(Unused02);
        Values.Write(writer);
        EndValues.Write(writer);
    }

    public void Compile()
    {
    }

    public Int32 GetLength()
    {
        return 7 + Values.GetLength() + EndValues.GetLength();
    }
}

/// <summary>
/// A cutscene's track of the camera: its shots (each the camera's values: the position's x, y and z, the turns about x, y and z, the field
/// of view in radians; it looks along its turn's z axis), indexed by the part's frame, the cuts (16 bit values in 4096ths of the first
/// joint's first channel: the next shot starts where they go above 0, static cuts have to be 0 or below) and its values at the end. The
/// shot the camera is on and the cuts' state carry over from part to part
/// </summary>
public class TwinCutsceneCameraTrack : ITwinSerializable
{
    public const Int32 MostShots = Byte.MaxValue;

    public UInt32 Unused { get; set; }
    public List<TwinCutsceneFloats> Shots { get; set; } = new();
    public TwinCutsceneShorts Cuts { get; set; } = new();
    public TwinCutsceneFloats EndValues { get; set; } = new();

    public void Read(BinaryReader reader, Int32 length)
    {
        Unused = reader.ReadUInt32();
        var shots = reader.ReadByte();
        Shots = new List<TwinCutsceneFloats>(shots);
        for (var i = 0; i < shots; i++)
        {
            var shot = new TwinCutsceneFloats();
            shot.Read(reader, length);
            Shots.Add(shot);
        }

        Cuts = new TwinCutsceneShorts();
        Cuts.Read(reader, length);
        EndValues = new TwinCutsceneFloats();
        EndValues.Read(reader, length);
    }

    public void Write(BinaryWriter writer)
    {
        if (Shots.Count > MostShots)
        {
            throw new InvalidOperationException($"A cutscene's camera has {Shots.Count} shots, its file counts them in a byte");
        }

        writer.Write(Unused);
        writer.Write((Byte)Shots.Count);
        foreach (var shot in Shots)
        {
            shot.Write(writer);
        }

        Cuts.Write(writer);
        EndValues.Write(writer);
    }

    public void Compile()
    {
    }

    public Int32 GetLength()
    {
        return 5 + Shots.Sum(shot => shot.GetLength()) + Cuts.GetLength() + EndValues.GetLength();
    }
}
