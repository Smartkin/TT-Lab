using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Twinsanity.Libraries;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Commands;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.ResourceTree;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Plugins;

// Import... makes what a folder's Create Asset makes of a file its importers take (TT Lab's waves, the test plugin's notes of text files),
// named after the file; Replace from file... and Export as... go through an asset's importers and exporters. A game's package takes no imports
// outside legacy mode
[Collection(PluginCollection.Name)]
public sealed class ImportExportCommandsTests(LoadedEditorPlugin plugin) : IDisposable
{
    private readonly Func<string, IReadOnlyList<FileKind>, Task<string?>> _read = ImportExportCommands.AskForFileToRead;
    private readonly Func<string, string, IReadOnlyList<FileKind>, Task<string?>> _write = ImportExportCommands.AskForFileToWrite;
    private TestProject? _project;

    public void Dispose()
    {
        ImportExportCommands.AskForFileToRead = _read;
        ImportExportCommands.AskForFileToWrite = _write;
        _project?.Dispose();
    }

    // A project with a folder of the global package's that makes notes and sound effects, and its levels folder
    private TestProject Open(bool legacy = true)
    {
        _project = new TestProject(legacy);
        var global = _project.Project.GlobalPackagePS2;
        // The game's packages' files first, like unpacking writes them: outside legacy mode they're never written again
        _project.WriteRetail();
        _project.BuildProjectTree(Path.Combine(global.Name, "Notes"), Path.Combine(global.Name, "levels"));
        return _project;
    }

    private Folder Folder(string name) => _project!.GetFolder(_project.Project.GlobalPackagePS2, name);

    private List<IAsset> Notes(Folder folder) =>
        folder.Children.Select(_project!.AssetManager.GetAsset).Where(asset => asset.GetType() == plugin.CoreType("TestNote")).ToList();

    private static string TextOf(IAsset note)
    {
        var data = note.GetData<AbstractAssetData>();
        return (string)data.GetType().GetProperty("Text")!.GetValue(data)!;
    }

    private static async Task<MenuItem?> ItemOf(ResourceTreeElementViewModel row, string header)
    {
        await row.CreateContextMenuAction();
        return row.MenuOptions.SingleOrDefault(item => Equals(item.Header, header) || item.Header is StackPanel panel && panel.Children.OfType<TextBlock>().First().Text == header);
    }

