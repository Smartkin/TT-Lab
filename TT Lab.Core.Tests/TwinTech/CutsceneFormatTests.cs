using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;

namespace TT_Lab.Tests.TwinTech;

// The recorded cutscenes' files (CutScene\_<number>_<part>.cts) the video controller plays, read the way the decomp's
// cutscenereader.cpp reads them
public class CutsceneFormatTests
{
    [Fact]
    public void PartsComeBackByteForByte()
    {
        var cutscene = MakeCutscene();

        var bytes = cutscene.ToBytes();
        var read = TwinCutscene.FromBytes(bytes);

        Assert.Equal(cutscene.GetLength(), bytes.Length);
        Assert.Equal(bytes, read.ToBytes());
        Assert.Equal((2, 1, 1, 2), (read.InstanceTracks.Count, read.SoundTracks.Count, read.EmitterTracks.Count, read.Camera.Shots.Count));
        Assert.NotNull(read.InstanceTracks[0].BlendShapes);
        Assert.Null(read.InstanceTracks[1].BlendShapes);
        Assert.Equal(0x1234567, read.InstanceTracks[0].Unused34.EmptyLayout);
        Assert.Equal(150, read.InstanceTracks[0].Joints.Frames);
        Assert.Equal(3, read.InstanceTracks[0].Joints.Joints.Count);
    }

    [Fact]
    public void TheHeaderIsWhereTheGameReadsIt()
    {
        var bytes = MakeCutscene().ToBytes();

        Assert.Equal(0xCAFEu, BitConverter.ToUInt32(bytes, 0));
        Assert.Equal((ushort)170, BitConverter.ToUInt16(bytes, 4));
        Assert.Equal((ushort)150, BitConverter.ToUInt16(bytes, 6));
        Assert.Equal((ushort)7, BitConverter.ToUInt16(bytes, 8));
        Assert.Equal((ushort)1, BitConverter.ToUInt16(bytes, 10));
        Assert.Equal(new byte[] { 2, 1, 1 }, bytes[12..15]);
        Assert.Equal((ushort)0x55, BitConverter.ToUInt16(bytes, 15));
        Assert.Equal(4u, BitConverter.ToUInt32(bytes, 29));
        // The first instance track starts after the 33 bytes of the header: its skipped word, its model slot and its blend shapes' byte
        Assert.Equal((ushort)3, BitConverter.ToUInt16(bytes, 37));
        Assert.Equal(1, bytes[39]);
    }

    [Fact]
    public void BlocksAreWhatTheGamePlayed()
    {
        // The demo's writer (CutsceneDemo/make_cts.py's floats and static_shorts), whose file the game played on the PAL beach
        var rows = Enumerable.Range(0, 3).Select(frame => new[] { 1.0f, 0.5f * frame, 2.0f, 0.0f, -0.25f * frame, 0.0f, 1.0f }).ToList();

        Assert.Equal(Convert.FromHexString("812b8000030025076d00000000000000803f0000004000000000000000000000803f00000000000000800000003f000080be0000803f000000bf"),
            Bytes(TwinCutsceneFloats.OfFrames(rows)));
        Assert.Equal(Convert.FromHexString("813b0000010007077f00000000000000803f0000803f0000004000000000000000bf000000000000803f"),
            Bytes(TwinCutsceneFloats.OfFrames(new[] { rows[^1] })));
        Assert.Equal(Convert.FromHexString("81080000010001010100000000000000"), Bytes(TwinCutsceneShorts.OfFrames(new[] { new short[] { 0 } })));
        Assert.Equal(new byte[6], Bytes(new TwinCutsceneShorts()));
    }

    [Fact]
    public void ABlockWithoutFramesHasNoData()
    {
        var bytes = new byte[] { 0x81, 0x2B, 0x80, 0x00, 0x00, 0x00, 0xFF };

        var block = new TwinCutsceneFloats();
        using var reader = new BinaryReader(new MemoryStream(bytes));
        block.Read(reader, bytes.Length);

        Assert.Equal(6, reader.BaseStream.Position);
        Assert.Equal(0, block.Frames);
        Assert.Empty(block.Joints);
        Assert.Equal(bytes[..6], Bytes(block));
        Assert.Throws<InvalidOperationException>(() => block.ChannelsAt(0));
    }

