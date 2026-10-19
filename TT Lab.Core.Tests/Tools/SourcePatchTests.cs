using System.Diagnostics;
using System.Text;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine.Patches;

namespace TT_Lab.Tests.Tools;

// The engine's source patches: made of a pristine tree and an engine folder (git's unified diff, the ignored files left out, text alone),
// applied all or nothing, summed up; the line diff behind them minimal. Made-up trees only
public sealed class SourcePatchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"patch_{Guid.NewGuid():N}");

    public SourcePatchTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private string Folder(string name, IReadOnlyDictionary<string, string> files)
    {
        var folder = Path.Combine(_root, name);
        foreach (var (path, text) in files)
        {
            Write(folder, path, text);
        }

        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void Write(string folder, string path, string text)
    {
        var file = Path.Combine(folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    // Every file of the folder but the ignored ones, its text with LF line ends
    private static Dictionary<string, string> Read(string folder, IgnoreRules? ignore = null)
    {
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(folder, file).Replace('\\', '/'), File: file))
            .Where(file => ignore == null || !ignore.IsIgnored(file.Path, false))
            .ToDictionary(file => file.Path, file => File.ReadAllText(file.File).Replace("\r\n", "\n"));
    }

    private static Dictionary<string, string> Snapshot(string folder)
    {
        return Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(entry => Path.GetRelativePath(folder, entry), entry => File.Exists(entry) ? FakeEngine.Sha256(File.ReadAllBytes(entry)) : "folder");
    }

    [Fact]
    public void ChangedNewAndDeletedFilesAreWrittenTheWayGitWritesThem()
    {
        var pristine = Folder("pristine", new Dictionary<string, string>
        {
            ["f.txt"] = "a\nb",
            ["old.txt"] = "z\n",
            ["empty.txt"] = "",
            ["same.txt"] = "same\n"
        });
        var engine = Folder("engine", new Dictionary<string, string>
        {
            ["f.txt"] = "a\nb\nc",
            ["new.txt"] = "x\ny\n",
            ["blank.txt"] = "",
            ["same.txt"] = "same\r\n"
        });

        var patch = SourcePatch.Create(pristine, engine, IgnoreRules.Default);

        Assert.Equal(
            "diff --git a/blank.txt b/blank.txt\nnew file mode 100644\n" +
            "diff --git a/empty.txt b/empty.txt\ndeleted file mode 100644\n" +
            "diff --git a/f.txt b/f.txt\n--- a/f.txt\n+++ b/f.txt\n@@ -1,2 +1,3 @@\n a\n-b\n\\ No newline at end of file\n+b\n+c\n\\ No newline at end of file\n" +
            "diff --git a/new.txt b/new.txt\nnew file mode 100644\n--- /dev/null\n+++ b/new.txt\n@@ -0,0 +1,2 @@\n+x\n+y\n" +
            "diff --git a/old.txt b/old.txt\ndeleted file mode 100644\n--- a/old.txt\n+++ /dev/null\n@@ -1 +0,0 @@\n-z\n", patch);
        Assert.Equal([
            new SourcePatchFile("blank.txt", SourcePatchChange.Added, 0, 0), new SourcePatchFile("empty.txt", SourcePatchChange.Deleted, 0, 0),
            new SourcePatchFile("f.txt", SourcePatchChange.Modified, 2, 1), new SourcePatchFile("new.txt", SourcePatchChange.Added, 2, 0),
            new SourcePatchFile("old.txt", SourcePatchChange.Deleted, 0, 1)
        ], SourcePatch.Summary(patch));

        SourcePatch.Apply(patch, pristine);

        Assert.Equal(Read(engine), Read(pristine));
        Assert.Equal("a\nb\nc", File.ReadAllText(Path.Combine(pristine, "f.txt")));
    }

    [Fact]
    public void HunksKeepThreeLinesOfContextAndJoinWhenTheyTouch()
    {
        var lines = Enumerable.Range(1, 30).Select(line => $"line {line}\n").ToList();
        var changed = lines.ToList();
        changed[4] = "five\n";
        changed[10] = "eleven\n";
        changed[25] = "twenty-six\n";
        var pristine = Folder("pristine", new Dictionary<string, string> { ["a.cpp"] = string.Concat(lines) });
        var engine = Folder("engine", new Dictionary<string, string> { ["a.cpp"] = string.Concat(changed) });

        var patch = SourcePatch.Create(pristine, engine, IgnoreRules.Default);

        // 5 and 11 are 5 lines apart, their contexts touch; 26 is a hunk of its own
        Assert.Equal(["@@ -2,13 +2,13 @@", "@@ -23,7 +23,7 @@"], patch.Split('\n').Where(line => line.StartsWith("@@")));
        SourcePatch.Apply(patch, pristine);
        Assert.Equal(string.Concat(changed), File.ReadAllText(Path.Combine(pristine, "a.cpp")));
    }

    [Fact]
    public void CrlfFilesGiveLfHunks()
    {
        var pristine = Folder("pristine", new Dictionary<string, string> { ["src/a.cpp"] = "int a;\nint b;\nint c;\n" });
        var engine = Folder("engine", new Dictionary<string, string> { ["src/a.cpp"] = "int a;\r\nint b = 2;\r\nint c;\r\n" });

        var patch = SourcePatch.Create(pristine, engine, IgnoreRules.Default);

        Assert.DoesNotContain('\r', patch);
        Assert.Contains("-int b;\n+int b = 2;\n", patch);
        SourcePatch.Apply(patch, pristine);
        Assert.Equal("int a;\nint b = 2;\nint c;\n", File.ReadAllText(Path.Combine(pristine, "src", "a.cpp")));
    }

    // The engine's sources as the decomp's .gitignore has them: what the split and the builds make, TT Lab's engine.json and a repository's .git
    [Fact]
    public void IgnoredFilesAndEngineJsonAreLeftOut()
    {
        var files = new Dictionary<string, string> { [".gitignore"] = FakeEngine.GitIgnore, ["src/a.cpp"] = "int a;\n" };
        var pristine = Folder("pristine", files);
        var engine = Folder("engine", files);
        foreach (var made in new[] { "SLES_525.68", "asm/a.s", "build/src/a.o", "build.ninja", "engine.json", ".git/config", "src/__pycache__/a.cpython-314.pyc",
                     "tools/a.pyc", ".vscode/settings.json", "include/include_asm.h", "local.json", ".cache/clangd/index", "src/a.cpp~" })
        {
            Write(engine, made, "\0made\n");
        }

        Assert.Equal(string.Empty, SourcePatch.Create(pristine, engine, IgnoreRules.Of(engine)));

        Write(engine, "src/b.cpp", "int b;\n");
        Assert.Equal(["src/b.cpp"], SourcePatch.Summary(SourcePatch.Create(pristine, engine, IgnoreRules.Of(engine))).Select(file => file.Path));
    }

    [Fact]
    public void BinaryAndNonUtf8FilesAreRefusedWithTheirPaths()
    {
        var pristine = Folder("pristine", new Dictionary<string, string> { ["src/a.cpp"] = "int a;\n" });
        var engine = Folder("engine", new Dictionary<string, string> { ["src/a.cpp"] = "int a;\n" });
        File.WriteAllBytes(Path.Combine(engine, "src", "data.bin"), [1, 0, 2]);

        var binary = Assert.Throws<SourcePatchException>(() => SourcePatch.Create(pristine, engine, IgnoreRules.Default));
        Assert.Equal("src/data.bin", binary.Path);
        Assert.Contains("binary", binary.Message);

        File.Delete(Path.Combine(engine, "src", "data.bin"));
        File.WriteAllBytes(Path.Combine(engine, "src", "a.cpp"), [(byte)'i', 0xC3, 0x28, (byte)'\n']);
        var latin = Assert.Throws<SourcePatchException>(() => SourcePatch.Create(pristine, engine, IgnoreRules.Default));
        Assert.Equal("src/a.cpp", latin.Path);
        Assert.Contains("UTF-8", latin.Message);

        // A file that didn't change has whatever name it has
        File.WriteAllText(Path.Combine(pristine, "notes é.txt"), "x\n");
        File.WriteAllText(Path.Combine(engine, "notes é.txt"), "x\n");
        File.WriteAllText(Path.Combine(engine, "src", "a.cpp"), "int a;\n");
        Assert.Equal(string.Empty, SourcePatch.Create(pristine, engine, IgnoreRules.Default));
        File.WriteAllText(Path.Combine(engine, "notes é.txt"), "y\n");
        Assert.Equal("notes é.txt", Assert.Throws<SourcePatchException>(() => SourcePatch.Create(pristine, engine, IgnoreRules.Default)).Path);
        File.WriteAllText(Path.Combine(engine, "notes é.txt"), "x\n");

        // A binary file that didn't change isn't read
        File.WriteAllBytes(Path.Combine(pristine, "logo.png"), [0x89, 0, 1]);
        File.WriteAllBytes(Path.Combine(engine, "logo.png"), [0x89, 0, 1]);
        File.WriteAllText(Path.Combine(engine, "src", "a.cpp"), "int a;\n");
        Assert.Equal(string.Empty, SourcePatch.Create(pristine, engine, IgnoreRules.Default));
    }

    // Strict: the context and removed lines where the hunk says, and nothing changes when any file doesn't apply
    [Fact]
    public void ApplyRefusesAChangedContextAndLeavesEveryFileUntouched()
    {
        var files = new Dictionary<string, string>
        {
            ["a.cpp"] = "1\n2\n3\n4\n5\n",
            ["b.cpp"] = "one\ntwo\nthree\n",
            ["gone.cpp"] = "bye\n"
        };
        var pristine = Folder("pristine", files);
        var engine = Folder("engine", files);
        Write(engine, "a.cpp", "1\n2\nthree\n4\n5\n");
        Write(engine, "b.cpp", "one\n2\nthree\n");
        Write(engine, "new/dir/c.cpp", "new\n");
        File.Delete(Path.Combine(engine, "gone.cpp"));
        var patch = SourcePatch.Create(pristine, engine, IgnoreRules.Default);
        var target = Folder("target", files);
        Write(target, "b.cpp", "one\ntwo\nTHREE\n");
        var before = Snapshot(target);

        var refused = Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(patch, target));

        Assert.Equal("b.cpp", refused.Path);
        Assert.Equal(before, Snapshot(target));

        // A file the patch adds that's there already, and one it changes that isn't, are refused too
        Write(target, "b.cpp", "one\ntwo\nthree\n");
        Write(target, "new/dir/c.cpp", "mine\n");
        Assert.Contains("there already", Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(patch, target)).Message);
        File.Delete(Path.Combine(target, "new", "dir", "c.cpp"));
        File.Delete(Path.Combine(target, "gone.cpp"));
        Assert.Contains("isn't there", Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(patch, target)).Message);
        Write(target, "gone.cpp", "bye\n");
        var whole = Snapshot(target);
        Assert.DoesNotContain(whole.Keys, entry => entry.EndsWith(".tt-lab-patch") || entry.EndsWith(".tt-lab-patch-old"));

        SourcePatch.Apply(patch, target);
        Assert.Equal(Read(engine), Read(target));
        Assert.False(File.Exists(Path.Combine(target, "gone.cpp")));
    }

    [Fact]
    public void ApplyRefusesPathsOutsideTheFolderAndIgnoredOnes()
    {
        var target = Folder("target", new Dictionary<string, string> { ["a.cpp"] = "a\n" });
        string Added(string path) => $"diff --git a/{path} b/{path}\nnew file mode 100644\n--- /dev/null\n+++ b/{path}\n@@ -0,0 +1 @@\n+x\n";

        Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(Added("../escape.cpp"), target));
        Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(Added("/etc/x"), target));
        Assert.Contains("ignored", Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(Added("engine.json"), target)).Message);
        Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(Added(".git/hooks/post-checkout"), target));
        Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(Added("build/x.o"), target, IgnoreRules.Parse(FakeEngine.GitIgnore)));
        Assert.Throws<SourcePatchException>(() => SourcePatch.Apply("diff --git a/a.cpp b/b.cpp\n", target));
        Assert.Throws<SourcePatchException>(() => SourcePatch.Apply("diff --git a/a.cpp b/a.cpp\nold mode 100644\nnew mode 100755\n", target));
        Assert.Throws<SourcePatchException>(() => SourcePatch.Apply("diff --git a/a.cpp b/a.cpp\n--- a/a.cpp\n+++ b/a.cpp\n@@ -1 +1 @@\n-a\n", target));
        Assert.Throws<SourcePatchException>(() => SourcePatch.Apply("garbage\n", target));

        // What Windows takes for another place or name is refused on every system: a drive (C:/Users/Public/x.bat went there on Windows), a
        // stream, its other refused characters, the dots and spaces it drops, .git's short name and TT Lab's own in another case
        foreach (var path in new[] { "C:/Users/Public/x.bat", "C:x", "a.cpp:stream", "x*.cpp", "x?.cpp", "x<y.cpp", "x>y.cpp", "x|y.cpp", "engine.json.",
                     ".git./config", ".git /config", "src/a.cpp ", "GIT~1/hooks/post-checkout", ".GIT/hooks/post-checkout", "Engine.JSON" })
        {
            Assert.Equal(path, Assert.Throws<SourcePatchException>(() => SourcePatch.Apply(Added(path), target)).Path);
        }

        // And what a system makes of a path that gets past that is held inside: a rooted path, which Combine gives as it is, and one going up
        Assert.Throws<SourcePatchException>(() => SourcePatch.TargetOf(target, Path.Combine(_root, "escape.cpp")));
        Assert.Throws<SourcePatchException>(() => SourcePatch.TargetOf(target, "../escape.cpp"));
        Assert.False(File.Exists(Path.Combine(_root, "escape.cpp")));
        Assert.Equal(["a.cpp"], Read(target).Keys);
    }

    // A patch made where the file system keeps the names Windows can't have (not on Windows) refuses them, so it applies on every system
    [Fact]
    public void CreateRefusesNamesWindowsCantHave()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var pristine = Folder("pristine", new Dictionary<string, string> { ["a.cpp"] = "a\n" });
        var engine = Folder("engine", new Dictionary<string, string> { ["a.cpp"] = "a\n" });
        foreach (var name in new[] { "src/b:c.cpp", "src/d.cpp.", "git~1/config" })
        {
            Write(engine, name, "x\n");
            Assert.Equal(name, Assert.Throws<SourcePatchException>(() => SourcePatch.Create(pristine, engine, IgnoreRules.Default)).Path);
            File.Delete(Path.Combine(engine, name));
        }

        Assert.Equal(string.Empty, SourcePatch.Create(pristine, engine, IgnoreRules.Default));
    }

    [Fact]
    public void TheSamePatchComesOfTheSameFolders()
    {
        var (pristine, engine) = RandomTrees(new Random(7), 0);

        var first = SourcePatch.Create(pristine, engine, IgnoreRules.Default);

        Assert.NotEmpty(first);
        Assert.Equal(first, SourcePatch.Create(pristine, engine, IgnoreRules.Default));
        var paths = SourcePatch.Summary(first).Select(file => file.Path).ToList();
        Assert.Equal(paths.Order(StringComparer.Ordinal), paths);
    }

    // Random line edits of made-up trees (a fixed seed): new, deleted and changed files, files without a last line end and CRLF files
    [Fact]
    public void RandomEditsGoThroughThePatch()
    {
        var random = new Random(2026);
        for (var round = 0; round < 12; round++)
        {
            var (pristine, engine) = RandomTrees(random, round);

            var patch = SourcePatch.Create(pristine, engine, IgnoreRules.Default);
            SourcePatch.Apply(patch, pristine);

            Assert.Equal(Read(engine), Read(pristine));
            Assert.Equal(string.Empty, SourcePatch.Create(pristine, engine, IgnoreRules.Default));
        }
    }

    // git applies TT Lab's patches as they are (when git is there to ask)
    [Fact]
    public void GitAppliesThePatches()
    {
        var (pristine, engine) = RandomTrees(new Random(11), 0);
        var patch = SourcePatch.Create(pristine, engine, IgnoreRules.Default);
        var patchFile = Path.Combine(_root, "engine.patch");
        File.WriteAllText(patchFile, patch);
        var info = new ProcessStartInfo("git") { WorkingDirectory = pristine, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "apply", "--whitespace=nowarn", patchFile })
        {
            info.ArgumentList.Add(argument);
        }

        Process? git;
        try
        {
            git = Process.Start(info);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No git on this system
            return;
        }

        var errors = git!.StandardError.ReadToEnd();
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, errors);
        Assert.Equal(Read(engine), Read(pristine));
    }

    [Fact]
    public void TheLineDiffIsMinimal()
    {
        var random = new Random(3);
        for (var round = 0; round < 400; round++)
        {
            var before = Enumerable.Range(0, random.Next(0, 25)).Select(_ => "abc"[random.Next(3)].ToString()).ToList();
            var after = Enumerable.Range(0, random.Next(0, 25)).Select(_ => "abc"[random.Next(3)].ToString()).ToList();

            var (removed, added) = LineDiff.Diff(before, after);

            var keptBefore = before.Where((_, i) => !removed[i]).ToList();
            var keptAfter = after.Where((_, i) => !added[i]).ToList();
            Assert.Equal(keptBefore, keptAfter);
            Assert.Equal(LongestCommonSubsequence(before, after), keptBefore.Count);
        }
    }

    // A rewrite of most of a file: thousands of differences, in linear memory
    [Fact]
    public void ARewriteOfMostOfAFileDiffs()
    {
        var before = Enumerable.Range(0, 4000).Select(i => $"old {i}\n").ToList();
        var after = Enumerable.Range(0, 4000).Select(i => i % 7 == 0 ? $"old {i}\n" : $"new {i}\n").ToList();

        var (removed, added) = LineDiff.Diff(before, after);

        Assert.Equal(4000 - 572, removed.Count(line => line));
        Assert.Equal(removed.Count(line => line), added.Count(line => line));
        Assert.All(Enumerable.Range(0, 4000).Where(i => i % 7 == 0), i => Assert.False(removed[i]));
    }

    private static int LongestCommonSubsequence(List<string> a, List<string> b)
    {
        var lengths = new int[a.Count + 1, b.Count + 1];
        for (var i = 1; i <= a.Count; i++)
        {
            for (var j = 1; j <= b.Count; j++)
            {
                lengths[i, j] = a[i - 1] == b[j - 1] ? lengths[i - 1, j - 1] + 1 : Math.Max(lengths[i - 1, j], lengths[i, j - 1]);
            }
        }

        return lengths[a.Count, b.Count];
    }

    private (string Pristine, string Engine) RandomTrees(Random random, int round)
    {
        var pristine = new Dictionary<string, string>();
        for (var file = 0; file < 8; file++)
        {
            var lines = Enumerable.Range(0, random.Next(0, 60)).Select(_ => $"line {random.Next(20)}").ToList();
            pristine[$"src/game/file{file}.cpp"] = Join(lines, random.Next(4) != 0);
        }

        var engine = new Dictionary<string, string>();
        foreach (var (path, text) in pristine)
        {
            switch (random.Next(6))
            {
                case 0:
                    // Deleted
                    break;
                case 1:
                    engine[path] = text;
                    break;
                default:
                {
                    var lines = text.Split('\n').Where(line => line.Length > 0).ToList();
                    for (var edit = random.Next(1, 6); edit > 0; edit--)
                    {
                        var at = random.Next(lines.Count + 1);
                        switch (random.Next(3))
                        {
                            case 0:
                                lines.Insert(at, $"added {random.Next(1000)}");
                                break;
                            case 1 when at < lines.Count:
                                lines.RemoveAt(at);
                                break;
                            default:
                                if (at < lines.Count)
                                {
                                    lines[at] = $"changed {random.Next(1000)}";
                                }

                                break;
                        }
                    }

                    var changed = Join(lines, random.Next(4) != 0);
                    engine[path] = random.Next(3) == 0 ? changed.Replace("\n", "\r\n") : changed;
                    break;
                }
            }
        }

        for (var file = random.Next(3); file > 0; file--)
        {
            engine[$"src/new{file}/added{random.Next(100)}.h"] = Join(Enumerable.Range(0, random.Next(0, 10)).Select(i => $"new {i}").ToList(), random.Next(2) == 0);
        }

        return (Folder($"pristine{round}", pristine), Folder($"engine{round}", engine));
    }

    private static string Join(List<string> lines, bool lastLineEnd)
    {
        var text = string.Join("\n", lines);
        return lines.Count > 0 && lastLineEnd ? text + "\n" : text;
    }
}