    private string WriteFile(string name, string text)
    {
        var file = Path.Combine(_project!.Root, name);
        File.WriteAllText(file, text);
        return file;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task ImportMakesWhatTheFoldersCreateAssetMakesOfAFileItsImportersTake()
    {
        Open();
        var notes = Folder("Notes");
        IReadOnlyList<FileKind>? offered = null;
        var file = WriteFile("Behind the crate.txt", "Behind the crate");
        ImportExportCommands.AskForFileToRead = (_, kinds) =>
        {
            offered = kinds;
            return Task.FromResult<string?>(file);
        };

        var import = (await ItemOf(notes.GetResourceTreeElement(), "Import..."))!;
        import.Command!.Execute(null);
        await WaitUntil(() => Notes(notes).Count == 1);

        // What the folder's Create Asset makes and an importer reads: TT Lab's waves as sound effects, the plugin's notes
        Assert.Equal(["Wave", "Note text"], offered!.Select(kind => kind.Name));
        var note = Notes(notes).Single();
        Assert.Equal("Behind the crate", note.Alias);
        Assert.Equal("Behind the crate", TextOf(note));
        Assert.True(File.Exists(note.FullDataPath));

        // Again, a name of its own
        import.Command.Execute(null);
        await WaitUntil(() => Notes(notes).Count == 2);
        Assert.Contains(Notes(notes), each => each.Alias == "Behind the crate (2)");

        // A file of no importer of the folder's kinds makes nothing
        file = WriteFile("picture.png", "not imported");
        import.Command.Execute(null);
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.Equal(2, Notes(notes).Count);

        // The levels folder makes chunks, which nothing imports
        Assert.Null(await ItemOf(Folder("levels").GetResourceTreeElement(), "Import..."));
    }

    // A wave becomes a sound effect at its rate's pitch; one its importer can't read makes nothing, the log says why
    [AvaloniaFact]
    public async Task AWaveImportedIsASoundEffect()
    {
        Open();
        var notes = Folder("Notes");
        var errors = new List<string>();
        Action<string, Log.LogType> listener = (line, type) =>
        {
            if (type == Log.LogType.Error)
            {
                errors.Add(line);
            }
        };
        Log.LineWritten += listener;
        try
        {
            var broken = WriteFile("Broken.wav", "not a wave");
            ImportExportCommands.AskForFileToRead = (_, _) => Task.FromResult<string?>(broken);
            (await ItemOf(notes.GetResourceTreeElement(), "Import..."))!.Command!.Execute(null);
            await WaitUntil(() => errors.Any(line => line.Contains("Couldn't import Broken.wav into Notes: Couldn't read the wave")));
        }
        finally
        {
            Log.LineWritten -= listener;
        }

        Assert.DoesNotContain(notes.Children.Select(_project!.AssetManager.GetAsset), asset => asset is SoundEffect);
        var file = Path.Combine(_project!.Root, "Splash.wav");
        using (var writer = new BinaryWriter(File.Create(file)))
        {
            short channels = 1;
            uint rate = 22050;
            Riff.SaveRiff(writer, new byte[400], ref channels, ref rate);
        }

        ImportExportCommands.AskForFileToRead = (_, _) => Task.FromResult<string?>(file);

        (await ItemOf(notes.GetResourceTreeElement(), "Import..."))!.Command!.Execute(null);

        await WaitUntil(() => notes.Children.Select(_project.AssetManager.GetAsset).OfType<SoundEffect>().Any());
        var sound = notes.Children.Select(_project.AssetManager.GetAsset).OfType<SoundEffect>().Single();
        Assert.Equal("Splash", sound.Alias);
        Assert.Equal(Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.ITwinSound.PitchOf(22050), sound.Pitch);
    }

    // Outside legacy mode the game's packages take nothing, the entry says why
    [AvaloniaFact]
    public async Task AGamesPackageTakesNoImports()
    {
        Open(legacy: false);

        var import = (await ItemOf(Folder("Notes").GetResourceTreeElement(), "Import..."))!;

        Assert.False(import.IsEnabled);
        Assert.Equal("Global PS2 is one of the game's packages, import into a package of your own",
            ((StackPanel)import.Header!).Children.OfType<TextBlock>().Last().Text);
    }

    [AvaloniaFact]
    public async Task ReplaceFromFileAndExportAsGoThroughTheAssetsImporterAndExporter()
    {
        Open();
        var notes = Folder("Notes");
        var file = WriteFile("Note.txt", "Under the palm");
        ImportExportCommands.AskForFileToRead = (_, _) => Task.FromResult<string?>(file);
        (await ItemOf(notes.GetResourceTreeElement(), "Import..."))!.Command!.Execute(null);
        await WaitUntil(() => Notes(notes).Count == 1);
        var note = Notes(notes).Single();
        var row = note.GetResourceTreeElement();

        file = WriteFile("Replacement.txt", "Behind the crate");
        (await ItemOf(row, "Replace from file..."))!.Command!.Execute(null);
        await WaitUntil(() => File.ReadAllText(note.FullDataPath).Contains("Behind the crate"));
        Assert.Equal("Behind the crate", TextOf(note));

        string? suggested = null;
        var exported = Path.Combine(_project!.Root, "Exported.txt");
        ImportExportCommands.AskForFileToWrite = (_, name, kinds) =>
        {
            suggested = name;
            Assert.Equal(".txt", Assert.Single(Assert.Single(kinds).Extensions));
            return Task.FromResult<string?>(exported);
        };
        (await ItemOf(row, "Export as..."))!.Command!.Execute(null);
        await WaitUntil(() => File.Exists(exported));
        Assert.Equal("Note.txt", suggested);
        Assert.Equal("Behind the crate", File.ReadAllText(exported));
    }
}
