using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Tools;

namespace TT_Lab.Converter.Converting;

// The game's videos (FMV's PSS files) as MP4 files through twinpss --export, a few at a time (x264 takes every core it gets), each written next to
// where it goes and moved there once whole. What keeps twinpss from running fails this step alone
internal static class VideoConverter
{
    public const string ToolVariable = "TT_LAB_TWINPSS";
    private const string VideosFolder = "FMV";
    private const string ExportSwitch = "--export";
    private const string ProgressPrefix = "progress ";
    // What twinpss ends with saying why, any other failure is the process dying
    private const int RefusedExitCode = 1;
    private const int MostTries = 3;
    private static readonly TimeSpan ProbeTime = TimeSpan.FromSeconds(10);

    // The twinpss a conversion runs: the one asked for, the environment's, else the one in tools/ next to the converter
    public static string? FindTool(string? given)
    {
        if (!string.IsNullOrWhiteSpace(given))
        {
            return given;
        }

        var variable = Environment.GetEnvironmentVariable(ToolVariable);
        return string.IsNullOrWhiteSpace(variable) ? ExternalTools.FindExecutable(DiscFileTool.Video) : variable;
    }

    // Why the tool can't convert, none when it can. The first versions never read their command line and open a window, which the wait ends, the later
    // ones without --export answer --help. A tool that fails at it couldn't run (a library it loads is missing), which tells nothing of its version
    public static async Task<string?> WhyNotAsync(string? tool, CancellationToken cancel = default, TimeSpan? probeTime = null)
    {
        if (tool == null)
        {
            return $"twinpss isn't there: {ExternalTools.ToolFolder(DiscFileTool.Video)} has none. --twinpss or {ToolVariable} names another";
        }

        if (!File.Exists(tool))
        {
            return $"{tool} isn't there";
        }

        try
        {
            using var process = Start(tool, ["--help"]);
            var read = process.StandardOutput.ReadToEndAsync(cancel);
            var lastError = ReadLastError(process);
            using var time = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            time.CancelAfter(probeTime ?? ProbeTime);
            try
            {
                await process.WaitForExitAsync(time.Token);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                Kill(process);
                return $"{tool} didn't answer --help, which versions without {ExportSwitch} don't";
            }
            finally
            {
                if (cancel.IsCancellationRequested)
                {
                    Kill(process);
                }
            }

            if ((await read).Contains(ExportSwitch, StringComparison.Ordinal))
            {
                return null;
            }

            return process.ExitCode == 0 ? $"{tool} is a version without {ExportSwitch}" : $"{tool} couldn't run: {lastError() ?? $"it ended with {ExitCodeOf(process)}"}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return $"{tool} couldn't be started: {exception.Message}";
        }
    }

    public static async Task<StepResult> RunAsync(string? discFolder, string? tool, OutputFolder output, IProgress<ConvertProgress>? progress, CancellationToken cancel)
    {
        var videos = VideosIn(discFolder);
        if (videos.Count == 0)
        {
            return new StepResult(OutputState.VideosStep, StepState.Skipped, "The game's files have no videos");
        }

        var found = FindTool(tool);
        if (await WhyNotAsync(found, cancel) is { } why)
        {
            Log.WriteLine($"The videos didn't convert: {why}", Log.LogType.Error);
            return new StepResult(OutputState.VideosStep, StepState.Failed, why);
        }

        var problems = new ConcurrentQueue<string>();
        var shares = new double[videos.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 3), CancellationToken = cancel };
        await Parallel.ForEachAsync(videos.Select((video, index) => (video, index)), options, async (video, token) =>
        {
            var (source, relative) = video.video;
            var file = $"{OutputFolder.VideoFolder}/{Path.ChangeExtension(relative, ".mp4")}";
            if (await ConvertAsync(found!, source, output, file, share => Report(shares, video.index, share, relative, progress), token) is { } failed)
            {
                problems.Enqueue($"{relative}: {failed}");
                Log.WriteLine($"{relative} didn't convert: {failed}", Log.LogType.Error);
            }
        });

