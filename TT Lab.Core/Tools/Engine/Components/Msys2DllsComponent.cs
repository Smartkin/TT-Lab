using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools.Engine.Components;

// The DLLs ps2dev's Windows toolchain needs from MSYS2 (its programs are built in MSYS2's MINGW32 and leave them out), put next to the
// toolchain's programs by the decomp's tools/toolchain_dlls.py: each package checked against the SHA-256 MSYS2's database gives it, the live
// repository's (it can't be pinned). The script and its local_config.py are copied out of the pinned tree into <user>/msys2-dlls/tools and
// run there, so its cache (build/msys2) never lands in a source tree. Done for a toolchain once (the marker names it), offered unticked for
// the user's own toolchain, which it writes into
internal sealed class Msys2DllsComponent : ToolComponent
{
    // What every ps2dev Windows program needs, there once the script ran
    public const string SentinelDll = "libwinpthread-1.dll";
    private static readonly string[] Scripts = ["toolchain_dlls.py", "local_config.py"];

    private readonly Func<EngineToolsOptions> _options;

    public Msys2DllsComponent(Func<EngineToolsOptions> options)
    {
        _options = options;
    }

    public override string Id => EngineComponents.Msys2Dlls;

    public override string Name => "MSYS2's DLLs";

    public override string Description => "The DLLs the Windows toolchain's programs need, from MSYS2's repository, put next to them (the decomp's toolchain_dlls.py)";

    public override string Pin => "MSYS2";

    public override long DownloadBytes => 20L << 20;

    public override long DiskBytes => 30L << 20;

    public override IReadOnlyList<string> DependsOn => [EngineComponents.Decomp, EngineComponents.Toolchain, EngineComponents.DecompPackages];

    public override ToolRoot Root => ToolRoot.User;

    public override ToolStatus Status(ToolInstallContext context)
    {
        var options = _options.In(context);
        if (HasDlls(options))
        {
            return new ToolStatus(ToolState.Installed, $"Next to {options.Toolchain}'s programs");
        }

        return options.OwnToolchain is { } own
            ? new ToolStatus(ToolState.Missing, $"It puts MSYS2's DLLs into your own toolchain at {own}, tick it to let it") { AskFirst = true }
            : new ToolStatus(ToolState.Missing);
    }

    public override async Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken)
    {
        var options = _options.In(context);
        if (!context.Reinstall.Contains(Id) && HasDlls(options))
        {
            return ToolOutcome.UpToDate;
        }

        var python = options.OwnPython ?? options.VenvPython;
        if (!File.Exists(python))
        {
            throw new ToolInstallException($"{python} isn't there to run toolchain_dlls.py with");
        }

        // The installer holds the root's lock, the tree is fetched without taking it again
        var decomp = options.Pins.Decomp;
        var tree = EngineTools.FindTree(options, decomp.Commit, decomp.TreeSha256) ??
                   await EngineTools.FetchTreeAsync(options, context, decomp.Commit, decomp.TreeSha256, this, cancellationToken);
        var tools = Path.Combine(options.Msys2Folder, "tools");
        Directory.CreateDirectory(tools);
        foreach (var script in Scripts)
        {
            File.Copy(Path.Combine(tree, "tools", script), Path.Combine(tools, script), true);
        }

        context.Report(this, "Putting MSYS2's DLLs next to the toolchain's programs");
        var command = new EngineCommand(python, ["-X", "utf8", Path.Combine(tools, "toolchain_dlls.py")])
        {
            WorkingDirectory = options.Msys2Folder,
            Environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["PS2DEV"] = options.Toolchain,
                ["PS2SDK"] = null,
                ["PYTHONPATH"] = null,
                ["PYTHONHOME"] = null,
                ["PYTHONDONTWRITEBYTECODE"] = "1",
                ["PYTHONUTF8"] = "1"
            }
        };
        var result = await EngineComponents.RunAsync(command, cancellationToken);
        if (!result.Succeeded || !HasSentinel(options))
        {
            throw new ToolInstallException($"toolchain_dlls.py couldn't put MSYS2's DLLs next to the toolchain's programs: {result.Tail(5)}");
        }

        ToolFolders.WriteMarker(options.Msys2Folder, new ToolFolders.Marker(Id, options.Toolchain, null));
        return ToolOutcome.Installed;
    }

    // Done for this toolchain (a toolchain installed again comes without them)
    private static bool HasDlls(EngineToolsOptions options)
    {
        return ToolFolders.ReadMarker(options.Msys2Folder) is { } marker && marker.Component == EngineComponents.Msys2Dlls &&
               string.Equals(marker.Pin, options.Toolchain, StringComparison.OrdinalIgnoreCase) && HasSentinel(options);
    }

    private static bool HasSentinel(EngineToolsOptions options)
    {
        return File.Exists(Path.Combine(options.Toolchain, "ee", "bin", SentinelDll));
    }
}
