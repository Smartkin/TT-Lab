using Avalonia.Controls;
using TT_Lab.Assets;
using TT_Lab.Tools;
using TT_Lab.Util;

namespace TT_Lab.ViewModels.ResourceTree;

/// <summary>
/// A disc file's row: double clicking opens it with its twinstudio tool
/// </summary>
internal class DiscFileElementViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : ResourceTreeElementViewModel(asset, parent)
{
    internal DiscFile File => GetAsset<DiscFile>();

    internal override void CreateEditor()
    {
        OpenWithTool();
    }

    internal void CopyMainPath() => CopyPath(File.MainPath);

    internal void ShowInFolder() => ExternalTools.ShowInFileManager(File.MainPath);

    internal void OpenWithTool()
    {
        CopyPath(File.MainPath);
        ExternalTools.Launch(File.Tool, File.MainPath);
    }

    // The tools have no file on their command line yet, the path is pasted into their file picker
    private static async void CopyPath(string path)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(UiUtils.GetMainWindow())?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(path);
            }
        }
        catch (System.Exception ex)
        {
            Log.WriteLine($"Couldn't put the path on the clipboard: {ex.Message}", Log.LogType.Debug);
        }
    }
}
