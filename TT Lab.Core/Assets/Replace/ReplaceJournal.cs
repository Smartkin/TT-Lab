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
/// nothing changed them since and what was replaced is still there (<see cref="WhyNotUndoable"/>, <see cref="UndoAsync"/>)
/// </summary>
internal sealed class ReplaceJournal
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
    /// Why the project's last replace can't be undone, none when it can: there's none, what it replaced isn't in the project any more, or a
    /// file it wrote changed since (named). A menu asks it each time it opens: the files go by their write times, undoing reads them
    /// </summary>
    public static string? WhyNotUndoable(IProject project) => Load(project) is { } journal ? journal.WhyNot(project, true) : "Nothing was replaced";

    private string? WhyNot(IProject project, bool byTime)
    {
        // Deleted or moved since, nothing linked to it any more and neither touched what the replace wrote: the links put back would lead
        // nowhere
        if (!project.AssetManager.DoesAssetExist(Target))
        {
            return $"{Target} isn't in the project any more";
        }

        var changed = Files.ChangedSince(byTime);
        if (changed.Count == 0)
        {
            return null;
        }

        var names = changed.Select(path => Path.GetRelativePath(project.ProjectPath, path)).ToList();
        return $"{Names(names)} changed since";
    }

    private static string Names(IReadOnlyList<string> names)
    {
        return names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(3))}{(names.Count > 3 ? $" and {names.Count - 3} more" : string.Empty)}";
    }

    private void CheckUndoable(IProject project)
    {
        if (WhyNot(project, false) is { } why)
        {
            throw new InvalidOperationException($"The replace can't be undone: {why}");
        }
    }

    /// <summary>
    /// Undoes the project's last replace: the editors of its holders close first (asking about their unsaved changes), its files get their
    /// bytes back and what it made goes, the holders are read again and the journal goes. False when it was cancelled; refused saying why
    /// when it can't be undone (<see cref="WhyNotUndoable"/>), an editor saving its holder as it closed included, or a linked Blender's
    /// changes of one aren't saved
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

        journal.CheckUndoable(project);
        var assets = project.AssetManager;
        var holders = journal.Holders.Select(LinkHolder.AssetOf).OfType<IAsset>().Select(asset => asset.URI).ToHashSet();
        if (EditorHost.Current is { } editors)
        {
            if (!await editors.CloseEditorsReferencing(holders))
            {
                Log.WriteLine($"Undoing the replace of {journal.Target} was cancelled");
                return false;
            }

            // Saved from the question closing it asked, the files would get their bytes back over the save. Releasing the documents of no
            // tab lets go of their unsaved changes
            journal.CheckUndoable(project);
            if (editors.UnsavedEditorsReferencing(holders) is { Count: > 0 } unsaved)
            {
                throw new InvalidOperationException($"The replace can't be undone: unsaved changes in {Names(unsaved)}, save them first");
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
