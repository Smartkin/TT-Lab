using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;
using TT_Lab.Project;

namespace TT_Lab.Converter.Converting;

// The game's music and voices (Crash6's MH and MB banks) as OGG files under Audio/<bank>/ and Audio/audio.json. The game plays a track by its
// index in a bank, so audio.json has an entry for every index: tracks of the same samples share a file (every repeated "undefined" entry is the
// same record of the bank), and an entry of the music bank standing for a track of the language's bank has no file. Tracks are decoded and encoded
// in parallel, a track's samples only kept while it's encoded
internal static class MusicConverter
{
    public const string JsonFile = "audio.json";
    private const string BanksFolder = "Crash6";
    private const string HeaderExtension = ".mh";
    private const string SamplesExtension = ".mb";
    private const string MusicBankName = "Music";
    private const int FileFormat = 1;

    private sealed record Bank(string Name, MusicBank Reader);

    // A record of a bank a file gets made of, and the entries of audio.json playing it
    private sealed record Track(Bank Bank, MusicBankEntry Entry, string File)
    {
        public List<JObject> Entries { get; } = [];
    }

    // The banks of a disc's files: the music's first, then the languages' voices. Named one way whatever case the release's disc has them in
    // (Music.mh, MUSIC.MH): the port finds them by these names
    public static IReadOnlyList<string> BanksIn(string? discFolder)
    {
        return FolderOf(discFolder) is { } folder ? HeadersIn(folder).Select(header => NameOf(header)).OrderBy(name => name != MusicBankName).ThenBy(name => name, StringComparer.Ordinal).ToList() : [];
    }

    private static IEnumerable<string> HeadersIn(string folder)
    {
        return Directory.EnumerateFiles(folder).Where(file => HeaderExtension.Equals(Path.GetExtension(file), StringComparison.OrdinalIgnoreCase) && SamplesOf(file) != null);
    }

