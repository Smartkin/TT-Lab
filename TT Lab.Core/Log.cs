using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.Util;

namespace TT_Lab;

/// <summary>
/// TT Lab's log: every line goes into the session's log file at once (the user's logs folder keeps the last 5 sessions) and, in TT Lab, into
/// the Log panel. A plugin's core part logs through its context (<see cref="Plugins.CorePluginContext.Log"/>), which names the plugin
/// </summary>
public static class Log
{
    private static StreamWriter? sessionWriter;
    private static readonly object SessionLock = new();
    private const int MaxSessionLogs = 5;

    /// <summary>
    /// What a line is
    /// </summary>
    public enum LogType
    {
        /// <summary>
        /// What happened, for the user
        /// </summary>
        Info,
        /// <summary>
        /// Something the user should know is wrong, which TT Lab works around
        /// </summary>
        Warning,
        /// <summary>
        /// Something that failed
        /// </summary>
        Error,
        /// <summary>
        /// For whoever reads the log file, never the Log panel
        /// </summary>
        Debug,
        /// <summary>
        /// Even more detail for the log file alone
        /// </summary>
        Trace
    }

    // Where a line is about: a file (an absolute path), its line and column (0 when it isn't known)
    internal readonly record struct SourceLocation(string File, int Line, int Column = 0);

    // Read on every access like the user's other folders, a session's log stays where it started
    internal static string LogsDirectory => UserFolders.Logs;

    internal static string? SessionLogPath { get; private set; }

    // Every line as the session log has it, of every type, raised on the thread that wrote it once it's in the file
    internal static event Action<string, LogType>? LineWritten;

    // Every line again with where it's about, none for most, raised after LineWritten: the Log panel opens a located one's file at its line
    internal static event Action<string, LogType, SourceLocation?>? EntryWritten;

    internal static event Action? Cleared;

    // Every program using the log keeps its sessions in the same folder, under a prefix of its own: starting one only lets go of the old
    // sessions of its prefix
    internal static void StartSession(string filePrefix = "session")
    {
        lock (SessionLock)
        {
            if (sessionWriter != null)
            {
                return;
            }

            var folder = LogsDirectory;
            try
            {
                Directory.CreateDirectory(folder);
                DeleteOldSessionLogs(folder, filePrefix);

                SessionLogPath = Path.Combine(folder, $"{filePrefix}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{Environment.ProcessId}.log");
                // Flushing every line hands it to the OS right away so the log survives the application crashing
                sessionWriter = new StreamWriter(new FileStream(SessionLogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                {
                    AutoFlush = true
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to create the session log in {folder}: {ex.Message}");
            }
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteToSessionLog(FormatLine("Crash", $"{args.ExceptionObject}"));
        TaskScheduler.UnobservedTaskException += (_, args) => WriteToSessionLog(FormatLine(LogType.Error.ToString(), $"Unobserved task exception: {args.Exception}"));
    }

    /// <summary>
    /// Writes a line, from any thread: into the session's log file at once, then to the Log panel (which takes lines in batches, at most
    /// every 100 ms)
    /// </summary>
    /// <param name="text">The line, the type and time put in front of it</param>
    /// <param name="type">What it is, <see cref="LogType.Info"/> by default</param>
    public static void WriteLine(string text, LogType type = LogType.Info) => Write(text, type, null);

    // A line about a place in a file (a compile error)
    internal static void WriteLine(string text, LogType type, SourceLocation location) => Write(text, type, location);

    private static void Write(string text, LogType type, SourceLocation? location)
    {
        var line = FormatLine(type.ToString(), text);
        WriteToSessionLog(line);
        LineWritten?.Invoke(line, type);
        EntryWritten?.Invoke(line, type, location);
    }

    // Where a line's text starts after the type and time FormatLine puts in front of it, 0 for a line of no such start
    internal static int TextStart(string line)
    {
        var type = line.StartsWith('[') ? line.IndexOf(']') : -1;
        var separator = type < 0 ? -1 : line.IndexOf(": ", type + 1, StringComparison.Ordinal);
        return separator < 0 ? 0 : separator + 2;
    }

    internal static void Clear()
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
}
