using Newtonsoft.Json.Linq;
using TT_Lab.Converter.Converting;
using TT_Lab.Pc;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using static TT_Lab.Tests.Support.TestMusicBanks;

namespace TT_Lab.Converter.Tests;

// The banks of made-up game files as WAV files and audio.json: an entry for every index, records of one blob in one file, the samples the bank decodes
// to, loops in the sampler chunk
public sealed class MusicConversionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    private string Disc => Path.Combine(_root, "disc");

    private OutputFolder? _output;

    private OutputFolder Output => _output ??= new OutputFolder(Path.Combine(_root, "out"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private (string Header, string Samples) Write(string bank, params Track[] tracks) => TestMusicBanks.Write(Path.Combine(Disc, "Crash6"), bank, tracks);

    private StepResult Convert()
    {
        using var gate = new MemoryGate(1L << 34);
        return MusicConverter.Run(Disc, Output, gate, null, CancellationToken.None);
    }

    private JObject Audio() => JObject.Parse(File.ReadAllText(Output.FullPath("Audio/audio.json")));

    private (int Channels, uint SampleRate, short[] Samples, int LoopStart, int LoopEnd) Wave(string file)
    {
        using var reader = new BinaryReader(File.OpenRead(Output.FullPath(file)));
        byte[] pcm = [];
        short channels = 0;
        uint rate = 0;
        Riff.LoadRiff(reader, ref pcm, ref channels, ref rate, out var loopStart, out var loopEnd);
        var samples = new short[pcm.Length / sizeof(short)];
        Buffer.BlockCopy(pcm, 0, samples, 0, pcm.Length);
        return (channels, rate, samples, loopStart, loopEnd);
    }

    private static short[][] Decoded((string Header, string Samples) bank, int track)
    {
        using var reader = MusicBank.Open(bank.Header, bank.Samples);
        return reader.ReadTrack(reader.Entries[track]).Channels;
    }

    [Fact]
    public void EveryIndexHasAnEntryAndOnlyTheOnesWithSamplesAFile()
    {
        var undefined = Mono("undefined", Samples(560));
        Write("Music", undefined, Repeat(undefined), InVoiceBank(), Interleaved(Samples(280), Samples(280, 11)), Mono("L05_Chickens", Samples(560, 5)));
        var result = Convert();
        Assert.Equal(StepState.Done, result.State);
        Assert.Equal(3, result.Count);

        var tracks = Audio()["Banks"]!["Music"]!["Tracks"]!;
        Assert.Equal([0, 1, 2, 3, 4], tracks.Select(track => (int?)track["Index"]));
        Assert.Equal(["Mono", "Mono", "InVoiceBank", "Interleaved", "Mono"], tracks.Select(track => (string?)track["Kind"]));
        Assert.Equal("Audio/Music/000 undefined.wav", (string?)tracks[0]!["File"]);
        Assert.Equal("Audio/Music/000 undefined.wav", (string?)tracks[1]!["File"]);
        Assert.Null((string?)tracks[2]!["File"]);
        Assert.Equal("Audio/Music/003.wav", (string?)tracks[3]!["File"]);
        Assert.Equal("Audio/Music/004 L05_Chickens.wav", (string?)tracks[4]!["File"]);
        Assert.Equal(1, (int?)tracks[0]!["Channels"]);
        Assert.Equal(2, (int?)tracks[3]!["Channels"]);
        Assert.Equal(SampleRate, (int?)tracks[3]!["SampleRate"]);
        Assert.True((int?)tracks[3]!["StreamValue"] > 0);
        Assert.Null((int?)tracks[2]!["SampleRate"]);
        Assert.Equal(["000 undefined.wav", "003.wav", "004 L05_Chickens.wav"], Directory.GetFiles(Output.FullPath("Audio/Music")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AudioJsonIsOfThePortsFormat()
    {
        Write("Music", Mono("One", Samples(280)));
        Convert();
        Assert.Equal(PcFormat.Number, (int?)Audio()["Format"]);
    }

    [Fact]
    public void AWavIsItsTracksSamplesExactly()
    {
        var bank = Write("Music", Mono("One", Samples(5600)), Interleaved(Samples(8400), Samples(8400, 11)));
        Convert();
        var mono = Wave("Audio/Music/000 One.wav");
        Assert.Equal((1, (uint)SampleRate), (mono.Channels, mono.SampleRate));
        Assert.Equal(5600, mono.Samples.Length);
        Assert.Equal(Decoded(bank, 0)[0], mono.Samples);

        var stereo = Wave("Audio/Music/001.wav");
        var sides = Decoded(bank, 1);
        Assert.NotEqual(sides[0], sides[1]);
        Assert.Equal((2, (uint)SampleRate), (stereo.Channels, stereo.SampleRate));
        Assert.Equal(8400 * 2, stereo.Samples.Length);
        Assert.Equal(sides[0], stereo.Samples.Where((_, index) => index % 2 == 0));
        Assert.Equal(sides[1], stereo.Samples.Where((_, index) => index % 2 == 1));
    }

    [Fact]
    public void ALoopIsInTheSamplerChunkAndInAudioJson()
    {
        Write("Music", Mono("Loop", Samples(2800), 280, 2520));
        Convert();
        var wave = Wave("Audio/Music/000 Loop.wav");
        Assert.Equal((280, 2520), (wave.LoopStart, wave.LoopEnd));
        var track = Audio()["Banks"]!["Music"]!["Tracks"]![0]!;
        Assert.Equal((280, 2240), ((int?)track["Loop"]!["Start"], (int?)track["Loop"]!["Length"]));
    }

    [Fact]
    public void ATrackWithoutALoopHasNone()
    {
        Write("Music", Mono("Once", Samples(560)));
        Convert();
        var wave = Wave("Audio/Music/000 Once.wav");
        Assert.Equal((-1, -1), (wave.LoopStart, wave.LoopEnd));
        Assert.Equal(JTokenType.Null, Audio()["Banks"]!["Music"]!["Tracks"]![0]!["Loop"]!.Type);
    }

    [Fact]
    public void BanksAreTheMusicAndTheLanguages()
    {
        Write("English", Mono("H01", Samples(280)));
        Write("French", Mono("H01", Samples(280, 3)));
        Write("Music", InVoiceBank());
        Assert.Equal(["Music", "English", "French"], MusicConverter.BanksIn(Disc));
        Assert.Equal(StepState.Done, Convert().State);
        Assert.True(File.Exists(Output.FullPath("Audio/French/000 H01.wav")));
        Assert.Equal(new[] { "Music", "English", "French" }, ((JObject)Audio()["Banks"]!).Properties().Select(property => property.Name));
    }

    // The NTSC discs have every name in upper case
    [Fact]
    public void BanksHaveOneNameWhateverTheDiscsCase()
    {
        var folder = Path.Combine(Disc, "CRASH6");
        TestMusicBanks.Write(folder, "MUSIC", InVoiceBank());
        TestMusicBanks.Write(folder, "AMERICAN", Mono("H01", Samples(280)));
        foreach (var file in Directory.GetFiles(folder))
        {
            File.Move(file, Path.ChangeExtension(file, Path.GetExtension(file).ToUpperInvariant()));
        }

        Assert.Equal(["Music", "American"], MusicConverter.BanksIn(Disc));
        Assert.Equal(StepState.Done, Convert().State);
        Assert.True(File.Exists(Output.FullPath("Audio/American/000 H01.wav")));
    }

    [Fact]
    public void ABadBankFailsTheStep()
    {
        Write("Music", Mono("One", Samples(280)));
        File.WriteAllBytes(Path.Combine(Disc, "Crash6", "Music.mb"), new byte[8]);
        var result = Convert();
        Assert.Equal(StepState.Failed, result.State);
        Assert.Contains("Track 0", result.Message);
    }

    [Fact]
    public void NoBanksIsASkippedStep()
    {
        Directory.CreateDirectory(Disc);
        Assert.Equal(StepState.Skipped, Convert().State);
    }

    [Fact]
    public void FilesOfTheSameTracksAreTheSameBytes()
    {
        Write("Music", Mono("One", Samples(2800)));
        Convert();
        var first = File.ReadAllBytes(Output.FullPath("Audio/Music/000 One.wav"));
        Convert();
        Assert.Equal(first, File.ReadAllBytes(Output.FullPath("Audio/Music/000 One.wav")));
    }
}
