using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Controls;
using TT_Lab.Util;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.Views;

namespace TT_Lab.ViewModels.Editors.Cutscenes;

/// <summary>
/// What the cutscene editor asks and opens, hooks the tests answer: an asset picked of some (an actor's model, an existing queuing object), a
/// question of a few answers (the queuing object, what starts the cutscene) and a chunk's scene opened in its tab
/// </summary>
internal static class CutsceneDialogues
{
    /// <summary>
    /// One of the candidates picked in the resource browser, none when it's closed
    /// </summary>
    internal static Func<Type, IReadOnlyList<LabURI>, Task<LabURI?>> PickAsset { get; set; } = PickInBrowserAsync;

    /// <summary>
    /// The index of the answer picked, none when it's cancelled
    /// </summary>
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> Ask { get; set; } = ChoiceDialogue.Ask;

    /// <summary>
    /// The chunk's scene opened in a tab (loading, which the queuing flow waits for)
    /// </summary>
    internal static Func<LevelChunk, Task> OpenChunk { get; set; } = OpenChunkTab;

    /// <summary>
    /// The dialogues as they are in the app again
    /// </summary>
    internal static void Reset()
    {
        PickAsset = PickInBrowserAsync;
        Ask = ChoiceDialogue.Ask;
        OpenChunk = OpenChunkTab;
    }

    private static Task OpenChunkTab(LevelChunk chunk)
    {
        if (Locator.Current.GetService<ILabManager>() is { } shell)
        {
            shell.OpenEditor(chunk);
        }
        else
        {
            Locator.Current.GetService<EditorsViewModel>()?.OpenEditor(chunk);
        }

        return Task.CompletedTask;
    }

    private static async Task<LabURI?> PickInBrowserAsync(Type type, IReadOnlyList<LabURI> candidates)
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        var browser = new ResourceBrowserViewModel(type, candidates, candidates[0]);
        var dialogue = new ResourceBrowserView { DataContext = browser };
        var result = await dialogue.ShowDialog<bool?>(UiUtils.GetMainWindow());
        return result == true && browser.SelectedLink != LabURI.Empty && candidates.Contains(browser.SelectedLink) ? browser.SelectedLink : null;
    }
}
