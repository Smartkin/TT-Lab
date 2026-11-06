using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TT_Lab.Converter.Converting;
using TT_Lab.Converter.Services;

namespace TT_Lab.Converter.ViewModels;

// The converter's window: the game's disc or a project, what it is (the disc's files checked in the background), the folder the files go into, what's
// converted, and the conversion running with its step, its progress and the log. How it ended says what's in the folder. The choices are remembered
internal sealed class MainViewModel : ViewModelBase, IDisposable
{
    private readonly IDialogs _dialogs;
    private readonly IConverter _converter;
    private CancellationTokenSource? _checking;
    private CancellationTokenSource? _running;
    private string _input;
    private string _output;
    private string _inputStatus = "Choose the game's disc or a TT Lab project.";
    private string? _inputProblem = "Choose the game's disc or a TT Lab project";
    private bool _isChecking;
    private double _checkProgress;
    private bool _convertAssets;
    private bool _convertMusic;
    private bool _convertVideos;
    private bool _keepUnpacked;
    private string _step = string.Empty;
    private string _message = string.Empty;
    private double _progress;
    private bool _isProgressKnown;
    private string? _result;
    private bool _failed;
    private bool _isStopping;
    private bool _closesWhenStopped;

    public MainViewModel(IDialogs dialogs, IConverter converter)
    {
        _dialogs = dialogs;
        _converter = converter;
        _input = Preferences.GetPreference<string>(ConverterSettings.Input);
        _output = Preferences.GetPreference<string>(ConverterSettings.Output);
        _convertAssets = Preferences.GetPreference<bool>(ConverterSettings.ConvertAssets);
        _convertMusic = Preferences.GetPreference<bool>(ConverterSettings.ConvertMusic);
        _convertVideos = Preferences.GetPreference<bool>(ConverterSettings.ConvertVideos);
        _keepUnpacked = Preferences.GetPreference<bool>(ConverterSettings.KeepUnpacked);
        PickImage = new Command(async () =>
        {
            if (await _dialogs.PickDiscImageAsync() is { } image)
            {
                await UseInputAsync(image);
            }
        });
        PickFolder = new Command(async () =>
        {
            if (await _dialogs.PickFolderAsync("The folder of the game's files", Input) is { } folder)
            {
                await UseInputAsync(folder);
            }
        });
        PickProject = new Command(async () =>
        {
            if (await _dialogs.PickFolderAsync("The TT Lab project's folder", Input) is { } folder)
            {
                await UseInputAsync(folder);
            }
        });
        PickOutput = new Command(async () =>
        {
            if (await _dialogs.PickFolderAsync("The folder the PC files go into", Output) is { } folder)
            {
                Output = folder;
            }
        });
        Convert = new Command(ConvertAsync, () => WhyNotConvert == null);
        Cancel = new Command(Stop, () => IsConverting && !IsStopping);
        OpenOutput = new Command(() => _dialogs.OpenFolder(Output), () => Result != null && Directory.Exists(Output));
    }

    // The window can go: it was closed while a conversion ran, and that has ended and cleaned up
    public event Action? Stopped;

    public string Title => "TT Lab Converter";

    public LogViewModel Log { get; } = new();

    public string Input
    {
        get => _input;
        private set => Set(ref _input, value);
    }

    // What's under the input: the release with its files checked, the project, or why it can't be converted
    public string InputStatus
    {
        get => _inputStatus;
        private set => Set(ref _inputStatus, value);
    }

