using Newtonsoft.Json.Linq;
using TT_Lab.Converter.Converting;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using static TT_Lab.Tests.Support.TestMusicBanks;

namespace TT_Lab.Converter.Tests;

// The banks of made-up game files as OGG files and audio.json: an entry for every index, records of one blob in one file, loops in the comments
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

    private void Write(string bank, params Track[] tracks) => TestMusicBanks.Write(Path.Combine(Disc, "Crash6"), bank, tracks);

    private StepResult Convert()
    {
        using var gate = new MemoryGate(1L << 34);
        return MusicConverter.Run(Disc, Output, gate, null, CancellationToken.None);
    }

    private JObject Audio() => JObject.Parse(File.ReadAllText(Output.FullPath("Audio/audio.json")));

    private OggFiles.Header Ogg(string file) => OggFiles.Read(File.ReadAllBytes(Output.FullPath(file)));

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
        Assert.Equal("Audio/Music/000 undefined.ogg", (string?)tracks[0]!["File"]);
        Assert.Equal("Audio/Music/000 undefined.ogg", (string?)tracks[1]!["File"]);
        Assert.Null((string?)tracks[2]!["File"]);
        Assert.Equal("Audio/Music/003.ogg", (string?)tracks[3]!["File"]);
        Assert.Equal("Audio/Music/004 L05_Chickens.ogg", (string?)tracks[4]!["File"]);
        Assert.Equal(1, (int?)tracks[0]!["Channels"]);
        Assert.Equal(2, (int?)tracks[3]!["Channels"]);
        Assert.Equal(SampleRate, (int?)tracks[3]!["SampleRate"]);
        Assert.True((int?)tracks[3]!["StreamValue"] > 0);
        Assert.Null((int?)tracks[2]!["SampleRate"]);
        Assert.Equal(3, Directory.GetFiles(Output.FullPath("Audio/Music"), "*.ogg").Length);
    }

    [Fact]
    public void AnOggIsItsTracksSamplesExactly()
    {
        Write("Music", Mono("One", Samples(5600)), Interleaved(Samples(2800), Samples(2800, 11)));
        Convert();
        var mono = Ogg("Audio/Music/000 One.ogg");
        Assert.Equal((1, SampleRate), (mono.Channels, mono.SampleRate));
        Assert.Equal(5600, mono.Samples);
        var stereo = Ogg("Audio/Music/001.ogg");
        Assert.Equal((2, SampleRate), (stereo.Channels, stereo.SampleRate));
        Assert.Equal(2800, stereo.Samples);
    }

    [Fact]
    public void ALoopIsInTheCommentsAndInAudioJson()
    {
        Write("Music", Mono("Loop", Samples(2800), 280, 2520));
        Convert();
        var header = Ogg("Audio/Music/000 Loop.ogg");
        Assert.Equal("280", header.Comments[OggFiles.LoopStartTag]);
        Assert.Equal("2240", header.Comments[OggFiles.LoopLengthTag]);
        var track = Audio()["Banks"]!["Music"]!["Tracks"]![0]!;
        Assert.Equal((280, 2240), ((int?)track["Loop"]!["Start"], (int?)track["Loop"]!["Length"]));
    }

    [Fact]
    public void ATrackWithoutALoopHasNone()
    {
        Write("Music", Mono("Once", Samples(560)));
        Convert();
        Assert.Empty(Ogg("Audio/Music/000 Once.ogg").Comments);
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
        Assert.True(File.Exists(Output.FullPath("Audio/French/000 H01.ogg")));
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
        Assert.True(File.Exists(Output.FullPath("Audio/American/000 H01.ogg")));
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
        var first = File.ReadAllBytes(Output.FullPath("Audio/Music/000 One.ogg"));
        Convert();
        Assert.Equal(first, File.ReadAllBytes(Output.FullPath("Audio/Music/000 One.ogg")));
    }

    [Fact]
    public void AnEmptyTrackStillMakesAFile()
    {
        var bytes = OggFiles.Encode([Array.Empty<short>()], SampleRate, -1, -1, 1);
        var header = OggFiles.Read(bytes);
        Assert.Equal(0, header.Samples);
        Assert.Equal(1, header.Channels);
    }
}
