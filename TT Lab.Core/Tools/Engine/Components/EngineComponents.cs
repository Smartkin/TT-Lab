using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools.Engine.Components;

// What Tools > Install the tools installs for building the engine, into the user's tools root (a folder per pin, so two TT Labs' pins sit
// side by side): the decomp's sources at the pinned commit, ps2dev's toolchain, MSYS2's DLLs next to its programs on Windows, uv, the Python
// it installs and a venv of the decomp's packages. Each reads the user's own tools from the options when asked, so the preferences' toolchain,
// Python and clone show as theirs
internal static class EngineComponents
{
    public const string Decomp = "decomp";
    public const string Toolchain = "ps2dev";
    public const string Msys2Dlls = "msys2-dlls";
    public const string Uv = "uv";
    public const string Python = "python";
    public const string DecompPackages = "decomp-packages";

    // Registered in ToolComponents, of EngineTools.Options (the tests' through its seam)
    public static IReadOnlyList<ToolComponent> All { get; } = Create(OperatingSystem.IsWindows(), () => EngineTools.Options);

    // In the order the dialogue lists them; MSYS2's DLLs only on Windows. Each reads the pins and the user's own tools of the options whenever
    // it's asked
    public static IReadOnlyList<ToolComponent> Create(bool windows, Func<EngineToolsOptions> options)
    {
        var components = new List<ToolComponent> { new DecompSourcesComponent(options), new ToolchainComponent(options) };
        if (windows)
        {
            components.Add(new Msys2DllsComponent(options));
        }

        components.Add(new UvComponent(options));
        components.Add(new PythonComponent(options));
        components.Add(new DecompPackagesComponent(options));
        return components;
    }

    // A program an install runs, its lines in the log file; one that can't be started fails the install
    internal static async Task<EngineCommandResult> RunAsync(EngineCommand command, CancellationToken cancellationToken)
    {
        try
        {
            return await EngineProcesses.RunAsync(command, cancellationToken, line => Log.WriteLine(line, Log.LogType.Debug));
        }
        catch (EngineProcessException exception)
        {
            throw new ToolInstallException(exception.Message, exception);
        }
    }

    // The options with the installer's roots, where it installs
    internal static EngineToolsOptions In(this Func<EngineToolsOptions> options, ToolInstallContext context)
    {
        return options() with { UserRoot = context.UserRoot, ExecutableRoot = context.ExecutableRoot };
    }

    // A tool missing while another pin of it is installed next to where it goes is outdated
    internal static ToolStatus OrOutdated(this ToolStatus status, PinnedArchiveComponent archive, ToolInstallContext context, string uses)
    {
        return status.State == ToolState.Missing && archive.Asset != null && OtherPinInstalled(archive.FolderIn(context), archive.Id) is { } other
            ? new ToolStatus(ToolState.Outdated, $"{other} is installed, this TT Lab {uses} {archive.Pin}")
            : status;
    }

    // Another pin of the component installed next to the one this TT Lab wants (the folders of a tool's pins share their parent)
    private static string? OtherPinInstalled(string folder, string component)
    {
        var parent = Path.GetDirectoryName(folder);
        if (parent == null || !Directory.Exists(parent))
        {
            return null;
        }

        return Directory.EnumerateDirectories(parent).Where(other => !string.Equals(other, folder, StringComparison.Ordinal))
            .Select(ToolFolders.ReadMarker).OfType<ToolFolders.Marker>().Where(marker => marker.Component == component)
            .Select(marker => marker.Pin).Order(StringComparer.Ordinal).LastOrDefault();
    }
}
