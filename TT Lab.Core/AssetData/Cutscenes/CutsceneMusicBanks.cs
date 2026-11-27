using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;

namespace TT_Lab.AssetData.Cutscenes;

/// <summary>
/// A track of a version's music bank a cutscene can play: its index (what QueueObjectVideo's word names), the name its header has, and
/// whether its samples are in a language's voice bank, at the same index there
/// </summary>
internal sealed record CutsceneMusicTrack(Int32 Index, String Name, bool InVoiceBank)
{
    public String Caption => InVoiceBank ? $"{Index}: in the voice banks" : String.IsNullOrEmpty(Name) ? $"{Index}" : $"{Index}: {Name}";

    public override String ToString() => Caption;
}

/// <summary>
/// The music banks of a version's disc (Crash6's MH and MB pairs, whatever case they're named in): the music's and the languages' voices,
/// read a track at a time
/// </summary>
internal sealed class CutsceneMusicBanks
{
    private const String BanksFolder = "Crash6";
    private const String MusicName = "Music";
    // The language the preview plays a voice bank's track in first
    private const String FirstLanguage = "English";

    private readonly Dictionary<String, (String Header, String Samples)> _banks;

    private CutsceneMusicBanks(Dictionary<String, (String Header, String Samples)> banks)
    {
        _banks = banks;
    }

    /// <summary>
    /// The banks of a disc's folder, none without its music bank
    /// </summary>
    public static CutsceneMusicBanks? Of(String? discFolder)
    {
        if (discFolder == null || !Directory.Exists(discFolder))
        {
            return null;
        }

        var folder = Directory.EnumerateDirectories(discFolder).FirstOrDefault(each => Path.GetFileName(each).Equals(BanksFolder, StringComparison.OrdinalIgnoreCase));
        if (folder == null)
        {
            return null;
        }

        var files = Directory.EnumerateFiles(folder).ToList();
        var banks = new Dictionary<String, (String, String)>();
        foreach (var header in files.Where(file => Path.GetExtension(file).Equals(".mh", StringComparison.OrdinalIgnoreCase)))
        {
            var stem = Path.GetFileNameWithoutExtension(header);
            var samples = files.FirstOrDefault(file => Path.GetExtension(file).Equals(".mb", StringComparison.OrdinalIgnoreCase) &&
                                                       Path.GetFileNameWithoutExtension(file).Equals(stem, StringComparison.OrdinalIgnoreCase));
            if (samples != null)
            {
                banks[CultureInfo.InvariantCulture.TextInfo.ToTitleCase(stem.ToLowerInvariant())] = (header, samples);
            }
        }

        return banks.ContainsKey(MusicName) ? new CutsceneMusicBanks(banks) : null;
    }

    /// <summary>
    /// The languages of the voice banks, English first
    /// </summary>
    public IReadOnlyList<String> Languages => _banks.Keys.Where(name => name != MusicName).OrderBy(name => name != FirstLanguage).ThenBy(name => name, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The music bank's tracks by their indexes
    /// </summary>
    public IReadOnlyList<CutsceneMusicTrack> Tracks()
    {
        using var bank = Open(MusicName);
        return bank.Entries.Select(entry => new CutsceneMusicTrack(entry.Index, entry.Name ?? String.Empty, entry.Kind == PS2MB.RecordType.InVoiceBank)).ToList();
    }

    /// <summary>
    /// The track's samples (a channel each) and rate: the music bank's, or of the language's voice bank for a track there. None for an index
    /// the bank hasn't got, or a voice bank's track without the language's bank
    /// </summary>
    public (Int16[][] Channels, Int32 SampleRate)? Read(Int32 index, String? language = null)
    {
        using var music = Open(MusicName);
        if (index < 0 || index >= music.Entries.Count)
        {
            return null;
        }

        var entry = music.Entries[index];
        if (entry.Kind != PS2MB.RecordType.InVoiceBank)
        {
            return (music.ReadTrack(entry).Channels, entry.SampleRate);
        }

        var name = language != null && _banks.ContainsKey(language) ? language : Languages.FirstOrDefault();
        if (name == null)
        {
            return null;
        }

        using var voices = Open(name);
        if (index >= voices.Entries.Count || voices.Entries[index].Kind == PS2MB.RecordType.InVoiceBank)
        {
            return null;
        }

        var voice = voices.Entries[index];
        return (voices.ReadTrack(voice).Channels, voice.SampleRate);
    }

    private MusicBank Open(String name)
    {
        var (header, samples) = _banks[name];
        return MusicBank.Open(header, samples);
    }

    /// <summary>
    /// The samples as a 16 bit PCM wave file, the channels interleaved
    /// </summary>
    public static Byte[] Wave(Int16[][] channels, Int32 sampleRate)
    {
        var count = channels.Length == 0 ? 0 : channels.Min(channel => channel.Length);
        var channelCount = Math.Max(channels.Length, 1);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var dataSize = count * channelCount * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + dataSize);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((Int16)1);
        writer.Write((Int16)channelCount);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channelCount * 2);
        writer.Write((Int16)(channelCount * 2));
        writer.Write((Int16)16);
        writer.Write("data"u8);
        writer.Write(dataSize);
        for (var sample = 0; sample < count; sample++)
        {
            foreach (var channel in channels)
            {
                writer.Write(channel[sample]);
            }
        }

        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// The channels mixed into one, what the waveform shows
    /// </summary>
    public static Int16[] Mono(Int16[][] channels)
    {
        if (channels.Length == 1)
        {
            return channels[0];
        }

        var count = channels.Length == 0 ? 0 : channels.Min(channel => channel.Length);
        var mixed = new Int16[count];
        for (var sample = 0; sample < count; sample++)
        {
            var sum = 0;
            foreach (var channel in channels)
            {
                sum += channel[sample];
            }

            mixed[sample] = (Int16)(sum / channels.Length);
        }

        return mixed;
    }
}
