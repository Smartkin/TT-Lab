using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TT_Lab.Util;

namespace TT_Lab.Tools.Engine;

// The code editor engine sources are edited in (Q18: the modder's own, Preferences > Engine, VS Code by default): Project > Open Engine Sources
// opens the engine folder in it and the Log's located entries their file at their line. Each preset has a command line for a folder and one for
// a file at a line, the user's own (Custom) are the preferences' CodeEditorFolderCommand and CodeEditorFileCommand. A command line is split
// into its arguments first (CommandLineArguments) and {folder}, {file}, {line} and {column} put into each after, so a path with spaces stays
// one argument; its first argument is the program, which the presets find where their editor installs itself
internal static class CodeEditorLauncher
{
    public const string VsCode = "VS Code";
    public const string VsCodium = "VSCodium";
    public const string CLion = "CLion";
    public const string Kate = "Kate";
    public const string Custom = "Custom";

    // A preset: its command lines (the first word the program), the names it has on the PATH, the folders of its installs (under the local
    // application data folder or Program Files, on Windows), its Snap's name and its Flatpak
    internal sealed record Preset(string Name, string FolderCommand, string FileCommand, IReadOnlyList<string> LinuxNames, IReadOnlyList<string> WindowsNames,
        IReadOnlyList<string> WindowsInstalls, string? Snap = null, string? FlatpakId = null);

    public static IReadOnlyList<Preset> Presets { get; } =
    [
        new(VsCode, "code {folder}", "code {folder} --goto {file}:{line}:{column}", ["code"], ["code.cmd"],
            [@"Programs\Microsoft VS Code\Code.exe", @"Microsoft VS Code\Code.exe"], "code", "com.visualstudio.code"),
        new(VsCodium, "codium {folder}", "codium {folder} --goto {file}:{line}:{column}", ["codium"], ["codium.cmd"],
            [@"Programs\VSCodium\VSCodium.exe", @"VSCodium\VSCodium.exe"], "codium", "com.vscodium.codium"),
        new(CLion, "clion {folder}", "clion --line {line} --column {column} {file}", ["clion", "clion.sh"], ["clion.cmd", "clion64.exe"], [], "clion"),
        new(Kate, "kate {folder}", "kate --line {line} --column {column} {file}", ["kate"], ["kate.exe"], [@"Kate\bin\kate.exe"], null, "org.kde.kate"),
        new(Custom, string.Empty, string.Empty, [], [], [])
    ];

