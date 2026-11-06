using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using TT_Lab.Tests.Support;
using static TT_Lab.Tests.Support.TestMusicBanks;

namespace TT_Lab.Tests.TwinTech;

// A bank's tracks read one at a time: what the header and a mono track's own header say without its samples, each kind's samples and loops, and
// what's refused of a bank that isn't one
public sealed class MusicBankTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private MusicBank Open(params Track[] tracks)
    {
        var (header, samples) = Write(_folder, "Bank", tracks);
        return MusicBank.Open(header, samples);
    }

    [Fact]
    public void AnEntryIsWhatTheHeaderAndAMonoTracksOwnHeaderSay()
    {
        var mono = Mono("Hello", Samples(560));
        using var bank = Open(mono, Interleaved(Samples(280), Samples(280, 11)), InVoiceBank());
        Assert.Equal(BlockSize, bank.BlockSize);
        Assert.Equal(3, bank.Entries.Count);
        Assert.Equal((0, PS2MB.RecordType.Mono, "Hello", SampleRate), (bank.Entries[0].Index, bank.Entries[0].Kind, bank.Entries[0].Name, bank.Entries[0].SampleRate));
        Assert.Equal(PS2MB.RecordType.Interleaved, bank.Entries[1].Kind);
        Assert.Null(bank.Entries[1].Name);
        Assert.True(bank.Entries[1].StreamValue > 0);
        Assert.Equal(PS2MB.RecordType.InVoiceBank, bank.Entries[2].Kind);
        Assert.Equal(0, bank.Entries[2].SampleRate);
    }

    [Fact]
    public void AMonoTrackIsItsBlocksSamples()
    {
        var samples = Samples(560);
        using var bank = Open(Mono("Hello", samples));
        var track = bank.ReadTrack(bank.Entries[0]);
        var channel = Assert.Single(track.Channels);
        Assert.Equal(ADPCM.Decode(ADPCM.Encode(samples, -1, -1)), channel);
        Assert.Equal((-1, -1), (track.LoopStart, track.LoopEnd));
    }

    [Fact]
    public void AMonoTracksLoopIsItsBlocksFlags()
    {
        using var bank = Open(Mono("Loop", Samples(280), 56, 224));
        var track = bank.ReadTrack(bank.Entries[0]);
        Assert.Equal((56, 224), (track.LoopStart, track.LoopEnd));
        Assert.Equal(224, track.Channels[0].Length);
    }

    [Fact]
    public void AnInterleavedTracksSidesAlternateAndEndWhereItsHeaderSays()
    {
        // More samples than a block of each side holds, so the sides cross a block
        var left = Samples(BlockSize / ADPCM.BlockSize * ADPCM.SamplesPerBlock + 280);
        var right = Samples(left.Length, 11);
        using var bank = Open(Interleaved(left, right));
        var track = bank.ReadTrack(bank.Entries[0]);
        Assert.Equal(2, track.Channels.Length);
        Assert.Equal(left.Length, track.Channels[0].Length);
        Assert.Equal(left.Length, track.Channels[1].Length);
        Assert.NotEqual(track.Channels[0], track.Channels[1]);
        Assert.Equal(new[] { left, right }.Select(side => ADPCM.Decode(ADPCM.Encode(side, -1, -1)).Take(left.Length)).Select(side => side.ToArray()), track.Channels);
    }

    [Fact]
    public void AnInterleavedTracksLoopIsInEitherSide()
    {
        using var bank = Open(Interleaved(Samples(280), Samples(280, 11), 28, 280));
        var track = bank.ReadTrack(bank.Entries[0]);
        Assert.Equal((28, 280), (track.LoopStart, track.LoopEnd));
    }

    [Fact]
    public void AnEntryOfTheVoicesBankHasNoSamples()
    {
        using var bank = Open(InVoiceBank());
        Assert.Throws<InvalidOperationException>(() => bank.ReadTrack(bank.Entries[0]));
    }

    [Fact]
    public void TracksReadAtOnceAreEachTheirOwn()
    {
        var tracks = Enumerable.Range(0, 16).Select(index => Mono($"T{index}", Samples(560, index + 3))).ToArray();
        using var bank = Open(tracks);
        var read = new short[16][];
        Parallel.For(0, 16, index => read[index] = bank.ReadTrack(bank.Entries[index]).Channels[0]);
        Assert.Equal(16, read.Select(samples => string.Join(',', samples)).Distinct().Count());
    }

    [Fact]
    public void AHeaderOfMoreTracksThanItHoldsIsRefused()
    {
        var (header, samples) = Write(_folder, "Bank", Mono("Hello", Samples(56)));
        var bytes = File.ReadAllBytes(header);
        bytes[0] = 200;
        File.WriteAllBytes(header, bytes);
        Assert.Contains("200 tracks", Assert.Throws<InvalidDataException>(() => MusicBank.Open(header, samples)).Message);
    }

    [Fact]
    public void ATrackPastItsFileIsRefused()
    {
        var (header, samples) = Write(_folder, "Bank", Mono("Hello", Samples(56)));
        File.WriteAllBytes(samples, new byte[0x10]);
        Assert.Contains("Track 0", Assert.Throws<InvalidDataException>(() => MusicBank.Open(header, samples)).Message);
    }

    [Fact]
    public void AMonoTrackWithoutItsHeaderIsRefused()
    {
        var (header, samples) = Write(_folder, "Bank", Mono("Hello", Samples(56)));
        var bytes = File.ReadAllBytes(samples);
        bytes[0] = 0;
        File.WriteAllBytes(samples, bytes);
        Assert.Contains("MSVp", Assert.Throws<InvalidDataException>(() => MusicBank.Open(header, samples)).Message);
    }

    [Fact]
    public void AnInterleavedTrackOfPartOfABlockIsRefusedWhenRead()
    {
        var (header, samples) = Write(_folder, "Bank", Interleaved(Samples(56), Samples(56, 11)));
        var bytes = File.ReadAllBytes(header);
        BitConverter.TryWriteBytes(bytes.AsSpan(12), BlockSize + 16);
        File.WriteAllBytes(header, bytes);
        using var bank = MusicBank.Open(header, samples);
        Assert.Throws<InvalidDataException>(() => bank.ReadTrack(bank.Entries[0]));
    }
}
