using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools;

/// <summary>
/// The twinstudio tools shipped next to TT Lab, each in its own folder under tools: twinmusic for the MH/MB music archives and twinpss
/// for the PSS videos. They take no file on their command line, so the file's path is handed over and put on the clipboard as well
/// </summary>
internal static class ExternalTools
{
    public const string FolderName = "tools";
    public const string ReleasesUrl = "https://github.com/Smartkin/twinstudio/releases";

    // Tests point it at a folder of their own
    internal static string ToolsFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, FolderName);

    public static string ToolName(DiscFileTool tool) => tool == DiscFileTool.Music ? "twinmusic" : "twinpss";

    public static string ToolFolder(DiscFileTool tool) => Path.Combine(ToolsFolder, ToolName(tool));

    public static string? FindExecutable(DiscFileTool tool)
    {
        var name = ToolName(tool);
        var folder = ToolFolder(tool);
        string[] candidates = OperatingSystem.IsWindows() ? [$"{name}.exe"] : [name, $"{name}.exe"];
        foreach (var candidate in candidates)
        {
            var path = Path.Combine(folder, candidate);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    public static string MissingMessage(DiscFileTool tool)
    {
        return $"{ToolName(tool)} isn't installed: Tools > Install the tools gets it from the twinstudio releases into {ToolFolder(tool)}";
    }

    /// <summary>
    /// The release asset of a tool for the operating system, none for one twinstudio isn't built for
    /// </summary>
    public static string? ReleaseAssetName(DiscFileTool tool)
    {
        if (OperatingSystem.IsWindows())
        {
            return $"{ToolName(tool)}-windows-latest.zip";
        }

        return OperatingSystem.IsLinux() ? $"{ToolName(tool)}-ubuntu-latest.zip" : null;
    }

    /// <summary>
    /// Installs the latest release of both tools for this system into their folders, in place of what's there, through Tools.Install: each
    /// zip checked by the size and SHA-256 GitHub gives for it and extracted safely, the tools folder locked meanwhile
    /// </summary>
    public static async Task<bool> InstallAsync(CancellationToken cancellation = default)
    {
        using var context = ToolInstallContext.Default();
        var report = await ToolsInstaller.InstallAsync(TwinstudioComponent.All, context, cancellation);
        return report.Succeeded;
    }

    /// <summary>
    /// Unpacks a tool's release zip into its folder in place of what's there, and makes its executable runnable
    /// </summary>
    public static void InstallFromZip(DiscFileTool tool, Stream zip)
    {
        ToolFolders.Replace(ToolFolder(tool), into => TwinstudioComponent.Unpack(tool, zip, into));
    }

    /// <summary>
    /// Starts the tool in its own folder, with the file to open as its argument
    /// </summary>
    public static bool Launch(DiscFileTool tool, string? filePath = null)
    {
        var executable = FindExecutable(tool);
        if (executable == null)
        {
            Log.WriteLine(MissingMessage(tool), Log.LogType.Warning);
            return false;
        }

        try
        {
            // Zips extracted by other tools lose the executable bit
            if (!OperatingSystem.IsWindows() && !File.GetUnixFileMode(executable).HasFlag(UnixFileMode.UserExecute))
            {
                File.SetUnixFileMode(executable, File.GetUnixFileMode(executable) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }

            var info = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable), UseShellExecute = false };
            if (filePath != null)
            {
                info.ArgumentList.Add(filePath);
            }

            Process.Start(info);
            Log.WriteLine(filePath == null ? $"Started {ToolName(tool)}" : $"Started {ToolName(tool)} for {filePath}, the path is on the clipboard");
            return true;
        }
        catch (Exception ex)
        {
            Log.WriteLine($"Couldn't start {ToolName(tool)}: {ex.Message}", Log.LogType.Error);
            return false;
        }
    }

    public static void OpenInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.WriteLine($"Couldn't open {url}: {ex.Message}", Log.LogType.Warning);
        }
    }

    public static void ShowInFileManager(string path)
    {
        try
        {
            var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.WriteLine($"Couldn't open {path}: {ex.Message}", Log.LogType.Warning);
        }
    }
}
