using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Importing;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Util;
using TT_Lab.ViewModels.ResourceTree;

namespace TT_Lab.Commands;

// A kind of file a file dialogue offers: its name and its extensions with their dots
internal sealed record FileKind(string Name, IReadOnlyList<string> Extensions);

// Import... makes an asset of a file in a folder of the project tree through the importers (AssetImporters) of what the folder's Create Asset
// makes there (AssetCreationEntries.For); Replace from file... puts a file's data in place of an asset's, and Export as... writes an asset into
// a file, through the importers and exporters (AssetExporters) of its kind: on the tree's rows, Chunk Resources' and the asset header's More
// menu
internal sealed class ImportExportCommands : ICommandSet
{
    private const string Group = "Files";

    // The file dialogues, which tests answer: a file to read of the kinds, none when cancelled; a file to write of the kinds, the name suggested
    internal static Func<string, IReadOnlyList<FileKind>, Task<string?>> AskForFileToRead { get; set; } = PickFileToReadAsync;

    internal static Func<string, string, IReadOnlyList<FileKind>, Task<string?>> AskForFileToWrite { get; set; } = PickFileToWriteAsync;

    public void Register()
    {
        AssetCommands.Add(new AssetCommand("tt-lab.files.import", "Import...")
        {
            Group = Group,
            Order = 700,
            Places = AssetCommandPlaces.ProjectTree,
            ToolTip = "Makes an asset of a file in the folder: what the folder's Create Asset makes and an importer reads (a wave as a sound effect, a plugin's own)",
            AppliesTo = context => FolderOf(context) is { } folder && ImportsInto(folder).Count > 0,
            WhyDisabled = context => WhyNotInto(FolderOf(context)!),
            Run = context => ImportAsync(FolderOf(context)!),
        });
        AssetCommands.Add(new AssetCommand("tt-lab.files.replace", "Replace from file...")
        {
            Group = Group,
            Order = 710,
            ToolTip = "Puts a file's data in place of the asset's and saves it, which can't be undone: the editors showing it close first, asking about their unsaved changes",
            AppliesTo = context => ReplacersOf(context.Asset).Count > 0,
            Run = ReplaceAsync,
        });
        AssetCommands.Add(new AssetCommand("tt-lab.files.export", "Export as...")
        {
            Group = Group,
            Order = 720,
            ToolTip = "Writes the asset into a file, what an editor has of it unsaved included",
            AppliesTo = context => AssetExporters.For(context.Asset).Count > 0,
            Run = context => ExportAsync(context.Asset),
        });
    }

    // What a folder's row imports into: the folder, not a chunk's or the disc's (they list the game's files, never assets)
    private static Folder? FolderOf(AssetCommandContext context) =>
        context.Row is FolderElementViewModel { IsChunkFolder: false } && context.Asset is Folder folder && !folder.Mark.HasFlag(FolderMark.Disc) ? folder : null;

    // The importers making assets of what the folder's Create Asset makes, each with the entry of the kind it makes there
    internal static IReadOnlyList<(AssetImporter Importer, AssetCreationEntry Entry)> ImportsInto(Folder folder)
    {
        var entries = AssetCreationEntries.For(folder);
        var imports = new List<(AssetImporter, AssetCreationEntry)>();
        foreach (var importer in AssetImporters.All.Where(importer => importer.CanCreate))
        {
            if (entries.FirstOrDefault(entry => importer.Imports(entry.AssetType)) is { } entry)
            {
                imports.Add((importer, entry));
            }
        }

        return imports;
    }

    internal static IReadOnlyList<AssetImporter> ReplacersOf(IAsset asset) => AssetImporters.Of(asset.GetType()).Where(importer => importer.CanReplace).ToList();

    private static string? WhyNotInto(Folder folder) =>
        PackageAccess.IsReadOnly(folder.Package) ? $"{folder.Package.GetPackageName()} is one of the game's packages, import into a package of your own" : null;