    [Fact]
    public void ChannelsThatNeverChangeAreStatic()
    {
        var rows = new[]
        {
            new[] { 1.0f, 0.0f, 5.0f },
            new[] { 1.0f, -0.0f, 6.0f },
        };

        var block = TwinCutsceneFloats.OfFrames(rows);

        // A negative zero is another value: the bits come back as they were
        Assert.Equal(new[] { 1.0f }, block.StaticValues);
        Assert.Equal(2, block.ValuesAFrame);
        Assert.Equal(1 | 3 << 7 | 1 << 11 | 2 << 22, block.Layout);
        Assert.Equal(1 | 2 << 4 | 3 << 8, block.Joints[0].Flags);
        Assert.Equal(1, block.Joints[0].StaticChannels);
        Assert.Equal(BitConverter.SingleToInt32Bits(-0.0f), BitConverter.SingleToInt32Bits(block.ChannelsAt(1)[1]));

        var still = TwinCutsceneFloats.OfFrames(new[] { rows[0], rows[0] });
        Assert.Equal(1, still.Frames);
        Assert.Equal(0, still.ValuesAFrame);
        Assert.Equal(rows[0], still.ChannelsAt(0));
    }

    [Fact]
    public void TracksPlayAShareOfTheWayToTheNextFrame()
    {
        var block = TwinCutsceneFloats.OfFrames(new[] { new[] { 1.0f, 0.0f }, new[] { 1.0f, 4.0f }, new[] { 1.0f, 8.0f } });

        Assert.Equal(new[] { 1.0f, 1.0f }, block.Sample(0, 0.25f));
        Assert.Equal(new[] { 1.0f, 6.0f }, block.Sample(1, 0.5f));
        // The game reads the frame after the one it plays, so the last frame can't be played
        Assert.Throws<ArgumentOutOfRangeException>(() => block.Sample(2, 0.0f));
    }

    [Fact]
    public void TheFirstJointsChannelsAreFoundByItsIndexes()
    {
        var block = new TwinCutsceneShorts
        {
            Channels = 2,
            Joints =
            [
                new TwinCutsceneJoint { Flags = 1 | 1 << 4 | 2 << 8, StaticChannels = 0b10, StaticIndex = 1, FrameIndex = 1 },
                new TwinCutsceneJoint { Flags = 2 << 8, StaticChannels = 0b11, StaticIndex = 0 },
            ],
            StaticValues = [10, 20],
            FrameValues = [[1, 2], [3, 4]],
        };

        Assert.Equal(new short[] { 4, 20 }, block.ChannelsAt(1));

        var read = new TwinCutsceneShorts();
        var bytes = Bytes(block);
        read.Read(new BinaryReader(new MemoryStream(bytes)), bytes.Length);
        Assert.Equal(bytes, Bytes(read));
        Assert.Equal(new short[] { 2, 20 }, read.ChannelsAt(0));
    }

    [Fact]
    public void AnAnimationsDataIsABlock()
    {
        var animation = TestAnimations.CreateTwinAnimation(TwinCutscene.AnimationFrames, 4);
        var data = Bytes(animation);

        var block = TwinCutsceneShorts.OfAnimationData(data);

        Assert.Equal(data, Bytes(block));
        Assert.Equal((4, 9, 150), (block.Joints.Count, block.Channels, block.Frames));
        // The game copies an animation's values working those of a frame out again of its joints and channels
        Assert.Equal(block.Joints.Count * block.Channels - block.StaticValues.Count, block.ValuesAFrame);
    }

    [Theory]
    [InlineData(1, 1, new[] { 1 })]
    [InlineData(149, 149, new[] { 149 })]
    [InlineData(150, 151, new[] { 150, 1 })]
    [InlineData(299, 299, new[] { 150, 149 })]
    [InlineData(300, 301, new[] { 150, 150, 1 })]
    public void PartsAre150FramesBeforeAShorterLastOne(int frames, int written, int[] parts)
    {
        Assert.Equal(written, TwinCutscene.WrittenFrames(frames));
        Assert.Equal(parts, TwinCutscene.PartFramesOf(written));
    }

    [Fact]
    public void ALastPartOf150FramesIsRefused()
    {
        // The game would ask for a part after it
        Assert.Throws<ArgumentOutOfRangeException>(() => TwinCutscene.PartFramesOf(300));
        Assert.Throws<ArgumentOutOfRangeException>(() => TwinCutscene.WrittenFrames(0));
    }

    [Fact]
    public void FilesAreNamedTheGamesWay()
    {
        Assert.Equal("_007_012.cts", TwinCutscene.FileName(7, 12));
        Assert.True(TwinCutscene.TryParseFileName("_007_012.CTS", out var number, out var part));
        Assert.Equal((7, 12), (number, part));
        Assert.True(TwinCutscene.TryParseFileName("_1000_000.cts", out number, out _));
        Assert.Equal(1000, number);
        Assert.False(TwinCutscene.TryParseFileName("_7_12.cts", out _, out _));
        Assert.False(TwinCutscene.TryParseFileName("_007_012.cts.bak", out _, out _));
    }

