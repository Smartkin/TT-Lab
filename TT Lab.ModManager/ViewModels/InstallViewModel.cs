using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TT_Lab.ModManager.Services;
using TT_Lab.Mods.Install;
using TT_Lab.Plugins;

namespace TT_Lab.ModManager.ViewModels;

// The disc bar's install: Build Image runs the plan the model has on the disc into the image the disc bar names (ModInstaller), its phase and
// progress shown, Cancel stops it leaving the last image as it was, and Play boots a PS2 image in PCSX2 once it's there, asking for PCSX2's
// executable when neither the settings nor the computer have one
internal sealed class InstallViewModel : ViewModelBase
{
    private readonly ModManagerModel _model;
    private readonly DiscViewModel _disc;
    private readonly IInstaller _installer;
    private readonly IGameLauncher _launcher;
    private readonly IDialogs _dialogs;
    private CancellationTokenSource? _running;
    private string _phase = string.Empty;
    private string _step = string.Empty;
    private double _progress;
    private bool _isProgressKnown;
    private string? _result;
    private bool _failed;

    public InstallViewModel(ModManagerModel model, DiscViewModel disc, IInstaller installer, IGameLauncher launcher, IDialogs dialogs)
    {
        _model = model;
        _disc = disc;
        _installer = installer;
        _launcher = launcher;
        _dialogs = dialogs;
        Install = new Command(InstallAsync, () => WhyNotInstall == null);
        Cancel = new Command(() => _running?.Cancel(), () => IsInstalling);
        Play = new Command(PlayImageAsync, () => WhyNotPlay == null);
        _model.Changed += Refresh;
        _disc.PropertyChanged += OnDiscChanged;
    }

    public Command Install { get; }

    public Command Cancel { get; }

    public Command Play { get; }

    public bool IsInstalling => _running != null;

    // The phase the install is in, told the way the player reads it
    public string Phase
    {
        get => _phase;
        private set => Set(ref _phase, value);
    }

    public string Step
    {
        get => _step;
        private set => Set(ref _step, value);
    }

    // How far the phase got, while it can tell (IsProgressKnown)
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

    // How the last install went: the image made, or why not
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

    // Why Build Image is off: an install running, the plan's reason, no image to write or one over the disc
    public string? WhyNotInstall
    {
        get
        {
            if (IsInstalling)
            {
                return "The image is being made";
            }

            if (_model.Plan.WhyNotReady is { } why)
            {
                return why;
            }

            return string.IsNullOrWhiteSpace(_disc.Output) ? "Choose where the image goes" : ModInstallRequest.WhyNotOutput(_disc.Input, _disc.Output);
        }
    }

    // Why Play is off: an install running, an image of the Xbox version or none yet
    public string? WhyNotPlay
    {
        get
        {
            if (IsInstalling)
            {
                return "The image is being made";
            }

            if (_disc.Platform != "PS2")
            {
                return "PCSX2 plays the PS2 version's images, the Xbox version's play in an Xbox emulator";
            }

            return string.IsNullOrWhiteSpace(_disc.Output) || !File.Exists(_disc.Output) ? "Make the image first" : null;
        }
    }

    // An install of the plan made its image, with what the mods do to each other
    public event Action<ModInstallResult, InstallPlan>? Installed;

    // An install of the plan was refused or failed
    public event Action<ModInstallException, InstallPlan>? Refused;

    public void Detach()
    {
        _running?.Cancel();
        _model.Changed -= Refresh;
        _disc.PropertyChanged -= OnDiscChanged;
    }

    private async Task InstallAsync()
    {
        var plan = _model.Plan;
        Result = null;
        Failed = false;
        var consents = ModManagerSettings.Consents;
        if (await AskPluginConsentsAsync(plan, consents) is { } declined)
        {
            Result = declined;
            Failed = true;
            return;
        }

        var request = new ModInstallRequest { Plan = plan, Disc = _disc.Input, Output = _disc.Output, DataFolder = ModManagerSettings.DataFolderPath, Consents = consents };
        using var running = new CancellationTokenSource();
        _running = running;
        Show(new InstallProgress(InstallPhase.Plan, "Checking the mods"));
        Refresh();
        try
        {
            var result = await _installer.RunAsync(request, new UiProgress(this), running.Token);
            Show(new InstallProgress(InstallPhase.Done, $"Made {Path.GetFileName(result.Output)}", 1));
            Result = $"Made {result.Output} in {result.Elapsed:hh\\:mm\\:ss}";
            Installed?.Invoke(result, plan);
        }
        catch (OperationCanceledException)
        {
            Result = "Cancelled, the image is as it was";
        }
        catch (ModInstallException exception)
        {
            Result = exception.Message;
            Failed = true;
            Refused?.Invoke(exception, plan);
        }
        finally
        {
            _running = null;
            Refresh();
        }
    }

