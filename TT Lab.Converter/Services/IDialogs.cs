using System.Threading.Tasks;

namespace TT_Lab.Converter.Services;

// What the converter asks the user, the window's dialogues (AvaloniaDialogs); tests answer them themselves
internal interface IDialogs
{
    // A disc image's file, none when cancelled
    Task<string?> PickDiscImageAsync();

    // A folder, none when cancelled
    Task<string?> PickFolderAsync(string title, string? start = null);

    void OpenFolder(string folder);
}
