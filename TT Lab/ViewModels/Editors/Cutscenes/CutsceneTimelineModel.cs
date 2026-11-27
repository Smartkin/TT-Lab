using System;
using System.Collections.Generic;
using Avalonia.Media;
using TT_Lab.AssetData.Cutscenes;

namespace TT_Lab.ViewModels.Editors.Cutscenes;

/// <summary>
/// What a lane of the cutscene's timeline shows
/// </summary>
internal enum TimelineLaneKind
{
    /// <summary>
    /// An actor's header: its name and whether it takes a character over
    /// </summary>
    Actor,
    Position,
    Turn,
    Visible,
    /// <summary>
    /// An actor's clips
    /// </summary>
    Clips,
    /// <summary>
    /// The camera's shots, from cut to cut
    /// </summary>
    Shots,
    CameraPosition,
    CameraTurn,
    FieldOfView,
    Music,
}

/// <summary>
/// A key of a lane: its frame and the shot it's of (the camera's lanes), -1 for an actor's. A lane's key is its channels' keys of the frame
/// </summary>
internal readonly record struct TimelineKey(int Frame, int Shot, CutsceneInterpolation Interpolation);

/// <summary>
/// A channel the curve view draws: its name, color, keys and value at a frame, over the frames it's drawn in (a shot's from cut to cut)
/// </summary>
internal sealed record TimelineCurve(string Name, Color Color, IReadOnlyList<(int Frame, float Value)> Keys, Func<double, float> ValueAt, int From, int To, int Shot);

/// <summary>
/// A clip of an actor's lane: where it plays, how long one cycle of its trimmed animation lasts (it loops past it) and what it plays
/// </summary>
internal sealed record TimelineClip(int Index, string Name, int Start, int Length, int Cycle, bool IsMissing);

/// <summary>
/// A shot of the camera's lane, from its cut to the next one
/// </summary>
internal sealed record TimelineShot(int Index, string Name, int Start, int End);

/// <summary>
/// A lane of the timeline: its name, kind, the actor it's of (-1 for the camera's and the music), keys, clips, shots and curves
/// </summary>
internal sealed record TimelineLane(string Name, TimelineLaneKind Kind, int Actor)
{
    public IReadOnlyList<TimelineKey> Keys { get; init; } = [];
    public IReadOnlyList<TimelineClip> Clips { get; init; } = [];
    public IReadOnlyList<TimelineShot> Shots { get; init; } = [];
    public IReadOnlyList<TimelineCurve> Curves { get; init; } = [];

    /// <summary>
    /// A word next to the name: an actor's Takes over or Copy
    /// </summary>
    public string? Note { get; init; }

    public string? Hint { get; init; }

    public bool HasKeys => Kind is not (TimelineLaneKind.Actor or TimelineLaneKind.Clips or TimelineLaneKind.Shots or TimelineLaneKind.Music);
}

/// <summary>
/// What's selected on the timeline: a lane, and in it a key, a clip or a shot
/// </summary>
internal sealed record TimelineSelection(int Lane, int? KeyFrame = null, int KeyShot = -1, int? Clip = null, int? Shot = null);

/// <summary>
/// The music lane's waveform: a mixed channel's samples and their rate, from frame 0 like the game plays the track
/// </summary>
internal sealed record TimelineWaveform(short[] Samples, int SampleRate);
