using System;
using System.IO;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;

namespace TT_Lab.Pc.Documents;

// Sound effects as WAV files: the samples at the rate the game plays them at, with their loop
internal static class SoundDocuments
{
    // The rate is what the sound plays at: the asset's pitch, which the WAV has unless it's been changed in the inspector. The pitch of a rate is
    // truncated, so the rate of a pitch is only worked out when they differ
    public static byte[] Bytes(IAsset asset)
    {
        var sound = (SoundEffect)asset;
        var wave = File.ReadAllBytes(asset.FullDataPath);
        if (ITwinSound.PitchOf(WaveFiles.RateOf(wave)) != sound.Pitch)
        {
            wave = WaveFiles.WithRate(wave, (uint)Math.Round(sound.Pitch * 48000.0 / 4096.0));
        }

        return WaveFiles.WithLoop(wave, sound.LoopStart, sound.LoopEnd);
    }
}
