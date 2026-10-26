using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TT_Lab.Tools.Engine.Patches;

internal enum SourcePatchChange
{
    Added,
    Deleted,
    Modified
}

// A file of a source patch and how many of its lines the patch adds and removes
internal sealed record SourcePatchFile(string Path, SourcePatchChange Change, int Added, int Removed);

// A patch that can't be made or applied, naming the file (and its line) when it's about one
internal sealed class SourcePatchException : Exception
{
    public SourcePatchException(string message, string? path = null, Exception? inner = null) : base(message, inner)
    {
        Path = path;
    }

    public string? Path { get; }
}

// An engine folder's changes as a git-style unified diff (the decomp design's 5.1): what differs from the pristine tree of its base commit,
// cumulative, text files alone. Create compares the files either side but the ignored ones (IgnoreRules: the folder's .gitignore, engine.json,
// .git), reading CRLF as LF (the decomp keeps every file LF) and refusing a file of a NUL in its first 8 KB, that isn't UTF-8 or whose name
// Windows can't have, naming it;
// Myers' line diff with 3 lines of context, files by path in ordinal order, "diff --git a/p b/p", new and deleted files' modes 100644,
// "\ No newline at end of file": the same folders always give the same text, and no changes give an empty one. Apply is strict (every hunk's
// context and removed lines where it says, a deleted file all of it, an added one not there yet) and changes nothing unless every file
// applies: the new files are written next to their targets first and moved in, put back when a move fails. Summary counts each file's lines
internal static class SourcePatch
{
    public const int ContextLines = 3;
    public const string NoNewline = "\\ No newline at end of file";

    // Where a file's NUL bytes make it binary, git's own look
    private const int BinaryProbeBytes = 8000;
    private const string NewFileMode = "new file mode 100644";
    private const string DeletedFileMode = "deleted file mode 100644";
    private const string TemporarySuffix = ".tt-lab-patch";
    private const string BackupSuffix = ".tt-lab-patch-old";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly Regex HunkHeader = new(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@(?: .*)?$", RegexOptions.CultureInvariant);

    public static string Create(string pristineRoot, string engineRoot, IgnoreRules ignore)
    {
        var pristine = Files(pristineRoot, ignore);
        var engine = Files(engineRoot, ignore);
        var patch = new StringBuilder();
        foreach (var path in pristine.Keys.Union(engine.Keys).Order(StringComparer.Ordinal))
        {
            var before = pristine.TryGetValue(path, out var pristineFile) ? pristineFile : null;
            var after = engine.TryGetValue(path, out var engineFile) ? engineFile : null;
            if (before != null && after != null && SameBytes(before, after))
            {
                continue;
            }

            var oldText = before == null ? null : ReadText(before, path);
            var newText = after == null ? null : ReadText(after, path);
            if (oldText == newText)
            {
                continue;
            }

            CheckPath(path);
            WriteFile(patch, path, oldText, newText);
        }

        return patch.ToString();
    }

    // Why a patch can't be made of the folder for a file of it that isn't text (binary, not UTF-8), none when every file is: what an export
    // finds before it builds anything. A file the pristine tree at hand has the same bytes of isn't a change, one it has and the folder hasn't is
    public static string? WhyNotText(string engineRoot, IgnoreRules ignore, string? pristineRoot)
    {
        var pristine = pristineRoot != null && Directory.Exists(pristineRoot) ? Files(pristineRoot, ignore) : new Dictionary<string, string>();
        var engine = Files(engineRoot, ignore);
        foreach (var path in engine.Keys.Union(pristine.Keys).Order(StringComparer.Ordinal))
        {
            var file = engine.TryGetValue(path, out var engineFile) ? engineFile : pristine[path];
            if (engineFile != null && pristine.TryGetValue(path, out var pristineFile) && SameBytes(engineFile, pristineFile))
            {
                continue;
            }

            try
            {
                ReadText(file, path);
            }
            catch (SourcePatchException exception)
            {
                return exception.Message;
            }
        }

        return null;
    }

    public static IReadOnlyList<SourcePatchFile> Summary(string patch)
    {
        return Parse(patch).Select(file => new SourcePatchFile(file.Path, file.Change, file.Hunks.Sum(hunk => hunk.Lines.Count(line => line.Op == '+')),
            file.Hunks.Sum(hunk => hunk.Lines.Count(line => line.Op == '-')))).ToList();
    }

    // The patch onto the folder (a pristine tree of the base commit, or an engine folder made of one), all of it or nothing; the paths it
    // names are refused when they'd lead out of the folder, Windows can't have them or the rules ignore them (TT Lab's engine.json and .git
    // always)
    public static void Apply(string patch, string root, IgnoreRules? ignore = null)
    {
        ignore ??= IgnoreRules.Default;
        var files = Parse(patch);
        var results = new List<(string Target, string? Text)>();
        foreach (var file in files)
        {
            if (ignore.IsIgnored(file.Path, false))
            {
                throw new SourcePatchException($"The patch changes {file.Path}, which an engine's sources don't have (it's ignored)", file.Path);
            }

            var target = TargetOf(root, file.Path);
            results.Add((target, Result(file, target)));
        }

        Commit(root, results);
    }

    // Every file under the folder but the ignored ones (an ignored folder isn't walked), by its path with '/'
    private static Dictionary<string, string> Files(string root, IgnoreRules ignore)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var pending = new Stack<(DirectoryInfo Folder, string Prefix)>([(new DirectoryInfo(root), string.Empty)]);
        while (pending.TryPop(out var current))
        {
            foreach (var entry in current.Folder.EnumerateFileSystemInfos())
            {
                var path = current.Prefix + entry.Name;
                if (entry is DirectoryInfo folder)
                {
                    // A link to a folder isn't followed: it can lead out of the tree or back up it
                    if (folder.LinkTarget == null && !ignore.IsIgnored(path, true))
                    {
                        pending.Push((folder, path + "/"));
                    }

                    continue;
                }

                if (!ignore.IsIgnored(path, false))
                {
                    files[path] = entry.FullName;
                }
            }
        }

        return files;
    }

