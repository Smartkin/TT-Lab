using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools.Engine.Components;

// The decomp's Python packages (splat, spimdisasm, rabbitizer, ninja and what they need) in a venv of the pinned Python, one per lock
// (<user>/venvs/<12 hex digits of the lock's SHA-256>), installed with uv pip sync --require-hashes from the lock this TT Lab embeds. A venv
// keeps its folder's path in its scripts, so it's made in place and the marker, written last, tells a whole one; one without it is made
// anew. The user's own Python has to have them itself
internal sealed class DecompPackagesComponent : ToolComponent
{
    public const string LockFileName = "tt-lab-requirements.lock";

    private readonly Func<EngineToolsOptions> _options;

    public DecompPackagesComponent(Func<EngineToolsOptions> options)
    {
        _options = options;
    }

    public override string Id => EngineComponents.DecompPackages;

    public override string Name => "The decomp's Python packages";

    public override string Description => "splat, spimdisasm, rabbitizer and ninja at the versions the decomp's split was made with, each checked by its hash";

    public override string Pin => _options().Pins.LockKey;

    public override long DownloadBytes => 20L << 20;

    public override long DiskBytes => 60L << 20;

    public override IReadOnlyList<string> DependsOn => [EngineComponents.Python, EngineComponents.Uv];

    public override ToolRoot Root => ToolRoot.User;

    public override ToolStatus Status(ToolInstallContext context)
    {
        var options = _options.In(context);
        if (options.OwnPython is { } own)
        {
            return new ToolStatus(ToolState.Overridden, $"{own} has to have them") { Label = "Your Python's" };
        }

        if (EngineTools.IsVenvInstalled(options))
        {
            return new ToolStatus(ToolState.Installed, options.Venv);
        }

        return Directory.Exists(options.Venv) ? new ToolStatus(ToolState.Missing, "An install that didn't finish") : new ToolStatus(ToolState.Missing);
    }

    public override async Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken)
    {
        var options = _options.In(context);
        if (options.OwnPython != null || !context.Reinstall.Contains(Id) && EngineTools.IsVenvInstalled(options))
        {
            return ToolOutcome.UpToDate;
        }

        ToolFolders.DeleteTree(options.Venv);
        try
        {
            context.Report(this, "Making the venv");
            var pins = options.Pins;
            var venv = await EngineComponents.RunAsync(EngineTools.Uv(options, false, "venv", "--no-project", "--python", pins.PythonVersion, options.Venv),
                cancellationToken);
            if (!venv.Succeeded || !File.Exists(options.VenvPython))
            {
                throw new ToolInstallException($"uv couldn't make the venv of Python {pins.PythonVersion}: {venv.Tail(5)}");
            }

            var lockFile = Path.Combine(options.Venv, LockFileName);
            await File.WriteAllTextAsync(lockFile, pins.LockText, cancellationToken);
            context.Report(this, "Installing the decomp's packages");
            var sync = await EngineComponents.RunAsync(EngineTools.Uv(options, false, "pip", "sync", "--require-hashes", "--python", options.VenvPython, lockFile),
                cancellationToken);
            if (!sync.Succeeded)
            {
                throw new ToolInstallException($"uv couldn't install the decomp's packages: {sync.Tail(5)}");
            }

            ToolFolders.WriteMarker(options.Venv, new ToolFolders.Marker(Id, pins.LockKey, pins.Requirements.Sha256));
        }
        catch
        {
            ToolFolders.DeleteTree(options.Venv);
            throw;
        }

        return ToolOutcome.Installed;
    }
}
