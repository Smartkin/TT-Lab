using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Discs;
using TT_Lab.ModManager.Services;
using TT_Lab.Mods.Install;

namespace TT_Lab.ModManager.ViewModels;

// The disc bar: the game's disc the mods are installed on (an image or a folder of its files, remembered per version of the game), the
// release it is (DiscRelease, its executable read) and its game files' fingerprint (DiscFingerprint, worked out in the background once and
// remembered by what it was worked out of), and what they're installed into with where that goes: the image to write, remembered per version
// too, or the folder of the converted game the PC port's mods go into
internal sealed class DiscViewModel : ViewModelBase
{
    private const int RememberedFingerprints = 16;

    private readonly ModManagerModel _model;
    private readonly IDialogs _dialogs;
    private CancellationTokenSource? _checking;
    private string _platform;
    private TargetOption _target;
    private string _input = string.Empty;
    private string _output = string.Empty;
    private string _status = "Choose the game's disc: its image or the folder of its files.";
    private double _progress;
    private bool _isChecking;

    public DiscViewModel(ModManagerModel model, IDialogs dialogs)
    {
        _model = model;
        _dialogs = dialogs;
        _platform = Preferences.GetPreference<string>(ModManagerSettings.DiscPlatform) == "Xbox" ? "Xbox" : "PS2";
        _target = TargetOption.Of(Preferences.GetPreference<string>(ModManagerSettings.InstallTarget));
        PickImage = new Command(async () =>
        {
            if (await _dialogs.PickDiscImageAsync() is { } image)
            {
                await UseAsync(image);
            }
        });
        PickFolder = new Command(async () =>
        {
            if (await _dialogs.PickFolderAsync("The folder of the game's files", Input) is { } folder)
            {
                await UseAsync(folder);
            }
        });
        PickOutput = new Command(async () =>
        {
            // Whatever is shown once it's picked
            var (target, platform) = (Target, Platform);
            var picked = IsImage ? _dialogs.PickOutputImageAsync(Output) : _dialogs.PickFolderAsync("The folder the game was converted into", Output);
            if (await picked is { } output)
            {
                SetOutput(target, platform, output);
            }
        });
    }

    public IReadOnlyList<string> Platforms { get; } = ["PS2", "Xbox"];

    // The version whose disc and image are shown, switched to the version of a disc given
    public string Platform
    {
        get => _platform;
        set
        {
            if (Set(ref _platform, value))
            {
                Preferences.SetPreference(ModManagerSettings.DiscPlatform, value);
                ShowRemembered();
            }
        }
    }

    public string Input
    {
        get => _input;
        private set => Set(ref _input, value);
    }

    public IReadOnlyList<TargetOption> Targets => TargetOption.All;

    // What the mods are installed into, each with its own output
    public TargetOption Target
    {
        get => _target;
        set
        {
            // None for as long as the combo box has no item picked
            if (value == null || value == _target)
            {
                return;
            }

            _target = value;
            Preferences.SetPreference(ModManagerSettings.InstallTarget, value.Key);
            ModManagerSettings.Save();
            // Its own output first: whoever hears of the target looks at the output too
            ShowOutput();
            Raise(nameof(Target));
        }
    }

    // The image to write, the PC port's the converted game's folder
    public string Output
    {
        get => _output;
        set => SetOutput(Target, Platform, value);
    }

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    // The share of the game's files hashed, while they're checked
    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public bool IsChecking
    {
        get => _isChecking;
        private set => Set(ref _isChecking, value);
    }

    public Command PickImage { get; }

    public Command PickFolder { get; }

    public Command PickOutput { get; }

    // Shows the disc and output remembered of the version, the disc read again
    public void Start() => ShowRemembered();

