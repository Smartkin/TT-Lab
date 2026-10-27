using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using TT_Lab.Util;
using TT_Lab.ViewModels;

namespace TT_Lab.Controls;

// Tools > Install the tools: the tools TT Lab installs, ticked or not, their states and sizes, and the install's progress
internal partial class InstallToolsDialogue : Window
{
    public InstallToolsDialogue()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is InstallToolsViewModel viewModel)
            {
                viewModel.CloseRequested += Close;
            }
        };
    }

    internal static Task Show(InstallToolsViewModel viewModel)
    {
        return new InstallToolsDialogue { DataContext = viewModel }.ShowDialog(UiUtils.GetMainWindow());
    }

    // Closed while it installs, the install is cancelled
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is InstallToolsViewModel { IsInstalling: true } viewModel)
        {
            viewModel.CancelCommand.Execute().Subscribe();
        }

        base.OnClosing(e);
    }
}
