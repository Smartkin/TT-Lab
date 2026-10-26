using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Tools.Install;

namespace TT_Lab.ViewModels;

// A tool of Install the tools: whether it's ticked, its state, its sizes and what's said of it (its version, whose it is, why it can't be had).
// What's missing or outdated starts ticked but what writes into something of the user's own (ToolStatus.AskFirst), the user's own can't be
internal sealed partial class InstallToolRow : ReactiveObject
{
    [Reactive]
    private bool _isSelected;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isEnabled = true;

    [Reactive(SetModifier = AccessModifier.Private)]
    private ToolState _state;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _stateText = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _detail;

    internal InstallToolRow(ToolComponent component)
    {
        Component = component;
    }

    public ToolComponent Component { get; }

    public string Name => Component.Name;

    public string Description => Component.Description;

    public string Sizes => Component.DownloadBytes <= 0 ? string.Empty : $"{Megabytes(Component.DownloadBytes)} to download, {Megabytes(Component.DiskBytes)} on disk";

    internal void Refresh(ToolInstallContext context, bool tickWhatsNeeded)
    {
        var status = Component.Status(context);
        State = status.State;
        Detail = status.Detail;
        StateText = status.Label ?? status.State switch
        {
            ToolState.Installed => "Installed",
            ToolState.Overridden => "Your own",
            ToolState.Outdated => "Outdated",
            _ => "Not installed"
        };
        IsEnabled = status.State != ToolState.Overridden;
        if (tickWhatsNeeded)
        {
            IsSelected = status.State is ToolState.Missing or ToolState.Outdated && !status.AskFirst;
        }
        else if (!IsEnabled)
        {
            IsSelected = false;
        }
    }

    private static string Megabytes(long bytes) => $"{Math.Max(1, (bytes + (1 << 19)) >> 20).ToString(CultureInfo.InvariantCulture)} MB";
}

// Tools > Install the tools: every component Tools.Install has, ticked or not, installed one at a time with the progress and the current
// step shown, cancelled with Cancel; the log gets every component's outcome like before. What got installed or was up to date is unticked
// afterwards, so Install again (after a failure) only tries what didn't, never installing a 270 MB toolchain again
internal sealed partial class InstallToolsViewModel : ReactiveObject
{
    private readonly Func<IProgress<ToolInstallProgress>?, IReadOnlySet<string>, ToolInstallContext> _contextOf;
    private CancellationTokenSource? _cancel;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isInstalling;

    [Reactive(SetModifier = AccessModifier.Private)]
    private double _progress;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _step = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _summary = string.Empty;

    public InstallToolsViewModel() : this(ToolComponents.All, (progress, reinstall) => ToolInstallContext.Default(progress, reinstall))
    {
    }

    internal InstallToolsViewModel(IReadOnlyList<ToolComponent> components, Func<IProgress<ToolInstallProgress>?, IReadOnlySet<string>, ToolInstallContext> contextOf)
    {
        _contextOf = contextOf;
        Rows = components.Select(component => new InstallToolRow(component)).ToList();
        using (var context = contextOf(null, new HashSet<string>()))
        {
            foreach (var row in Rows)
            {
                row.Refresh(context, true);
            }
        }

        InstallCommand = ReactiveCommand.CreateFromTask(InstallAsync, this.WhenAnyValue(viewModel => viewModel.IsInstalling).Select(installing => !installing));
        CancelCommand = ReactiveCommand.Create(Cancel);
    }

    public IReadOnlyList<InstallToolRow> Rows { get; }

    public ReactiveCommand<Unit, Unit> InstallCommand { get; }

    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    public string CancelText => IsInstalling ? "Cancel" : "Close";

    // The last install's
    public ToolInstallReport? Report { get; private set; }

    public event Action? CloseRequested;

    internal async Task InstallAsync()
    {
        var chosen = Rows.Where(row => row.IsSelected && row.IsEnabled).ToList();
        if (chosen.Count == 0)
        {
            Summary = "Tick what to install.";
            return;
        }

        IsInstalling = true;
        this.RaisePropertyChanged(nameof(CancelText));
        Summary = string.Empty;
        Progress = 0;
        _cancel = new CancellationTokenSource();
        var progress = new Progress<ToolInstallProgress>(Show);
        // What's installed already is installed again when it's ticked
        var reinstall = chosen.Where(row => row.State == ToolState.Installed).Select(row => row.Component.Id).ToHashSet();
        try
        {
            using var context = _contextOf(progress, reinstall);
            var components = chosen.Select(row => row.Component).ToList();
            var cancel = _cancel.Token;
            Log.WriteLine($"Installing {string.Join(", ", components.Select(component => component.Name))}...");
            Report = await Task.Run(() => ToolsInstaller.InstallAsync(components, context, cancel), CancellationToken.None);
            foreach (var row in Rows)
            {
                row.Refresh(context, false);
            }

            foreach (var result in Report.Results.Where(result => result.Outcome is ToolOutcome.Installed or ToolOutcome.UpToDate))
            {
                Rows.First(row => row.Component == result.Component).IsSelected = false;
            }

            Summary = Describe(Report);
            Log.WriteLine(Report.Succeeded ? "The tools are installed" : "The tools couldn't all be installed, see the messages above",
                Report.Succeeded ? Log.LogType.Info : Log.LogType.Warning);
        }
        finally
        {
            _cancel.Dispose();
            _cancel = null;
            Step = string.Empty;
            IsInstalling = false;
            this.RaisePropertyChanged(nameof(CancelText));
        }
    }

    private void Show(ToolInstallProgress progress)
    {
        Step = $"{progress.Component}: {progress.Step}";
        if (progress.Fraction is { } fraction)
        {
            Progress = fraction;
        }
    }

    private void Cancel()
    {
        if (_cancel != null)
        {
            _cancel.Cancel();
            return;
        }

        CloseRequested?.Invoke();
    }

    private static string Describe(ToolInstallReport report)
    {
        return string.Join(Environment.NewLine, report.Results.Select(result => result.Outcome switch
        {
            ToolOutcome.Installed => $"{result.Component.Name} is installed.",
            ToolOutcome.UpToDate => $"{result.Component.Name} was up to date.",
            ToolOutcome.Cancelled => $"{result.Component.Name} wasn't installed: cancelled.",
            _ => $"{result.Component.Name} wasn't installed: {result.Detail}"
        }));
    }
}