    // The disc of an image or a folder: its release read, then its game files' fingerprint worked out (or the one remembered of the same
    // files). Done when both are known or the disc turned out not to be the game's
    public async Task UseAsync(string path)
    {
        _checking?.Cancel();
        var checking = new CancellationTokenSource();
        _checking = checking;
        Input = path;
        IsChecking = true;
        Progress = 0;
        Status = $"Reading {Path.GetFileName(path.TrimEnd('/', '\\'))}...";
        try
        {
            var release = await Task.Run(() =>
            {
                using var disc = DiscSource.Open(path);
                return DiscRelease.Detect(disc);
            }, checking.Token);
            if (checking.IsCancellationRequested)
            {
                return;
            }

            var platform = release.Platform.ToString();
            if (platform != Platform)
            {
                _platform = platform;
                Preferences.SetPreference(ModManagerSettings.DiscPlatform, platform);
                Raise(nameof(Platform));
                ShowOutput();
            }

            Remember(ModManagerSettings.DiscInputs, Platform, path);
            var name = $"{release.Name} ({release.Executable})";
            var stamp = await Task.Run(() => StampOf(path), checking.Token);
            if (checking.IsCancellationRequested)
            {
                return;
            }

            if (ModManagerSettings.Map(ModManagerSettings.Fingerprints).TryGetValue(stamp, out var remembered))
            {
                Finish(release, remembered, name);
                return;
            }

            _model.SetDisc(new DiscIdentity(release, null));
            Status = $"{name}: checking its game files...";
            var progress = new Progress<double>(fraction => Progress = fraction);
            var fingerprint = await Task.Run(() =>
            {
                using var disc = DiscSource.Open(path);
                return DiscFingerprint.Compute(disc, release.Platform, progress, checking.Token);
            }, checking.Token);
            if (checking.IsCancellationRequested)
            {
                return;
            }

            RememberFingerprint(stamp, fingerprint);
            Finish(release, fingerprint, name);
        }
        catch (OperationCanceledException) when (checking.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (_checking == checking)
            {
                _model.SetDisc(null);
                Status = exception.Message;
                Log.WriteLine($"{path} isn't a disc of the game the mods install on: {exception.Message}", Log.LogType.Warning);
            }
        }
        finally
        {
            if (_checking == checking)
            {
                IsChecking = false;
            }
        }
    }

    // What a disc's fingerprint is worked out of, which the one remembered is kept by: an image's path, length and write time, every file's
    // of a folder
    internal static string StampOf(string path)
    {
        if (File.Exists(path))
        {
            var image = new FileInfo(path);
            return $"image|{image.FullName}|{image.Length}|{image.LastWriteTimeUtc.Ticks}";
        }

        var folder = Path.GetFullPath(path);
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => new FileInfo(file))
            .Select(file => $"{Path.GetRelativePath(folder, file.FullName).Replace('\\', '/')}\t{file.Length}\t{file.LastWriteTimeUtc.Ticks}")
            .Order(StringComparer.Ordinal);
        return $"folder|{folder}|{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', files)))).ToLowerInvariant()}";
    }

    private void Finish(DetectedRelease release, string fingerprint, string name)
    {
        _model.SetDisc(new DiscIdentity(release, fingerprint));
        Progress = 1;
        Status = $"{name}, checked";
    }

    // The disc and output remembered of the version shown, its disc read again
    private void ShowRemembered()
    {
        _checking?.Cancel();
        ShowOutput();
        var input = Remembered(ModManagerSettings.DiscInputs);
        Input = input;
        if (!string.IsNullOrEmpty(input) && (File.Exists(input) || Directory.Exists(input)))
        {
            _ = UseAsync(input);
            return;
        }

        _model.SetDisc(null);
        IsChecking = false;
        Status = $"Choose the game's {Platform} disc: its image or the folder of its files.";
    }

    private bool IsImage => Target == TargetOption.Image;

    // A target's output, an image's of the version: remembered, and shown while it's the one that's shown
    private void SetOutput(TargetOption target, string platform, string output)
    {
        var isShown = target == Target && (!IsImage || platform == Platform);
        if (isShown && !Set(ref _output, output, nameof(Output)))
        {
            return;
        }

        if (target == TargetOption.Image)
        {
            Remember(ModManagerSettings.OutputImages, platform, output);
        }
        else
        {
            Preferences.SetPreference(ModManagerSettings.PcFolder, output);
            ModManagerSettings.Save();
        }
    }

    // The output remembered of the target, the image's of the version shown
    private void ShowOutput()
    {
        _output = IsImage ? Remembered(ModManagerSettings.OutputImages) : Preferences.GetPreference<string>(ModManagerSettings.PcFolder);
        Raise(nameof(Output));
    }

    private string Remembered(string key) => ModManagerSettings.Map(key).GetValueOrDefault(Platform, string.Empty);

    private static void Remember(string key, string platform, string value)
    {
        var values = ModManagerSettings.Map(key);
        values[platform] = value;
        Preferences.SetPreference(key, values);
        ModManagerSettings.Save();
    }

    private static void RememberFingerprint(string stamp, string fingerprint)
    {
        var fingerprints = ModManagerSettings.Map(ModManagerSettings.Fingerprints);
        fingerprints.Remove(stamp);
        var kept = fingerprints.Skip(Math.Max(0, fingerprints.Count - (RememberedFingerprints - 1))).Append(new KeyValuePair<string, string>(stamp, fingerprint));
        Preferences.SetPreference(ModManagerSettings.Fingerprints, kept.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        ModManagerSettings.Save();
    }
}
