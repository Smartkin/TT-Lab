using TT_Lab.Assets.Importing;
using TT_Lab.Assets.Raw;
using TT_Lab.Plugins;
using TT_Lab.Project.Build;

namespace TtLab.Samples.Notes;

// The sample plugin's core part: what TT Lab and the ModManager both load. Its asset types (Note, NoteData) are registered by TT Lab before
// Register runs, the rest goes through the registries TT Lab's own entries use. Its IDs start with the plugin's ID
public sealed class NotesCore : ICorePlugin
{
    public const string PluginId = "smartkin.notes";

    public void Register(CorePluginContext context)
    {
        BuildSteps.Register(new NotesBuildStep());
        RawItemFormats.Register(new NotesTextFormat());
        AssetImporters.Register(new NoteTextImporter());
        AssetExporters.Register(new NoteTextExporter());
        context.ProjectOpened += project =>
        {
            var notes = project.AssetManager.GetAllAssetsOf<Note>().Count;
            if (notes > 0)
            {
                context.Log($"{project.Name} has {notes} notes");
            }
        };
    }
}
