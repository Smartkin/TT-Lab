using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Tools.Install;
using TT_Lab.Util;

namespace TT_Lab.Tools.Engine;

// What the engine's tools are run with: TT Lab's own environment scrubbed of what would change what they do (the user's Python, a PS2DEV of
// their own, the decomp's own variables), the toolset's PS2DEV, PS2SDK and venv, Python's UTF-8 and C's quotes. TT Lab never writes the
// decomp's local.json, its variables win over it anyway
internal static class EngineEnvironment
{
    public static readonly IReadOnlyList<string> Removed =
    [
        "PYTHONPATH", "PYTHONHOME", "PYTHONSTARTUP", "VIRTUAL_ENV", "CONDA_PREFIX", "PS2DEV", "PS2SDK", "PLATFORM", "TWINSANITY_ISO", "PCSX2"
    ];

    // The warnings resolving the tools gave, told once each
    private static readonly ConcurrentDictionary<string, byte> Warned = new();

    // The variables set over TT Lab's environment (null taking one out): the venv's programs first on the PATH, so build.py takes its ninja
    public static IReadOnlyDictionary<string, string?> For(EngineToolset toolset, bool windows, string? path = null)
    {
        var environment = new Dictionary<string, string?>(windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var name in Removed)
        {
            environment[name] = null;
        }

        environment["PS2DEV"] = toolset.Ps2Dev;
        environment["PS2SDK"] = toolset.Ps2Sdk;
        environment["PLATFORM"] = "ps2";
        path ??= Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        if (toolset.VenvBin is { } venvBin)
        {
            environment["PATH"] = path.Length == 0 ? venvBin : venvBin + (windows ? ';' : ':') + path;
            environment["VIRTUAL_ENV"] = Path.GetDirectoryName(venvBin);
        }

        environment["PYTHONUTF8"] = "1";
        environment["PYTHONIOENCODING"] = "utf-8";
        environment["PYTHONDONTWRITEBYTECODE"] = "1";
        environment["PYTHONNOUSERSITE"] = "1";
        // GCC's plain quotes
        environment["LC_ALL"] = "C";
        environment["NINJA_STATUS"] = "[%f/%t] ";
        return environment;
    }

    // <python> -X utf8 <arguments> in the folder. Not -I: build.py imports toolchain_dlls from its own folder
    public static EngineCommand Python(EngineToolset toolset, string folder, params string[] arguments)
    {
        var windows = EngineTools.Options.Windows;
        return new EngineCommand(toolset.Python, ["-X", "utf8", .. arguments]) { WorkingDirectory = folder, Environment = For(toolset, windows) };
    }

    // The tools the folder builds with: TT Lab's (EngineTools.ResolveAsync), with a venv of the folder's own requirements.txt when it isn't
    // the one the pinned lock was made of (made with uv once, unlocked, logged), never with the user's own Python, which has to have them.
    // An EngineToolsMissingException names what's missing
    public static async Task<EngineToolset> ResolveAsync(EngineFolder folder, CancellationToken cancellationToken)
    {
        var resolution = await EngineTools.ResolveAsync(cancellationToken);
        foreach (var warning in resolution.Warnings.Where(warning => Warned.TryAdd(warning, 0)))
        {
            Log.WriteLine(warning, Log.LogType.Warning);
        }

        if (resolution.Toolset is not { } toolset)
        {
            throw new EngineToolsMissingException(resolution.Problems);
        }

        if (toolset.OwnPython || toolset.Uv == null || !File.Exists(folder.RequirementsPath))
        {
            return toolset;
        }

        var options = EngineTools.Options;
        var requirementsSha256 = EnginePins.Sha256(File.ReadAllText(folder.RequirementsPath).Replace("\r\n", "\n"));
        if (string.Equals(requirementsSha256, options.Pins.Requirements.RequirementsSha256, StringComparison.OrdinalIgnoreCase))
        {
            return toolset;
        }

        var venv = Path.Combine(options.UserRoot, "venvs", "requirements-" + requirementsSha256[..12]);
        var venvBin = Path.Combine(venv, options.Windows ? "Scripts" : "bin");
        var venvPython = Path.Combine(venvBin, options.Windows ? "python.exe" : "python");
        var marker = ToolFolders.ReadMarker(venv);
        if (marker is not { Component: RequirementsVenvComponent } || marker.Sha256 != requirementsSha256 || !File.Exists(venvPython))
        {
            using (await FileLock.AcquireAsync(Path.Combine(options.UserRoot, ToolInstallContext.LockFileName), Timeout.InfiniteTimeSpan, cancellationToken))
            {
                await MakeVenvAsync(options, folder, venv, venvPython, requirementsSha256, cancellationToken);
            }
        }

        return toolset with { Python = venvPython, VenvBin = venvBin };
    }

    private const string RequirementsVenvComponent = "engine-requirements";

    // The engine sources' requirements.txt isn't the one TT Lab's lock was made of (another base commit, or edited): its packages in a venv of
    // their own, installed unlocked from it
    private static async Task MakeVenvAsync(EngineToolsOptions options, EngineFolder folder, string venv, string venvPython, string requirementsSha256,
        CancellationToken cancellationToken)
    {
        if (ToolFolders.ReadMarker(venv) is { Component: RequirementsVenvComponent } marker && marker.Sha256 == requirementsSha256 && File.Exists(venvPython))
        {
            return;
        }

        Log.WriteLine($"The engine sources' requirements.txt isn't the one TT Lab's lock was made of, their packages go into a venv of their own: {venv}");
        ToolFolders.DeleteTree(venv);
        try
        {
            var made = await EngineProcesses.RunAsync(EngineTools.Uv(options, false, "venv", "--no-project", "--python", options.Pins.PythonVersion, venv),
                cancellationToken, line => Log.WriteLine(line, Log.LogType.Debug));
            if (!made.Succeeded || !File.Exists(venvPython))
            {
                throw new EngineSetupException($"uv couldn't make the venv of the engine sources' requirements: {made.Tail(5)}");
            }

            var installed = await EngineProcesses.RunAsync(EngineTools.Uv(options, false, "pip", "install", "--python", venvPython, "-r", folder.RequirementsPath),
                cancellationToken, line => Log.WriteLine(line, Log.LogType.Debug));
            if (!installed.Succeeded)
            {
                throw new EngineSetupException($"uv couldn't install the engine sources' requirements.txt: {installed.Tail(5)}");
            }

            ToolFolders.WriteMarker(venv, new ToolFolders.Marker(RequirementsVenvComponent, requirementsSha256[..12], requirementsSha256));
        }
        catch
        {
            ToolFolders.DeleteTree(venv);
            throw;
        }
    }
}

// The engine's tools aren't there or don't run: the problems name what gets each (Tools > Install the tools, Preferences > Engine)
internal sealed class EngineToolsMissingException : Exception
{
    public EngineToolsMissingException(IReadOnlyList<string> problems)
        : base("The engine's tools aren't ready: " + string.Join(" ", problems.Select(problem => problem.TrimEnd('.') + ".")))
    {
        Problems = problems;
    }

    public IReadOnlyList<string> Problems { get; }
}
