using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Converter.Converting;
using Twinsanity.Libraries;

namespace TT_Lab.Converter.Tests;

// What the files are made of: URIs as paths, JSON the same on every system, a WAV's chunks with a loop put in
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
