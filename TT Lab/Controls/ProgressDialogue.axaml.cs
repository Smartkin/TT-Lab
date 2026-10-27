using System;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TT_Lab.Hosting;
using TT_Lab.Util;

namespace TT_Lab.Controls;

/// <summary>
/// How a long operation of the project goes (closing it, unpacking the game's packages, opening it again): its step, how far it got when
/// it can tell, and Cancel, which gives up on it where it can stop. Shown over TT Lab's window, which takes no input meanwhile, until the
/// operation is done with it
/// </summary>
internal partial class ProgressDialogue : Window, IProgressSession
{
    private readonly CancellationTokenSource _cancel = new();
    private bool _done;

    public ProgressDialogue()
    {
        InitializeComponent();
    }

    public ProgressDialogue(string title) : this()
    {
        Title = title;
        Step.Text = title;
    }

    public CancellationToken CancellationToken => _cancel.Token;

    public static IProgressSession Open(string title)
    {
        var dialogue = new ProgressDialogue(title);
        if (UiUtils.GetMainWindow() is { } owner)
        {
            _ = dialogue.ShowDialog(owner);
        }
        else
        {
            dialogue.Show();
        }

        return dialogue;
    }

    public void Report(string step, double? fraction = null)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Step.Text = step;
            Bar.IsIndeterminate = fraction == null;
            if (fraction is { } done)
            {
                Bar.Value = Math.Clamp(done, 0, 1);
            }
        });
    }

    void IDisposable.Dispose()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _done = true;
            Close();
        });
    }

    // Closing it isn't the end of the operation: it's given up on like with Cancel, and closes once that's done. TT Lab closing closes it
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_done && !e.IsProgrammatic && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            GiveUp();
        }

        base.OnClosing(e);
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => GiveUp();

    private void GiveUp()
    {
        if (_cancel.IsCancellationRequested)
        {
            return;
        }

        _cancel.Cancel();
        CancelButton.IsEnabled = false;
        Step.Text = "Stopping where it can...";
    }
}
