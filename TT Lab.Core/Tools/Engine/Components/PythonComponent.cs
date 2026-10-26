using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools.Engine.Components;

// The Python the decomp's tools run with, the exact version pinned, which uv installs into <user>/python (UV_PYTHON_INSTALL_DIR) checked by
// its own checksums of python-build-standalone's builds: no executables put on the user's PATH, none registered with Windows. The user's own
// Python (Preferences > Engine) stands in for it
internal sealed class PythonComponent : ToolComponent
{
    private readonly Func<EngineToolsOptions> _options;

    public PythonComponent(Func<EngineToolsOptions> options)
    {
        _options = options;
    }

    public override string Id => EngineComponents.Python;

    public override string Name => "Python";

    public override string Description => "The Python the decomp's tools (the split, the build) run with, installed by uv";

    public override string Pin => _options().Pins.PythonVersion;

    public override long DownloadBytes => 32L << 20;

    public override long DiskBytes => 110L << 20;

    public override IReadOnlyList<string> DependsOn => [EngineComponents.Uv];

    public override ToolRoot Root => ToolRoot.User;

    public override ToolStatus Status(ToolInstallContext context)
    {
        var options = _options.In(context);
        if (options.OwnPython is { } own)
        {
            return new ToolStatus(ToolState.Overridden, own);
        }

        return options.ManagedPython != null ? new ToolStatus(ToolState.Installed, $"Python {options.Pins.PythonVersion}") : new ToolStatus(ToolState.Missing);
    }

    public override async Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken)
    {
        var options = _options.In(context);
        var reinstall = context.Reinstall.Contains(Id);
        if (options.OwnPython != null || !reinstall && options.ManagedPython != null)
        {
            return ToolOutcome.UpToDate;
        }

        var version = options.Pins.PythonVersion;
        context.Report(this, $"Installing Python {version} with uv");
        List<string> arguments = ["python", "install", version, "--no-bin"];
        if (options.Windows)
        {
            arguments.Add("--no-registry");
        }

        if (reinstall)
        {
            arguments.Add("--reinstall");
        }

        var result = await EngineComponents.RunAsync(EngineTools.Uv(options, true, [.. arguments]), cancellationToken);
        if (!result.Succeeded || options.ManagedPython == null)
        {
            throw new ToolInstallException($"uv couldn't install Python {version}: {result.Tail(5)}");
        }

        return ToolOutcome.Installed;
    }
}