        var summary = $"{videos.Count} videos";
        return problems.IsEmpty
            ? new StepResult(OutputState.VideosStep, StepState.Done, summary, videos.Count)
            : new StepResult(OutputState.VideosStep, StepState.Failed, $"{problems.Count} of the {summary} didn't convert", videos.Count - problems.Count, problems.ToList());
    }

    // Every video of the disc's files, with its path from FMV ('/' between its folders) in upper case like the discs have it, whatever case a folder
    // of the disc's files has them in: the port finds a video at one path wherever it was converted from
    private static List<(string Source, string Relative)> VideosIn(string? discFolder)
    {
        if (discFolder == null || !Directory.Exists(discFolder) ||
            Directory.EnumerateDirectories(discFolder).FirstOrDefault(folder => Path.GetFileName(folder).Equals(VideosFolder, StringComparison.OrdinalIgnoreCase)) is not { } folder)
        {
            return [];
        }

        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(file => ".pss".Equals(Path.GetExtension(file), StringComparison.OrdinalIgnoreCase))
            .Select(file => (file, Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/').ToUpperInvariant())).OrderBy(video => video.Item2, StringComparer.Ordinal).ToList();
    }

    private static void Report(double[] shares, int index, double share, string relative, IProgress<ConvertProgress>? progress)
    {
        shares[index] = share;
        progress?.Report(new ConvertProgress(ConvertStep.Videos, relative, shares.Sum() / shares.Length));
    }

    // Why the video didn't convert, none when it did. A twinpss that crashed gets another try, which encoding can on a computer stable otherwise: one that
    // refused the video says why and would say it again
    private static async Task<string?> ConvertAsync(string tool, string source, OutputFolder output, string file, Action<double> report, CancellationToken cancel)
    {
        for (var tries = 1; ; tries++)
        {
            var (failure, crashed) = await TryConvertAsync(tool, source, output, file, report, cancel);
            if (!crashed || tries == MostTries)
            {
                return failure;
            }

            Log.WriteLine($"{file}: {failure}, trying again", Log.LogType.Warning);
        }
    }

    private static async Task<(string? Failure, bool Crashed)> TryConvertAsync(string tool, string source, OutputFolder output, string file, Action<double> report, CancellationToken cancel)
    {
        string? partial = null;
        Process? process = null;
        try
        {
            var path = output.PathToWrite(file);
            partial = $"{path}.partial";
            process = Start(tool, [ExportSwitch, source, partial]);
            var lastError = ReadLastError(process);
            process.OutputDataReceived += (_, line) =>
            {
                if (line.Data != null && line.Data.StartsWith(ProgressPrefix, StringComparison.Ordinal) && int.TryParse(line.Data.AsSpan(ProgressPrefix.Length), out var percent))
                {
                    report(percent / 100.0);
                }
            };
            process.BeginOutputReadLine();
            await process.WaitForExitAsync(cancel);
            if (process.ExitCode != 0 || !File.Exists(partial))
            {
                return (lastError() ?? $"twinpss ended with {ExitCodeOf(process)}", process.ExitCode is not (0 or RefusedExitCode));
            }

            File.Move(partial, path, true);
            report(1);
            return (null, false);
        }
        catch (OperationCanceledException)
        {
            if (process != null)
            {
                Kill(process);
            }

            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (exception.Message, false);
        }
        finally
        {
            process?.Dispose();
            if (partial != null && File.Exists(partial))
            {
                File.Delete(partial);
            }
        }
    }

    // In its own folder like every twinstudio tool, without a window of its own
    private static Process Start(string tool, IEnumerable<string> arguments)
    {
        // Zips extracted by other tools lose the executable bit
        if (!OperatingSystem.IsWindows() && !File.GetUnixFileMode(tool).HasFlag(UnixFileMode.UserExecute))
        {
            File.SetUnixFileMode(tool, File.GetUnixFileMode(tool) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }

        var info = new ProcessStartInfo(tool)
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(tool)), UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info) ?? throw new IOException($"{tool} didn't start");
    }

    // Reads what the process says on its standard error: its last line once it ended, none when it said nothing
    private static Func<string?> ReadLastError(Process process)
    {
        string? last = null;
        process.ErrorDataReceived += (_, line) =>
        {
            if (!string.IsNullOrWhiteSpace(line.Data))
            {
                last = line.Data.Trim();
            }
        };
        process.BeginErrorReadLine();
        return () => last;
    }

    // Windows' own failures are known by their hex (0xC0000135, a library that isn't there)
    private static string ExitCodeOf(Process process) => process.ExitCode < 0 ? $"0x{process.ExitCode:X8}" : process.ExitCode.ToString();

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(true);
            process.WaitForExit(ProbeTime);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It ended meanwhile
        }
    }
}