    public bool IsInputProblem => _inputProblem != null && !IsChecking && !string.IsNullOrEmpty(Input);

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (Set(ref _isChecking, value))
            {
                Raise(nameof(IsInputProblem));
            }
        }
    }

    public double CheckProgress
    {
        get => _checkProgress;
        private set => Set(ref _checkProgress, value);
    }

    public string Output
    {
        get => _output;
        set
        {
            if (Set(ref _output, value))
            {
                Remember(ConverterSettings.Output, value);
                Refresh();
            }
        }
    }

    public bool ConvertAssets
    {
        get => _convertAssets;
        set
        {
            if (Set(ref _convertAssets, value))
            {
                Remember(ConverterSettings.ConvertAssets, value);
                Refresh();
            }
        }
    }

    public bool ConvertMusic
    {
        get => _convertMusic;
        set
        {
            if (Set(ref _convertMusic, value))
            {
                Remember(ConverterSettings.ConvertMusic, value);
                Refresh();
            }
        }
    }

    public bool ConvertVideos
    {
        get => _convertVideos;
        set
        {
            if (Set(ref _convertVideos, value))
            {
                Remember(ConverterSettings.ConvertVideos, value);
                Refresh();
            }
        }
    }

    public bool KeepUnpacked
    {
        get => _keepUnpacked;
        set
        {
            if (Set(ref _keepUnpacked, value))
            {
                Remember(ConverterSettings.KeepUnpacked, value);
            }
        }
    }

    public Command PickImage { get; }

    public Command PickFolder { get; }

    public Command PickProject { get; }

    public Command PickOutput { get; }

    public Command Convert { get; }

    public Command Cancel { get; }

    public Command OpenOutput { get; }

    public bool IsConverting => _running != null;

    // Cancelled and still running: a conversion ends by cleaning up after itself
    public bool IsStopping
    {
        get => _isStopping;
        private set => Set(ref _isStopping, value);
    }

    public string Step
    {
        get => _step;
        private set => Set(ref _step, value);
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public bool IsProgressKnown
    {
        get => _isProgressKnown;
        private set => Set(ref _isProgressKnown, value);
    }

    // How the last conversion ended, naming what's in the folder
    public string? Result
    {
        get => _result;
        private set => Set(ref _result, value);
    }

    public bool Failed
    {
        get => _failed;
        private set => Set(ref _failed, value);
    }

    // Why Convert is off
    public string? WhyNotConvert
    {
        get
        {
            if (IsConverting)
            {
                return "The files are being converted";
            }

            if (IsChecking)
            {
                return "The game's files are being checked";
            }

            if (_inputProblem != null)
            {
                return _inputProblem;
            }

            if (string.IsNullOrWhiteSpace(Output))
            {
                return "Choose the folder the files go into";
            }

            if (!ConvertAssets && !ConvertMusic && !ConvertVideos)
            {
                return "Tick what's converted";
            }

            return OutputFolder.WhyNotOver(Input, Output) ?? OutputFolder.WhyNot(Output, OutputState.StepsOf(ConvertAssets, ConvertMusic, ConvertVideos));
        }
    }

    // The input remembered is read again
    public void Start()
    {
        if (!string.IsNullOrEmpty(Input) && (File.Exists(Input) || Directory.Exists(Input)))
        {
            _ = UseInputAsync(Input);
        }
        else
        {
            Refresh();
        }
    }

    public async Task UseInputAsync(string path)
    {
        _checking?.Cancel();
        var checking = new CancellationTokenSource();
        _checking = checking;
        Input = path;
        Remember(ConverterSettings.Input, path);
        IsChecking = true;
        CheckProgress = 0;
        InputStatus = $"Reading {Path.GetFileName(path.TrimEnd('/', '\\'))}...";
        Refresh();
        try
        {
            var progress = new Progress<double>(fraction => CheckProgress = fraction);
            var check = await Task.Run(() => ConvertSource.Check(path, progress, checking.Token), checking.Token);
            if (_checking != checking)
            {
                return;
            }

            _inputProblem = check.Problem;
            InputStatus = check.Problem ?? check.Description;
        }
        catch (OperationCanceledException) when (checking.IsCancellationRequested)
        {
        }
        finally
        {
            if (_checking == checking)
            {
                IsChecking = false;
                Raise(nameof(IsInputProblem));
                Refresh();
            }
        }
    }

    // The window is closing: true keeps it open, a conversion running stops first, which takes twinpss and the unpacked game with it, and Stopped says when
    public bool StopToClose()
    {
        if (!IsConverting)
        {
            return false;
        }

        _closesWhenStopped = true;
        Stop();
        return true;
    }

    public void Dispose()
    {
        _checking?.Cancel();
        _running?.Cancel();
        Log.Dispose();
    }

    private void Stop()
    {
        _running?.Cancel();
        IsStopping = true;
        Step = "Stopping";
        Message = "cleaning up, this can take a moment";
        IsProgressKnown = false;
        Refresh();
    }

    private async Task ConvertAsync()
    {
        var request = new ConvertRequest
        {
            Input = Path.GetFullPath(Input), Output = Path.GetFullPath(Output), Assets = ConvertAssets, Music = ConvertMusic, Videos = ConvertVideos, KeepUnpacked = KeepUnpacked
        };
        using var running = new CancellationTokenSource();
        _running = running;
        Result = null;
        Failed = false;
        Show(new ConvertProgress(ConvertStep.Source, "Starting"));
        Refresh();
        try
        {
            var result = await _converter.RunAsync(request, new UiProgress(this), running.Token);
            Failed = !result.Succeeded;
            Result = Describe(result);
        }
        catch (OperationCanceledException)
        {
            Result = OutputFolder.AfterCancelling(request.Output);
        }
        catch (ConvertException exception)
        {
            Failed = true;
            Result = exception.Message;
            TT_Lab.Log.WriteLine($"The conversion failed: {exception.Message}", TT_Lab.Log.LogType.Error);
        }
        finally
        {
            _running = null;
            IsStopping = false;
            Refresh();
            if (_closesWhenStopped)
            {
                Stopped?.Invoke();
            }
        }
    }

    // What's in the folder now, step by step
    internal static string Describe(ConvertResult result)
    {
        var lines = new List<string> { $"{(result.Succeeded ? "Converted" : "Not everything converted")} in {result.Elapsed:hh\\:mm\\:ss}, the files are in {result.Output}:" };
        lines.AddRange(result.Steps.Select(step => $"{step.Name}: {(step.State == StepState.Skipped ? "skipped, " : string.Empty)}{step.Message}"));
        return string.Join('\n', lines);
    }

    private void Show(ConvertProgress progress)
    {
        if (IsStopping)
        {
            return;
        }

        Step = ConvertProgress.NameOf(progress.Step);
        Message = progress.Message;
        IsProgressKnown = progress.Fraction != null;
        Progress = progress.Fraction ?? 0;
    }

    private void Refresh()
    {
        Raise(nameof(IsConverting));
        Raise(nameof(WhyNotConvert));
        Convert.RaiseCanExecuteChanged();
        Cancel.RaiseCanExecuteChanged();
        OpenOutput.RaiseCanExecuteChanged();
    }

    private static void Remember(string key, object value)
    {
        Preferences.SetPreference(key, value);
        ConverterSettings.Save();
    }

    // The conversion's reports shown on the UI thread, in the order they came
    private sealed class UiProgress(MainViewModel owner) : IProgress<ConvertProgress>
    {
        public void Report(ConvertProgress value)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                owner.Show(value);
            }
            else
            {
                Dispatcher.UIThread.Post(() => owner.Show(value));
            }
        }
    }
}