public sealed class IgnoreRulesTests
{
    private static readonly IgnoreRules Decomp = IgnoreRules.Parse(FakeEngine.GitIgnore);

    [Theory]
    [InlineData("SLES_525.68", false, true)]
    [InlineData("src/SLES_525.68", false, false)]
    [InlineData("asm", true, true)]
    [InlineData("asm/data/a.s", false, true)]
    [InlineData("src/asm/a.cpp", false, false)]
    [InlineData("build", false, false)]
    [InlineData("build/tt-lab/state.json", false, true)]
    [InlineData("build.ninja", false, true)]
    [InlineData("tools/__pycache__/x.pyc", false, true)]
    [InlineData("tools/x.pyc", false, true)]
    [InlineData("tools/x.pyx", false, false)]
    [InlineData("include/include_asm.h", false, true)]
    [InlineData("include/game/a.h", false, false)]
    [InlineData("src/.cache/clangd", false, true)]
    [InlineData("a.cpp~", false, true)]
    [InlineData(".vscode/settings.json", false, true)]
    [InlineData("engine.json", false, true)]
    [InlineData("src/engine.json", false, false)]
    [InlineData("Engine.JSON", false, true)]
    [InlineData("src/ENGINE.JSON", false, false)]
    [InlineData(".GIT/config", false, true)]
    [InlineData(".git", false, true)]
    [InlineData(".git/config", false, true)]
    [InlineData("sub/.git/config", false, true)]
    [InlineData("README.md", false, false)]
    [InlineData(".gitignore", false, false)]
    public void TheDecompsGitignoreIsRead(string path, bool isFolder, bool ignored)
    {
        Assert.Equal(ignored, Decomp.IsIgnored(path, isFolder));
    }

