using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using ReactiveUI;
using Splat;
using SoundFlow.Components;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Project;
using TT_Lab.Services;

namespace TT_Lab.ViewModels.Editors.Cutscenes;

/// <summary>
/// A cutscene's music in its editor: the version's music bank's tracks to pick from (by number and header name), the language a voice bank's
/// track plays in (English first), the track's waveform for the music lane and its playing with the playhead: the game starts it with the
/// cutscene, so the playhead's frame is the track's time, looping with the cutscene's setting
/// </summary>
internal sealed class CutsceneMusicViewModel : ReactiveObject, IDisposable
{
    // Off by more than this the track is put back where the playhead is
    private const double MostDrift = 0.12;

    private readonly CutsceneEditorViewModel _editor;
    private readonly Dictionary<(int Track, string? Language), (short[] Mono, byte[] Wave, int Rate)?> _read = new();
    private CutsceneMusicBanks? _banks;
    private bool _banksRead;
    private IReadOnlyList<CutsceneMusicTrack> _tracks = [];
    private IReadOnlyList<string> _languages = [];
    private string? _language;
    private TimelineWaveform? _waveform;
    private SoundPlayer? _player;
    private MemoryStream? _playerStream;
    private (int Track, string? Language)? _loaded;
    private double _length;
    private int _loading;
    private bool _isShowing;
    private bool _isDisposed;

    public CutsceneMusicViewModel(CutsceneEditorViewModel editor)
    {
        _editor = editor;
    }

    /// <summary>
    /// What the picker offers: none, then every track of the music bank
    /// </summary>
    public IReadOnlyList<object> Choices => [NoTrack, .. Tracks];

    public static readonly string NoTrack = "No music";

    public IReadOnlyList<CutsceneMusicTrack> Tracks
    {
        get
        {
            ReadBanks();
            return _tracks;
        }
    }

    public IReadOnlyList<string> Languages
    {
        get
        {
            ReadBanks();
            return _languages;
        }
    }

    public bool HasLanguages => Languages.Count > 0;

    public string? Language
    {
        get => _language;
        set
        {
            if (_language == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _language, value);
            LoadTrack();
        }
    }

    /// <summary>
    /// The picked track, or <see cref="NoTrack"/>: picking one sets the cutscene's music
    /// </summary>
    public object Picked
    {
        get
        {
            var music = _editor.Data.Music;
            return music.HasTrack ? (object?)Tracks.FirstOrDefault(track => track.Index == music.Track) ?? NoTrack : NoTrack;
        }
        set
        {
            if (_isShowing || value == null || ReferenceEquals(value, Picked))
            {
                return;
            }

            var musicNode = _editor.DataNode.FindChild($".{nameof(CutsceneData.Music)}")!;
            _editor.Document.History.CloseStep();
            using (_editor.Document.History.BeginGroup(value is CutsceneMusicTrack picked ? $"Picked music track {picked.Caption}" : "Took the music off"))
            {
                if (value is CutsceneMusicTrack track)
                {
                    musicNode.FindChild($".{nameof(CutsceneMusic.HasTrack)}")!.SetValue(true);
                    if (_editor.Data.Music.Track != track.Index)
                    {
                        musicNode.FindChild($".{nameof(CutsceneMusic.Track)}")!.SetValue(track.Index);
                    }
                }
                else
                {
                    musicNode.FindChild($".{nameof(CutsceneMusic.HasTrack)}")!.SetValue(false);
                }
            }

            _editor.Document.History.CloseStep();
        }
    }

    public TimelineWaveform? Waveform
    {
        get => _waveform;
        private set => this.RaiseAndSetIfChanged(ref _waveform, value);
    }

    /// <summary>
    /// What the music lane says next to its name
    /// </summary>
    public string? LaneNote
    {
        get
        {
            var music = _editor.Data.Music;
            if (!music.HasTrack)
            {
                return "none";
            }

            var track = _tracks.FirstOrDefault(each => each.Index == music.Track);
            return track?.Caption ?? $"track {music.Track}";
        }
    }

    public string? Problem { get; private set; }

    // The banks of the cutscene's version's disc, read once
    private void ReadBanks()
    {
        if (_banksRead)
        {
            return;
        }

        _banksRead = true;
        try
        {
            var project = ProjectContext.Current;
            var version = project?.VersionOf(_editor.Cutscene);
            var disc = version == TT_Lab.Project.Project.GamePlatform.Xbox ? project?.DiscContentPathXbox : project?.DiscContentPathPS2;
            _banks = CutsceneMusicBanks.Of(disc);
            if (_banks == null)
            {
                Problem = "The version's game files have no music bank (Crash6/Music.mh and .mb), the preview plays no music";
                return;
            }

            _tracks = _banks.Tracks();
            _languages = _banks.Languages;
            _language = _languages.FirstOrDefault();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Problem = $"The music bank couldn't be read: {exception.Message}";
            Log.WriteLine(Problem, Log.LogType.Warning);
        }
    }

