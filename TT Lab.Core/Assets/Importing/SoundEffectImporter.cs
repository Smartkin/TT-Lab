using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets.Code;
using Twinsanity.Libraries;

namespace TT_Lab.Assets.Importing;

// A wave file as a sound effect: mono, or stereo up to 22050 Hz, at most 48000 Hz. The sound plays at the pitch of its rate and loops what the
// wave's sampler chunk loops; replaced, a sound that looped and gets a wave without a loop loops all of it. The sound editor's Replace reads
// it the same way
internal sealed class SoundEffectImporter : AssetImporter
{
    public const string ImporterId = "tt-lab.import.sound-effect";

    public override string Id => ImporterId;

    public override string Name => "Wave";

    public override IReadOnlyList<string> Extensions { get; } = [".wav"];

    public override Type AssetType => typeof(SoundEffect);

    public override bool CanCreate => true;

    public override bool CanReplace => true;

    // The wave's data, pitch and loop, refused when it doesn't read or the game can't play it
    public static SoundWave Read(IAsset owner, string file)
    {
        var pcm = Array.Empty<Byte>();
        Int16 channels = 0;
        UInt32 frequency = 0;
        Int32 loopStart;
        Int32 loopEnd;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read);
            using var reader = new BinaryReader(stream);
            Riff.LoadRiff(reader, ref pcm, ref channels, ref frequency, out loopStart, out loopEnd);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            throw new ImportException($"Couldn't read the wave: {exception.Message}", exception);
        }

        if (channels > 2)
        {
            throw new ImportException("Buddy, what kind of audio are you trying to use here? Either mono or stereo.");
        }

        if (channels == 2 && frequency > 22050)
        {
            throw new ImportException("Stereo sounds can not be over 22050 Hz.");
        }

        if (frequency > 48000)
        {
            throw new ImportException("Sounds over 48000 Hz are not supported.");
        }

        var data = new SoundEffectData(owner, file);
        return new SoundWave(data, data.GetPitch(), pcm.Length / (2 * Math.Max((Int32)channels, 1)), loopStart, loopEnd);
    }

    // The new sound effect of the wave
    public static void Create(IAsset asset, string file)
    {
        var wave = Read(asset, file);
        asset.SetData(wave.Data);
        Take(asset, wave, false);
    }

    // The sound effect's wave replaced and saved
    public static void Replace(IAsset asset, string file)
    {
        var wave = Read(asset, file);
        var looped = asset is SoundEffect { LoopStart: >= 0 };
        asset.SetData(wave.Data);
        Take(asset, wave, looped);
        asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
    }

    public override Task CreateAsync(ImportCreation creation, CancellationToken cancellationToken)
    {
        Create(creation.Asset, creation.File);
        return Task.CompletedTask;
    }

    public override Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        Replace(asset, file);
        return Task.CompletedTask;
    }

    private static void Take(IAsset asset, SoundWave wave, bool looped)
    {
        if (asset is not SoundEffect sound)
        {
            return;
        }

        sound.Pitch = wave.Pitch;
        (sound.LoopStart, sound.LoopEnd) = wave.LoopFor(looped);
    }
}

// A wave read for a sound effect: its data, the pitch the PS2 plays its rate at, its samples (a channel's) and the loop of its sampler chunk
// (the first sample and the one after the last, -1 for none)
internal sealed record SoundWave(SoundEffectData Data, UInt16 Pitch, Int32 Samples, Int32 LoopStart, Int32 LoopEnd)
{
    // A loop ends on a whole block of the ADPCM: the samples of a last block that isn't full never get into it
    public const Int32 Block = ADPCM.SamplesPerBlock;

    public bool HasLoop => LoopStart >= 0 && LoopEnd > LoopStart;

    public Int32 MaxLoopEnd => Math.Max(Block, Samples / Block * Block);

    // The sound's loop in whole blocks, at least one long: the wave's own, else all of it for a sound that looped, else none (-1, -1)
    public (Int32 Start, Int32 End) LoopFor(bool looped)
    {
        if (HasLoop)
        {
            var end = Math.Clamp(Snap(LoopEnd), Block, MaxLoopEnd);
            return (Math.Clamp(Snap(LoopStart), 0, end - Block), end);
        }

        return looped ? (0, MaxLoopEnd) : (-1, -1);
    }

    public static Int32 Snap(Int32 sample) => (Int32)Math.Round(sample / (double)Block) * Block;
}
