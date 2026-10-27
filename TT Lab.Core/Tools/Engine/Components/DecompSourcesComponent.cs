using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tools.Engine.Components;

// The decomp's sources at the commit this TT Lab pins, what Add Engine Sources copies into a project: GitHub's archive of the commit into
// <user>/decomp/<commit>, checked by its tree hash (GitHub's archives aren't the same bytes every time, their files are). Installed when the
// tree is there or next to the executable (CI's); a clone of the user's (Preferences > Engine, TT_LAB_DECOMP) gives the trees instead
internal sealed class DecompSourcesComponent : ToolComponent
{
    private readonly Func<EngineToolsOptions> _options;

    public DecompSourcesComponent(Func<EngineToolsOptions> options)
    {
        _options = options;
    }

    private DecompPin Decomp => _options().Pins.Decomp;

    public override string Id => EngineComponents.Decomp;

    public override string Name => "Engine sources";

    public override string Description => $"The decomp of the game's engine ({Decomp.Repository}) at the commit this TT Lab builds, which Project > Add Engine " +
                                          "Sources copies into a project";

    public override string Pin => Decomp.Commit[..Math.Min(12, Decomp.Commit.Length)];

    // GitHub's tar.gz of the sources is about a third of them
    public override long DownloadBytes => Decomp.Bytes / 3;

    public override long DiskBytes => Decomp.Bytes;

    public override ToolRoot Root => ToolRoot.User;

    public override ToolStatus Status(ToolInstallContext context)
    {
        var options = _options.In(context);
        if (options.DecompClone is { } clone)
        {
            return new ToolStatus(ToolState.Overridden, $"Taken out of your clone {clone}" + (options.CloneFromEnvironment ? $" ({EngineTools.DecompCloneVariable})" : string.Empty));
        }

        var decomp = options.Pins.Decomp;
        var folder = EngineTools.FindTree(options, decomp.Commit, decomp.TreeSha256);
        if (folder == null)
        {
            return new ToolStatus(ToolState.Missing);
        }

        return new ToolStatus(ToolState.Installed, folder == options.ShippedDecomp(decomp.Commit) ? $"{Pin}, shipped with TT Lab" : Pin);
    }

    public override async Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken)
    {
        var options = _options.In(context);
        if (options.DecompClone != null)
        {
            return ToolOutcome.UpToDate;
        }

        var decomp = options.Pins.Decomp;
        if (!context.Reinstall.Contains(Id) && EngineTools.FindTree(options, decomp.Commit, decomp.TreeSha256) != null)
        {
            return ToolOutcome.UpToDate;
        }

        await EngineTools.FetchTreeAsync(options, context, decomp.Commit, decomp.TreeSha256, this, cancellationToken);
        return ToolOutcome.Installed;
    }
}
