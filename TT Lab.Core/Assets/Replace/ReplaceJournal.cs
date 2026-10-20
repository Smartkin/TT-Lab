using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Links;

namespace TT_Lab.Assets.Replace;

/// <summary>
/// The last replace's journal (<see cref="ReplaceExecutor"/>), kept in the project's <c>build/journal/last-replace</c> in place of the one
/// before it: what was replaced with what, the holders and what their files were before and after it. Undoing it puts the files back while
/// nothing changed them since (<see cref="WhyNotUndoable"/>, <see cref="UndoAsync"/>)
/// </summary>
public sealed class ReplaceJournal
{
    private const string FileName = "replace.json";

    internal ReplaceJournal(LabURI target, LabURI replacement, IReadOnlyList<string> holders, FileJournal files)
    {
        Target = target;
        Replacement = replacement;
        Holders = holders;
        Files = files;
    }

    public LabURI Target { get; }

    public LabURI Replacement { get; }

    /// <summary>
    /// The holders whose links were replaced, by their keys in the link index
    /// </summary>
    public IReadOnlyList<string> Holders { get; }

    internal FileJournal Files { get; }

    public static string FolderOf(IProject project) => Path.Combine(project.ProjectPath, "build", "journal", "last-replace");

    internal void Persist(IProject project)
    {
        var folder = FolderOf(project);
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        Files.Persist(folder, project.ProjectPath);
        var record = new Record { Target = Target.ToString(), Replacement = Replacement.ToString(), Holders = Holders.ToList() };
        File.WriteAllText(Path.Combine(folder, FileName), JsonConvert.SerializeObject(record, Formatting.Indented));
    }

    /// <summary>
    /// The project's last replace, none when it has none or its journal doesn't read
    /// </summary>
    public static ReplaceJournal? Load(IProject project)
    {
        var folder = FolderOf(project);
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var record = JsonConvert.DeserializeObject<Record>(File.ReadAllText(path));
            if (record?.Target is not { } target || record.Replacement is not { } replacement || !target.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal)
                || !replacement.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) || FileJournal.Load(folder, project.ProjectPath) is not { } files)
            {
                return null;
            }

            return new ReplaceJournal(new LabURI(target), new LabURI(replacement), record.Holders ?? [], files);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"The last replace's journal couldn't be read: {exception.Message}", Log.LogType.Warning);
            return null;
        }
    }

    /// <summary>
    /// Why the project's last replace can't be undone, none when it can: there's none, or a file it wrote changed since (named)
    /// </summary>
    public static string? WhyNotUndoable(IProject project)
    {
        if (Load(project) is not { } journal)
        {
            return "Nothing was replaced";
        }

        var changed = journal.Files.ChangedSince();
        if (changed.Count == 0)
        {
            return null;
        }

        var names = changed.Select(path => Path.GetRelativePath(project.ProjectPath, path)).ToList();
        return $"{(names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(3))}{(names.Count > 3 ? $" and {names.Count - 3} more" : string.Empty)}")} changed since";
    }

    /// <summary>
    /// Undoes the project's last replace: the editors of its holders close first (asking about their unsaved changes), its files get their
    /// bytes back and what it made goes, the holders are read again and the journal goes. False when it was cancelled; refused naming the
    /// files when something changed them since
    /// </summary>
    public static async Task<bool> UndoAsync(IProject project)
    {
        if (ProjectContext.Manager is { WorkableProject: false })
        {
            throw new InvalidOperationException("The project is busy, a build or something else is working on it. Try again once it's done.");
        }

        if (Load(project) is not { } journal)
        {
            throw new InvalidOperationException("Nothing was replaced");
        }

        if (WhyNotUndoable(project) is { } why)
        {
            throw new InvalidOperationException($"The replace can't be undone: {why}");
        }

        var assets = project.AssetManager;
        var holders = journal.Holders.Where(holder => !LinkHolder.IsFileKey(holder) && assets.DoesAssetExist(new LabURI(holder))).Select(holder => new LabURI(holder)).ToHashSet();
        if (EditorHost.Current is { } editors)
        {
            if (!await editors.CloseEditorsReferencing(holders))
            {
                Log.WriteLine($"Undoing the replace of {journal.Target} was cancelled");
                return false;
            }

            editors.ReleaseLinkedDocuments(holders);
        }

        journal.Files.Rollback();
        var changed = holders.Select(assets.GetAsset).ToList();
        ReplaceExecutor.ReadAgain(project, changed, journal.Files);
        Directory.Delete(FolderOf(project), true);
        ReplaceExecutor.Tell(changed, journal.Holders.Any(LinkHolder.IsFileKey));
        Log.WriteLine($"Undid the replace of {journal.Target} with {journal.Replacement}");
        return true;
    }

    private sealed class Record
    {
        public string? Target { get; set; }
        public string? Replacement { get; set; }
        public List<string>? Holders { get; set; }
    }
}