    // The new asset of the file the user picks, named after it: none when it was cancelled or the importer refused the file, which the log says
    internal static async Task<IAsset?> ImportAsync(Folder folder)
    {
        var imports = ImportsInto(folder);
        var file = await AskForFileToRead($"Import into {folder.Alias}", imports.Select(import => KindOf(import.Importer)).ToList());
        if (string.IsNullOrEmpty(file))
        {
            return null;
        }

        var (importer, entry) = imports.FirstOrDefault(import => import.Importer.Takes(file));
        if (importer == null)
        {
            Log.WriteLine($"Nothing imports {Path.GetFileName(file)} into {folder.Alias}, its importers take {string.Join(", ", imports.SelectMany(import => import.Importer.Extensions).Distinct())} files",
                Log.LogType.Warning);
            return null;
        }

        string? refusal = null;
        // Named like what the Create Asset dialogue makes
        var variation = ProjectContext.Current?.BasePackage.ID.ToString() ?? string.Empty;
        var asset = await AssetFactory.CreateAsset(entry.AssetType, folder, NameFor(folder, file, importer), variation, TwinIdGeneratorServiceProvider.GetGenerator(entry.AssetType),
            async created =>
            {
                try
                {
                    await importer.CreateAsync(new ImportCreation(created, file) { Folder = folder }, CancellationToken.None);
                    return AssetCreationStatus.Success;
                }
                catch (Exception exception) when (exception is ImportException || OwnerOf(importer) != null)
                {
                    refusal = Failure(importer, exception);
                    return AssetCreationStatus.Failed;
                }
            });
        if (asset == null)
        {
            Log.WriteLine($"Couldn't import {Path.GetFileName(file)} into {folder.Alias}: {refusal ?? "its importer refused it"}", Log.LogType.Error);
            return null;
        }

        Log.WriteLine($"Imported {file} as {asset.URI}");
        return asset;
    }

    // Replacing whole data can't be undone: the editors showing the asset close first, asking about their unsaved changes (one keeping the data
    // it had would show it and save it over the file's), then what drew it without showing it draws it again and the editor it was replaced
    // from opens again. A chunk's view of an asset it shares (the header's in the chunk's inspector) is never saved as itself: the file replaces
    // the asset's data, every chunk's
    private static async Task ReplaceAsync(AssetCommandContext context)
    {
        var asset = context.Asset is SerializableAsset { OverriddenAsset: { } shared } ? shared : context.Asset;
        var importers = ReplacersOf(asset);
        var file = await AskForFileToRead($"Replace {asset.Alias} from a file", importers.Select(KindOf).ToList());
        if (string.IsNullOrEmpty(file))
        {
            return;
        }

        var importer = importers.FirstOrDefault(each => each.Takes(file));
        if (importer == null)
        {
            Log.WriteLine($"Nothing replaces {asset.Alias} with {Path.GetFileName(file)}, its importers take {string.Join(", ", importers.SelectMany(each => each.Extensions).Distinct())} files",
                Log.LogType.Warning);
            return;
        }

        var shown = context.Document?.DocumentModel as IAsset;
        var editors = EditorHost.Current;
        if (editors != null && !await editors.CloseEditorsReferencing(new HashSet<LabURI> { asset.URI }))
        {
            Log.WriteLine($"Replacing {asset.Alias} was cancelled.");
            return;
        }

        try
        {
            await importer.ReplaceAsync(asset, file, CancellationToken.None);
        }
        catch (Exception exception) when (exception is ImportException || OwnerOf(importer) != null)
        {
            Log.WriteLine($"Couldn't replace {asset.Alias} with {Path.GetFileName(file)}: {Failure(importer, exception)}", Log.LogType.Error);
            return;
        }

        Log.WriteLine($"Replaced {asset.Alias} with {file}");
        if (editors != null)
        {
            await editors.ShowChangedAssets([asset]);
        }

        if (shown != null)
        {
            context.OpenEditor(shown);
        }
    }