    // Where the programs are looked for, tests give folders of their own
    internal sealed record Places(string PathVariable, string LocalAppData, IReadOnlyList<string> ProgramFolders, string Home, bool IsWindows, bool IsLinux,
        string SnapBin = "/snap/bin")
    {
        public static Places OfThisSystem()
        {
            var programs = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(Environment.GetFolderPath).Where(folder => !string.IsNullOrEmpty(folder)).ToList();
            return new Places(Environment.GetEnvironmentVariable("PATH") ?? string.Empty, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                programs, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), OperatingSystem.IsWindows(), OperatingSystem.IsLinux());
        }
    }

    // How the editor is started: its executable (through cmd.exe for a .cmd or .bat), or its Flatpak
    internal sealed record EditorProgram(string? Executable, string? FlatpakId)
    {
        public bool ThroughCmd => Executable != null && Path.GetExtension(Executable).ToLowerInvariant() is ".cmd" or ".bat";

        public override string ToString() => Executable ?? $"its Flatpak {FlatpakId}";
    }

    // Starts a process, tests keep what it'd start
    internal static Func<ProcessStartInfo, bool> Start { get; set; } = info =>
    {
        using var process = Process.Start(info);
        return process != null;
    };

    internal static Func<Places> PlacesOfSystem { get; set; } = Places.OfThisSystem;

    // The preferences' preset, VS Code's when it names none of them
    public static Preset Current
    {
        get
        {
            var name = Preferences.GetPreference<string>(UiPreferences.CodeEditor);
            return Presets.FirstOrDefault(preset => preset.Name == name) ?? Presets[0];
        }
    }

    public static (string Folder, string File) CommandsOf(Preset preset)
    {
        return preset.Name == Custom
            ? (Preferences.GetPreference<string>(UiPreferences.CodeEditorFolderCommand), Preferences.GetPreference<string>(UiPreferences.CodeEditorFileCommand))
            : (preset.FolderCommand, preset.FileCommand);
    }

    // The command line's arguments with the placeholders put in: split first, so what's put in stays inside its argument
    public static List<string> Expand(string commandLine, string folder, string? file = null, int line = 1, int column = 1)
    {
        var values = new Dictionary<string, string>
        {
            ["{folder}"] = folder,
            ["{file}"] = file ?? folder,
            ["{line}"] = Math.Max(line, 1).ToString(CultureInfo.InvariantCulture),
            ["{column}"] = Math.Max(column, 1).ToString(CultureInfo.InvariantCulture)
        };
        return CommandLineArguments.Split(commandLine)
            .Select(argument => Regex.Replace(argument, @"\{(folder|file|line|column)\}", match => values[match.Value]))
            .ToList();
    }

    // Opens the folder in the editor, false with a warning naming the preference when it can't
    public static bool OpenFolder(string folder)
    {
        var preset = Current;
        return Launch(preset, CommandsOf(preset).Folder, folder, null, 1, 1);
    }

    // Opens the file at the line and column in the editor, with the folder it's in for the editors that open folders (the engine folder for
    // what's in it, else the file's own)
    public static bool OpenFile(string file, int line, int column, string? folder = null)
    {
        var preset = Current;
        return Launch(preset, CommandsOf(preset).File, folder ?? Path.GetDirectoryName(file) ?? file, file, line, column);
    }

    // What Preferences > Engine says of the preset's program
    public static string FoundText(Preset preset)
    {
        var places = PlacesOfSystem();
        var commands = CommandsOf(preset);
        if (preset.Name == Custom && string.IsNullOrWhiteSpace(commands.Folder) && string.IsNullOrWhiteSpace(commands.File))
        {
            return "Your editor's command lines go below, {folder}, {file}, {line} and {column} put into them";
        }

        var program = Find(preset, CommandLineArguments.Split(commands.Folder).FirstOrDefault() ?? string.Empty, places);
        return program == null ? $"{preset.Name} wasn't found: install it, or pick another editor" : $"Found: {program}";
    }

    private static bool Launch(Preset preset, string commandLine, string folder, string? file, int line, int column)
    {
        var arguments = Expand(commandLine, folder, file, line, column);
        if (arguments.Count == 0)
        {
            Log.WriteLine($"Preferences > Engine has no command line for {(file == null ? "opening a folder" : "opening a file")} in your code editor", Log.LogType.Warning);
            return false;
        }

        var places = PlacesOfSystem();
        var program = Find(preset, arguments[0], places);
        if (program == null)
        {
            Log.WriteLine($"{(preset.Name == Custom ? arguments[0] : preset.Name)} wasn't found: Preferences > Engine's code editor picks the one to open " +
                          "engine sources in, or names its command lines", Log.LogType.Warning);
            return false;
        }

        var info = StartInfo(program, arguments.Skip(1).ToList(), folder);
        try
        {
            return Start(info);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            Log.WriteLine($"{program} couldn't be started: {exception.Message}", Log.LogType.Warning);
            return false;
        }
    }

    // The preset's program: its installs (Windows), its names on the PATH, its Snap, its Flatpak (Linux); for your own command line its first
    // argument, a path or a name on the PATH (one not found there is started as it is)
    internal static EditorProgram? Find(Preset preset, string first, Places places)
    {
        if (preset.Name == Custom)
        {
            if (string.IsNullOrWhiteSpace(first))
            {
                return null;
            }

            if (Path.IsPathRooted(first))
            {
                return File.Exists(first) ? new EditorProgram(first, null) : null;
            }

            string[] names = places.IsWindows && Path.GetExtension(first).Length == 0 ? [first + ".exe", first + ".cmd", first + ".bat"] : [first];
            return new EditorProgram(ProgramSearch.FindOnPath(names, places.PathVariable) ?? first, null);
        }

        if (places.IsWindows)
        {
            var installed = preset.WindowsInstalls
                .SelectMany(install => new[] { places.LocalAppData }.Concat(places.ProgramFolders).Where(root => !string.IsNullOrEmpty(root))
                    .Select(root => Path.Combine([root, .. install.Split('\\')])))
                .FirstOrDefault(File.Exists);
            installed ??= ProgramSearch.FindOnPath(preset.WindowsNames, places.PathVariable);
            return installed == null ? null : new EditorProgram(installed, null);
        }

        var onPath = ProgramSearch.FindOnPath(preset.LinuxNames, places.PathVariable) ??
                     (preset.Snap != null && File.Exists(Path.Combine(places.SnapBin, preset.Snap)) ? Path.Combine(places.SnapBin, preset.Snap) : null);
        if (onPath != null)
        {
            return new EditorProgram(onPath, null);
        }

        return places.IsLinux && preset.FlatpakId != null && ProgramSearch.IsFlatpakInstalled(preset.FlatpakId, places.Home) ? new EditorProgram(null, preset.FlatpakId) : null;
    }

    internal static ProcessStartInfo StartInfo(EditorProgram program, IReadOnlyList<string> arguments, string folder)
    {
        ProcessStartInfo info;
        if (program.FlatpakId != null)
        {
            info = ProgramSearch.FlatpakStartInfo(program.FlatpakId, [folder]);
        }
        else if (program.ThroughCmd)
        {
            // cmd.exe takes no argument list: one command line of its own quoting, /s taking the outer quotes off
            return new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                Arguments = $"/d /s /c \"{CmdLine(program.Executable!, arguments)}\""
            };
        }
        else
        {
            info = new ProcessStartInfo(program.Executable!) { UseShellExecute = false };
        }

        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return info;
    }

    // cmd's metacharacters, each escaped with a caret
    private static readonly Regex CmdMetacharacters = new(@"([()\][%!^""`<>&|;, *?])");

    // A .cmd or .bat program and its arguments as one command line for cmd.exe /d /s /c "...": the program's metacharacters escaped, every
    // argument quoted the way the C runtime reads it (backslashes before a quote and at the end doubled, quotes escaped) and its
    // metacharacters escaped twice, cmd reading them once and the batch file's %* again
    internal static string CmdLine(string program, IEnumerable<string> arguments)
    {
        return string.Join(' ', new[] { CmdMetacharacters.Replace(program, "^$1") }.Concat(arguments.Select(CmdArgument)));
    }

    private static string CmdArgument(string argument)
    {
        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var character in argument)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', character == '"' ? backslashes * 2 + 1 : backslashes);
            backslashes = 0;
            quoted.Append(character);
        }

        quoted.Append('\\', backslashes * 2).Append('"');
        var escaped = CmdMetacharacters.Replace(quoted.ToString(), "^$1");
        return CmdMetacharacters.Replace(escaped, "^$1");
    }
}