    // The plugins the plan's mods carry run on the player's computer: each part not allowed yet is asked about first, an answer allowing it
    // remembered. One not allowed turns the mods carrying it off (and the enabled ones depending on them), so the plan changes and nothing is
    // installed: what's said instead. None when every part may run
    private async Task<string?> AskPluginConsentsAsync(InstallPlan plan, PluginConsentStore consents)
    {
        var off = new List<string>();
        var declined = new List<string>();
        foreach (var plugin in plan.Plugins)
        {
            var consent = CarriedParts.ConsentOf(plugin.Part, plugin.CarriedBy.Select(id => plan.Find(id)?.Manifest.Name ?? id).ToList());
            if (consents.IsAllowed(consent))
            {
                continue;
            }

            if (await _dialogs.AskPluginConsentAsync(consent))
            {
                consents.Allow(consent);
                continue;
            }

            declined.Add($"{plugin.Id} {plugin.Version}");
            off.AddRange(plugin.CarriedBy);
            Log.WriteLine($"The plugin {plugin.Id} {plugin.Version} wasn't allowed to run, the mods carrying it are turned off: {string.Join(", ", plugin.CarriedBy)}", Log.LogType.Warning);
        }

        if (off.Count == 0)
        {
            return null;
        }

        string NameOf(string id) => plan.Find(id)?.Manifest.Name ?? id;
        var names = off.Distinct(StringComparer.Ordinal).Select(NameOf).ToList();
        var dependents = off.SelectMany(_model.DependentsOf).Where(id => !off.Contains(id)).Distinct(StringComparer.Ordinal).ToList();
        _model.Disable(off.Concat(dependents).Distinct(StringComparer.Ordinal).ToList());
        var told = $"{Join(names)} {(names.Count > 1 ? "are" : "is")} off: {(declined.Count > 1 ? "the plugins" : "the plugin")} {Join(declined)} " +
                   $"{(declined.Count > 1 ? "weren't" : "wasn't")} allowed to run";
        if (dependents.Count > 0)
        {
            told += $", and so {(dependents.Count > 1 ? "are" : "is")} {Join(dependents.Select(NameOf).ToList())}, which {(dependents.Count > 1 ? "depend" : "depends")} on " +
                    (names.Count > 1 ? "them" : "it");
        }

        return told + ". Build Image makes the image without them";
    }

    private static string Join(IReadOnlyList<string> names) => names.Count <= 1 ? string.Concat(names) : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";

    // The executable picked is the settings' from then on, like one chosen in the settings
    private async Task PlayImageAsync()
    {
        if (!_launcher.IsFound)
        {
            var picked = await _dialogs.PickPcsx2Async();
            if (string.IsNullOrEmpty(picked))
            {
                Result = "Play needs PCSX2: install it, or choose its executable";
                Failed = true;
                return;
            }

            Preferences.SetPreference(Preferences.Pcsx2Path, picked);
            ModManagerSettings.Save();
        }

        try
        {
            _launcher.Play(_disc.Output);
            Result = $"Playing {Path.GetFileName(_disc.Output)} in PCSX2";
            Failed = false;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or Win32Exception)
        {
            Result = exception.Message;
            Failed = true;
            Log.WriteLine($"{_disc.Output} couldn't be played: {exception.Message}", Log.LogType.Warning);
        }
    }

    private void Show(InstallProgress progress)
    {
        Phase = InstallProgress.NameOf(progress.Phase);
        Step = progress.Step;
        IsProgressKnown = progress.Fraction != null;
        Progress = progress.Fraction ?? 0;
    }

    private void OnDiscChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DiscViewModel.Output) or nameof(DiscViewModel.Platform) or nameof(DiscViewModel.Input))
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        Raise(nameof(IsInstalling));
        Raise(nameof(WhyNotInstall));
        Raise(nameof(WhyNotPlay));
        Install.RaiseCanExecuteChanged();
        Cancel.RaiseCanExecuteChanged();
        Play.RaiseCanExecuteChanged();
    }

    // The install's reports shown on the UI thread, in the order they came
    private sealed class UiProgress(InstallViewModel owner) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value)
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
