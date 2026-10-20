using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TT_Lab.Discs;
using TT_Lab.Project;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools.Engine;

// Project > Add Engine Sources: the pinned commit's tree (EngineTools.PristineTreeAsync) copied byte for byte into <project>/engine, engine.json
// written as Splitting, then the rest Finish does again after a failure or cancel: the disc's own SLES_525.68 copied in and checked, the
// decomp's split run (tools/split.py: make_splat, splat twice, fix_asm and configure.py), the editor files and the stamps written, and
// engine.json Complete last. Nothing of the game is downloaded. The folder is never renamed once it's split: build/splat.yaml and
// include/include_asm.h hold its absolute path
public static class EngineSetup
{
    // The split's lines the Log gets when it fails, the rest is in the session log
    private const int FailureLines = 20;

    public static async Task<EngineFolder> AddAsync(IProject project, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (EngineFolder.WhyNotAddable(project) is { } reason)
        {
            throw new EngineSetupException(reason);
        }

        progress?.Report("Looking for the engine's tools");
        var resolution = await EngineTools.ResolveAsync(cancellationToken);
        if (!resolution.IsReady)
        {
            throw new EngineToolsMissingException(resolution.Problems);
        }

        var (commit, treeSha256) = EngineTools.SourcesCommit();
        progress?.Report($"Getting the decomp's sources of {Short(commit)}");
        var pristine = await EngineTools.PristineTreeAsync(commit, treeSha256, cancellationToken);
        var folder = EngineFolder.Of(project);
        progress?.Report("Copying the sources into the project");
        Log.WriteLine($"Copying the decomp's {Short(commit)} from {pristine} into {folder.Root}");
        CopyTree(pristine, folder.Root, cancellationToken);

        var options = EngineTools.Options;
        var pin = options.Pins.FindCommit(commit);
        new EngineInfo
        {
            Repository = pin?.Repository ?? options.Pins.Decomp.Repository,
            BaseCommit = pin?.Commit ?? commit,
            BaseTreeSha256 = treeSha256 ?? EngineTools.TreeSha256(pristine),
            ContractVersion = pin?.ContractVersion ?? ContractVersionOf(folder),
            Release = DiscRelease.Ps2Pal101,
            RetailExecutable = RetailExecutables.Of(folder.DiscExecutable!) with { Name = RetailExecutables.PalName },
            Setup = EngineSetupState.Splitting
        }.Write(folder.InfoPath);
        return await FinishAsync(project, progress, cancellationToken);
    }

    // The split and what follows it, again after a failure or a cancel left the folder Splitting: the executable copied in again, split, the
    // editor files and stamps, Complete
    public static async Task<EngineFolder> FinishAsync(IProject project, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var folder = EngineFolder.Of(project);
        var info = folder.TryReadInfo(out var problem) ?? throw new EngineSetupException(problem!);
        if (info.Setup == EngineSetupState.Complete)
        {
            return folder;
        }

        if (EngineFolder.WhyNotPalDisc(project) is { } reason)
        {
            throw new EngineSetupException(reason);
        }

        progress?.Report($"Copying the disc's {RetailExecutables.PalName}");
        File.Delete(folder.RetailExecutablePath);
        folder.RestoreRetailExecutable();

        progress?.Report("Looking for the engine's tools");
        var toolset = await EngineEnvironment.ResolveAsync(folder, cancellationToken);
        progress?.Report("Splitting the game's executable into its asm (a few minutes)");
        await SplitAsync(folder, toolset, cancellationToken);

        WriteEditorFiles(folder);
        new EngineStamps { Split = EngineStamps.SplitStamp(folder, toolset), Configure = EngineStamps.ConfigureStamp(folder, toolset) }.Write(folder);
        (info with { Setup = EngineSetupState.Complete }).Write(folder.InfoPath);
        Log.WriteLine($"The project's engine sources are ready in {folder.Root}: Project > Open Engine Sources opens them");
        return folder;
    }

    // tools/split.py, its lines in the session log, its last ones in the Log when it fails
    internal static async Task SplitAsync(EngineFolder folder, EngineToolset toolset, CancellationToken cancellationToken)
    {
        Log.WriteLine("Splitting the game's executable (tools/split.py)...");
        EngineCommandResult result;
        try
        {
            result = await EngineProcesses.RunAsync(EngineEnvironment.Python(toolset, folder.Root, "tools/split.py"), cancellationToken,
                line => Log.WriteLine(line, Log.LogType.Debug));
        }
        catch (EngineProcessException exception)
        {
            throw new EngineSetupException($"The decomp's split couldn't be started: {exception.Message}", exception);
        }

        if (result.Succeeded)
        {
            return;
        }

        foreach (var line in result.Output.TakeLast(FailureLines))
        {
            Log.WriteLine(line, Log.LogType.Error);
        }

        throw new EngineSetupException($"The decomp's split failed (exit code {result.ExitCode}), its last lines are above");
    }

    // VS Code's preset of the folder, written only when missing: the decomp ignores /.vscode/, so they're never engine changes. clangd reads
    // build/compile_commands.json through the decomp's .clangd, Microsoft's C++ extension would fight it
    internal static void WriteEditorFiles(EngineFolder folder)
    {
        var vscode = Path.Combine(folder.Root, ".vscode");
        Directory.CreateDirectory(vscode);
        WriteIfMissing(Path.Combine(vscode, "extensions.json"), new JObject
        {
            ["recommendations"] = new JArray("llvm-vs-code-extensions.vscode-clangd"),
            ["unwantedRecommendations"] = new JArray("ms-vscode.cpptools")
        });
        WriteIfMissing(Path.Combine(vscode, "settings.json"), new JObject
        {
            ["files.eol"] = "\n",
            ["C_Cpp.intelliSenseEngine"] = "disabled"
        });
    }

    // Removes the engine folder, what an incomplete setup offers
    public static void Remove(IProject project)
    {
        var folder = EngineFolder.Of(project);
        if (folder.Exists)
        {
            Log.WriteLine($"Removing the engine sources in {folder.Root}");
            folder.Remove();
        }
    }

    private static void WriteIfMissing(string path, JObject json)
    {
        if (!File.Exists(path))
        {
            File.WriteAllText(path, json.ToString(Newtonsoft.Json.Formatting.Indented).Replace("\r\n", "\n") + "\n");
        }
    }

    // A copy of every file of the tree, the bytes as they are, made next to the destination and moved into place: nothing is left of one that
    // failed or was cancelled
    private static void CopyTree(string source, string destination, CancellationToken cancellationToken)
    {
        var copying = destination + ".tt-lab-adding";
        ToolFolders.DeleteTree(copying);
        try
        {
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = Path.Combine(copying, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            Directory.CreateDirectory(copying);
            Directory.Move(copying, destination);
        }
        catch
        {
            ToolFolders.DeleteTree(copying);
            throw;
        }
    }

    // A commit TT Lab has no pin of keeps its contract's version in src/main.cpp (g_TtLabDevVersion = N), what update_pins.py reads too
    private static int ContractVersionOf(EngineFolder folder)
    {
        var main = Path.Combine(folder.Root, "src", "main.cpp");
        var match = File.Exists(main) ? Regex.Match(File.ReadAllText(main), @"g_TtLabDevVersion\s*=\s*(\d+)") : Match.Empty;
        return match.Success ? int.Parse(match.Groups[1].Value) : 1;
    }

    private static string Short(string commit) => commit[..Math.Min(12, commit.Length)];
}
