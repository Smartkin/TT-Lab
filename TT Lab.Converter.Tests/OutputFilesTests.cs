using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Converter.Converting;
using TT_Lab.Pc.Documents;
using Twinsanity.Libraries;

namespace TT_Lab.Converter.Tests;

// What the files are made of: URIs as paths, JSON the same on every system, a track's WAV and a sound's chunks with a loop put in
public sealed class OutputFilesTests
{
    private static byte[] Wave(params (string Id, byte[] Content)[] extra)
    {
        short channels = 2;
        uint rate = 32000;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        Riff.SaveRiff(writer, new byte[8], ref channels, ref rate);
        foreach (var (id, content) in extra)
        {
            writer.Write(Encoding.ASCII.GetBytes(id));
            writer.Write(content.Length);
            writer.Write(content);
            if (content.Length % 2 != 0)
            {
                writer.Write((byte)0);
            }
        }

        writer.Flush();
        var bytes = stream.ToArray();
        BitConverter.TryWriteBytes(bytes.AsSpan(4), bytes.Length - 8);
        return bytes;
    }

    private static short[][] Sides(int channels, int frames)
    {
        return Enumerable.Range(0, channels).Select(channel => Enumerable.Range(0, frames).Select(frame => (short)(frame * 7919 + channel * 40503)).ToArray()).ToArray();
    }

    private static byte[] Written(short[][] sides, int loopStart = -1, int loopEnd = -1)
    {
        using var stream = new MemoryStream();
        WaveFiles.Write(stream, sides, 32000, loopStart, loopEnd);
        return stream.ToArray();
    }

    // The same samples' file, put together whole
    private static byte[] Whole(short[][] sides)
    {
        var channels = (short)sides.Length;
        uint rate = 32000;
        var frames = Enumerable.Range(0, sides[0].Length).SelectMany(frame => sides.SelectMany(side => BitConverter.GetBytes(side[frame]))).ToArray();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        Riff.SaveRiff(writer, frames, ref channels, ref rate);
        writer.Flush();
        return stream.ToArray();
    }

    private static (int Start, int End, uint Rate, int Length) Read(byte[] wave)
    {
        using var reader = new BinaryReader(new MemoryStream(wave));
        byte[] pcm = [];
        short channels = 0;
        uint rate = 0;
        Riff.LoadRiff(reader, ref pcm, ref channels, ref rate, out var start, out var end);
        return (start, end, rate, pcm.Length);
    }

    [Fact]
    public void AUriIsItsPath()
    {
        Assert.Equal("PS2/levels/earth/hub/beach/beach.json", OutputFolder.PathOf(new LabURI("res://PS2/levels/earth/hub/beach/beach"), ".json"));
        Assert.Equal("P/Name.png", OutputFolder.PathOf(new LabURI("res://P//Name"), ".png"));
    }

    [Theory]
    [InlineData("PS2", true)]
    [InlineData("Global PS2", true)]
    [InlineData("a.first", true)]
    [InlineData("Name.", true)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("...", false)]
    [InlineData(".. ", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("/a", false)]
    public void APlainNameIsOneNameOfTheFolder(string name, bool isPlain)
    {
        Assert.Equal(isPlain, OutputFolder.IsPlainName(name));
    }

    [Fact]
    public void JsonHasTheSameLinesOnEverySystem()
    {
        Assert.Equal("{\n  \"A\": 1\n}\n", OutputFolder.ToText(new JObject { ["A"] = 1 }));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 4096)]
    [InlineData(1, 10000)]
    [InlineData(2, 1)]
    [InlineData(2, 4097)]
    [InlineData(2, 10000)]
    public void ATracksFileIsTheOneRiffWrites(int channels, int frames)
    {
        var sides = Sides(channels, frames);
        Assert.Equal(Whole(sides), Written(sides));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ATracksLoopIsTheChunkASoundHas(int channels)
    {
        var sides = Sides(channels, 5000);
        var wave = Written(sides, 28, 4984);
        Assert.Equal(WaveFiles.WithLoop(Whole(sides), 28, 4984), wave);
        Assert.Equal((28, 4984, 32000u, 5000 * channels * 2), Read(wave));
    }

    [Fact]
    public void AnEmptyTrackIsAFileOfNoSamples()
    {
        var wave = Written(Sides(2, 0));
        Assert.Equal((-1, -1, 32000u, 0), Read(wave));
        Assert.Equal(Whole(Sides(2, 0)), wave);
    }

    [Fact]
    public void ASoundWithoutALoopIsItsFile()
    {
        var wave = Wave();
        Assert.Same(wave, WaveFiles.WithLoop(wave, -1, -1));
    }

    [Fact]
    public void ALoopIsReadBackFromItsFile()
    {
        var wave = WaveFiles.WithLoop(Wave(), 1, 4);
        Assert.Equal((1, 4, 32000u, 8), Read(wave));
        Assert.Equal(wave.Length - 8, BitConverter.ToInt32(wave, 4));
    }

    [Fact]
    public void ARateChangesTheRateAlone()
    {
        var wave = Wave();
        var changed = WaveFiles.WithRate(wave, 15996);
        Assert.Equal(15996u, WaveFiles.RateOf(changed));
        Assert.Equal(32000u, WaveFiles.RateOf(wave));
        Assert.Equal((-1, -1, 15996u, 8), Read(changed));
        var blockAlign = BitConverter.ToUInt16(changed, 32);
        Assert.Equal(15996u * blockAlign, BitConverter.ToUInt32(changed, 28));
        Assert.Equal(wave.Length, changed.Length);
    }

    [Fact]
    public void OtherChunksStayAndAnOldLoopGoes()
    {
        var once = WaveFiles.WithLoop(Wave(("LIST", [1, 2, 3])), 0, 2);
        var twice = WaveFiles.WithLoop(once, 1, 4);
        Assert.Equal((1, 4, 32000u, 8), Read(twice));
        Assert.Equal(once.Length, twice.Length);
        Assert.Contains("LIST", Encoding.ASCII.GetString(twice));
    }
}
