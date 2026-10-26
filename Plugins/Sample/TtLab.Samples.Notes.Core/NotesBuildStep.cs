using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TT_Lab.Assets;
using TT_Lab.Project.Build;

namespace TtLab.Samples.Notes;

// Once a build has written the game's files, build/notes.txt lists the notes of the chunks of the version it built with where they stand, for
// whoever builds the project (the notes themselves went into the chunks' sceneries, Note.ResolveChunkResources). It runs in the builds of
// projects that need the plugin, the ones with notes
public sealed class NotesBuildStep : BuildStep
{
    public const string FileName = "notes.txt";

    public override string Id => $"{NotesCore.PluginId}/list";

    public override string Name => "Notes list";

    public override void FilesWritten(BuildRun run)
    {
        var assets = run.Project.AssetManager;
        var list = new StringBuilder();
        foreach (var chunk in assets.GetAllAssetsOf<LevelChunk>().Where(chunk => run.Project.VersionOf(chunk) == run.Platform)
                     .OrderBy(chunk => chunk.AdditionalPath, StringComparer.Ordinal).ThenBy(chunk => chunk.Package.ToString(), StringComparer.Ordinal))
        {
            var notes = NotesText.NotesOf(chunk);
            if (notes.Count == 0)
            {
                continue;
            }

            var package = assets.DoesAssetExist(chunk.Package) ? assets.GetAsset(chunk.Package).Name : chunk.Package.ToString();
            list.Append($"{chunk.AdditionalPath?.Replace('\\', '/')} ({package})\n");
            foreach (var note in notes)
            {
                var data = (NoteData)note.GetData();
                var firstLine = data.Text.Split('\n')[0].TrimEnd('\r');
                list.Append(string.Create(CultureInfo.InvariantCulture, $"  {note.Alias} at ({data.Position.X}, {data.Position.Y}, {data.Position.Z}): {firstLine}\n"));
            }
        }

        var folder = Path.Combine(run.Project.ProjectPath, "build");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FileName), list.ToString());
    }
}