    /// <summary>
    /// The cutscene's music changed (or its editor opened): the picker shows it and the track it names gets read
    /// </summary>
    public void Refresh()
    {
        _isShowing = true;
        try
        {
            this.RaisePropertyChanged(nameof(Picked));
            this.RaisePropertyChanged(nameof(Choices));
            this.RaisePropertyChanged(nameof(Languages));
            this.RaisePropertyChanged(nameof(HasLanguages));
            this.RaisePropertyChanged(nameof(Language));
        }
        finally
        {
            _isShowing = false;
        }

        LoadTrack();
    }

    // The track read in the background: its waveform, its wave file for playing
    private void LoadTrack()
    {
        if (_isDisposed)
        {
            return;
        }

        var music = _editor.Data.Music;
        ReadBanks();
        if (!music.HasTrack || _banks == null)
        {
            Waveform = null;
            Unload();
            return;
        }

        var key = (music.Track, Track(music.Track)?.InVoiceBank == true ? _language : null);
        if (_loaded == key)
        {
            return;
        }

        var banks = _banks;
        var loading = ++_loading;
        _read.TryGetValue(key, out var known);
        Task.Run<(short[] Mono, byte[] Wave, int Rate)?>(() =>
        {
            if (known != null)
            {
                return known;
            }

            try
            {
                var read = banks.Read(key.Item1, key.Item2);
                return read == null ? null : (CutsceneMusicBanks.Mono(read.Value.Channels), CutsceneMusicBanks.Wave(read.Value.Channels, read.Value.SampleRate), read.Value.SampleRate);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException)
            {
                Log.WriteLine($"Music track {key.Item1} couldn't be read: {exception.Message}", Log.LogType.Warning);
                return null;
            }
        }).ContinueWith(task => Dispatcher.UIThread.Post(() =>
        {
            // Its editor closed (or made again over another program's changes) while the track was read: nothing plays it any more
            if (loading != _loading || _isDisposed)
            {
                return;
            }

            _read[key] = task.Result;
            Unload();
            _loaded = key;
            if (task.Result is not { } track)
            {
                Waveform = null;
                return;
            }

            Waveform = new TimelineWaveform(track.Mono, track.Rate);
            _length = track.Mono.Length / (double)track.Rate;
            MakePlayer(track.Wave);
        }), TaskScheduler.Default);
    }

    private CutsceneMusicTrack? Track(int index) => _tracks.FirstOrDefault(track => track.Index == index);

    private void MakePlayer(byte[] wave)
    {
        if (_isDisposed)
        {
            return;
        }

        try
        {
            var audio = Locator.Current.GetService<IAudioService>();
            if (audio == null)
            {
                return;
            }

            _playerStream = new MemoryStream(wave);
            _player = audio.CreateSoundPlayer(_playerStream);
            if (_editor.IsPlaying)
            {
                Play();
            }
        }
        catch (Exception exception)
        {
            Log.WriteLine($"The cutscene's music can't be played: {exception.Message}", Log.LogType.Warning);
            _player = null;
        }
    }

    private void Unload()
    {
        _loaded = null;
        _player?.Stop();
        _player?.Dispose();
        _player = null;
        _playerStream?.Dispose();
        _playerStream = null;
    }

    // The track's time at the playhead, none past its end when it doesn't loop
    private double? TimeAt(double frame)
    {
        var seconds = frame / CutsceneData.FramesPerSecond;
        if (_length <= 0)
        {
            return null;
        }

        if (seconds < _length)
        {
            return seconds;
        }

        return _editor.Data.Music.Loops ? seconds % _length : null;
    }

    public void Play()
    {
        if (_player == null || TimeAt(_editor.Frame) is not { } time)
        {
            return;
        }

        _player.Seek((float)time);
        _player.Play();
    }

    public void Pause() => _player?.Pause();

    /// <summary>
    /// The cutscene started over (looping): the track does too, like the game starting it with the cutscene
    /// </summary>
    public void Restart()
    {
        if (_player == null)
        {
            return;
        }

        _player.Seek(0);
        _player.Play();
    }

    /// <summary>
    /// The playhead moved: the track goes where it is when it's off (scrubbing while it plays), or stops past its end
    /// </summary>
    public void Follow()
    {
        if (_player == null || !_editor.IsPlaying)
        {
            return;
        }

        if (TimeAt(_editor.Frame) is not { } time)
        {
            _player.Pause();
            return;
        }

        if (Math.Abs(_player.Time - time) > MostDrift || _player.State != SoundFlow.Enums.PlaybackState.Playing)
        {
            _player.Seek((float)time);
            _player.Play();
        }
    }

    public void Dispose()
    {
        _isDisposed = true;
        _loading++;
        Unload();
    }
}