    private static string NameOf(string header) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Path.GetFileNameWithoutExtension(header).ToLowerInvariant());

    public static StepResult Run(string? discFolder, OutputFolder output, MemoryGate gate, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        var names = BanksIn(discFolder);
        if (names.Count == 0)
        {
            return new StepResult(OutputState.MusicStep, StepState.Skipped, "The game's files have no music banks");
        }

        var folder = FolderOf(discFolder)!;
        var banks = new List<Bank>();
        try
        {
            foreach (var name in names)
            {
                var header = HeadersIn(folder).First(file => NameOf(file) == name);
                banks.Add(new Bank(name, MusicBank.Open(header, SamplesOf(header)!)));
            }

            var json = new JObject { ["Format"] = FileFormat };
            var banksJson = new JObject();
            var tracks = new List<Track>();
            foreach (var bank in banks)
            {
                banksJson[bank.Name] = Describe(bank, tracks);
            }

            var problems = new ConcurrentQueue<string>();
            var done = 0;
            var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = cancel };
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(tracks, EnumerablePartitionerOptions.NoBuffering), options, track =>
            {
                gate.Enter();
                try
                {
                    Encode(track, output);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    var problem = $"Track {track.Entry.Index} of {track.Bank.Name}: {exception.Message}";
                    problems.Enqueue(problem);
                    Log.WriteLine(problem, Log.LogType.Error);
                }
                finally
                {
                    gate.Exit();
                }

                var finished = Interlocked.Increment(ref done);
                progress?.Report(new ConvertProgress(ConvertStep.Music, $"{track.Bank.Name}: track {track.Entry.Index}", (double)finished / tracks.Count));
            });

            json["Banks"] = banksJson;
            output.WriteJson($"{OutputFolder.AudioFolder}/{JsonFile}", json);
            var summary = $"{tracks.Count} tracks of {banks.Count} banks";
            return problems.IsEmpty
                ? new StepResult(OutputState.MusicStep, StepState.Done, summary, tracks.Count)
                : new StepResult(OutputState.MusicStep, StepState.Failed, $"{problems.Count} of the {summary} didn't convert", tracks.Count - problems.Count, problems.ToList());
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"The music didn't convert: {exception.Message}", Log.LogType.Error);
            return new StepResult(OutputState.MusicStep, StepState.Failed, exception.Message);
        }
        finally
        {
            foreach (var bank in banks)
            {
                bank.Reader.Dispose();
            }
        }
    }

    // A bank's entries for audio.json: every index, what plays there. What has samples and isn't the same record as an earlier index gets a file
    private static JObject Describe(Bank bank, List<Track> tracks)
    {
        var byRecord = new Dictionary<(long Offset, int Size), Track>();
        var entries = new JArray();
        foreach (var entry in bank.Reader.Entries)
        {
            var hasSamples = entry.Kind != PS2MB.RecordType.InVoiceBank;
            Track? track = null;
            if (hasSamples && !byRecord.TryGetValue((entry.Offset, entry.Size), out track))
            {
                track = new Track(bank, entry, FileOf(bank.Name, entry));
                byRecord[(entry.Offset, entry.Size)] = track;
                tracks.Add(track);
            }

            var json = new JObject
            {
                ["Index"] = entry.Index,
                ["Kind"] = entry.Kind.ToString(),
                ["File"] = track?.File,
                ["Name"] = entry.Name,
                ["SampleRate"] = hasSamples ? entry.SampleRate : null,
                ["Channels"] = hasSamples ? entry.Kind == PS2MB.RecordType.Interleaved ? 2 : 1 : null,
                ["Loop"] = null,
                ["StreamValue"] = entry.StreamValue
            };
            track?.Entries.Add(json);
            entries.Add(json);
        }

        return new JObject { ["BlockSize"] = bank.Reader.BlockSize, ["Tracks"] = entries };
    }

    private static void Encode(Track track, OutputFolder output)
    {
        var samples = track.Bank.Reader.ReadTrack(track.Entry);
        output.WriteBytes(track.File, OggFiles.Encode(samples.Channels, track.Entry.SampleRate, samples.LoopStart, samples.LoopEnd, SerialOf(track.File)));
        if (samples.LoopStart < 0)
        {
            return;
        }

        foreach (var entry in track.Entries)
        {
            entry["Loop"] = new JObject { ["Start"] = samples.LoopStart, ["Length"] = samples.LoopEnd - samples.LoopStart };
        }
    }

    // FNV-1a of the file's path
    private static int SerialOf(string file)
    {
        var hash = 2166136261;
        foreach (var character in file)
        {
            hash = (hash ^ character) * 16777619;
        }

        return (int)hash;
    }

    private static string FileOf(string bank, MusicBankEntry entry)
    {
        var name = string.IsNullOrEmpty(entry.Name) ? string.Empty : $" {FileNameOf(entry.Name)}";
        return $"{OutputFolder.AudioFolder}/{bank}/{entry.Index:000}{name}.ogg";
    }

    // Names in the game's banks are anyone's bytes
    private static string FileNameOf(string name)
    {
        var invalid = "<>:\"/\\|?*";
        return new string(name.Select(character => character < ' ' || invalid.Contains(character) ? '_' : character).ToArray()).TrimEnd('.', ' ');
    }

    private static string? FolderOf(string? discFolder)
    {
        return discFolder == null || !Directory.Exists(discFolder)
            ? null
            : Directory.EnumerateDirectories(discFolder).FirstOrDefault(folder => Path.GetFileName(folder).Equals(BanksFolder, StringComparison.OrdinalIgnoreCase));
    }

    private static string? SamplesOf(string header)
    {
        var folder = Path.GetDirectoryName(header)!;
        var name = Path.GetFileNameWithoutExtension(header) + SamplesExtension;
        return Directory.EnumerateFiles(folder).FirstOrDefault(file => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase));
    }
}
