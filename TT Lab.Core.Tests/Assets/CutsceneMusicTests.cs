using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Tests.Support;
using static TT_Lab.Tests.Support.TestMusicBanks;

namespace TT_Lab.Tests.Assets;

// The tracks a cutscene's music picks from and plays in its editor: the music bank's by number and header name, a voice bank's track in the
// language picked, English first, the banks found whatever case the disc names them in
public sealed class CutsceneMusicTests : IDisposable
{
    private readonly string _disc = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_disc))
        {
            Directory.Delete(_disc, true);
        }
    }

    [Fact]
    public void TracksAreListedByNumberAndNameAndRead()
    {
        var folder = Path.Combine(_disc, "CRASH6");
        Write(folder, "MUSIC", Mono("BEACH", Samples(560)), InVoiceBank(), Interleaved(Samples(280), Samples(280, 11)));
        Write(folder, "FRENCH", Mono("F00", Samples(28)), Mono("F01", Samples(280, 5)));
        Write(folder, "ENGLISH", Mono("E00", Samples(28)), Mono("E01", Samples(560, 3)));

        var banks = CutsceneMusicBanks.Of(_disc)!;

        Assert.Equal(["English", "French"], banks.Languages);
        Assert.Equal(["0: BEACH", "1: in the voice banks", "2"], banks.Tracks().Select(track => track.Caption));
        var beach = banks.Read(0)!.Value;
        Assert.Equal((1, SampleRate), (beach.Channels.Length, beach.SampleRate));
        Assert.Equal(2, banks.Read(2)!.Value.Channels.Length);
        // A voice bank's track: English unless another language is asked for
        Assert.InRange(banks.Read(1)!.Value.Channels[0].Length, 560, 560 + 56);
        Assert.InRange(banks.Read(1, "French")!.Value.Channels[0].Length, 280, 280 + 56);
        Assert.Null(banks.Read(7));
        Assert.Null(CutsceneMusicBanks.Of(Path.Combine(_disc, "missing")));
    }

    [Fact]
    public void ATrackIsAWaveFileOfItsSamples()
    {
        short[][] channels = [[1, 2, 3], [4, 5, 6]];

        var wave = CutsceneMusicBanks.Wave(channels, 32000);

        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wave, 0, 4));
        Assert.Equal(44 + 12, wave.Length);
        Assert.Equal(32000, BitConverter.ToInt32(wave, 24));
        Assert.Equal([1, 4, 2, 5, 3, 6], Enumerable.Range(0, 6).Select(index => (int)BitConverter.ToInt16(wave, 44 + index * 2)));
        Assert.Equal([2, 3, 4], CutsceneMusicBanks.Mono(channels).Select(sample => (int)sample));
    }
}
