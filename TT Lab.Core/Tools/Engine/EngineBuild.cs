using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Util;

namespace TT_Lab.Tools.Engine;

// Which executable a build makes: the normal one (build/SLES_525.68.elf, Build ISO's) or the development build (TT_LAB_DEV,
// build/tt-lab-dev/SLES_525.68.elf, Play's)
internal enum EngineTarget
{
    Normal,
    Development
}

// How a build went: the executable and its SHA-256 when it built, the errors and warnings it logged, how long it took, whether it was
// cancelled
internal sealed record EngineBuildResult(bool Succeeded, string? ExecutablePath, string? Sha256, int Errors, int Warnings, TimeSpan Took, bool Cancelled);

// Builds a project's engine sources (the decomp design's 3): one build of a folder at a time (a lock file in its state folder, a second build
// waiting for the first), the tools resolved and the retail executable checked, the split or configure.py run again when what they read
// changed (EngineStamps), then tools/build.py [--tt-lab-dev] -k 0 -j<N> through the scrubbed environment. Every line goes to the session log,
// what the build said to the Log as entries located in their files (EngineOutput), and a summary ends it. Build > Cancel Engine Build kills
// what runs (CancelAll), a cancelled build is a result, never an exception
internal static class EngineBuild
{
    private const string LockFileName = "build.lock";
    // Each cc1plus takes a few hundred MB
    private const double MegabytesPerJob = 400;

    private static readonly HashSet<CancellationTokenSource> Running = [];

    // A build started or ended: Build > Cancel Engine Build is only offered while one runs
    public static event Action? RunningChanged;

    public static bool IsRunning
    {
        get
        {
            lock (Running)
            {
                return Running.Count > 0;
            }
        }
    }

    // Kills the builds running now (their processes and everything they started)
    public static void CancelAll()
    {
        List<CancellationTokenSource> running;
        lock (Running)
        {
            running = [.. Running];
        }

        foreach (var build in running)
        {
            try
            {
                build.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ended meanwhile
            }
        }
    }

    // How many compiles at once: no more than the processors, and the build's memory budget's share of each
    public static int Jobs(double budgetMegabytes) => Math.Min(Environment.ProcessorCount, Math.Max(1, (int)(budgetMegabytes / MegabytesPerJob)));