    [Fact]
    public void MoreTracksThanTheGameHasRoomForAreRefused()
    {
        var cutscene = MakeCutscene();
        cutscene.SoundTracks = Enumerable.Range(0, TwinCutscene.MostTracks + 1).Select(_ => cutscene.SoundTracks[0]).ToList();

        Assert.Throws<InvalidOperationException>(() => cutscene.ToBytes());
    }

    [Fact]
    public void AFileWithMoreAfterItsCameraIsRefused()
    {
        var bytes = MakeCutscene().ToBytes();

        Assert.Throws<InvalidDataException>(() => TwinCutscene.FromBytes([.. bytes, 0]));
        Assert.Throws<InvalidDataException>(() => TwinCutscene.FromBytes(bytes[..^1]));
    }

    private static TwinCutscene MakeCutscene()
    {
        var frames = 151;
        var walk = Enumerable.Range(0, frames).Select(frame => new[] { 0.1f * frame, 0.0f, 2.0f, 0.0f, 0.01f * frame, 0.0f, frame < 100 ? 1.0f : 0.0f }).ToList();
        var standing = Enumerable.Range(0, frames).Select(_ => new[] { 1.0f, 0.0f, -1.0f, 0.0f, 3.0f, 0.0f, 1.0f }).ToList();
        var face = Enumerable.Range(0, TwinCutscene.AnimationFrames).Select(frame => new[] { (short)(frame * 10), (short)(4096 - frame) }).ToList();
        var camera = Enumerable.Range(0, frames).Select(frame => new[] { 5.0f, 2.0f, -4.0f + 0.05f * frame, -0.2f, 0.0f, 0.0f, 0.78f }).ToList();
        var closeUp = Enumerable.Range(0, frames).Select(frame => new[] { 1.0f, 1.2f, 1.5f, 0.0f, 3.1f, 0.0f, 0.6f }).ToList();
        var cuts = Enumerable.Range(0, frames).Select(frame => new[] { (short)(frame == 80 ? 4096 : 0) }).ToList();
        return new TwinCutscene
        {
            Unused = 0xCAFE,
            Frames = 170,
            PartFrames = 150,
            Number = 7,
            Part = 1,
            Unused08 = 0x55,
            Unused10 = [1, 2, 3, 4],
            InstanceTracks =
            [
                new TwinCutsceneInstanceTrack
                {
                    ModelSlot = 3,
                    BlendShapesByte = 1,
                    Values = TwinCutsceneFloats.OfFrames(walk),
                    EndValues = TwinCutsceneFloats.OfFrames([walk[^1]]),
                    Joints = TwinCutsceneShorts.OfAnimationData(Bytes(TestAnimations.CreateTwinAnimation(TwinCutscene.AnimationFrames, 3))),
                    Unused34 = new TwinCutsceneShorts { EmptyLayout = 0x1234567 },
                    BlendShapes = TwinCutsceneShorts.OfFrames(face),
                    Unused40 = new TwinCutsceneShorts(),
                },
                new TwinCutsceneInstanceTrack
                {
                    Unused = 9,
                    ModelSlot = 1,
                    Values = TwinCutsceneFloats.OfFrames(standing),
                    EndValues = TwinCutsceneFloats.OfFrames([standing[0]]),
                    Joints = TwinCutsceneShorts.OfAnimationData(Bytes(TestAnimations.CreateTwinAnimation(TwinCutscene.AnimationFrames, 2, variant: 1))),
                },
            ],
            SoundTracks =
            [
                new TwinCutsceneSoundTrack
                {
                    SoundSlot = 2,
                    Values = TwinCutsceneFloats.OfFrames([[0.0f, 1.0f, 2.0f, 0.0f, 0.5f], [0.0f, 1.0f, 2.0f, 0.0f, 1.0f]]),
                    EndValues = TwinCutsceneFloats.OfFrames([[0.0f, 1.0f, 2.0f, 0.0f, 1.0f]]),
                },
            ],
            EmitterTracks =
            [
                new TwinCutsceneEmitterTrack
                {
                    Unused00 = 12,
                    Unused02 = 1,
                    Values = TwinCutsceneFloats.OfFrames([[0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 1.0f]]),
                    EndValues = new TwinCutsceneFloats(),
                },
            ],
            Camera = new TwinCutsceneCameraTrack
            {
                Unused = 0xBEEF,
                Shots = [TwinCutsceneFloats.OfFrames(camera), TwinCutsceneFloats.OfFrames(closeUp)],
                Cuts = TwinCutsceneShorts.OfFrames(cuts),
                EndValues = TwinCutsceneFloats.OfFrames([closeUp[0]]),
            },
        };
    }

    private static byte[] Bytes(Twinsanity.TwinsanityInterchange.Interfaces.ITwinSerializable item)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        writer.Flush();
        Assert.Equal(item.GetLength(), (int)stream.Length);
        return stream.ToArray();
    }
}
