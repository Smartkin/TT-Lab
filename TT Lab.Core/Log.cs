using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace TT_Lab;

public static class Log
{
    private static StreamWriter? sessionWriter;
    private static readonly object SessionLock = new();
    private const int MaxSessionLogs = 5;

    public enum LogType
    {
        Info,
        Warning,
        Error,
        Debug,
        Trace
    }

    public static string LogsDirectory { get; } = GetLogsDirectory();

    public static string? SessionLogPath { get; private set; }

    // Every line as the session log has it, of every type, raised on the thread that wrote it once it's in the file
    public static event Action<string, LogType>? LineWritten;

    public static event Action? Cleared;

    // Every program using the log keeps its sessions in the same folder, under a prefix of its own: starting one only lets go of the old
    // sessions of its prefix
    public static void StartSession(string filePrefix = "session")
    {
        lock (SessionLock)
        {
            if (sessionWriter != null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(LogsDirectory);
                DeleteOldSessionLogs(LogsDirectory, filePrefix);

                SessionLogPath = Path.Combine(LogsDirectory, $"{filePrefix}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{Environment.ProcessId}.log");
                // Flushing every line hands it to the OS right away so the log survives the application crashing
                sessionWriter = new StreamWriter(new FileStream(SessionLogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                {
                    AutoFlush = true
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to create the session log in {LogsDirectory}: {ex.Message}");
            }
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteToSessionLog(FormatLine("Crash", $"{args.ExceptionObject}"));
        TaskScheduler.UnobservedTaskException += (_, args) => WriteToSessionLog(FormatLine(LogType.Error.ToString(), $"Unobserved task exception: {args.Exception}"));
    }

    public static void WriteLine(string text, LogType type = LogType.Info)
    {
        var line = FormatLine(type.ToString(), text);
        WriteToSessionLog(line);
        LineWritten?.Invoke(line, type);
    }

    public static void Clear()
    {
        Cleared?.Invoke();
    }

    private static string FormatLine(string type, string text)
    {
        return $"[{type}]" + DateTime.Now + ": " + text;
    }

    private static void WriteToSessionLog(string line)
    {
        lock (SessionLock)
        {
            try
            {
                sessionWriter?.WriteLine(line);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to write to the session log: {ex.Message}");
            }
        }
    }

    internal static void DeleteOldSessionLogs(string folder, string prefix)
    {
        // Timestamped names sort chronologically, keep room for the session being started
        var oldSessions = new DirectoryInfo(folder).GetFiles($"{prefix}_*.log")
            .OrderByDescending(file => file.Name, StringComparer.Ordinal)
            .Skip(MaxSessionLogs - 1);
        foreach (var session in oldSessions)
        {
            try
            {
                session.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Most likely still in use by another running instance
            }
        }
    }

    private static string GetLogsDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TT Lab", "Logs");
        }

        var stateHome = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (string.IsNullOrEmpty(stateHome))
        {
            stateHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
        }

        return Path.Combine(stateHome, "tt-lab", "logs");
    }
}