    public static async Task<EngineBuildResult> RunAsync(EngineFolder folder, EngineTarget target, CancellationToken cancellationToken = default,
        IProgress<string>? progress = null)
    {
        var watch = Stopwatch.StartNew();
        var name = target == EngineTarget.Development ? "the engine (development build)" : "the engine";
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Track(cancel, true);
        try
        {
            if (folder.TryReadInfo(out var problem) is not { Setup: EngineSetupState.Complete })
            {
                return Failed(watch, problem ?? "Adding the project's engine sources didn't finish: Project > Finish Adding Engine Sources... finishes it");
            }

            Directory.CreateDirectory(folder.StateFolder);
            using var held = await LockAsync(folder, cancel.Token).ConfigureAwait(false);
            EngineToolset toolset;
            try
            {
                toolset = await EngineEnvironment.ResolveAsync(folder, cancel.Token).ConfigureAwait(false);
            }
            catch (EngineToolsMissingException exception)
            {
                foreach (var missing in exception.Problems)
                {
                    Log.WriteLine(missing, Log.LogType.Error);
                }

                return Failed(watch, $"{name} can't be built without its tools");
            }

            folder.RestoreRetailExecutable();
            if (await PrepareAsync(folder, toolset, cancel.Token, progress).ConfigureAwait(false) is { } failed)
            {
                return failed with { Took = watch.Elapsed };
            }

            Log.WriteLine($"Building {name}...");
            progress?.Report($"Building {name}");
            var jobs = Jobs(Preferences.GetPreference<double>(Preferences.BuildMemoryBudget));
            List<string> arguments = ["tools/build.py", .. target == EngineTarget.Development ? new[] { "--tt-lab-dev" } : [], "-k", "0", $"-j{jobs}"];
            var result = await EngineProcesses.RunAsync(EngineEnvironment.Python(toolset, folder.Root, [.. arguments]), cancel.Token, line =>
            {
                Log.WriteLine(line, Log.LogType.Debug);
                if (EngineOutput.TryReadProgress(line, out var done, out var total))
                {
                    progress?.Report($"Building {name} ({done}/{total})");
                }
            }).ConfigureAwait(false);
            var (errors, warnings) = Report(folder, result);
            var executable = folder.ExecutablePath(target);
            if (result.Succeeded && File.Exists(executable))
            {
                Log.WriteLine($"Built {name} in {watch.Elapsed.TotalSeconds:F0} s" + (warnings > 0 ? $", {Count(warnings, "warning")}" : string.Empty));
                return new EngineBuildResult(true, executable, Sha256Of(executable), errors, warnings, watch.Elapsed, false);
            }

            Log.WriteLine($"{Capitalized(name)} didn't build: {Count(Math.Max(errors, 1), "error")}, {Count(warnings, "warning")}", Log.LogType.Error);
            return new EngineBuildResult(false, null, null, Math.Max(errors, 1), warnings, watch.Elapsed, false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Log.WriteLine($"Building {name} was cancelled", Log.LogType.Warning);
            return new EngineBuildResult(false, null, null, 0, 0, watch.Elapsed, true);
        }
        catch (Exception exception) when (exception is EngineSetupException or EngineProcessException or IOException or UnauthorizedAccessException)
        {
            return Failed(watch, exception.Message);
        }
        finally
        {
            Track(cancel, false);
        }
    }

    // Waits for another build of the folder (Build ISO and Play at once, another TT Lab), saying so
    private static async Task<FileLock> LockAsync(EngineFolder folder, CancellationToken cancellationToken)
    {
        var path = Path.Combine(folder.StateFolder, LockFileName);
        if (FileLock.TryAcquire(path) is { } held)
        {
            return held;
        }

        Log.WriteLine("Another build of the engine is running, this one waits for it");
        return await FileLock.AcquireAsync(path, Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
    }

    // The split again when what it reads changed, configure.py when what it lists or writes into build.ninja did: none when the folder's
    // ready for ninja, the failed result otherwise (what failed is logged)
    private static async Task<EngineBuildResult?> PrepareAsync(EngineFolder folder, EngineToolset toolset, CancellationToken cancellationToken,
        IProgress<string>? progress)
    {
        var stamps = EngineStamps.Read(folder);
        var split = EngineStamps.SplitStamp(folder, toolset);
        if (stamps.Split != split || !Directory.Exists(Path.Combine(folder.Root, "asm")))
        {
            Log.WriteLine("What the engine's split reads changed (symbol_addrs.txt, splat.yaml, the split's scripts or the executable): it's split again");
            progress?.Report("Splitting the game's executable into its asm (a few minutes)");
            await EngineSetup.SplitAsync(folder, toolset, cancellationToken).ConfigureAwait(false);
            new EngineStamps { Split = split, Configure = EngineStamps.ConfigureStamp(folder, toolset) }.Write(folder);
            return null;
        }

        if (stamps.Configure == EngineStamps.ConfigureStamp(folder, toolset))
        {
            return null;
        }

        Log.WriteLine("The engine's sources or tools changed where configure.py looks (sources added or removed, paths, the folder moved): it's configured again");
        progress?.Report("Configuring the engine's build");
        var result = await EngineProcesses.RunAsync(EngineEnvironment.Python(toolset, folder.Root, "configure.py"), cancellationToken,
            line => Log.WriteLine(line, Log.LogType.Debug)).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            var (errors, warnings) = Report(folder, result);
            Log.WriteLine($"The engine's build couldn't be configured (configure.py's exit code {result.ExitCode})", Log.LogType.Error);
            return new EngineBuildResult(false, null, null, Math.Max(errors, 1), warnings, TimeSpan.Zero, false);
        }

        (stamps with { Configure = EngineStamps.ConfigureStamp(folder, toolset) }).Write(folder);
        return null;
    }

    // What the output said as Log entries, each located in its file (the linker's of an object at the object's source), its notes after it;
    // errors and warnings counted, ninja's own lines only when nothing else says why. A run that failed without a line Parse knows (a script's
    // SystemExit) has its last line as the error
    internal static (int Errors, int Warnings) Report(EngineFolder folder, EngineCommandResult result)
    {
        var diagnostics = EngineOutput.Parse(result.Output);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var errors = 0;
        var ninjaErrors = 0;
        var warnings = 0;
        foreach (var parsed in diagnostics)
        {
            var diagnostic = parsed is { File: null, Object: { } objectFile } && SourceOf(folder, objectFile) is { } source ? parsed with { File = source } : parsed;
            var text = TextOf(folder, diagnostic, string.Empty);
            if (!seen.Add(text))
            {
                continue;
            }

            Write(folder, diagnostic, text);
            foreach (var note in diagnostic.Notes)
            {
                Write(folder, note, TextOf(folder, note, "  "));
            }

            switch (diagnostic.Kind)
            {
                case EngineDiagnosticKind.Error when diagnostic.Source == EngineDiagnosticSource.Ninja:
                    ninjaErrors++;
                    break;
                case EngineDiagnosticKind.Error:
                    errors++;
                    break;
                case EngineDiagnosticKind.Warning:
                    warnings++;
                    break;
            }
        }

        if (!result.Succeeded && errors == 0 && ninjaErrors == 0 && EngineOutput.LastWords(result.Output) is { } last)
        {
            Log.WriteLine(last, Log.LogType.Error);
            errors++;
        }

        return (errors > 0 ? errors : ninjaErrors, warnings);
    }

    private static void Write(EngineFolder folder, EngineDiagnostic diagnostic, string text)
    {
        var type = diagnostic.Kind switch
        {
            EngineDiagnosticKind.Error => Log.LogType.Error,
            EngineDiagnosticKind.Warning => Log.LogType.Warning,
            _ => Log.LogType.Info
        };
        if (diagnostic.File is { Length: > 0 } file)
        {
            Log.WriteLine(text, type, new Log.SourceLocation(FullPathOf(folder, file), diagnostic.Line, diagnostic.Column));
            return;
        }

        Log.WriteLine(text, type);
    }

    // engine/src/game/foo.cpp:12:5: error: ..., the path from the project's folder
    private static string TextOf(EngineFolder folder, EngineDiagnostic diagnostic, string indent)
    {
        var word = diagnostic.Kind switch
        {
            EngineDiagnosticKind.Error when diagnostic.Message.StartsWith("fatal error: ", StringComparison.Ordinal) => string.Empty,
            EngineDiagnosticKind.Error => "error: ",
            EngineDiagnosticKind.Warning => "warning: ",
            _ => "note: "
        };
        if (diagnostic.File is not { Length: > 0 } file)
        {
            var tool = diagnostic.Source switch
            {
                EngineDiagnosticSource.Ninja => "ninja: ",
                EngineDiagnosticSource.Linker => "ld: ",
                _ => string.Empty
            };
            return indent + tool + (diagnostic.Object is { } objectFile ? $"{objectFile}: " : string.Empty) + diagnostic.Message;
        }

        var place = Shown(folder, FullPathOf(folder, file));
        if (diagnostic.Line > 0)
        {
            place += $":{diagnostic.Line}" + (diagnostic.Column > 0 ? $":{diagnostic.Column}" : string.Empty);
        }

        return $"{indent}{place}: {word}{diagnostic.Message}";
    }

    // The engine folder's source an object of its build was compiled from: the file its path less ".o" ends with (build/src/game/e.cpp.o and
    // the development build's build/tt-lab-dev/src/game/e.cpp.o are src/game/e.cpp), none for a library's member
    internal static string? SourceOf(EngineFolder folder, string objectFile)
    {
        var stem = objectFile.EndsWith(".o", StringComparison.Ordinal) ? objectFile[..^2] : objectFile.EndsWith(".obj", StringComparison.Ordinal) ? objectFile[..^4] : null;
        if (stem == null)
        {
            return null;
        }

        var parts = stem.Split('/', '\\');
        // Its folders from the last that can't be one of the engine folder's (a drive, "..")
        var first = Array.FindLastIndex(parts, part => part.Length == 0 || part is "." or ".." || part.Contains(':')) + 1;
        for (var start = first; start < parts.Length; start++)
        {
            var candidate = Path.Combine([folder.Root, .. parts[start..]]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    // GCC prints the paths it's given, relative to the engine folder where ninja runs it
    private static string FullPathOf(EngineFolder folder, string file)
    {
        try
        {
            return Path.GetFullPath(Path.IsPathRooted(file) ? file : Path.Combine(folder.Root, file));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return file;
        }
    }

    private static string Shown(EngineFolder folder, string fullPath)
    {
        var project = Path.GetDirectoryName(folder.Root);
        if (project == null)
        {
            return fullPath;
        }

        var relative = Path.GetRelativePath(project, fullPath);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? fullPath : relative.Replace('\\', '/');
    }

    private static EngineBuildResult Failed(Stopwatch watch, string reason)
    {
        Log.WriteLine(reason, Log.LogType.Error);
        return new EngineBuildResult(false, null, null, 1, 0, watch.Elapsed, false);
    }

    private static void Track(CancellationTokenSource build, bool running)
    {
        lock (Running)
        {
            if (running)
            {
                Running.Add(build);
            }
            else
            {
                Running.Remove(build);
            }
        }

        RunningChanged?.Invoke();
    }

    private static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";

    private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