    internal static async Task ExportAsync(IAsset asset)
    {
        var exporters = AssetExporters.For(asset);
        if (exporters.Count == 0)
        {
            return;
        }

        var file = await AskForFileToWrite($"Export {asset.Alias}", FileNameOf(asset.Alias) + exporters[0].Extension, exporters.Select(KindOf).ToList());
        if (string.IsNullOrEmpty(file))
        {
            return;
        }

        var exporter = exporters.FirstOrDefault(each => string.Equals(Path.GetExtension(file), each.Extension, StringComparison.OrdinalIgnoreCase)) ?? exporters[0];
        try
        {
            await exporter.ExportAsync(asset, file, CancellationToken.None);
        }
        catch (Exception exception)
        {
            var owner = ExtensionLedger.OwnerOfKey(nameof(AssetExporters), exporter.Id);
            Log.WriteLine($"Couldn't export {asset.Alias} to {Path.GetFileName(file)}: {(owner == null ? string.Empty : $"{owner}: {exporter.Name} failed: ")}{exception.Message}",
                Log.LogType.Error);
            return;
        }

        Log.WriteLine($"Exported {asset.Alias} to {file}");
    }

    // The file's name as an asset's: plain ASCII, no character a file name can't have, not longer than a name can be, free in the folder
    private static string NameFor(Folder folder, string file, AssetImporter importer)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(NameRules.ToAscii(Path.GetFileNameWithoutExtension(file)).Select(character => character == '?' || invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        // Room for a copy's number
        name = name.Length > AssetRelocation.MaxNameLength - 6 ? name[..(AssetRelocation.MaxNameLength - 6)].TrimEnd() : name;
        if (name.Length == 0)
        {
            name = importer.Name;
        }

        var assets = AssetManager.Get();
        var taken = folder.Children.Where(assets.DoesAssetExist).Select(child => assets.GetAsset(child).InvariantName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return taken.Contains(name) ? AssetRelocation.SuggestName(name, candidate => !taken.Contains(candidate)) : name;
    }

    private static string FileNameOf(string alias)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(alias.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return name.Length == 0 ? "Exported" : name;
    }

    private static PluginInfo? OwnerOf(AssetImporter importer) => ExtensionLedger.OwnerOfKey(nameof(AssetImporters), importer.Id);

    // What the user is told of a file an importer couldn't take: its reason, a plugin's importer failing named with its plugin
    private static string Failure(AssetImporter importer, Exception exception)
    {
        return exception is ImportException || OwnerOf(importer) is not { } owner ? exception.Message : $"{owner}: {importer.Name} failed: {exception.Message}";
    }

    private static FileKind KindOf(AssetImporter importer) => new(importer.Name, importer.Extensions);

    private static FileKind KindOf(AssetExporter exporter) => new(exporter.Name, [exporter.Extension]);

    private static async Task<string?> PickFileToReadAsync(string title, IReadOnlyList<FileKind> kinds)
    {
        if (MainWindow() is not { } window)
        {
            return null;
        }

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = TypesOf(kinds, true) });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private static async Task<string?> PickFileToWriteAsync(string title, string suggestedName, IReadOnlyList<FileKind> kinds)
    {
        if (MainWindow() is not { } window)
        {
            return null;
        }

        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = kinds[0].Extensions[0],
            FileTypeChoices = TypesOf(kinds, false),
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    // A choice per kind, and for a file to read every kind together first
    private static List<FilePickerFileType> TypesOf(IReadOnlyList<FileKind> kinds, bool together)
    {
        var types = kinds.Select(kind => new FilePickerFileType($"{kind.Name} ({string.Join(", ", kind.Extensions)})") { Patterns = kind.Extensions.Select(extension => $"*{extension}").ToList() })
            .ToList();
        if (together && kinds.Count > 1)
        {
            types.Insert(0, new FilePickerFileType("Every kind it takes") { Patterns = kinds.SelectMany(kind => kind.Extensions).Distinct().Select(extension => $"*{extension}").ToList() });
        }

        return types;
    }

    private static TopLevel? MainWindow() => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window } ? window : null;
}
