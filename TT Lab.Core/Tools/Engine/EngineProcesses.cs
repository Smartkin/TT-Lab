using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive.Disposables;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Tools.Engine;

// A program the engine's tools run: its file, arguments (each one argument, spaces and all), folder, and the variables set over TT Lab's own
// environment (a null value takes the variable out)
internal sealed record EngineCommand(string FileName, IReadOnlyList<string> Arguments)
{
    public string? WorkingDirectory { get; init; }

    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();

    public override string ToString() => string.Join(' ', new[] { FileName }.Concat(Arguments).Select(Quote));

    private static string Quote(string argument) => argument.Length > 0 && !argument.Any(char.IsWhiteSpace) && !argument.Contains('"') ? argument : $"\"{argument}\"";
}

// What a program printed (its output and errors as they came, a line each) and its exit code
internal sealed record EngineCommandResult(int ExitCode, IReadOnlyList<string> Output)
{
    public bool Succeeded => ExitCode == 0;

    // The last lines it printed, what a failure is told with
    public string Tail(int lines = 20) => string.Join(Environment.NewLine, Output.TakeLast(lines));
}

// A program started for the engine: its exit waited for (killing it with everything it started when the wait is cancelled) or it killed
internal interface IEngineProcess : IDisposable
{
    Task<int> WaitForExitAsync(CancellationToken cancellationToken);

    void Kill();
}

// A program that couldn't be started (not there, not runnable)
internal sealed class EngineProcessException : Exception
{
    public EngineProcessException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

// Where the engine's tools start programs: the system's processes, their output read as UTF-8 a line at a time (output and errors handed to
// the same callback, which two threads may call at once), standard input closed. The seam tests start fakes through (FakeEngine), kept per
// async flow so tests running at once each have their own
internal static class EngineProcesses
{
    private static readonly AsyncLocal<Func<EngineCommand, Action<string>, IEngineProcess>?> Starter = new();

    internal static IDisposable Use(Func<EngineCommand, Action<string>, IEngineProcess> starter)
    {
        var before = Starter.Value;
        Starter.Value = starter;
        return Disposable.Create(() => Starter.Value = before);
    }

    public static IEngineProcess Start(EngineCommand command, Action<string> onLine)
    {
        return Starter.Value is { } starter ? starter(command, onLine) : new SystemProcess(command, onLine);
    }

    // A program of the system whatever the seam has: the tests' fakes running a real one to kill
    internal static IEngineProcess StartSystem(EngineCommand command, Action<string> onLine) => new SystemProcess(command, onLine);

    // Runs the program to its end, its lines kept (and handed on as they come)
    public static async Task<EngineCommandResult> RunAsync(EngineCommand command, CancellationToken cancellationToken, Action<string>? onLine = null)
    {
        var lines = new List<string>();
        using var process = Start(command, line =>
        {
            lock (lines)
            {
                lines.Add(line);
            }

            onLine?.Invoke(line);
        });
        var exitCode = await process.WaitForExitAsync(cancellationToken);
        lock (lines)
        {
            return new EngineCommandResult(exitCode, [.. lines]);
        }
    }

    private sealed class SystemProcess : IEngineProcess
    {
        private readonly Process _process;

        public SystemProcess(EngineCommand command, Action<string> onLine)
        {
            var info = new ProcessStartInfo(command.FileName)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = command.WorkingDirectory ?? string.Empty
            };
            foreach (var argument in command.Arguments)
            {
                info.ArgumentList.Add(argument);
            }

            foreach (var (name, value) in command.Environment)
            {
                if (value == null)
                {
                    info.Environment.Remove(name);
                }
                else
                {
                    info.Environment[name] = value;
                }
            }

            _process = new Process { StartInfo = info };
            _process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null)
                {
                    onLine(e.Data);
                }
            };
            _process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                {
                    onLine(e.Data);
                }
            };
            try
            {
                _process.Start();
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                _process.Dispose();
                throw new EngineProcessException($"{command.FileName} couldn't be started: {exception.Message}", exception);
            }

            _process.StandardInput.Close();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            try
            {
                // Waits for the output to be read to its end too
                await _process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Kill();
                throw;
            }

            return _process.ExitCode;
        }

        public void Kill()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(true);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // Gone by itself meanwhile
            }
        }

        public void Dispose()
        {
            _process.Dispose();
        }
    }
}