    [Fact]
    public void PatternsWorkTheWayGitsDo()
    {
        // An escaped space at the end of a pattern stays, the others go
        var rules = IgnoreRules.Parse(string.Join("\n", "# a comment", "*.o", "!keep.o", "logs/", "!logs/important.txt", "docs/**/*.tmp", "**/cache",
            "out/**", "\\#hash", "[!a]x.txt", "spaced\\ ", "trailing   ", "!engine.json"));

        Assert.True(rules.IsIgnored("src/a.o", false));
        // The file's patterns keep their case
        Assert.False(rules.IsIgnored("src/a.O", false));
        Assert.False(rules.IsIgnored("src/keep.o", false));
        // Nothing comes back out of an ignored folder
        Assert.True(rules.IsIgnored("logs/important.txt", false));
        Assert.False(rules.IsIgnored("logs", false));
        Assert.True(rules.IsIgnored("docs/a.tmp", false));
        Assert.True(rules.IsIgnored("docs/x/y/a.tmp", false));
        Assert.False(rules.IsIgnored("src/docs/a.tmp", false));
        Assert.True(rules.IsIgnored("cache", false));
        Assert.True(rules.IsIgnored("a/b/cache", true));
        Assert.True(rules.IsIgnored("out/a/b", false));
        Assert.False(rules.IsIgnored("out", true));
        Assert.True(rules.IsIgnored("#hash", false));
        Assert.True(rules.IsIgnored("bx.txt", false));
        Assert.False(rules.IsIgnored("ax.txt", false));
        Assert.False(rules.IsIgnored("b/x.txt", false));
        Assert.True(rules.IsIgnored("spaced ", false));
        Assert.True(rules.IsIgnored("trailing", false));
        // TT Lab's own can't be taken back in, and are in any case
        Assert.True(rules.IsIgnored("engine.json", false));
        Assert.True(rules.IsIgnored("ENGINE.json", false));
        Assert.True(IgnoreRules.Default.IsIgnored(".git/HEAD", false));
        Assert.False(IgnoreRules.Default.IsIgnored("src/a.cpp", false));
    }

    [Fact]
    public void AFolderWithoutAGitignoreHasTheDefaultRules()
    {
        var folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"ignore_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            Assert.False(IgnoreRules.Of(folder).IsIgnored("build/a.o", false));
            File.WriteAllText(Path.Combine(folder, ".gitignore"), "/build/\r\n");
            Assert.True(IgnoreRules.Of(folder).IsIgnored("build/a.o", false));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
