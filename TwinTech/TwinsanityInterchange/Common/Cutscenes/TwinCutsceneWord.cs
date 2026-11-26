using System;

namespace Twinsanity.TwinsanityInterchange.Common.Cutscenes;

/// <summary>
/// The word QueueObjectVideo (command 180) is given, what the game TT Lab patches reads of it: the cutscene's number (the <c>nnn</c> of
/// <c>CutScene\_nnn_ppp.cts</c>) in bits 0-9, the music's track (an index of the version's music bank) in bits 10-19, no music (20), the
/// track looping (21), playing on after the cutscene's end (22), the level's music paused while it plays (23) and bit 24 set, which says the
/// word is TT Lab's; bits 25-31 are 0. A word without bit 24 is the retail game's: the whole word is the number, track 1, faded out at the end
/// </summary>
public sealed class TwinCutsceneWord
{
    /// <summary>
    /// The cutscenes a version has numbers for, 0 to 999 (three digits of a file's name)
    /// </summary>
    public const Int32 MostCutscenes = 1000;

    /// <summary>
    /// The tracks the word has room for
    /// </summary>
    public const Int32 MostTracks = 0x400;

    /// <summary>
    /// The track the retail game asks for whatever the script says
    /// </summary>
    public const Int32 RetailTrack = 1;

    private const Int32 NumberMask = 0x3FF;
    private const Int32 TrackShift = 10;
    private const Int32 TrackMask = 0x3FF;
    private const Int32 NoMusicBit = 1 << 20;
    private const Int32 LoopsBit = 1 << 21;
    private const Int32 PlaysOnBit = 1 << 22;
    private const Int32 PausesLevelMusicBit = 1 << 23;
    private const Int32 TtLabsBit = 1 << 24;
    private const Int32 UnusedBits = unchecked((Int32)0xFE000000);

    /// <summary>
    /// The cutscene's number: 0 to 999 in TT Lab's words, the whole word in the retail game's
    /// </summary>
    public Int32 Number { get; init; }

    /// <summary>
    /// The music's track, an index of the version's music bank, none for a cutscene without music
    /// </summary>
    public Int32? Track { get; init; } = RetailTrack;

    /// <summary>
    /// The track plays again from its start once it ends
    /// </summary>
    public Boolean Loops { get; init; }

    /// <summary>
    /// The track plays on after the cutscene's end: the end, CancelVideo and a reset don't fade it out
    /// </summary>
    public Boolean PlaysOn { get; init; }

    /// <summary>
    /// The level's music is faded out while the cutscene plays and back in at its end, instead of playing on quietly
    /// </summary>
    public Boolean PausesLevelMusic { get; init; }

    /// <summary>
    /// Whether the word is TT Lab's (bit 24), the game behaving as retail without it
    /// </summary>
    public Boolean IsTtLabs { get; init; } = true;

    /// <summary>
    /// Bits 25-31 of a TT Lab word, which are 0 in what TT Lab writes
    /// </summary>
    public Int32 UnknownBits { get; init; }

    /// <summary>
    /// The word: TT Lab's (bit 24 set) of the number and the music's settings, or the retail game's number as it is
    /// </summary>
    /// <exception cref="InvalidOperationException">A TT Lab word of a number past 999 or a track past what the word holds</exception>
    public Int32 Pack()
    {
        if (!IsTtLabs)
        {
            return Number;
        }

        if (Number is < 0 or >= MostCutscenes)
        {
            throw new InvalidOperationException($"A cutscene's number is 0 to {MostCutscenes - 1}, not {Number}");
        }

        if (Track is < 0 or >= MostTracks)
        {
            throw new InvalidOperationException($"QueueObjectVideo's word holds the tracks 0 to {MostTracks - 1}, not {Track}");
        }

        var word = Number | TtLabsBit | UnknownBits & UnusedBits;
        word |= Track is { } track ? track << TrackShift : NoMusicBit;
        if (Loops)
        {
            word |= LoopsBit;
        }

        if (PlaysOn)
        {
            word |= PlaysOnBit;
        }

        if (PausesLevelMusic)
        {
            word |= PausesLevelMusicBit;
        }

        return word;
    }

    /// <summary>
    /// What a script's word says: TT Lab's settings when bit 24 is set, else the retail game's (the whole word the number, track 1)
    /// </summary>
    public static TwinCutsceneWord Decode(Int32 word)
    {
        if ((word & TtLabsBit) == 0)
        {
            return new TwinCutsceneWord { Number = word, Track = RetailTrack, IsTtLabs = false };
        }

        return new TwinCutsceneWord
        {
            Number = word & NumberMask,
            Track = (word & NoMusicBit) != 0 ? null : word >> TrackShift & TrackMask,
            Loops = (word & LoopsBit) != 0,
            PlaysOn = (word & PlaysOnBit) != 0,
            PausesLevelMusic = (word & PausesLevelMusicBit) != 0,
            UnknownBits = word & UnusedBits
        };
    }

    /// <summary>
    /// The number a word queues, whichever game's it is
    /// </summary>
    public static Int32 NumberOf(Int32 word) => Decode(word).Number;
}