    // Paths inside the folder that a unified diff takes as they are (git quotes the others) and every system writes where they say, on every
    // system alike, so a patch made on Linux applies on Windows: Windows refuses :*?<>| in names (C: names a drive, a ':' a file's stream),
    // drops the dots and spaces at a name's end (.git. is .git) and takes git~1 for .git's short name, which git refuses in any repository
    private static void CheckPath(string path)
    {
        var parts = path.Split('/');
        if (path.StartsWith('/') || parts.Any(part => part is "" or "." or ".."))
        {
            throw new SourcePatchException($"{path} isn't a path inside an engine folder", path);
        }

        if (path.Any(character => character < ' ' || character > '~' || character is '"' or '\\'))
        {
            throw new SourcePatchException($"{path} can't be in an engine patch: its name has to be plain ASCII without quotes or backslashes", path);
        }

        if (path.IndexOfAny([':', '*', '?', '<', '>', '|']) >= 0)
        {
            throw new SourcePatchException($"{path} can't be in an engine patch: it has a character Windows refuses in a file's name", path);
        }

        if (parts.FirstOrDefault(part => part.EndsWith('.') || part.EndsWith(' ') || part.Equals("git~1", StringComparison.OrdinalIgnoreCase)) is { } aliased)
        {
            throw new SourcePatchException($"{path} can't be in an engine patch: Windows takes '{aliased}' for another name", path);
        }
    }

    private static bool SameBytes(string first, string second)
    {
        var a = new FileInfo(first);
        var b = new FileInfo(second);
        return a.Length == b.Length && File.ReadAllBytes(first).AsSpan().SequenceEqual(File.ReadAllBytes(second));
    }

    // A file's text with LF line ends, refused when it isn't UTF-8 text
    private static string ReadText(string file, string path)
    {
        var bytes = File.ReadAllBytes(file);
        if (bytes.AsSpan(0, Math.Min(bytes.Length, BinaryProbeBytes)).IndexOf((byte)0) >= 0)
        {
            throw new SourcePatchException($"{path} is a binary file, engine patches only have text files", path);
        }

        try
        {
            return StrictUtf8.GetString(bytes).Replace("\r\n", "\n");
        }
        catch (DecoderFallbackException exception)
        {
            throw new SourcePatchException($"{path} isn't UTF-8 text, engine patches only have text files", path, exception);
        }
    }

