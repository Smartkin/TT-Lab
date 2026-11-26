#pragma warning disable CS1591
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace Twinsanity.TwinsanityInterchange.Common.Cutscenes;

/// <summary>
/// A part of a recorded cutscene, the file <c>CutScene\_&lt;number&gt;_&lt;part&gt;.cts</c> the video controller plays (the decomp's
/// cutscenereader.cpp, the same layout in every PS2 and Xbox release): a word the game skips, the cutscene's frames (it ends when its clock
/// gets there, 25 frames a second), the part's frames (150 or more makes the game read the next part while this one plays), the
/// cutscene's number and the part's (the next part's file is named of them), the counts of its instance, sound and emitter tracks, a
/// halfword and four words the game reads and never uses, the tracks and the camera's track. Little endian, nothing aligned
/// </summary>
public class TwinCutscene : ITwinSerializable
{
    /// <summary>
    /// The frames of every part but the last one: the game reads the next part while a part of this many frames or more plays
    /// </summary>
    public const Int32 PartLength = 150;

    public const Int32 FramesPerSecond = 25;

    /// <summary>
    /// The frames an instance track's joints and blend shapes are played for, at 25 a second, whatever the part's length
    /// </summary>
    public const Int32 AnimationFrames = 150;

    /// <summary>
    /// The tracks of each kind the video controller has room for (the file's counts are bytes the game doesn't check)
    /// </summary>
    public const Int32 MostTracks = 32;

    /// <summary>
    /// The folder of the game's files the cutscenes are in
    /// </summary>
    public const String Folder = "CutScene";

    public const String Extension = ".cts";

