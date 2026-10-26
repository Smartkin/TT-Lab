using System.Threading.Tasks;
using Avalonia.Controls;

namespace TT_Lab.ModManager.Views;

// A question with two answers, true for the first
internal partial class MessageWindow : Window
{
    public MessageWindow()
    {
        InitializeComponent();
        Yes.Click += (_, _) => Close(true);
        No.Click += (_, _) => Close(false);
    }

    public static async Task<bool> AskAsync(Window owner, string title, string message, string yes, string no)
    {
        var window = new MessageWindow { Title = title };
        window.Message.Text = message;
        window.Yes.Content = yes;
        window.No.Content = no;
        return await window.ShowDialog<bool>(owner);
    }
}
