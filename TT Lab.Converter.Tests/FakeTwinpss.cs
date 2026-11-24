namespace TT_Lab.Converter.Tests;

// A twinpss made up as a script of this system: --help says what it has, --export writes the output and prints its progress, or does what the test
// wants of it instead. What can't run or never answers does so whatever it's asked
public sealed class FakeTwinpss
{
    private FakeTwinpss(string path)
    {
        Path = path;
    }

    public string Path { get; }

    public static FakeTwinpss Working(string folder) => Make(folder, true, """
        echo progress 50
        cp "$2" "$3"
        echo progress 100
        exit 0
        """, """
        echo progress 50
        copy /y "%~2" "%~3" >nul
        echo progress 100
        exit /b 0
        """);

    // Fails on every video, saying why on stderr, each try leaving a line in the file next to it named after the video
    public static FakeTwinpss Failing(string folder) => Make(folder, true, """
        echo try >> "$0.$(basename "$2")"
        echo "twinpss: that isn't a video" >&2
        exit 1
        """, """
        echo try>>"%~f0.%~nx2"
        echo twinpss: that isn't a video 1>&2
        exit /b 1
        """);

    // Crashes on a video's first try, the way a process killed by a signal ends
    public static FakeTwinpss CrashingOnce(string folder) => Make(folder, true, """
        if [ ! -e "$0.$(basename "$2")" ]; then
            : > "$0.$(basename "$2")"
            exit 139
        fi
        cp "$2" "$3"
        exit 0
        """, """
        if not exist "%~f0.%~nx2" (
            type nul > "%~f0.%~nx2"
            exit /b 139
        )
        copy /y "%~2" "%~3" >nul
        exit /b 0
        """);

    // Crashes on every try, each leaving a line in the file next to it named after the video
    public static FakeTwinpss Crashing(string folder, string? says = null) => Make(folder, true, $$"""
        echo try >> "$0.$(basename "$2")"
        {{(says == null ? ":" : $"echo \"{says}\" >&2")}}
        exit 139
        """, $"""
        echo try>>"%~f0.%~nx2"
        {(says == null ? "rem" : $"echo {says} 1>&2")}
        exit /b 139
        """);

    // Writes a part of its output, then fails saying why, each try leaving a line in the file next to it named after the video
    public static FakeTwinpss Refusing(string folder) => Make(folder, true, """
        echo try >> "$0.$(basename "$2")"
        echo part > "$3"
        echo "twinpss: the disk is full" >&2
        exit 1
        """, """
        echo try>>"%~f0.%~nx2"
        echo part > "%~3"
        echo twinpss: the disk is full 1>&2
        exit /b 1
        """);

    // Says it finished and wrote nothing
    public static FakeTwinpss WritingNothing(string folder) => Make(folder, true, "exit 0", "exit /b 0");

    // Writes a part of its output and never ends, until it's killed
    public static FakeTwinpss Hanging(string folder) => Make(folder, true, """
        echo progress 1
        echo part > "$3"
        exec sleep 60
        """, """
        echo progress 1
        echo part > "%~3"
        ping -n 60 127.0.0.1 >nul
        """);

    // An older twinpss: --help doesn't name --export
    public static FakeTwinpss WithoutExport(string folder) => Make(folder, false, "exit 0", "exit /b 0");

    // Dies as it starts with the exit code, saying the lines on stderr, the way a process does whose libraries are missing
    public static FakeTwinpss DyingAtOnce(string folder, int exitCode, params string[] says) => Make(folder,
        string.Join('\n', says.Select(line => $"echo \"{line}\" >&2").Append($"exit {exitCode}")),
        string.Join('\n', says.Select(line => $"echo {line} 1>&2").Append($"exit /b {exitCode}")));

    // Prints the usage --export is in and fails
    public static FakeTwinpss FailingItsHelp(string folder) => Make(folder, """
        echo "usage --export in out"
        exit 2
        """, """
        echo usage --export in out
        exit /b 2
        """);

    // The first versions: nothing's read of the command line, its window stays open
    public static FakeTwinpss NotAnswering(string folder) => Make(folder, "exec sleep 60", "ping -n 60 127.0.0.1 >nul");

    private static FakeTwinpss Make(string folder, bool hasExport, string unix, string windows)
    {
        var help = hasExport ? "usage --export in out" : "usage";
        return Make(folder, $"if [ \"$1\" = \"--help\" ]; then\necho \"{help}\"\nexit 0\nfi\n{unix}", $"if \"%1\"==\"--help\" (\necho {help}\nexit /b 0\n)\n{windows}");
    }

    private static FakeTwinpss Make(string folder, string unix, string windows)
    {
        Directory.CreateDirectory(folder);
        if (OperatingSystem.IsWindows())
        {
            var batch = System.IO.Path.Combine(folder, "twinpss.cmd");
            File.WriteAllText(batch, $"@echo off\r\n{windows.ReplaceLineEndings("\r\n")}\r\n");
            return new FakeTwinpss(batch);
        }

        var script = System.IO.Path.Combine(folder, "twinpss");
        File.WriteAllText(script, $"#!/bin/sh\n{unix.ReplaceLineEndings("\n")}\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new FakeTwinpss(script);
    }
}