    private static readonly Regex FileNamePattern = new(@"^_(\d{3,})_(\d{3,})\.cts$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public UInt32 Unused { get; set; }
    public UInt16 Frames { get; set; }
    public UInt16 PartFrames { get; set; }
    public UInt16 Number { get; set; }
    public UInt16 Part { get; set; }
    public UInt16 Unused08 { get; set; }
    public UInt32[] Unused10 { get; set; } = new UInt32[4];

    public List<TwinCutsceneInstanceTrack> InstanceTracks { get; set; } = new();
    public List<TwinCutsceneSoundTrack> SoundTracks { get; set; } = new();
    public List<TwinCutsceneEmitterTrack> EmitterTracks { get; set; } = new();
    public TwinCutsceneCameraTrack Camera { get; set; } = new();

    /// <summary>
    /// Whether the game reads the next part while this one plays
    /// </summary>
    public Boolean StreamsNextPart => PartFrames >= PartLength;

    public void Read(BinaryReader reader, Int32 length)
    {
        Unused = reader.ReadUInt32();
        Frames = reader.ReadUInt16();
        PartFrames = reader.ReadUInt16();
        Number = reader.ReadUInt16();
        Part = reader.ReadUInt16();
        var instanceTracks = reader.ReadByte();
        var soundTracks = reader.ReadByte();
        var emitterTracks = reader.ReadByte();
        Unused08 = reader.ReadUInt16();
        Unused10 = new UInt32[4];
        for (var i = 0; i < Unused10.Length; i++)
        {
            Unused10[i] = reader.ReadUInt32();
        }

        InstanceTracks = ReadTracks<TwinCutsceneInstanceTrack>(reader, instanceTracks, length);
        SoundTracks = ReadTracks<TwinCutsceneSoundTrack>(reader, soundTracks, length);
        EmitterTracks = ReadTracks<TwinCutsceneEmitterTrack>(reader, emitterTracks, length);
        Camera = new TwinCutsceneCameraTrack();
        Camera.Read(reader, length);
    }

    public void Write(BinaryWriter writer)
    {
        if (InstanceTracks.Count > MostTracks || SoundTracks.Count > MostTracks || EmitterTracks.Count > MostTracks)
        {
            throw new InvalidOperationException($"A cutscene of {InstanceTracks.Count} instance, {SoundTracks.Count} sound and {EmitterTracks.Count} emitter tracks: the game has room for {MostTracks} of each");
        }

        if (Unused10.Length != 4)
        {
            throw new InvalidOperationException("A cutscene's header has 4 words after its counts");
        }

        writer.Write(Unused);
        writer.Write(Frames);
        writer.Write(PartFrames);
        writer.Write(Number);
        writer.Write(Part);
        writer.Write((Byte)InstanceTracks.Count);
        writer.Write((Byte)SoundTracks.Count);
        writer.Write((Byte)EmitterTracks.Count);
        writer.Write(Unused08);
        foreach (var word in Unused10)
        {
            writer.Write(word);
        }

        foreach (var track in InstanceTracks)
        {
            track.Write(writer);
        }

        foreach (var track in SoundTracks)
        {
            track.Write(writer);
        }

        foreach (var track in EmitterTracks)
        {
            track.Write(writer);
        }

        Camera.Write(writer);
    }

    public void Compile()
    {
    }

    public Int32 GetLength()
    {
        return 33 + InstanceTracks.Sum(track => track.GetLength()) + SoundTracks.Sum(track => track.GetLength())
               + EmitterTracks.Sum(track => track.GetLength()) + Camera.GetLength();
    }

    public Byte[] ToBytes()
    {
        using var stream = new MemoryStream(GetLength());
        using var writer = new BinaryWriter(stream);
        Write(writer);
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// Reads a part's file, all of it: what's left after the camera's track is refused
    /// </summary>
    public static TwinCutscene FromBytes(Byte[] bytes)
    {
        var cutscene = new TwinCutscene();
        using var reader = new BinaryReader(new MemoryStream(bytes));
        try
        {
            cutscene.Read(reader, bytes.Length);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException($"A cutscene's file of {bytes.Length} bytes ends inside its tracks");
        }

        if (reader.BaseStream.Position != bytes.Length)
        {
            throw new InvalidDataException($"A cutscene's file has {bytes.Length - reader.BaseStream.Position} bytes after its camera's track");
        }

        return cutscene;
    }

    /// <summary>
    /// The name of a part's file in the <see cref="Folder"/>, the way the game names it (<c>_%03d_%03d.cts</c>)
    /// </summary>
    public static String FileName(Int32 number, Int32 part)
    {
        return string.Format(CultureInfo.InvariantCulture, "_{0:D3}_{1:D3}{2}", number, part, Extension);
    }

    public static Boolean TryParseFileName(String name, out Int32 number, out Int32 part)
    {
        number = 0;
        part = 0;
        var match = FileNamePattern.Match(name);
        return match.Success
               && Int32.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out number)
               && Int32.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out part);
    }

    /// <summary>
    /// The frames a cutscene of a length is written with: the game asks for the part after a last part of 150 frames (and a loose file it
    /// doesn't find stays open), so a length of whole parts gets a frame more
    /// </summary>
    public static Int32 WrittenFrames(Int32 frames)
    {
        if (frames < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(frames), "A cutscene has a frame at least");
        }

        return frames % PartLength == 0 ? frames + 1 : frames;
    }

    /// <summary>
    /// Every part's frames for a cutscene's written frames: parts of 150 frames, then a last one of fewer
    /// </summary>
    public static IReadOnlyList<Int32> PartFramesOf(Int32 frames)
    {
        if (frames < 1 || frames % PartLength == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frames), $"A cutscene of {frames} frames can't be split into parts the game ends after: {nameof(WrittenFrames)} gives its length");
        }

        if (frames > UInt16.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(frames), $"A cutscene of {frames} frames: its count is 16 bits");
        }

        var parts = Enumerable.Repeat(PartLength, frames / PartLength).ToList();
        parts.Add(frames % PartLength);
        return parts;
    }

    private static List<T> ReadTracks<T>(BinaryReader reader, Int32 count, Int32 length) where T : ITwinSerializable, new()
    {
        var tracks = new List<T>(count);
        for (var i = 0; i < count; i++)
        {
            var track = new T();
            track.Read(reader, length);
            tracks.Add(track);
        }

        return tracks;
    }
}