    // The lines with their line ends, the last one without one when the text has none
    private static List<string> Lines(string? text)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            return lines;
        }

        var start = 0;
        while (start < text.Length)
        {
            var end = text.IndexOf('\n', start);
            if (end < 0)
            {
                lines.Add(text[start..]);
                break;
            }

            lines.Add(text[start..(end + 1)]);
            start = end + 1;
        }

        return lines;
    }

    private static void WriteFile(StringBuilder patch, string path, string? oldText, string? newText)
    {
        patch.Append("diff --git a/").Append(path).Append(" b/").Append(path).Append('\n');
        if (oldText == null)
        {
            patch.Append(NewFileMode).Append('\n');
        }
        else if (newText == null)
        {
            patch.Append(DeletedFileMode).Append('\n');
        }

        var before = Lines(oldText);
        var after = Lines(newText);
        if (before.Count == 0 && after.Count == 0)
        {
            // An empty file added or deleted has no hunk
            return;
        }

        patch.Append(oldText == null ? "--- /dev/null" : $"--- a/{path}").Append('\n');
        patch.Append(newText == null ? "+++ /dev/null" : $"+++ b/{path}").Append('\n');
        var (removed, added) = LineDiff.Diff(before, after);
        foreach (var hunk in Hunks(Changes(removed, added)))
        {
            WriteHunk(patch, hunk, before, after);
        }
    }

    private readonly record struct Change(int OldStart, int OldCount, int NewStart, int NewCount);

    // The runs of lines removed and added between the lines both sides keep
    private static List<Change> Changes(bool[] removed, bool[] added)
    {
        var changes = new List<Change>();
        int i = 0, j = 0;
        while (i < removed.Length || j < added.Length)
        {
            if (i < removed.Length && j < added.Length && !removed[i] && !added[j])
            {
                i++;
                j++;
                continue;
            }

            var oldStart = i;
            var newStart = j;
            while (i < removed.Length && removed[i])
            {
                i++;
            }

            while (j < added.Length && added[j])
            {
                j++;
            }

            if (i == oldStart && j == newStart)
            {
                throw new InvalidOperationException("The line diff left a kept line on one side only");
            }

            changes.Add(new Change(oldStart, i - oldStart, newStart, j - newStart));
        }

        return changes;
    }

    // Changes whose context would touch go into one hunk
    private static IEnumerable<List<Change>> Hunks(List<Change> changes)
    {
        var hunk = new List<Change>();
        foreach (var change in changes)
        {
            if (hunk.Count > 0 && change.OldStart - (hunk[^1].OldStart + hunk[^1].OldCount) > 2 * ContextLines)
            {
                yield return hunk;
                hunk = [];
            }

            hunk.Add(change);
        }

        if (hunk.Count > 0)
        {
            yield return hunk;
        }
    }

    private static void WriteHunk(StringBuilder patch, List<Change> changes, List<string> before, List<string> after)
    {
        var first = changes[0];
        var last = changes[^1];
        var oldStart = Math.Max(0, first.OldStart - ContextLines);
        var oldEnd = Math.Min(before.Count, last.OldStart + last.OldCount + ContextLines);
        var newStart = first.NewStart - (first.OldStart - oldStart);
        var newEnd = last.NewStart + last.NewCount + (oldEnd - (last.OldStart + last.OldCount));
        patch.Append("@@ -").Append(Range(oldStart, oldEnd - oldStart)).Append(" +").Append(Range(newStart, newEnd - newStart)).Append(" @@\n");
        var old = oldStart;
        foreach (var change in changes)
        {
            for (; old < change.OldStart; old++)
            {
                WriteLine(patch, ' ', before[old]);
            }

            for (var i = 0; i < change.OldCount; i++)
            {
                WriteLine(patch, '-', before[change.OldStart + i]);
            }

            for (var i = 0; i < change.NewCount; i++)
            {
                WriteLine(patch, '+', after[change.NewStart + i]);
            }

            old = change.OldStart + change.OldCount;
        }

        for (; old < oldEnd; old++)
        {
            WriteLine(patch, ' ', before[old]);
        }
    }

    // A range of no lines names the line before it, one line its number alone
    private static string Range(int start, int count)
    {
        return count switch
        {
            0 => $"{start},0",
            1 => (start + 1).ToString(CultureInfo.InvariantCulture),
            _ => $"{start + 1},{count}"
        };
    }

    private static void WriteLine(StringBuilder patch, char op, string line)
    {
        patch.Append(op).Append(line);
        if (!line.EndsWith('\n'))
        {
            patch.Append('\n').Append(NoNewline).Append('\n');
        }
    }

    private sealed record HunkLine(char Op, string Text);

    private sealed record Hunk(int OldStart, int OldCount, int NewStart, int NewCount, List<HunkLine> Lines);

    private sealed record FilePatch(string Path, SourcePatchChange Change, List<Hunk> Hunks);

    private static List<FilePatch> Parse(string patch)
    {
        var lines = patch.Replace("\r\n", "\n").Split('\n');
        var count = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        var files = new List<FilePatch>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var at = 0;
        while (at < count)
        {
            var path = DiffGitPath(lines[at], at + 1);
            if (!paths.Add(path))
            {
                throw new SourcePatchException($"The patch has {path} twice", path);
            }

            at++;
            var change = SourcePatchChange.Modified;
            for (; at < count && !lines[at].StartsWith("--- ", StringComparison.Ordinal) && !lines[at].StartsWith("diff --git ", StringComparison.Ordinal); at++)
            {
                if (lines[at] == NewFileMode)
                {
                    change = SourcePatchChange.Added;
                }
                else if (lines[at] == DeletedFileMode)
                {
                    change = SourcePatchChange.Deleted;
                }
                else if (!lines[at].StartsWith("index ", StringComparison.Ordinal))
                {
                    throw new SourcePatchException($"Line {at + 1} of the patch, \"{lines[at]}\", isn't of a text change TT Lab applies", path);
                }
            }

            var hunks = new List<Hunk>();
            if (at < count && lines[at].StartsWith("--- ", StringComparison.Ordinal))
            {
                var from = lines[at];
                var to = at + 1 < count ? lines[at + 1] : string.Empty;
                var expectedFrom = change == SourcePatchChange.Added ? "--- /dev/null" : $"--- a/{path}";
                var expectedTo = change == SourcePatchChange.Deleted ? "+++ /dev/null" : $"+++ b/{path}";
                if (from != expectedFrom || to != expectedTo)
                {
                    throw new SourcePatchException($"Lines {at + 1} and {at + 2} of the patch don't name {path} the way its change does", path);
                }

                at += 2;
                while (at < count && lines[at].StartsWith("@@ ", StringComparison.Ordinal))
                {
                    hunks.Add(ReadHunk(lines, count, ref at, path));
                }

                if (hunks.Count == 0)
                {
                    throw new SourcePatchException($"The patch's {path} has no hunk after its names", path);
                }
            }

            if (at < count && !lines[at].StartsWith("diff --git ", StringComparison.Ordinal))
            {
                throw new SourcePatchException($"Line {at + 1} of the patch, \"{lines[at]}\", isn't part of {path}'s change", path);
            }

            files.Add(new FilePatch(path, change, hunks));
        }

        return files;
    }

    // "diff --git a/<path> b/<path>", the same path twice (it may hold spaces)
    private static string DiffGitPath(string line, int number)
    {
        const string head = "diff --git a/";
        if (!line.StartsWith(head, StringComparison.Ordinal))
        {
            throw new SourcePatchException($"Line {number} of the patch should start a file's change (diff --git a/... b/...), it's \"{line}\"");
        }

        var rest = line[head.Length..];
        // <path> b/<path>: the path is as long as what's left less " b/", halved
        var length = (rest.Length - 3) / 2;
        if (length <= 0 || rest.Length != 2 * length + 3 || rest.Substring(length, 3) != " b/" || rest[..length] != rest[(length + 3)..])
        {
            throw new SourcePatchException($"Line {number} of the patch names two files, TT Lab's patches change files in place: \"{line}\"");
        }

        var path = rest[..length];
        CheckPath(path);
        return path;
    }

    private static Hunk ReadHunk(string[] lines, int count, ref int at, string path)
    {
        var header = HunkHeader.Match(lines[at]);
        if (!header.Success)
        {
            throw new SourcePatchException($"Line {at + 1} of the patch isn't a hunk's header: \"{lines[at]}\"", path);
        }

        var headerLine = at + 1;

        int Number(int group, int missing)
        {
            if (!header.Groups[group].Success)
            {
                return missing;
            }

            return int.TryParse(header.Groups[group].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? number
                : throw new SourcePatchException($"Line {headerLine} of the patch has a number past what a file has", path);
        }

        var hunk = new Hunk(Number(1, 0), Number(2, 1), Number(3, 0), Number(4, 1), []);
        at++;
        int oldLines = 0, newLines = 0;
        while (oldLines < hunk.OldCount || newLines < hunk.NewCount)
        {
            if (at >= count)
            {
                throw new SourcePatchException($"The patch ends in the middle of {path}'s hunk", path);
            }

            var line = lines[at];
            var op = line.Length > 0 ? line[0] : '\0';
            switch (op)
            {
                case ' ':
                    oldLines++;
                    newLines++;
                    break;
                case '-':
                    oldLines++;
                    break;
                case '+':
                    newLines++;
                    break;
                default:
                    throw new SourcePatchException($"Line {at + 1} of the patch should be a line of {path}'s hunk, it's \"{line}\"", path);
            }

            if (oldLines > hunk.OldCount || newLines > hunk.NewCount)
            {
                throw new SourcePatchException($"{path}'s hunk at line {at + 1} of the patch has more lines than its header says", path);
            }

            at++;
            var text = line[1..];
            if (at < count && lines[at] == NoNewline)
            {
                at++;
            }
            else
            {
                text += "\n";
            }

            hunk.Lines.Add(new HunkLine(op, text));
        }

        return hunk;
    }

    internal static string TargetOf(string root, string path)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var target = Path.GetFullPath(Path.Combine(fullRoot, path.Replace('/', Path.DirectorySeparatorChar)));
        // CheckPath keeps a patch's paths inside, this holds what a system makes of one there (Combine gives a rooted path as it is)
        var inside = Path.EndsInDirectorySeparator(fullRoot) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        if (!target.StartsWith(inside, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new SourcePatchException($"{path} leads out of the engine folder", path);
        }

        // Nothing through a link: the patch's folders are the root's own
        for (var folder = Path.GetDirectoryName(target); folder != null && folder.Length > fullRoot.Length; folder = Path.GetDirectoryName(folder))
        {
            if (Directory.Exists(folder) && new DirectoryInfo(folder).LinkTarget != null)
            {
                throw new SourcePatchException($"{path} is in a folder that's a link, the patch writes into the engine folder's own folders alone", path);
            }
        }

        return target;
    }

    // What the file is once its change is applied, none when it's deleted
    private static string? Result(FilePatch file, string target)
    {
        var exists = File.Exists(target);
        if (Directory.Exists(target) || new FileInfo(target).LinkTarget != null)
        {
            throw new SourcePatchException($"{file.Path} is a folder or a link, the patch changes files", file.Path);
        }

        switch (file.Change)
        {
            case SourcePatchChange.Added when exists:
                throw new SourcePatchException($"The patch adds {file.Path}, which is there already", file.Path);
            case SourcePatchChange.Added:
            {
                if (file.Hunks.Count > 1 || file.Hunks.Count == 1 && (file.Hunks[0].OldCount != 0 || file.Hunks[0].OldStart != 0) ||
                    file.Hunks.SelectMany(hunk => hunk.Lines).Any(line => line.Op != '+'))
                {
                    throw new SourcePatchException($"The patch adds {file.Path} with lines of a file before it", file.Path);
                }

                return string.Concat(file.Hunks.SelectMany(hunk => hunk.Lines).Select(line => line.Text));
            }
            case SourcePatchChange.Deleted or SourcePatchChange.Modified when !exists:
                throw new SourcePatchException($"The patch changes {file.Path}, which isn't there", file.Path);
            case SourcePatchChange.Deleted:
            {
                var text = ReadText(target, file.Path);
                if (file.Hunks.Count > 1 || file.Hunks.Count == 1 && (file.Hunks[0].NewCount != 0 || file.Hunks[0].OldStart > 1) ||
                    file.Hunks.SelectMany(hunk => hunk.Lines).Any(line => line.Op != '-') ||
                    string.Concat(file.Hunks.SelectMany(hunk => hunk.Lines).Select(line => line.Text)) != text)
                {
                    throw new SourcePatchException($"The patch deletes {file.Path}, which isn't what the patch was made of", file.Path);
                }

                return null;
            }
            default:
                return Patched(file, Lines(ReadText(target, file.Path)));
        }
    }

    private static string Patched(FilePatch file, List<string> old)
    {
        var result = new StringBuilder();
        var cursor = 0;
        var written = 0;
        foreach (var hunk in file.Hunks)
        {
            // A hunk of no old lines goes after the line its start names
            var start = hunk.OldCount == 0 ? hunk.OldStart : hunk.OldStart - 1;
            if (start < cursor || start > old.Count)
            {
                throw new SourcePatchException($"{file.Path}'s hunk at line {hunk.OldStart} isn't after the one before it, inside the file", file.Path);
            }

            for (; cursor < start; cursor++, written++)
            {
                result.Append(old[cursor]);
            }

            if (hunk.NewStart != (hunk.NewCount == 0 ? written : written + 1))
            {
                throw new SourcePatchException($"{file.Path}'s hunk at line {hunk.OldStart} puts its lines at {hunk.NewStart}, they'd go at {written + 1}", file.Path);
            }

            foreach (var line in hunk.Lines)
            {
                if (line.Op == '+')
                {
                    result.Append(line.Text);
                    written++;
                    continue;
                }

                if (cursor >= old.Count || old[cursor] != line.Text)
                {
                    throw new SourcePatchException($"{file.Path} doesn't have at line {cursor + 1} what the patch's hunk at line {hunk.OldStart} has there: the " +
                                                   "file changed since the patch was made", file.Path);
                }

                if (line.Op == ' ')
                {
                    result.Append(line.Text);
                    written++;
                }

                cursor++;
            }
        }

        for (; cursor < old.Count; cursor++)
        {
            result.Append(old[cursor]);
        }

        return result.ToString();
    }

    // Every new file written next to its target, then moved in with the old one kept aside, and the deleted ones moved aside: a failure puts
    // back what was moved and leaves no file of its own
    private static void Commit(string root, List<(string Target, string? Text)> results)
    {
        var temporaries = new List<(string Target, string Temporary)>();
        // What's moved: a target and what was there before it (moved aside), none for a file the patch adds
        var moved = new List<(string Target, string? Before)>();
        try
        {
            foreach (var (target, text) in results.Where(result => result.Text != null))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var temporary = target + TemporarySuffix;
                temporaries.Add((target, temporary));
                File.WriteAllText(temporary, text, StrictUtf8);
            }

            foreach (var (target, temporary) in temporaries)
            {
                string? before = null;
                if (File.Exists(target))
                {
                    before = target + BackupSuffix;
                    File.Move(target, before, true);
                }

                moved.Add((target, before));
                File.Move(temporary, target);
            }

            foreach (var (target, _) in results.Where(result => result.Text == null))
            {
                var before = target + BackupSuffix;
                File.Move(target, before, true);
                moved.Add((target, before));
            }
        }
        catch
        {
            for (var i = moved.Count - 1; i >= 0; i--)
            {
                var (target, before) = moved[i];
                if (before == null)
                {
                    TryDelete(target);
                }
                else if (File.Exists(before))
                {
                    File.Move(before, target, true);
                }
            }

            foreach (var (target, temporary) in temporaries)
            {
                TryDelete(temporary);
                RemoveEmptyFolders(root, Path.GetDirectoryName(target)!);
            }

            throw;
        }

        foreach (var (target, before) in moved)
        {
            if (before != null)
            {
                TryDelete(before);
            }

            if (!File.Exists(target))
            {
                RemoveEmptyFolders(root, Path.GetDirectoryName(target)!);
            }
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{file} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
        }
    }

    // The folders a deleted file leaves empty go with it, like git's, never the root
    private static void RemoveEmptyFolders(string root, string folder)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        try
        {
            while (folder.Length > fullRoot.Length && folder.StartsWith(fullRoot, StringComparison.Ordinal) && Directory.Exists(folder) &&
                   !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
                folder = Path.GetDirectoryName(folder)!;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left as it is
        }
    }
}
