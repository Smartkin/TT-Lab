namespace TT_Lab.Converter.Tests;

// A twinpss made up as a script of this system: --help says what it has, --export writes the output and prints its progress, or does what the test
// wants of it instead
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

    // Fails on every video, saying why on stderr
    public static FakeTwinpss Failing(string folder) => Make(folder, true, """
        echo "twinpss: that isn't a video" >&2
        exit 1
        """, """
        echo twinpss: that isn't a video 1>&2
        exit /b 1
        """);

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

    private static FakeTwinpss Make(string folder, bool hasExport, string unix, string windows)
    {
        Directory.CreateDirectory(folder);
        var help = hasExport ? "usage --export in out" : "usage";
        if (OperatingSystem.IsWindows())
        {
            var batch = System.IO.Path.Combine(folder, "twinpss.cmd");
            File.WriteAllText(batch, $"@echo off\r\nif \"%1\"==\"--help\" (\r\necho {help}\r\nexit /b 0\r\n)\r\n{windows.ReplaceLineEndings("\r\n")}\r\n");
            return new FakeTwinpss(batch);
        }

        var script = System.IO.Path.Combine(folder, "twinpss");
        File.WriteAllText(script, $"#!/bin/sh\nif [ \"$1\" = \"--help\" ]; then\necho \"{help}\"\nexit 0\nfi\n{unix.ReplaceLineEndings("\n")}\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new FakeTwinpss(script);
    }
}
