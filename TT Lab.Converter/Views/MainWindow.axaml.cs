using Avalonia.Controls;
using TT_Lab.Converter.ViewModels;

namespace TT_Lab.Converter.Views;

internal partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    // Closed while a conversion runs it stays until that stopped and cleaned up: gone, Main would return with the game's unpacked files left behind and
    // twinpss running
    public void Attach(MainViewModel main)
    {
        DataContext = main;
        Closing += (_, closing) => closing.Cancel = main.StopToClose();
        main.Stopped += Close;
    }
}
