using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Assets.Replace;
using TT_Lab.Controls;
using TT_Lab.Hosting;
using TT_Lab.ViewModels.Editors;

namespace TT_Lab.Services.Hosting;

// Where the core reaches TT Lab: its UI thread, its editors and the dialogues moving and duplicating ask with. The app, the tests'
// application and their projects connect it, once per process: what's set after it stays, connecting again would put the dialogues back
// in the middle of a test answering them itself
internal static class CoreWiring
{
    private static readonly object Lock = new();
    private static bool _connected;

    public static void Connect()
    {
        lock (Lock)
        {
            if (_connected)
            {
                return;
            }

            MainThread.Current = AvaloniaMainThread.Instance;
            EditorHost.Current = new EditorsHost();
            // What the core changes of the project's overrides (reverting, a move's links) the editors showing the assets follow, what a
            // document's save wrote only gets worked out again
            OverrideStore.AnyLayerChanged += (_, assets) =>
            {
                var saved = DocumentViewModel.IsSaving;
                MainThread.Current.Post(() => EditorsHost.TellLayersChanged(assets, !saved));
            };
            // What replacing links everywhere wrote of the assets, or undoing it put back, the documents showing them under their links and the
            // Blender link follow like an edit of another editor
            ReplaceExecutor.Replaced += assets => MainThread.Current.Post(() =>
            {
                foreach (var asset in assets)
                {
                    DocumentViewModel.TellChanged(asset);
                }
            });
            AssetRelocation.Ask = ChoiceDialogue.Ask;
            AssetRelocation.AskName = NameDialogue.Ask;
            AssetRelocation.AskFolder = FolderPickerDialogue.Ask;
            _connected = true;
        }
    }
}
